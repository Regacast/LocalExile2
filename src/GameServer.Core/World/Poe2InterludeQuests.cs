using static GameServer.Core.World.Poe2LateScenes;

namespace GameServer.Core.World;

/// <summary>
/// The interludes after Act 5, which the data calls Act 6 (G6_*, "The Edge of Oblivion" and the three dreams): what they wait for and what sets it
/// here. As <see cref="Poe2Act5Quests"/>: flags, order, options and items are from the data; that the bosses' flags follow the fight, that the
/// scenes are played by walking up to them and the <see cref="Implied"/> flags are inferred.
/// </summary>
public static class Poe2InterludeQuests
{
    const string M = "Metadata/Monsters/", Q = "Metadata/Items/QuestItems/Gallows/Act6/";
    const string Phase1 = M + "TheBeast/Phase1/TheBeastPhase1", Phase2 = M + "TheBeast/Phase2/TheBeastPhase2_";

    public static readonly IReadOnlyDictionary<string, Poe2LaterQuests.BossFlags> Bosses = new Dictionary<string, Poe2LaterQuests.BossFlags>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "Asala/AsalaDreamBoss"] = new(["AsalasNightmareBossSeen"], ["AsalasNightmareBossKilledJustNow", "AsalasNightmareBossKilled"]),
        [M + "Doryani/DoryaniDreamVersion/DreamDoryani"] = new(["DoryaniNightmareBossSeen"], ["DoryaniNightmareBossKilledJustNow", "DoryaniNightmareBossKilled"]),
        [M + "KaruiJadePalaceBoss/TavakaiDreamBoss"] = new(["TavakaiNightmareBossSeen"], ["TavakaiNightmareBossKilledJustNow", "TavakaiNightmareBossKilled"]),
        [M + "TwilightCountessOrder/CountessDreamBoss"] = new(["CountessArenaEntered"], ["OrianaDefeatedJustNow", "Act6OrianaBossDefeated"]),
        // The Beast's rows name no quest flag of their own. Its second form's death is "you have slain the Beast".
        [Phase1] = new(["Act6BeastBossSeen"], []),
        [Phase2] = new(["Act6BeastBossSeen"], ["Act6BeastKilledJustNow", "Beast_Killed"]),
    };

    /// <summary>Oriana's Book of Specialisation. The Beast's is Doryani's to give, in the Ziggurat Refuge (offer A6BeastQuest).</summary>
    public static readonly IReadOnlyDictionary<string, string> BossQuestItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "TwilightCountessOrder/CountessDreamBoss"] = Q + "OrianaSkillBook",
    };

    /// <summary>The room points the Beast's two forms stand at in the Nexus of Nightmare, which has no plain "mapboss".</summary>
    public static readonly IReadOnlyList<(string Area, string Variety, string Point)> BossPoints =
        [("G6_6_2", Phase1, "mapboss1"), ("G6_6_2", Phase2, "force:mapboss2")];

    public static readonly IReadOnlySet<string> Rescued = new HashSet<string>(StringComparer.Ordinal) { "AsalasNightmareRescued", "DoryaniRedRealmRescued", "TavakaiNightmareRescued" };

    /// <summary>The flags for so many of the three set free (the tracker counts them up; the last opens Oriana's Dream).</summary>
    public static IEnumerable<string> RescuedCount(int freed) =>
        Enumerable.Range(1, freed).Select(k => $"A6NightmareNPCsRescued{k}").Concat(freed == Rescued.Count ? ["A6NightmareNPCsRescued"] : []);

    public static readonly IReadOnlyDictionary<string, string[]> Implied = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // The three he calls on burst the growth before Oriana's Dream (their "pustule" state follows this flag); nothing else sets its flag.
        ["HoodedMentorA6_OnOrianasDreamEntranceAvailable"] = ["Act6OrianasDreamGrowthDestroyed"],
    };

    // A dream: its sleeper in the cocoon, the Hooded One by the first of them, the fight, the cocoon opened, the talk.
    static IEnumerable<Scene> Dream(string area, string entrance, string seen, string killed, string rescued, string talked, string name) =>
    [
        new("G6_1", ["exit:" + area], [], [entrance], 60),
        new(area, [$"npc:/{name}Dream", "boss"], [], [seen], 60),
        new(area, ["boss"], [seen], ["A6HoodedOneFirstDreamSeen"], 20, "/HoodedMentorCocoon"),
        new(area, [$"npc:/{name}Dream", "object:Cocoon", "boss"], [killed], [rescued], 15),
        new(area, [$"npc:/{name}Dream", "boss"], [rescued], [talked], 15, $"/{name}DreamRescue"),
    ];

    public static readonly IReadOnlyList<Scene> Scenes =
    [
        new("G6_town", ["npc:/HoodedMentorAct6Town"], [], ["HoodedMentorA6NexusSeen"], 15, "/HoodedMentorAct6TownStart"),
        new("G6_1", ["npc:/HoodedMentorPathOfExileSummon"], [], ["Act6HoodedMentorSummonedPathOfExile"]),
        new("G6_1", ["entrance:G6_5"], ["Act6HoodedMentorSummonedPathOfExile"], ["HoodedMentorA6_OnOrianasDreamSeen"], 15, "/HoodedMentorPathOfExileSummon"),
        .. Dream("G6_2", "AsalasDreamEntranceSeen", "AsalaCocoonSeen", "AsalasNightmareBossKilled", "AsalasNightmareRescued", "AsalasNightmareAwokenTalkSeen", "Asala"),
        .. Dream("G6_3", "RedRealmEntranceSeen", "DoryaniCocoonSeen", "DoryaniNightmareBossKilled", "DoryaniRedRealmRescued", "DoryaniNightmareAwokenTalkSeen", "Doryani"),
        .. Dream("G6_4", "TavakaisDreamEntranceSeen", "TavakaiCocoonSeen", "TavakaiNightmareBossKilled", "TavakaiNightmareRescued", "TavakaiNightmareAwokenTalkSeen", "Tavakai"),
        new("G6_1", ["npc:/HoodedMentorPathOfExileSummon", "entrance:G6_5"], ["A6NightmareNPCsRescued"], ["A6CorruptedExpanseHoodedMentorOpenOrianasDreamSeen"]),
        new("G6_1", ["entrance:G6_5"], ["A6NightmareNPCsRescued"], ["A6CorruptedExpanseHoodedMentorOpenOrianasDreamSeen", "HoodedMentorA6_OnOrianasDreamEntranceAvailable"], 20, "/HoodedMentorPathOfExileSummon"),
        new("G6_5", ["npc:/Four_Act6/TheCountess", "boss"], [], ["A6OrianasDreamOrianaSeen"], 50),
        new("G6_5", ["boss"], ["A6OrianasDreamOrianaSeen"], ["A6LumeriusChildDissolved"], 20, "/Four_Act6/TheCountess"),
        new("G6_6_1", ["exit:G6_6_2"], [], ["NexusOfNightmareEntranceSeen"], 60),
        new("G6_6_2", ["npc:/DoryaniEndgameTransition", "boss"], ["Beast_Killed"], ["A6BeastMovedToBeach"], 60),
        new("G6_6_2", ["boss"], ["Beast_Killed"], ["A6BeastDoryaniSpokenTo", "DoryaniGoToZigguratEndgameSeen"], 15, "/DoryaniEndgameTransition"),
    ];
}
