using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Placed = GameServer.Core.World.Poe2Areas.PlacedObject;

namespace GameServer.Gateway.Tests;

/// <summary>Act 5 and the interludes against the real session, in small stand-ins of their areas (Poe2Act5Quests, Poe2InterludeQuests,
/// Poe2LateScenes): one character goes through every place in its order and ends with all four books.</summary>
[Collection("Private campaign")]   // it changes the served areas and the endgame of the whole process
public sealed class Poe2HeadlessAct5Tests : IDisposable
{
    const string M = "Metadata/Monsters/", Q5 = "Metadata/Items/QuestItems/Gallows/Act5/", Q6 = "Metadata/Items/QuestItems/Gallows/Act6/", N = "Metadata/NPC/Four_Act";
    const string Beast = M + "TheBeast/Phase1/TheBeastPhase1", Beast2 = M + "TheBeast/Phase2/TheBeastPhase2_";

    static readonly string[] Way = ["G5_1", "G5_town", "G5_2", "G5_3_1", "G5_5", "G5_7", "G5_8_1", "G5_9", "G5_10", "G5_11", "G5_12", "G5_13", "G5_14", "G5_15", "G5_16",
        "G6_town", "G6_1", "G6_5", "G6_6_1", "G6_6_2"];
    static readonly Dictionary<string, string> Beside = new() { ["G5_6"] = "G5_5", ["G5_4"] = "G5_10", ["G6_2"] = "G6_1", ["G6_3"] = "G6_1", ["G6_4"] = "G6_1" };
    static readonly Poe2Areas.Area Hub = new("G_Endgame_Town", 0x6e19, 65, ["G6_6_2"], Town: true, Act: 10);
    static readonly Poe2Areas.Area[] Areas = [new("G4_town", 0x7300, 53, ["G5_1"], Town: true, Act: 4),
        .. Way.Select((id, i) => new Poe2Areas.Area(id, (ushort)(0x7301 + i), 60, [.. Way.Where((_, k) => Math.Abs(k - i) == 1), .. Beside.Where(b => b.Value == id).Select(b => b.Key)],
            Town: id.EndsWith("town"), Act: id[1] - '0')),
        .. Beside.Select((b, i) => new Poe2Areas.Area(b.Key, (ushort)(0x7341 + i), 60, [b.Value], Act: b.Key[1] - '0'))];

    static Poe2Items.ItemType Type(string id, uint hash) => new(id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Quest"]);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Type(Q5 + "CyclopsBossDrop", 0x5101), Type(Q5 + "CyclopsBossSkillBook", 0x5102),
        Type(Q5 + "DwarvenPipeBossSkillBook", 0x5103), Type(Q6 + "OrianaSkillBook", 0x5104), Type(Q6 + "BeastKilledSkillBook", 0x5105) }.ToDictionary(t => t.Id);
    static readonly string[] Books = ["CyclopsBoss-InterludePart1SkillBookUsed", "DwarvenPipeBoss-InterludePart2SkillBookUsed",
        "Oriana-InterludePart3SkillBookUsed", "BeastKilled-InterludeFinalSkillBookUsed"];

    static readonly Poe2Quests Quests = new([], [.. Areas.Select(a => new Poe2Quests.WaypointArea(a.Id, a.Hash, a.Act, a.Town))],
        passiveRewards: Books.ToDictionary(b => b, _ => new Poe2Quests.PassiveReward(2, 2)),
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Q5 + "CyclopsBossDrop"] = new("CyclopsBossDropHeld", "CyclopsBossDropGiven"),
            [Q5 + "CyclopsBossSkillBook"] = new("CyclopsBossSkillBookHeld", Books[0], "skill_book"),
            [Q5 + "DwarvenPipeBossSkillBook"] = new("DwarvenPipeBossSkillBookHeld", Books[1], "skill_book"),
            [Q6 + "OrianaSkillBook"] = new("OrianaSkillBookHeld", Books[2], "skill_book"),
            [Q6 + "BeastKilledSkillBook"] = new("BeastKilledSkillBookHeld", Books[3], "skill_book"),
        },
        offers: [new("Act5GladiatorArena", null, [(Q5 + "CyclopsBossSkillBook", 1, 1)], Direct: true), new("A6BeastQuest", null, [(Q6 + "BeastKilledSkillBook", 1, 1)], Direct: true)]);

    static readonly string[] Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];
    static ServerObjectPoe2 Npc(string type, params NpcTalk[] talks) => new(N + type, 212, 200, Components, SharedStates: []) { Talks = talks.ToDictionary(t => t.Index) };

    // The people's options, with the flags NPCTalk gives them.
    static readonly NpcTalk[] CedrusTalk = [new(0, "Quests", Requires: ["CyclopsBossDropHeld"], Start: ["CyclopsBossDropGiven"], Finish: "CyclopsBossDropGiven"),
        new(1, "QuestReward", Requires: ["CyclopsBossDropGiven"], Excludes: ["Act5GladiatorArenaRewardTaken"], Offer: "Act5GladiatorArena")];
    static readonly NpcTalk[] DoryaniTalk = [new(0, "Quests", Excludes: ["A6BeastDoryaniSpokenTo"], Start: ["A6BeastDoryaniSpokenTo"], Finish: "A6BeastDoryaniSpokenTo",
        Script: "SetQuestFlag(DoryaniGoToZigguratEndgameSeen)")];
    static readonly NpcTalk[] RefugeTalk = [new(0, "QuestReward", Requires: ["Visited-G_Endgame_Town", "Beast_Killed"], Offer: "A6BeastQuest")];

    static readonly string[] States = ["boss_life_bar", "hidden", "dead"];
    static readonly Poe2Monsters.LevelStats Level = new(60, 158, 29.93, 100, 0, 0, 0);
    static readonly string[] BossIds = [.. Poe2Act5Quests.Bosses.Keys, .. Poe2InterludeQuests.Bosses.Keys];
    static readonly Poe2Bosses Bosses = Poe2Bosses.Parse("{\"bosses\": [" + string.Join(",", BossIds.Select((id, i) =>
        $$"""{"id":"{{id}}","row":{{800 + i}},"name":"Boss {{i}}","areas":[],"bar":true,"lifeMultiplier":100,"damageMultiplier":100,"skills":[{"effect":200,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,900,950]]}]}""")) + "]}");

    static Poe2Monster Boss(string end)
    {
        string id = Assert.Single(BossIds, b => b.EndsWith(end, StringComparison.Ordinal));
        var v = new Poe2Monsters.Variety(id, 705, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: States, AttackSpeed: 1650,
            MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        var attack = Poe2Monsters.AttackOf(v, Level);
        return new(id, 705, 60, new MonsterObjectPoe2(205, 200, 1000, v.Components, SharedStates: States, Skills: Poe2Bosses.SkillsFor(Bosses.Find(id)!, 60, attack)), v, Level, attack);
    }

    public Poe2HeadlessAct5Tests()
    {
        Poe2Areas.ServeLaterActs(Areas);
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([Hub]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (new(Hub.Id, ["Grass"], [], new Dictionary<string, IReadOnlyList<string>>()), true);
    }

    public void Dispose()
    {
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        Poe2Areas.ServeLaterActs([]);
    }

    double _now;
    IReadOnlyList<string> _flags = ["Act4BossDefeated"];
    IReadOnlyList<SavedItem> _items = [];
    InstanceSessionPoe2 _session = null!;
    Poe2HeadlessPlayer _player = null!;

    // The character comes into an area whose exits lie in the east; its boss is beside it.
    void Enter(string area, string? boss = null, ServerObjectPoe2[]? npcs = null, Placed[]? placed = null, int x = 200, params string[] exits)
    {
        AreaTransitionObjectPoe2[] ways = [.. exits.Select((to, i) => new AreaTransitionObjectPoe2(280, 200 + 60 * i, Poe2Areas.ById(to)!.Hash))];
        var points = new List<Poe2RoomPoint> { new("mapboss", 205, 200, 0, "room") };
        var layout = new ServerLevelsPoe2.AreaData("generated", null, 400, 400, [], new Dictionary<string, int>()) { Points = points };
        var id = Poe2Areas.ById(area)!;
        _session = new InstanceSessionPoe2(new PlayerObjectPoe2(x, 200, 500000, Mana: 30, ClassRow: 6, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            itemTypes: Types, serverObjects: npcs ?? [], monsters: boss is null ? null : [Boss(boss)], exits: ways, questFlags: [.. _flags, "Visited-" + area], quests: Quests, area: id,
            items: _items, random: new Random(1), levelStarts: [0, 1, 2])
        {
            QuestObjectsOn = true, RewardWindow = true, LaterActsTravel = true, BossTable = Bosses, EndgameOn = true,
            Scenes = Program.Poe2Scenes("test", id.Hash, [.. placed ?? [], .. (npcs ?? []).Select(n => new Placed(n.TypePath, null, null, n.GridX, n.GridY, 0))], ways, layout, on: true),
        };
        _player = new(_session);
        _player.Enter(_now);
        Run(0.3);
    }

    void Run(double seconds)
    {
        for (double end = _now + seconds; _now < end;) _player.Frame(_now += InstanceSessionPoe2.FrameMs / 1000.0);
        (_flags, _items) = ([.. _session.QuestFlags], _session.SavedItems);
    }

    AgentSnapshot View => _session.AgentView(_now, 200)!;

    void Kill()
    {
        var hit = typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Run(1);
        for (int k = 0; k < 20 && _session.MonsterLife(0) > 0; k++) { _ = ((IEnumerable<byte[]>)hit.Invoke(_session, [0, 5000, _now])!).ToList(); Run(0.3); }
        Assert.Equal(0, _session.MonsterLife(0));
        for (int k = 0; k < 20 && !View.Items.Any(i => i.Quest); k++) Run(0.25);
        foreach (var item in View.Items.Where(i => i.Quest).ToList()) { _player.Act(new(PickUp: item.Id)); Run(2); }
    }

    void Talk(string type)
    {
        var npc = Assert.Single(View.Landmarks, l => l.Kind == "npc" && l.Type == N + type);
        Assert.True(npc.Ready);
        Assert.Null(_player.Act(new(Use: npc.Id)));
        Run(8);
    }

    void UseBook()
    {
        _player.Act(new(UseItem: Assert.Single(View.QuestItems).Id));
        Run(0.2);
    }

    // Walks east until the flag is there or an exit is taken.
    void WalkTo(string flag)
    {
        for (int k = 0; k < 60 && !_flags.Contains(flag) && _session.LeavingTo is null; k++) { _player.Act(new(Move: [1, 0])); Run(0.1); }
        Assert.Contains(flag, _flags);
        Assert.Null(_session.LeavingTo);        // it came before the exit was reached
    }

    void Dream(string area, string boss, string rescued)
    {
        Enter(area, boss, x: 190);
        Assert.DoesNotContain(View.Landmarks, l => l.Type == "Scenes/" + rescued);
        Kill();
        Assert.Contains(rescued, _flags);      // the cocoon is where the boss stood
    }

    [Fact]
    public void One_character_goes_from_the_harbour_to_the_last_book()
    {
        Enter("G5_1", "/HarbourGuardBoss");
        Kill();
        Assert.Contains("TwilightOrderBossBruteKilled", _flags);
        Enter("G5_3_1", "/RatKing");
        Kill();
        Assert.Contains("CisternRatKingEngaged", _flags);
        Assert.Contains("CisternRatKingDefeated", _flags);

        // Dear Veronica.
        Enter("G5_6", "/CyclopsBoss_");
        Kill();
        Assert.Contains("CyclopsBossDropHeld", _flags);
        Enter("G5_town", npcs: [Npc("5/CedrusTownAfterFirstConvo", CedrusTalk)]);
        Talk("5/CedrusTownAfterFirstConvo");
        Assert.Contains("CyclopsBossDropGiven", _flags);
        UseBook();
        Assert.Equal((2, 2), (_session.QuestPassivePoints, _session.WeaponSetPassivePoints));
        Talk5DoesNotRepeat();

        // Innocence, whom the server does not serve, by the place the level has of him.
        Enter("G5_7", placed: [new("Metadata/Terrain/Gallows/Act5/5_7/Objects/InnocenceStatue", null, "x.arm", 250, 200, 0)]);
        var innocence = Assert.Single(View.Landmarks, l => l.Kind == "npc");
        Assert.Equal(("Scenes/InnocenceTemple", 250, true), (innocence.Type, innocence.X, innocence.Ready));
        _player.Act(new(Use: innocence.Id));        // nobody is there to click, and nothing comes of it
        Run(0.5);
        Assert.DoesNotContain("InnocenceEstatesDialogueSeen", _flags);
        WalkTo("InnocenceEstatesDialogueSeen");
        Assert.DoesNotContain(View.Landmarks, l => l.Type == "Scenes/InnocenceTemple");

        Enter("G5_10", exits: ["G5_11"]);
        Assert.Contains(View.Landmarks, l => l is { Kind: "gate", Type: "Scenes/ElwynianDoorSequenceSeen", X: 280 });
        WalkTo("ElwynianDoorSequenceSeen");

        // Pleasure and Pain.
        Enter("G5_4", "/DwarvenPipeBoss");
        Kill();
        UseBook();
        Assert.Contains(Books[1], _flags);

        Enter("G5_11", "/GemlingBoss");
        Kill();
        Enter("G5_13", "/EssiePaulius_Paulius");
        Kill();
        Enter("G5_14", "/TwilightOrderHighPriestBoss");
        Kill();
        Assert.Superset(new HashSet<string> { "DominusEstateGemlingDefeated", "CradleOfTheNineBossDefeated", "ProcessionBossDefeated" }, new HashSet<string>(_flags));

        // The lever at the exit works once Magnus is dead.
        Enter("G5_15", "/TwilightOrderTenderizer", exits: ["G5_16"]);
        Assert.DoesNotContain(View.Landmarks, l => l.Type == "Scenes/Act5SeaGateOpened");
        Kill();
        Assert.Contains(View.Landmarks, l => l is { Kind: "gate", Type: "Scenes/Act5SeaGateOpened", X: 280 });
        WalkTo("Act5SeaGateOpened");
        Enter("G5_16", "/LumeriusBoss");
        Kill();
        Assert.Contains("Act5BossDefeated", _flags);

        // The interludes: the last of the three dreamers opens the way to Oriana.
        Dream("G6_3", "/DreamDoryani", "DoryaniRedRealmRescued");
        Dream("G6_2", "/AsalaDreamBoss", "AsalasNightmareRescued");
        Assert.Contains("A6NightmareNPCsRescued2", _flags);
        Assert.DoesNotContain("A6NightmareNPCsRescued", _flags);
        Enter("G6_1", exits: ["G6_5"]);
        Assert.DoesNotContain(View.Landmarks, l => l.Type == "Scenes/HoodedMentorPathOfExileSummon" && _flags.Contains("HoodedMentorA6_OnOrianasDreamSeen"));
        Dream("G6_4", "/TavakaiDreamBoss", "TavakaiNightmareRescued");
        Assert.Contains("A6NightmareNPCsRescued", _flags);
        Enter("G6_1", exits: ["G6_5"], placed: [new(N + "6/HoodedMentorPathOfExileSummon", null, null, 260, 200, 0)]);
        Assert.Contains(View.Landmarks, l => l is { Kind: "npc", Type: "Scenes/HoodedMentorPathOfExileSummon", X: 260 });
        WalkTo("Act6OrianasDreamGrowthDestroyed");

        Enter("G6_5", "/CountessDreamBoss");
        Kill();
        Assert.Contains("Act6OrianaBossDefeated", _flags);
        UseBook();
        Assert.Contains(Books[2], _flags);

        Enter("G6_6_2", "/TheBeastPhase1");
        Kill();
        Assert.DoesNotContain("Beast_Killed", _flags);
        Assert.DoesNotContain(Hub.Id, View.Waypoints);
        Enter("G6_6_2", "/TheBeastPhase2_", [Npc("6/DoryaniEndgameTransition", DoryaniTalk)]);
        Kill();
        Assert.Contains("Beast_Killed", _flags);
        Assert.DoesNotContain("DoryaniGoToZigguratEndgameSeen", _flags);        // he is there, so he says it himself
        Talk("6/DoryaniEndgameTransition");
        Assert.Contains("DoryaniGoToZigguratEndgameSeen", _flags);
        Assert.Contains(Hub.Id, View.Waypoints);
        Enter(Hub.Id, npcs: [Npc("6/DoryaniEndgameTown", RefugeTalk)]);
        Talk("6/DoryaniEndgameTown");
        UseBook();
        Assert.Superset(new HashSet<string>(Books), new HashSet<string>(_flags));
        Assert.Equal((8, 8), (_session.QuestPassivePoints, _session.WeaponSetPassivePoints));
    }

    void Talk5DoesNotRepeat() => Assert.DoesNotContain(View.Landmarks, l => l is { Kind: "npc", Ready: true });

    [Fact]
    public void Doryani_missing_from_the_nexus_is_stood_in_for_and_without_the_later_acts_no_scene_is_played()
    {
        _flags = ["Beast_Killed"];
        Enter("G6_6_2");
        Assert.Contains("DoryaniGoToZigguratEndgameSeen", _flags);
        Assert.Empty(Program.Poe2Scenes("test", Poe2Areas.ById("G5_1")!.Hash, [], [], new("generated", null, 1, 1, [], new Dictionary<string, int>()), on: false));
    }

    [Fact]
    public void The_beasts_two_forms_stand_at_their_own_points_until_they_are_killed()
    {
        Poe2RoomPoint[] points = [new("mapboss1", 100, 110, 1, "a"), new("force:mapboss2", 300, 310, 2, "b")];
        var placed = Program.Poe2WithPointBosses("G6_6_2", [], points, null, new HashSet<string>());
        Assert.Equal([(Beast, 100, 110), (Beast2, 300, 310)], placed.Select(p => (p.Type, p.X, p.Y)));
        Assert.Equal(Beast2, Assert.Single(Program.Poe2WithPointBosses("G6_6_2", [], points, null, new HashSet<string> { placed[0].Placement! })).Type);
        Assert.Empty(Program.Poe2WithPointBosses("G6_6_1", [], points, null, new HashSet<string>()));
        Assert.Same(placed, Program.Poe2WithPointBosses("G6_6_2", placed, points, null, new HashSet<string>()));
    }

    [Fact]
    public void Kingsmarchs_ship_goes_to_the_harbour_that_names_it()
    {
        // As should the port's own row not name the harbour: the harbour's names the port.
        Poe2Areas.ServeLaterActs([.. Areas.Select(a => a.Id == "G4_town" ? a with { Connections = [] } : a)]);
        var harbour = Poe2Areas.ById("G5_1")!;
        Poe2Areas.ServeLaterActs([.. Poe2Areas.LaterActs.Where(a => a.Id != "G5_1"), harbour with { Connections = ["G4_town", .. harbour.Connections] }]);
        Enter("G4_town");
        Assert.Equal(["G5_1"], View.Travel.Where(t => t.By == "town").Select(t => t.Area));
        _player.Act(new(Travel: "G5_1", By: "town"));
        Run(0.5);
        Assert.Equal(harbour.Hash, _session.LeavingTo);
        Enter("G5_town");
        Assert.DoesNotContain(View.Travel, t => t.Area == "G6_town");
    }

    // ---- Ways the levels lack ----------------------------------------------------------------------------------------

    [Fact]
    public void An_area_that_cannot_be_made_is_passed_only_along_the_way()
    {
        ushort H(string id) => Poe2Areas.ById(id)!.Hash;
        Assert.Equal(H("G5_16"), Poe2HeadlessWays.Past(H("G5_15"), H("G5_14")));
        Assert.Equal(H("G5_14"), Poe2HeadlessWays.Past(H("G5_15"), H("G5_16")));
        Assert.Null(Poe2HeadlessWays.Past(H("G5_15"), H("G5_town")));
        Assert.Null(Poe2HeadlessWays.Past(H("G5_14"), H("G5_13")));
        Assert.True(Poe2HeadlessWays.LeadsOn(H("G5_15")));
        Assert.False(Poe2HeadlessWays.LeadsOn(H("G5_4")));
    }

    [Fact]
    public void What_the_level_lacks_is_made_where_one_arrives_from_there_and_ground_apart_is_joined()
    {
        // Two halves with a wall between them; one comes in on the left, the boss stands on the right.
        static bool Open(int x, int y) => x is > 0 and < 299 && y is > 0 and < 199 && x is < 150 or > 155 and < 299;
        var log = new List<string>();
        var nexus = Poe2Areas.ById("G6_5")!;
        var known = new Dictionary<string, (int, int)> { ["entrance:G6_6_1"] = (280, 180) };
        AreaTransitionObjectPoe2[] exits = [new(10, 10, Poe2Areas.ById("G6_1")!.Hash)];
        var all = Poe2HeadlessWays.Add(nexus, exits, (x, y) => y is > 0 and < 199 && Open(x, y), 300, 200, (20, 20), known, [(250, 100)], log.Add);
        Assert.Equal((280, 180), all.Where(e => e.DestinationHash16 == Poe2Areas.ById("G6_6_1")!.Hash).Select(e => (e.GridX, e.GridY)).Single());
        var ways = all.Where(e => e.InAreaTarget is not null).ToList();
        Assert.Equal(2, ways.Count);        // one there and one back, for the boss and the exit both
        Assert.All(ways, w => Assert.Equal(nexus.Hash, w.DestinationHash16));
        Assert.True(ways[0].GridX < 150 && ways[0].InAreaTarget!.Value.X > 155);
        Assert.True(ways[1].GridX > 155 && ways[1].InAreaTarget!.Value.X < 150);
        Assert.True(Math.Abs(ways[0].GridX - ways[1].GridX) >= 34 || Math.Abs(ways[0].GridY - ways[1].GridY) >= 34);

        // Without such a point: the far end, out of the boss's way. A level with all its ways is left alone.
        var far = Poe2HeadlessWays.Add(nexus, exits, (x, y) => y is > 0 and < 199 && x is > 0 and < 299, 300, 200, (20, 20), new Dictionary<string, (int, int)>(), [(280, 180)], log.Add);
        var (fx, fy) = far.Where(e => e.DestinationHash16 == Poe2Areas.ById("G6_6_1")!.Hash).Select(e => (e.GridX, e.GridY)).Single();
        Assert.True(Math.Max(Math.Abs(fx - 280), Math.Abs(fy - 180)) >= 40 && fx + fy > 300);
        AreaTransitionObjectPoe2[] whole = [.. exits, new(200, 20, Poe2Areas.ById("G6_6_1")!.Hash)];
        Assert.Equal(whole, Poe2HeadlessWays.Add(nexus, whole, (x, y) => y is > 0 and < 199 && x is > 0 and < 299, 300, 200, (20, 20), known, [], log.Add));
        Assert.Same(exits, Poe2HeadlessWays.Add(Poe2Areas.ById("G4_town")!, exits, Open, 300, 200, (20, 20), known, [], log.Add));
    }

    [Fact]
    public async Task Walking_into_the_noble_terraces_comes_out_at_the_square()
    {
        var floor = Enumerable.Repeat((byte)1, 400 * 400).ToArray();
        // From the Procession Hall the only exit is that to the Terraces.
        ServerLevelsPoe2.AreaData Level(string area) => new("generated", floor, 400, 400,
            area == "G5_14" ? [new("Metadata/MiscellaneousObjects/AreaTransition", "x.ao", "door", 330, 200, 0)] : [], new Dictionary<string, int> { ["door"] = 2 });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Poe2AgentFeed.Source? feed = null;
        var play = Program.PlayPoe2Headless(new(new(CharacterClass.Witch, QuestFlags: ["ProcessionBossDefeated"]), "G5_14"), new Random(1),
            (area, _) => area == "G5_15" ? throw new InvalidDataException("no tile fits") : Task.FromResult(Level(area)), source => feed = source, stop.Token);
        AgentSnapshot? there = null;
        while (there is null && !play.IsCompleted)
        {
            await Task.Delay(20);
            if (feed?.State(400) is not { Leaving: false } state) continue;
            if (state.Area.Id == "G5_16") there = state;
            else    // to the door, which fair play tells of only once it is near
            {
                double dx = 330 - state.Player.X, dy = 200 - state.Player.Y;
                feed.Act!(new(Move: [Math.Abs(dx) < 2 ? 0 : Math.Sign(dx), Math.Abs(dy) < 2 ? 0 : Math.Sign(dy)]));
            }
        }
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => play);
        Assert.NotNull(there);
        Assert.DoesNotContain("G5_15", there.Closed);
    }
}
