using System.Diagnostics;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Game_POE2_HEADLESS=1: one new character on this server without a client, for the agent (agent/README.md). It needs no
// Auth, no login and no game window, listens on no game port and touches no save of the client's. The agent reads and plays it through the
// feed (Poe2AgentFeed: Game_POE2_AGENT_FEED_PORT, 8790 when unset). Game_POE2_HEADLESS_CLASS, _AREA and _SEED choose the
// character's class (Witch), its first area (G1_town) and the areas' layouts (random). Game_POE2_HEADLESS_SAVE is the file it
// is kept in (Poe2HeadlessRun), Game_POE2_HEADLESS_RESUME=1 goes on from it.
partial class Program
{
    const string HeadlessName = "Agent";

    internal sealed record Poe2HeadlessArea(InstanceSessionPoe2 Session, Func<Poe2HeadlessCharacter> Character, Action Leave);

    static async Task<int> RunPoe2Headless()
    {
        if (Poe2ItemTypes.Value.Count == 0 || Poe2Varieties.Value.Count == 0)
        {
            Console.Error.WriteLine("[headless] no game data in data/poe2 (Agents/docs/poe2-1.0.md).");
            return 2;
        }
        StartPoe2LaterActs();
        StartPoe2Endgame();     // Doryani gives the Beast's book in the Ziggurat Refuge
        Poe2HeadlessRun run;
        try { run = HeadlessRun(); }
        catch (InvalidDataException e)
        {
            Console.Error.WriteLine($"[headless] {e.Message}");
            return 2;
        }
        var seeds = new Random(int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_SEED"), out int chosen) ? chosen : Random.Shared.Next());

        if (Environment.GetEnvironmentVariable("Game_POE2_AGENT_FEED_PORT") is not { Length: > 0 })
            Environment.SetEnvironmentVariable("Game_POE2_AGENT_FEED_PORT", "8790");
        using var stop = new CancellationTokenSource();
        using var localStop = GameServer.Core.Diagnostics.LocalStop.Listen(stop);
        void OnCancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += OnCancel;
        bool fineTimer = OperatingSystem.IsWindows() && timeBeginPeriod(1) == 0;
        try
        {
            await using var feed = Poe2AgentFeed.StartFromEnvironment(stop.Token);
            if (feed is null) return 1;
            MonsterObjectPoe2.WithoutClient = Poe2AllTeleports = true;
            await PlayPoe2Headless(run, seeds, LoadPoe2Layout, Poe2AgentFeed.Attach, stop.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            Console.CancelKeyPress -= OnCancel;
            if (fineTimer) _ = timeEndPeriod(1);
        }
        Console.WriteLine("[headless] stopped");
        return 0;
    }

    // The run the environment asks for: one that goes on from its save, or a new character.
    internal static Poe2HeadlessRun HeadlessRun()
    {
        static string? Set(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
        string? save = Set("Game_POE2_HEADLESS_SAVE");
        if (Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_RESUME") == "1")
        {
            var saved = Poe2HeadlessRun.Load(save ?? throw new InvalidDataException("Game_POE2_HEADLESS_RESUME: Game_POE2_HEADLESS_SAVE names no file"));
            // A server that stops again and again where the save is starts in that act's town instead.
            if (Set("Game_POE2_HEADLESS_RESUME_IN_TOWN") == "1" && Poe2Areas.ById(saved.Area) is { } there && HeadlessRescue(there.Hash) is { } town)
                saved.Area = Poe2AreaId(town);
            Console.WriteLine($"[headless] going on from {save}: level {saved.Character.Level} {saved.Character.Class} in {saved.Area}, {saved.Deaths} deaths");
            if (saved.TestStart is { } given) Console.WriteLine($"[headless] *** TEST START, NOT A CAMPAIGN RUN: {given} ***");
            return saved;
        }
        string named = Set("Game_POE2_HEADLESS_CLASS") ?? nameof(CharacterClass.Witch), area = Set("Game_POE2_HEADLESS_AREA") ?? "G1_town";
        if (!Enum.TryParse(named, ignoreCase: true, out CharacterClass kind) || !Enum.IsDefined(kind))
            throw new InvalidDataException("Game_POE2_HEADLESS_CLASS: one of " + string.Join(", ", Enum.GetNames<CharacterClass>()));
        if (Set("Game_POE2_HEADLESS_TEST_START") is { } test) return HeadlessTestStart(test, Set("Game_POE2_HEADLESS_TEST_FLAGS"), kind, save);
        if (Poe2Areas.ById(area) is null) throw new InvalidDataException($"Game_POE2_HEADLESS_AREA: no area {area}");
        // The Miller's Riverbank is behind a character that starts further on.
        return new(new(kind, Items: area == "G1_1" ? null : HeadlessRiverbankItems(kind),
            QuestFlags: area == "G1_1" ? [] : ["MillerDefeated", "MillerRewardTaken", "TreeOfSoulsQuestReceived"]), area, save);
    }

    // What a Witch wears when she comes to the camp: her wand and, from a chest on the Riverbank, a Rattling Sceptre. The other
    // classes have their starting weapon.
    static IReadOnlyList<SavedItem>? HeadlessRiverbankItems(CharacterClass kind) =>
        kind == CharacterClass.Witch && Poe2Items.StartingWeapon(Poe2ItemTypes.Value, Poe2Classes.Of(kind).Index) is { } wand
            && Poe2ItemTypes.Value.Values.FirstOrDefault(t => t.Id.EndsWith("/Sceptres/FourSceptre1", StringComparison.Ordinal)) is { } sceptre
            ? [new(Poe2Equipment.Weapon1Row + 1, 0, 0, wand.Hash, 1), new(Poe2Equipment.Offhand1Row + 1, 0, 0, sceptre.Hash, 1)] : null;

    internal static async Task PlayPoe2Headless(Poe2HeadlessRun run, Random seeds, Func<string, uint, Task<ServerLevelsPoe2.AreaData>> load,
        Action<Poe2AgentFeed.Source> show, CancellationToken stop)
    {
        var sights = new Dictionary<(ushort Area, ulong Instance), AgentSight>();   // what she has seen of each area
        var kinds = new AgentKinds();                                              // and of the monsters
        var layouts = new Poe2HeadlessLayouts(seeds, load, (area, seed, layout) => Poe2Layout("headless", area.Hash, seed, layout).Exits);
        // A save can name an area this server no longer serves.
        ushort area = (Poe2Areas.ById(run.Area) ?? Poe2Areas.ById("G1_town")!).Hash;
        ushort? back = null;    // where it came from, when the way on fails
        Poe2Areas.Transfer? came = null;
        ulong through = 0;      // the instance a portal led back into
        uint ticket = 0;
        // The game's clock runs Game_POE2_HEADLESS_SPEED times as fast as the PC's, in the same frames.
        double speed = double.TryParse(Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_SPEED"), System.Globalization.CultureInfo.InvariantCulture, out double s)
            ? Math.Clamp(s, 1, 10) : 1;
        const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
        var pc = Stopwatch.StartNew();
        double Now() => pc.Elapsed.TotalSeconds * speed;
        while (true)
        {
            Poe2HeadlessArea? entered = null;
            (ushort, ulong) here = default;
            // One that could not be made a moment ago, and that lies on the way to another: straight on (Poe2HeadlessWays.Past).
            ushort? past = back is { } before ? Poe2HeadlessWays.Past(area, before) : null;
            if ((past is null || !layouts.Closed(Now()).Contains(area)) && await layouts.Get(area) is { } made)
            {
                here = (area, made.Instance);
                // A portal back leads into its own instance; when that is gone, to the area's usual way in.
                if (came is { At: not null } && through != made.Instance) came = new(came.From);
                if (came is not null) Poe2Areas.CameFrom[++ticket] = came;
                try { entered = EnterPoe2Headless(run.Character, area, ticket, made, layouts.Closed(Now())); }
                catch (Exception e) when (e is not OperationCanceledException) { Console.WriteLine($"[headless] {Poe2AreaId(area)}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            }
            if (entered is not { } visit)
            {
                if (!layouts.Closed(Now()).Contains(area)) layouts.Close(area, Now());
                if (past is { } on)
                {
                    Console.WriteLine($"[headless] {Poe2AreaId(area)} cannot be made on this server: past it from {Poe2AreaId(back!.Value)} to {Poe2AreaId(on)}");
                    (area, came) = (on, new(area));
                    continue;
                }
                ushort? to = back ?? HeadlessRescue(area);
                Console.Error.WriteLine($"[headless] {Poe2AreaId(area)} cannot be made on this server: " + (to is { } t ? $"back to {Poe2AreaId(t)}" : "nowhere else to go"));
                if (to is null) return;
                (area, came, back) = (to.Value, back is null ? null : new(area), null);
                continue;
            }
            var session = visit.Session;
            session.AgentRunOf = run.View;
            session.AgentSight = Poe2AgentSight() is { } view ? sights.TryGetValue(here, out var seen) ? seen : sights[here] = view with { Kinds = kinds } : null;
            int act = Poe2Areas.ByHash(area)?.Act ?? 1;
            void Save()
            {
                (run.Character, run.Area) = (visit.Character(), Poe2AreaId(session.LeavingTo ?? area));
                run.Save();
            }
            var player = new Poe2HeadlessPlayer(session)
            {
                OnFresh = id =>
                {
                    layouts.Fresh(Poe2Areas.ById(id)!.Hash);
                    Console.WriteLine($"[headless] {id}: a new layout at the next entry");
                },
                OnSave = Save,
            };
            double played = Now(), saved = played;
            bool alive = true;
            int failed = 0;
            player.Enter(played);
            var source = new Poe2AgentFeed.Source(radius => session.AgentView(Now(), radius),
                radius => session.AgentMapView(Now(), radius), player.Act);
            show(source);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(InstanceSessionPoe2.FrameMs));
            try
            {
                while (session.LeavingTo is null)
                {
                    await timer.WaitForNextTickAsync(stop);
                    double now = Now();
                    // A PC that cannot keep up skips frames, as at the normal speed.
                    int frames = Math.Clamp((int)Math.Round((now - played) / Frame), 1, (int)Math.Ceiling(speed));
                    try { for (int i = frames; i-- > 0 && session.LeavingTo is null;) player.Frame(played = now - i * Frame); failed = 0; }
                    // One bad frame costs nothing. An area where none works ends the server; the agent starts it again from the save.
                    catch (Exception e) when (++failed < 300)
                    {
                        if (failed < 5) Console.WriteLine($"[headless] frame: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                    }
                    run.Played(act, frames * Frame);
                    if (alive && session.PlayerLife <= 0) run.Deaths++;
                    alive = session.PlayerLife > 0;
                    if (now - saved >= Poe2HeadlessRun.SaveSeconds)
                    {
                        saved = now;
                        Save();
                    }
                }
            }
            finally { Save(); }
            visit.Leave();
            var portal = session.LeavingByPortal;
            (back, area) = (area, session.LeavingTo.Value);
            came = new(back.Value, session.LeavingAtWaypoint, ByPortal: portal is not null, At: portal?.ArriveAt);
            through = portal?.Instance ?? 0;
            Console.WriteLine($"[headless] {Poe2AreaId(back.Value)} -> {Poe2AreaId(area)}: level {run.Character.Level}, {run.Character.Gold} gold");
        }
    }

    // Where a character goes whose area cannot be made and who came from nowhere: its act's town, else the first camp.
    static ushort? HeadlessRescue(ushort area)
    {
        var here = Poe2Areas.ByHash(area);
        var town = Poe2TownPortals.TownFor(here) ?? Poe2Areas.ById("G1_town");
        return town is not null && town.Hash != area ? town.Hash : null;
    }

    // A session as HandlePoe2Async makes one for a client, without what only a client shows or buys, and without the test aids
    // that give a character something (Game_POE2_PASSIVE_POINTS, _SPIRIT, _GOLD, _QUEST_FLAGS, _MOVE_SPEED).
    internal static Poe2HeadlessArea EnterPoe2Headless(Poe2HeadlessCharacter character, ushort area, uint ticket, Poe2HeadlessLayouts.Made made,
        IReadOnlyCollection<ushort> closed)
    {
        const string remote = "headless";
        var (seed, instance, layout) = made;
        string key = Poe2ChestKey(area, instance);
        var row = Poe2Classes.Of(character.Class);
        var flags = new HashSet<string>(character.QuestFlags ?? [], StringComparer.Ordinal);
        var passives = character.Passives ?? [];
        var sheet = Poe2CharacterStats.For(row, character.Level, [.. Poe2PassiveNodes.Value.ModifiersOf([.. passives], character.WeaponSet,
                n => Poe2PassiveTreeTable.Value.OfClass(row.Index, n)),
            .. Poe2QuestTables.Value.RewardStats([.. flags])]);
        var walkable = layout.Walkable!;
        var (allExits, objects) = Poe2Layout(remote, area, seed, layout);
        allExits = Poe2CaravanExits(remote, ticket, HeadlessName, area, objects, allExits);
        allExits = Poe2HeadlessWays.AddAtEntrances(Poe2Areas.ByHash(area), allExits, Poe2WaysIn(area, layout), line => Console.WriteLine($"[headless] {Poe2AreaId(area)}: {line}"));
        IReadOnlyList<AreaTransitionObjectPoe2> exits = [.. allExits.Where(e => e.InAreaTarget is not null || !closed.Contains(e.DestinationHash16) || Poe2HeadlessWays.Past(e.DestinationHash16, area) is not null)];
        var spawn = Poe2Spawn(remote, ticket, area, allExits, objects, walkable, layout.Points);
        IReadOnlyList<(int X, int Y)> clear = [spawn, .. exits.Select(e => (e.GridX, e.GridY))];
        var (monsters, visit) = Poe2InstanceMonstersFor(remote, key, () => Poe2AreaMonsters(remote, area, seed, objects, layout, clear, key));
        var serverObjects = Poe2AreaServerObjects(remote, area, Poe2WithTileNpcs(remote, area, Poe2WithQuestObjects(remote, area, objects, layout, flags), layout));
        IReadOnlyList<ChestObjectPoe2> chests = [.. Poe2AreaChests(remote, area, seed, instance, objects, walkable, clear,
                [.. monsters.Select(m => (m.Object.GridX, m.Object.GridY)), .. serverObjects.Select(o => (o.GridX, o.GridY))]),
            .. Poe2QuestChests(remote, area, layout, flags)];
        var scenes = Poe2Scenes(remote, area, objects, exits, layout);
        exits = Poe2LateWays(area, exits, layout, spawn, objects, [.. monsters.Where(m => Poe2BossTable.Value.Find(m.VarietyId) is not null).Select(m => (m.Object.GridX, m.Object.GridY)),
            .. serverObjects.Where(o => o.IsNpc || o.IsWaypoint).Select(o => (o.GridX, o.GridY)), .. scenes.Select(s => s.At).OfType<(int, int)>()]);
        var weapon = Poe2Items.StartingWeapon(Poe2ItemTypes.Value, row.Index);
        var basic = Poe2StartingSkills.For(row, weapon);
        IReadOnlyList<int> gems = [.. character.Gems ?? []];
        IReadOnlyList<int> slots = character.SkillSlots ?? [];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(spawn.X, spawn.Y,
                Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
                Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(row, weapon)],
                Name: HeadlessName, ClassRow: row.Index, Experience: character.Experience,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(Poe2GemTable.Value, gems, InstanceGemsPoe2.HandOf(basic))],
                Visible: weapon is null ? null : [Poe2Items.Visible(weapon)],
                QuestFlags: [.. Poe2QuestTables.Value.FlagRows([.. flags])]),
            objectType: row.ObjectType, walkable: walkable, walkSpeed: DirectionWalk.DefaultSpeed * (100 + sheet.MovementPercent) / 100.0,
            exits: exits, monsters: monsters, minion: Poe2Minion(remote, (byte)Math.Clamp(character.Level, 1, 100)), minionAt: level => Poe2Minion(remote, level),
            levelStarts: Poe2Experience.LevelStarts, itemTypes: Poe2ItemTypes.Value, weapon: weapon, serverObjects: serverObjects,
            questFlags: flags, waypoints: character.Waypoints, quests: Poe2QuestTables.Value, area: Poe2Areas.ByHash(area),
            passives: passives, passiveNodes: Poe2PassiveNodes.Value, gold: character.Gold,
            gems: gems, gemTable: Poe2GemTable.Value, startingGem: character.Gems is null, startingUncutGem: character.Gems is null && flags.Contains("MillerRewardTaken"),
            items: character.Items, startingFlasks: true,
            skillSlots: slots, onSkillSlots: list => slots = [.. list], weaponSet: character.WeaponSet, mods: Poe2ModTable.Value,
            checkpoints: Poe2Checkpoints.GetValueOrDefault(Poe2CheckpointKey(HeadlessName, area, instance)),
            onCheckpoints: list => Poe2Checkpoints[Poe2CheckpointKey(HeadlessName, area, instance)] = [.. list],
            chests: chests, openedChests: Poe2OpenedChests.GetValueOrDefault(key), onChests: list => Poe2OpenedChests[key] = [.. list],
            heldBlockers: Poe2HeldBlockers(remote, area, objects, Poe2QuestObjectTypes.Value))
        {
            WaitForClient = true,
            ExitsByClick = Poe2LiveRules.Enabled,
            WalkArea = layout.Cells is { } cells ? Poe2Pathfinder.Area.FromGrid(cells, layout.Width, layout.Height) : null,
            LaterActsTravel = Poe2Travel.Enabled,
            MinionOf = (variety, level) => Poe2Minion(remote, level, variety),
            Buffs = Poe2BuffTable.Value,
            BossTable = Poe2Bosses.Enabled ? Poe2BossTable.Value : Poe2Bosses.Empty,
            OnBossKilled = boss => Poe2BossDied(remote, key, boss),
            QuestObjectsOn = Poe2QuestObjectsOn, QuestTriggers = Poe2QuestTriggers(remote, area, objects, layout),
            RewardWindow = Poe2RewardWindowOn, VendorStocks = character.VendorStocks, LeftQuestItems = character.QuestItemsLeft.GetValueOrDefault(key) ?? [],
            QuestTravel = Environment.GetEnvironmentVariable("Game_POE2_QUEST_TRAVEL") == "1",
            RequireMiller = Poe2CampaignStart && Poe2Bosses.Enabled, Benches = Poe2Benches.Enabled,
            TownPortalOn = Poe2TownPortalOn, TownPortalCast = Poe2TownPortalCast, TownPortalType = Poe2TownPortalType,
            TownPortalCostsScroll = Poe2TownPortalCost, PortalCharacter = HeadlessName, PortalInstance = instance,
            TownPortalSpot = Poe2TownPortals.Spot(objects),
            Scenes = scenes, EndgameOn = Poe2EndgameOn && Poe2Endgame.Enabled, EndgameCharacter = HeadlessName,
            AgentClosed = [.. closed.Where(c => !Poe2HeadlessWays.LeadsOn(c)).Select(Poe2AreaId)],
            AgentNoWayTo = [.. Poe2HeadlessWays.NoWayTo(Poe2Areas.ByHash(area), exits).Where(to => !closed.Contains(to.Hash)).Select(to => to.Id)],
        };
        session.PortalLog = line => Console.WriteLine($"[headless] portal: {line}");
        session.Uniques = Poe2Uniques.Current.DropPool(Poe2ItemTypes.Value);
        session.UniqueRoller = (type, random) => Poe2Uniques.Current.ChanceUnique(type, Poe2ItemTypes.Value, random);
        session.SetUpPassiveRules(Poe2PassiveTreeTable.Value, Poe2PassiveRulesOn, Poe2AscendancyOn, Poe2PassiveDamageOn);
        return new(session, () => character with
        {
            Experience = session.Experience, Gold = session.Gold, Items = session.SavedItems, QuestFlags = session.QuestFlags,
            Waypoints = session.Waypoints, Passives = session.Passives, Gems = session.Gems, SkillSlots = slots, WeaponSet = session.WeaponSet,
        }, () =>
        {
            Poe2LeaveInstance(visit, session);
            character.QuestItemsLeft[key] = session.QuestItemsLeft;
        });
    }
}
