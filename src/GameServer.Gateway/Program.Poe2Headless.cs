using System.Diagnostics;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Game_POE2_HEADLESS=1: one new character on this server without a client, for the agent (agent/README.md). It needs no
// Auth, no login and no game window, listens on no game port and saves nothing. The agent reads and plays it through the
// feed (Poe2AgentFeed: Game_POE2_AGENT_FEED_PORT, 8790 when unset). Game_POE2_HEADLESS_CLASS, _AREA and _SEED choose the
// character's class (Witch), its first area (G1_town) and the areas' layouts (random).
partial class Program
{
    const string HeadlessName = "Agent";
    const int HeadlessSeeds = 4;

    // What the character takes from one area to the next, as Auth keeps it for a client's character.
    sealed record Poe2HeadlessCharacter(CharacterClass Class, uint Experience = 0, uint Gold = 0, IReadOnlyList<SavedItem>? Items = null,
        IReadOnlyCollection<string>? QuestFlags = null, IReadOnlyCollection<string>? Waypoints = null, IReadOnlyCollection<int>? Passives = null,
        IReadOnlyCollection<int>? Gems = null, IReadOnlyList<int>? SkillSlots = null, byte WeaponSet = 0)
    {
        // As the Gateway keeps it for a client's character: a stock outlives the visit to the camp.
        public Poe2VendorStocks VendorStocks { get; } = new();
        /// <summary>The quest items it left on the ground, per area instance.</summary>
        public Dictionary<string, IReadOnlyList<GroundQuestItem>> QuestItemsLeft { get; } = [];
        public int Level => Math.Max(1, Poe2Experience.LevelStarts.Count(start => start <= Experience));
    }

    sealed record Poe2HeadlessArea(InstanceSessionPoe2 Session, Func<Poe2HeadlessCharacter> Leave);

    static async Task<int> RunPoe2Headless()
    {
        if (Poe2ItemTypes.Value.Count == 0 || Poe2Varieties.Value.Count == 0)
        {
            Console.Error.WriteLine("[headless] no game data in data/poe2 (Agents/docs/poe2-1.0.md).");
            return 2;
        }
        if (!Enum.TryParse(Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_CLASS") is { Length: > 0 } wanted ? wanted : nameof(CharacterClass.Witch),
                ignoreCase: true, out CharacterClass kind) || !Enum.IsDefined(kind))
        {
            Console.Error.WriteLine("[headless] Game_POE2_HEADLESS_CLASS: one of " + string.Join(", ", Enum.GetNames<CharacterClass>()));
            return 2;
        }
        string startId = Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_AREA") is { Length: > 0 } named ? named : "G1_town";
        if (Poe2Areas.ById(startId) is not { } start)
        {
            Console.Error.WriteLine($"[headless] Game_POE2_HEADLESS_AREA: no area {startId}");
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
            StartPoe2LaterActs();
            MonsterObjectPoe2.WithoutClient = Poe2AllTeleports = true;
            // The Miller's Riverbank is behind a character that starts further on.
            var character = new Poe2HeadlessCharacter(kind, Items: startId == "G1_1" ? null : HeadlessRiverbankItems(kind),
                QuestFlags: startId == "G1_1" ? [] : ["MillerDefeated", "MillerRewardTaken", "TreeOfSoulsQuestReceived"]);
            await PlayPoe2Headless(character, start, seeds, stop.Token);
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

    // What a Witch wears when she comes to the camp: her wand and, from a chest on the Riverbank, a Rattling Sceptre. The other
    // classes have their starting weapon.
    static IReadOnlyList<SavedItem>? HeadlessRiverbankItems(CharacterClass kind) =>
        kind == CharacterClass.Witch && Poe2Items.StartingWeapon(Poe2ItemTypes.Value, Poe2Classes.Of(kind).Index) is { } wand
            && Poe2ItemTypes.Value.Values.FirstOrDefault(t => t.Id.EndsWith("/Sceptres/FourSceptre1", StringComparison.Ordinal)) is { } sceptre
            ? [new(Poe2Equipment.Weapon1Row + 1, 0, 0, wand.Hash, 1), new(Poe2Equipment.Offhand1Row + 1, 0, 0, sceptre.Hash, 1)] : null;

    static async Task PlayPoe2Headless(Poe2HeadlessCharacter character, Poe2Areas.Area start, Random seeds, CancellationToken stop)
    {
        var layouts = new Dictionary<ushort, (uint Seed, ServerLevelsPoe2.AreaData Layout)>();
        var closed = new HashSet<ushort>();   // areas this server cannot make: their exits are taken away
        ushort area = start.Hash, from = 0;
        bool byWaypoint = false;
        uint ticket = 0;
        // The game's clock runs Game_POE2_HEADLESS_SPEED times as fast as the PC's, in the same frames.
        double speed = double.TryParse(Environment.GetEnvironmentVariable("Game_POE2_HEADLESS_SPEED"), System.Globalization.CultureInfo.InvariantCulture, out double s)
            ? Math.Clamp(s, 1, 10) : 1;
        const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
        var pc = Stopwatch.StartNew();
        double Now() => pc.Elapsed.TotalSeconds * speed;
        while (true)
        {
            if (await HeadlessLayout(area, layouts, seeds) is not { } made)
            {
                Console.Error.WriteLine($"[headless] {Poe2AreaId(area)} cannot be made on this server");
                if (from == 0) return;
                closed.Add(area);
                (area, from, byWaypoint) = (from, area, false);
                continue;
            }
            if (from != 0) Poe2Areas.CameFrom[++ticket] = new(from, ByWaypoint: byWaypoint);
            var visit = EnterPoe2Headless(character, area, ticket, made.Seed, made.Layout, closed);
            var session = visit.Session;
            var player = new Poe2HeadlessPlayer(session);
            double played = Now();
            player.Enter(played);
            var source = new Poe2AgentFeed.Source(radius => session.AgentView(Now(), radius),
                radius => session.AgentMapView(Now(), radius), player.Act);
            Poe2AgentFeed.Attach(source);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(InstanceSessionPoe2.FrameMs));
            while (session.LeavingTo is null)
            {
                await timer.WaitForNextTickAsync(stop);
                double now = Now();
                // A PC that cannot keep up skips frames, as at the normal speed.
                int frames = Math.Clamp((int)Math.Round((now - played) / Frame), 1, (int)Math.Ceiling(speed));
                try { for (int i = frames; i-- > 0 && session.LeavingTo is null;) player.Frame(played = now - i * Frame); }
                catch (Exception e) { Console.WriteLine($"[headless] frame: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            }
            character = visit.Leave();
            (from, area, byWaypoint) = (area, session.LeavingTo.Value, session.LeavingAtWaypoint);
            Console.WriteLine($"[headless] {Poe2AreaId(from)} -> {Poe2AreaId(area)}: level {character.Level}, {character.Gold} gold");
        }
    }

    // An area keeps its layout for the whole run. Some seeds do not generate: others are tried.
    static async Task<(uint Seed, ServerLevelsPoe2.AreaData Layout)?> HeadlessLayout(ushort area,
        Dictionary<ushort, (uint Seed, ServerLevelsPoe2.AreaData Layout)> layouts, Random seeds)
    {
        if (layouts.TryGetValue(area, out var known)) return known;
        if (Poe2Areas.ByHash(area) is not { } info) return null;
        for (int attempt = 0; attempt < HeadlessSeeds; attempt++)
        {
            uint seed = info.Town ? (uint)attempt + 1 : (uint)seeds.Next(1, int.MaxValue);
            var layout = await LoadPoe2Layout(info.Id, seed);
            if (layout.Walkable is not null && layout.Objects is not null) return layouts[area] = (seed, layout);
        }
        return null;
    }

    // A session as HandlePoe2Async makes one for a client, without what only a client shows or buys.
    static Poe2HeadlessArea EnterPoe2Headless(Poe2HeadlessCharacter character, ushort area, uint ticket, uint seed,
        ServerLevelsPoe2.AreaData layout, IReadOnlySet<ushort> closed)
    {
        const string remote = "headless";
        const ulong instance = 1;
        string key = Poe2ChestKey(area, instance);
        var row = Poe2Classes.Of(character.Class);
        var flags = new HashSet<string>(character.QuestFlags ?? [], StringComparer.Ordinal);
        var passives = character.Passives ?? [];
        var sheet = Poe2CharacterStats.For(row, character.Level, [.. Poe2PassiveNodes.Value.ModifiersOf([.. passives], character.WeaponSet),
            .. Poe2QuestTables.Value.RewardStats([.. flags])]);
        var walkable = layout.Walkable!;
        var (allExits, objects) = Poe2Layout(remote, area, seed, layout);
        IReadOnlyList<AreaTransitionObjectPoe2> exits = [.. allExits.Where(e => e.InAreaTarget is not null || !closed.Contains(e.DestinationHash16))];
        var spawn = Poe2Spawn(remote, ticket, area, allExits, objects, walkable, layout.Points);
        IReadOnlyList<(int X, int Y)> clear = [spawn, .. exits.Select(e => (e.GridX, e.GridY))];
        var (monsters, visit) = Poe2InstanceMonstersFor(remote, key, () => Poe2AreaMonsters(remote, area, seed, objects, layout, clear, key));
        var serverObjects = Poe2AreaServerObjects(remote, area, Poe2WithTileNpcs(remote, area, Poe2WithQuestObjects(remote, area, objects, layout, flags), layout));
        IReadOnlyList<ChestObjectPoe2> chests = [.. Poe2AreaChests(remote, area, seed, instance, objects, walkable, clear,
                [.. monsters.Select(m => (m.Object.GridX, m.Object.GridY)), .. serverObjects.Select(o => (o.GridX, o.GridY))]),
            .. Poe2QuestChests(remote, area, layout, flags)];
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
            chests: chests, openedChests: Poe2OpenedChests.GetValueOrDefault(key), onChests: list => Poe2OpenedChests[key] = [.. list],
            heldBlockers: Poe2HeldBlockers(remote, area, objects, Poe2QuestObjectTypes.Value))
        {
            WaitForClient = true,
            WalkArea = layout.Cells is { } cells ? Poe2Pathfinder.Area.FromGrid(cells, layout.Width, layout.Height) : null,
            LaterActsTravel = Poe2LaterActsOn,
            MinionOf = (variety, level) => Poe2Minion(remote, level, variety),
            Buffs = Poe2BuffTable.Value,
            BossTable = Poe2Bosses.Enabled ? Poe2BossTable.Value : Poe2Bosses.Empty,
            OnBossKilled = boss => Poe2BossDied(remote, key, boss),
            QuestObjectsOn = Poe2QuestObjectsOn, QuestTriggers = Poe2QuestTriggers(remote, area, objects, layout),
            RewardWindow = Poe2RewardWindowOn, VendorStocks = character.VendorStocks, LeftQuestItems = character.QuestItemsLeft.GetValueOrDefault(key) ?? [],
        };
        session.Uniques = Poe2Uniques.Current.DropPool(Poe2ItemTypes.Value);
        session.SetUpPassiveRules(Poe2PassiveTreeTable.Value, Poe2PassiveRulesOn, Poe2AscendancyOn, Poe2PassiveDamageOn);
        return new(session, () =>
        {
            Poe2LeaveInstance(visit, session);
            character.QuestItemsLeft[key] = session.QuestItemsLeft;
            return character with
            {
                Experience = session.Experience, Gold = session.Gold, Items = session.SavedItems, QuestFlags = session.QuestFlags,
                Waypoints = session.Waypoints, Passives = session.Passives, Gems = session.Gems, SkillSlots = slots, WeaponSet = session.WeaponSet,
            };
        });
    }
}
