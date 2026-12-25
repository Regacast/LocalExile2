using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Placed = GameServer.Core.World.Poe2Areas.PlacedObject;

namespace GameServer.Gateway.Tests;

/// <summary>Act 4's quests against the real session, in small stand-ins of its areas: what its bosses, people and ways do for a
/// character that comes from Act 3 (Poe2Act4Quests).</summary>
[Collection(nameof(LaterActsPoe2Tests))]
public sealed class Poe2HeadlessAct4Tests : IDisposable
{
    const string M = "Metadata/Monsters/", Q = "Metadata/Items/QuestItems/Gallows/Act4/", N = "Metadata/NPC/Four_Act4/";
    const string Krutog = M + "Goblins/GoblinGiantBoss/GoblinGiantBoss", Scourge = M + "Bird2/MutantBird2NOUltimatum", Prisoner = M + "PrisonerBoss/PrisonerBoss",
        Hartlin = M + "Pirates/CaptainRothBoss", Yama = M + "YamaBoss/YamaBoss", Torvian = M + "TwilightOrderSoldiers/TwilightOrderGuardBoss",
        Benedictus = M + "TwilightOrder/TwilightOrderExcavationOverlord/TwilightOrderOverlord";
    static readonly string[] Tavakai = [Poe2Act4Quests.Tavakai, Poe2Act4Quests.Tavakai + "_2", Poe2Act4Quests.Tavakai + "_3"];

    static readonly Poe2Areas.Area[] Areas =
    [
        new("G4_town", 0xd423, 53, ["G4_1_1", "G4_4_1"], Town: true, Act: 4), new("G4_1_2", 0x654d, 47, ["G4_1_1"], Act: 4), new("G4_2_2", 0x7101, 47, ["G4_2_1"], Act: 4),
        new("G4_4_1", 0x7102, 46, ["G4_town", "G4_4_2"], Act: 4), new("G4_4_2", 0x7103, 47, ["G4_4_1", "G4_4_3"], Act: 4), new("G4_4_3", 0x7104, 47, ["G4_4_2"], Act: 4),
        new("G4_11_2", 0x7105, 53, ["G4_11_1b"], Act: 4),
    ];

    static Poe2Items.ItemType Type(string id, uint hash) => new(Q + id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Quest"]);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Type("Verisium", 0x5001), Type("VerisiumSpikes", 0x5002), Type("BlindBeastSkillBook", 0x5003),
        Type("BlankTattoo4", 0x5004), Type("Tattoo4", 0x5005) }.ToDictionary(t => t.Id);

    static readonly Poe2Quests Quests = new([], [.. Areas.Select(a => new Poe2Quests.WaypointArea(a.Id, a.Hash, 4, a.Town))],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward> { ["A4BlindBeastSkillBookUsed"] = new(2, 2), ["A4Tattoo4Used"] = new(2, 2) },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Q + "Verisium"] = new("Act4KalguuranVerisiumHeld", "Act4KalguuranVerisiumGiven"),
            [Q + "VerisiumSpikes"] = new("Act4DannigRuneSpikesHeld", "Act4DeliriumEncounterStarted"),
            [Q + "BlindBeastSkillBook"] = new("BlindBeastSkillBookHeld", "A4BlindBeastSkillBookUsed", "skill_book"),
            [Q + "BlankTattoo4"] = new("BlankTattoo4Held", "A4Tattoo4Used"),
            [Q + "Tattoo4"] = new("Tattoo4Held", "A4Tattoo4Used", "skill_book"),
        },
        offers: [new("Act4DeliriumUnlock", null, [(Q + "VerisiumSpikes", 1, 1)], Direct: true), new("Act4DeliriumUnlockEmotions", null, [(Q + "BlindBeastSkillBook", 1, 1)], Direct: true),
            new("Act4KaruiElder", null, [(Q + "Tattoo4", 1, 1)], Direct: true)]);

    static readonly string[] Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];
    static ServerObjectPoe2 Npc(string type, params NpcTalk[] talks) =>
        new(type, 212, 200, Components, SharedStates: []) { Talks = talks.ToDictionary(t => t.Index) };

    // The people's options, with the flags NPCTalk gives them.
    static readonly NpcTalk[] DannigTalk = [new(9, "Quests", Requires: ["Act4KalguuranVerisiumHeld"], Start: ["Act4KalguuranVerisiumGiven"], Finish: "Act4KalguuranVerisiumGiven"),
        new(10, "QuestReward", Requires: ["Act4KalguuranVerisiumGiven"], Excludes: ["Act4DeliriumEncounterComplete"], Start: ["Act4RuneSpikesRewardSeen"], Offer: "Act4DeliriumUnlock")];
    static readonly NpcTalk[] FreyaTalk = [new(5, "Quests", Requires: ["Act4DannigRuneSpikesHeld"], Start: ["ImposterWomanShoutAboutSpikesSeen"], Finish: "ImposterWomanShoutAboutSpikesSeen")];
    static readonly NpcTalk[] TujenTalk = [new(4, "Quests", Requires: ["Act4DeliriumEncounterComplete"], Start: ["TujenA4DarkMistsCompleteSeen"], Finish: "TujenA4DarkMistsCompleteSeen"),
        new(5, "QuestReward", Requires: ["TujenA4DarkMistsCompleteSeen"], Start: ["TujenA4DarkMistsRewardSeen"], Offer: "Act4DeliriumUnlockEmotions")];
    static readonly NpcTalk[] NavaliTalk = [new(2, "Quests", Requires: ["BlankTattoo4Held"], Excludes: ["BlankTattoo4Given"], Start: ["BlankTattoo4Given"], Finish: "BlankTattoo4Given"),
        new(3, "QuestReward", Requires: ["BlankTattoo4Given"], Excludes: ["BlankTattoo4RewardTaken"], Start: ["BlankTattoo4RewardSeen"], Offer: "Act4KaruiElder")];

    static readonly string[] States = ["boss_life_bar", "hidden", "dead"];
    static readonly Poe2Monsters.LevelStats Level = new(47, 158, 29.93, 100, 0, 0, 0);

    // The bosses are in bosses.json; Tavakai's three have no script of their own but for the form that follows.
    static readonly Poe2Bosses Bosses = Poe2Bosses.Parse("{\"bosses\": [" + string.Join(",",
        new[] { Krutog, Scourge, Prisoner, Hartlin, Yama, Torvian, Benedictus, Poe2Act4Quests.Omniphobia }.Concat(Tavakai).Select((id, i) =>
            $$"""{"id":"{{id}}","row":{{700 + i}},"name":"Boss {{i}}","areas":[],"bar":true,"lifeMultiplier":100,"damageMultiplier":100,"skills":[{"effect":200,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,900,950]]}]}""")) + "]}");

    static Poe2Monster Boss(string id, bool dormant = false)
    {
        var v = new Poe2Monsters.Variety(id, 705, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: States, AttackSpeed: 1650,
            MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        var attack = Poe2Monsters.AttackOf(v, Level);
        return new(id, 705, 47, new MonsterObjectPoe2(205, 200, 1000, v.Components, SharedStates: States,
            Skills: Poe2Bosses.SkillsFor(Bosses.Find(id)!, 47, attack)), v, Level, attack) { Dormant = dormant };
    }

    public Poe2HeadlessAct4Tests() => Poe2Areas.ServeLaterActs(Areas);
    public void Dispose() => Poe2Areas.ServeLaterActs([]);

    // The character between areas, and the visit it is on.
    double _now;
    IReadOnlyList<string> _flags = ["DoryaniDefeated"];
    IReadOnlyList<SavedItem> _items = [];
    InstanceSessionPoe2 _session = null!;
    Poe2HeadlessPlayer _player = null!;

    void Enter(string area, ServerObjectPoe2[] objects, Poe2Monster[]? monsters = null, AreaTransitionObjectPoe2[]? exits = null, int x = 200)
    {
        _session = new InstanceSessionPoe2(new PlayerObjectPoe2(x, 200, 500000, Mana: 30, ClassRow: 6, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            itemTypes: Types, serverObjects: objects, monsters: monsters, exits: exits, questFlags: _flags, quests: Quests, area: Poe2Areas.ById(area),
            items: _items, random: new Random(1), levelStarts: [0, 1, 2]) { QuestObjectsOn = true, RewardWindow = true, LaterActsTravel = true, BossTable = Bosses };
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

    void Hit(int monster, int damage) => _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2)
        .GetMethod("DamageMonsterQuietly", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_session, [monster, damage, _now])!).ToList();

    // Fights the i-th monster to its death, and takes what it leaves for a quest.
    void Kill(int monster = 0)
    {
        Run(1);
        for (int k = 0; k < 20 && _session.MonsterLife(monster) > 0; k++) { Hit(monster, 5000); Run(0.3); }
        Assert.Equal(0, _session.MonsterLife(monster));
        for (int k = 0; k < 40 && !View.Items.Any(i => i.Quest); k++) Run(0.25);
        foreach (var item in View.Items.Where(i => i.Quest).ToList()) { _player.Act(new(PickUp: item.Id)); Run(2); }
    }

    void Talk(string type)
    {
        var npc = Assert.Single(View.Landmarks, l => l.Kind == "npc" && l.Type == type);
        Assert.True(npc.Ready);
        Assert.Null(_player.Act(new(Use: npc.Id)));
        Run(8);
    }

    void UseBook()
    {
        _player.Act(new(UseItem: Assert.Single(View.QuestItems).Id));
        Run(0.2);
    }

    [Fact]
    public void Any_three_of_the_piece_bosses_make_the_weapon_whole()
    {
        string[] pieces = ["Act4WeaponPiecesObtained1", "Act4WeaponPiecesObtained2", "Act4WeaponPiecesObtained3"];
        string[] bosses = [Prisoner, Krutog, Krutog, Scourge];      // one of them twice, in another instance
        int[] had = [1, 2, 2, 3];
        for (int i = 0; i < bosses.Length; i++)
        {
            Enter("G4_1_2", [], [Boss(bosses[i])]);
            Kill();
            Assert.Equal(pieces.Take(had[i]), pieces.Where(_flags.Contains));
        }
        Assert.Contains("Act4GoblinGiantBossKilledJustNow", _flags);
        Assert.Contains("G4_7-ScourgeSkiesTrophyKilledJustNow", _flags);
    }

    [Fact]
    public void Dark_mists_goes_from_hartlin_to_the_book()
    {
        Enter("G4_2_2", [], [Boss(Hartlin)]);
        Kill();
        Assert.Contains("Act4CaptainHartlinSeen", _flags);
        Assert.Contains("Act4KalguuranVerisiumHeld", _flags);

        Enter("G4_town", [Npc(N + "Expedition/Dannig", DannigTalk)]);
        Talk(N + "Expedition/Dannig");
        Assert.Contains("Act4DannigRuneSpikesHeld", _flags);
        Assert.Equal(Types[Q + "VerisiumSpikes"].Hash, Assert.Single(_session.MainInventory).Item.TypeHash);   // he keeps the Verisium

        Enter("G4_2_2", [Npc(Poe2Act4Quests.Freya, FreyaTalk)], [Boss(Poe2Act4Quests.Omniphobia, dormant: true)]);
        Assert.DoesNotContain(View.Landmarks, l => l.Kind == "boss");
        Talk(Poe2Act4Quests.Freya);
        Assert.Contains("Act4DeliriumEncounterStarted", _flags);
        Assert.Empty(_session.MainInventory);
        Assert.Contains(View.Landmarks, l => l is { Kind: "boss", Type: Poe2Act4Quests.Omniphobia });

        // Left alive, it is there again on the next visit, and the feed says where before it comes.
        Enter("G4_2_2", [Npc(Poe2Act4Quests.Freya, FreyaTalk)], [Boss(Poe2Act4Quests.Omniphobia, dormant: true)], x: 300);
        Assert.True(_session.IsDormant(0));
        Assert.Equal((212, 200), View.Landmarks.Where(l => l is { Kind: "boss", Ready: true }).Select(l => (l.X, l.Y)).Single());
        Enter("G4_2_2", [Npc(Poe2Act4Quests.Freya, FreyaTalk)], [Boss(Poe2Act4Quests.Omniphobia, dormant: true)]);
        Assert.False(_session.IsDormant(0));
        Kill();
        Assert.Contains("Act4DeliriumEncounterComplete", _flags);

        Enter("G4_town", [Npc(N + "Expedition/Tujen", TujenTalk)]);
        Talk(N + "Expedition/Tujen");
        UseBook();
        Assert.Contains("A4BlindBeastSkillBookUsed", _flags);
        Assert.Equal((2, 2), (_session.QuestPassivePoints, _session.WeaponSetPassivePoints));
        Talk(N + "Expedition/Tujen");       // his offer has no taken flag; it gives no second book
        Assert.Empty(View.QuestItems);
    }

    [Fact]
    public void Without_omniphobia_in_the_data_freya_keeps_waiting()
    {
        _flags = ["DoryaniDefeated", "Act4DannigRuneSpikesHeld"];
        Enter("G4_2_2", [Npc(Poe2Act4Quests.Freya, FreyaTalk)]);
        Talk(Poe2Act4Quests.Freya);
        Assert.DoesNotContain("Act4DeliriumEncounterStarted", _flags);
        Assert.Contains("Act4DannigRuneSpikesHeld", _flags);
    }

    static readonly Placed Portal = new("Metadata/Terrain/Gallows/Act4/4_4_2/Objects/AncestorPortal", null, "x.arm", 260, 200, 0);

    [Fact]
    public void Yamas_coin_opens_the_ancestors_portal_and_becomes_navalis_tattoo()
    {
        var halls = Poe2Areas.ById("G4_4_2")!;
        var exits = Poe2Act4Quests.WithWays(halls, [Portal], []).ToArray();
        Assert.Equal((260, 200, Poe2Areas.ById("G4_4_3")!.Hash), (exits[0].GridX, exits[0].GridY, exits[0].DestinationHash16));
        Assert.Same(exits, Poe2Act4Quests.WithWays(halls, [Portal], exits));       // a level with an exit of its own keeps it

        Enter("G4_4_2", [], [Boss(Yama)], exits, x: 230);
        for (int k = 0; k < 40; k++) { _player.Act(new(Move: [1, 0])); Run(0.25); }
        Assert.Null(_session.LeavingTo);        // closed, though it walked over it

        Enter("G4_4_2", [], [Boss(Yama)], exits);
        Kill();
        Assert.Contains("HallsOfDeadYamaDefeated", _flags);
        Assert.Contains("HinekoraEyeBarrierUnlocked", _flags);
        Assert.Contains("BlankTattoo4Held", _flags);
        for (int k = 0; k < 60 && _session.LeavingTo is null; k++) { _player.Act(new(Move: [1, 0])); Run(0.25); }
        Assert.Equal(Poe2Areas.ById("G4_4_3")!.Hash, _session.LeavingTo);

        Enter("G4_4_3", [Npc(N + "NavaliHallsOfTheDead", NavaliTalk)]);
        Talk(N + "NavaliHallsOfTheDead");
        Assert.Equal(Types[Q + "Tattoo4"].Hash, Assert.Single(_session.MainInventory).Item.TypeHash);       // she keeps the coin
        UseBook();
        Assert.Contains("A4Tattoo4Used", _flags);
        Assert.Equal((2, 2), (_session.QuestPassivePoints, _session.WeaponSetPassivePoints));
    }

    [Fact]
    public void Arastas_and_the_excavation_forge_the_weapon_and_tavakai_falls_three_times()
    {
        Enter("G4_1_2", [], [Boss(Torvian)]);
        Kill();
        Assert.Contains("ArastasGuardBossKilled", _flags);
        Enter("G4_1_2", [], [Boss(Benedictus)]);
        Kill();
        Assert.Contains("ExcavationHoodedMentorWeaponForged", _flags);

        Enter("G4_11_2", [], [Boss(Tavakai[0]), Boss(Tavakai[1], dormant: true), Boss(Tavakai[2], dormant: true)]);
        for (int stage = 0; stage < 3; stage++)
        {
            Assert.DoesNotContain("Act4BossDefeated", _flags);
            Assert.Equal(Tavakai[stage], Assert.Single(View.Landmarks, l => l.Kind == "boss").Type);
            Kill(stage);
        }
        Assert.Contains("Act4BossSeen", _flags);
        Assert.Contains("Act4BossDefeated", _flags);
        Assert.Contains("Act4CompleteGoToInterlude", _flags);
        Assert.DoesNotContain(View.Landmarks, l => l.Kind == "boss");
    }

    [Fact]
    public void Freya_stands_at_her_encounter_and_the_entrances_are_found_by_their_objects()
    {
        Placed place = new(Poe2Act4Quests.NightmarePlace, null, "x.arm", 50, 60, 1), other = place with { Type = place.Type + "NEW", X = 70 },
            mouth = place with { Type = "Metadata/Terrain/Gallows/Act4/4_1_1/Objects/VolcanicWarrensEntranceQuestFlag" };
        var freya = Assert.Single(Poe2Act4Quests.PlacedNpcs([other, place]));
        Assert.Equal((Poe2Act4Quests.Freya, 50, 60), (freya.Type, freya.X, freya.Y));
        Assert.Empty(Poe2Act4Quests.PlacedNpcs([place, freya]));
        Assert.Equal(["VolcanicWarrensEntranceSeen"], Assert.Single(Poe2Act4Quests.EntranceTriggers([other, mouth])).Sets);
        Assert.Equal([Poe2Act4Quests.Omniphobia], Poe2Act4Quests.KeptBack("G4_2_2"));
        Assert.Empty(Poe2Act4Quests.KeptBack("G4_2_1"));
    }
}
