using static GameServer.Core.World.Poe2LateScenes;

namespace GameServer.Core.World;

/// <summary>
/// Act 5, Oriath: what its quests ("The Siege of Oriath", "Dear Veronica", "Pleasure and Pain") wait for and what sets it here.
/// It comes after Act 4 and before the interludes: G5_1 needs Act4BossDefeated, G6_town Act5BossDefeated (WorldAreas RequiredFlags).
/// From the data: the flags and their order (QuestStates), the options (NPCTalk), the items (QuestItems, QuestRewardOffers). Inferred: that a
/// boss's "seen" and "defeated" flags follow the start of its fight and its death, as in Acts 1 to 3; which boss drops which item (by the
/// item's name and the tracker's "Pick up ..."); the <see cref="Implied"/> flags; the <see cref="Scenes"/>' places.
/// </summary>
public static class Poe2Act5Quests
{
    const string M = "Metadata/Monsters/", Q = "Metadata/Items/QuestItems/Gallows/Act5/";

    public static readonly IReadOnlyDictionary<string, Poe2LaterQuests.BossFlags> Bosses = new Dictionary<string, Poe2LaterQuests.BossFlags>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "TwilightOrder/TwilightOrderHarbourGuard/HarbourGuardBoss"] = new(["TwilightOrderBossBruteSeen"], ["TwilightOrderBossBruteKilled"]),
        [M + "RatKing/RatKing"] = new(["CisternRatKingEngaged"], ["CisternRatKingDefeated"]),
        [M + "CyclopsMiniBoss/CyclopsBoss_"] = new(["Act5GladiatorArenaBossSeen"], ["Act5GladiatorArenaBossKilledJustNow", "Act5GladiatorArenaBossKilled"]),
        [M + "DwarvenPipeCaster/DwarvenPipeBoss"] = new(["Act5DenOfPleasureBossSeen"], ["Act5DenOfPleasureBossKilledJustNow", "Act5DenOfPleasureBossKilled"]),
        [M + "GemlingPetMiniboss/GemlingBoss"] = new(["DominusEstateGemlingEngaged"], ["DominusEstateGemlingDefeated"]),
        // The sarcophagus stands behind him: "Defeat Paulius" follows seeing it.
        [M + "EssiePaulius/EssiePaulius_Paulius"] = new(["Act5CradleSarcophagusSeen"], ["CradleOfTheNineBossDefeatedJustNow", "CradleOfTheNineBossDefeated"]),
        [M + "TwilightOrderHighPriest/TwilightOrderHighPriestBoss"] = new(["ProcessionBossSeen"], ["ProcessionBossDefeated"]),
        [M + "TwilightOrder/TwilightOrderTenderizer/TwilightOrderTenderizer"] = new(["NobleTerracesBossSeen"], ["NobleTerracesBossDefeatedJustNow", "NobleTerracesBossDefeated"]),
        [M + "Domerius/LumeriusBoss"] = new(["LumeriusBossSeen"], ["Act5BossDefeatedJustNow", "Act5BossDefeated"]),
    };

    /// <summary>Veronica (for Cedrus) and the showman's Book of Specialisation.</summary>
    public static readonly IReadOnlyDictionary<string, string> BossQuestItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "CyclopsMiniBoss/CyclopsBoss_"] = Q + "CyclopsBossDrop",
        [M + "DwarvenPipeCaster/DwarvenPipeBoss"] = Q + "DwarvenPipeBossSkillBook",
    };

    public static readonly IReadOnlyDictionary<string, string[]> Implied = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // "Speak to Innocence" ends with it. No option sets it, and the areas beyond the Pantheon need it.
        ["InnocenceTempleDialogueComplete"] = ["InnocenceEstatesDialogueSeen"],
        // The transference plays after his talk; the Hooded One's option closes the Cradle.
        ["Act5CradleInnocenceTalkSeen"] = ["TransferencePartiallyComplete1", "Act5CradleTransferSeen"],
        // The offer has no "taken" flag of its own, but both its options wait for this one to be missing.
        ["CyclopsBossSkillBookHeld"] = ["Act5GladiatorArenaRewardTaken"],
        ["CyclopsBoss-InterludePart1SkillBookUsed"] = ["Act5GladiatorArenaRewardTaken", "Act5GladiatorArenaQuestComplete"],
        ["DwarvenPipeBoss-InterludePart2SkillBookUsed"] = ["Act5DenOfPleasureQuestComplete"],
    };

    static Scene Entrance(string area, string to, string flag, params string[] requires) => new(area, ["exit:" + to], requires, [flag], 60);

    public static readonly IReadOnlyList<Scene> Scenes =
    [
        new("G5_1", ["npc:/HoodedMentorHarbour"], [], ["A5HoodedMentorOriathHarbourSeen"]),
        new("G5_1", [], ["A5HoodedMentorOriathHarbourSeen"], ["A5HoodedMentorSiegeOfOriathIntroSeen"], 20, "/HoodedMentorHarbour"),
        new("G5_1", ["npc:/NPC/Cedrus/Cedrus"], ["A5HoodedMentorSiegeOfOriathIntroSeen"], ["CedrusSeen"]),
        new("G5_1", ["npc:/NPC/Cedrus/Cedrus"], ["CedrusSeen"], ["CedrusFreed"], 15),
        new("G5_1", [], ["CedrusFreed"], ["CedrusIntroductionSeen"], 15, "/NPC/Cedrus/Cedrus"),
        Entrance("G5_1", "G5_town", "RampartEncampmentEntranceSeen", "TwilightOrderBossBruteKilled"),
        new("G5_town", ["npc:/CedrusTownIntro"], [], ["CedrusElFirstGreeting"]),
        new("G5_town", ["npc:/CedrusTownIntro"], ["CedrusElFirstGreeting"], ["CedrusIntroductionTownSeen"], 15, "/CedrusTownAfterFirstConvo"),
        new("G5_town", ["npc:/HoodedMentorRampartEncampment"], ["CedrusIntroductionTownSeen"], ["CedrusIntroductionInterrogationSeen"], 15, "/HoodedMentorTownIntro"),
        Entrance("G5_2", "G5_3_1", "SlumsCisternExitSeen"),
        Entrance("G5_3_1", "G5_5", "PlazaOfPatronsEntranceSeen"),
        new("G5_5", ["npc:/CedrusPlazaOfPatrons"], [], ["PlazaOfPatronsCedrusSummonSeen", "SummonedCedrusPlazaOfPatrons"]),
        new("G5_5", [], ["SummonedCedrusPlazaOfPatrons"], ["Act5GladiatorArenaQuestIntroduction"], 15, "/CedrusPlazaOfPatrons"),
        Entrance("G5_5", "G5_6", "GladiatorArenaEntranceSeen"),
        Entrance("G5_5", "G5_7", "EternalPantheonEntranceSeen"),
        new("G5_7", ["npc:/CedrusPantheon", "npc:/HoodedMentorPantheon", "npc:/InnocenceTemple"], [],
            ["CedrusHoodedMentorSummonEternalPantheonSeen", "CedrusHoodedMentorSummonedEternalPantheon"]),
        new("G5_7", ["npc:/InnocenceTemple"], ["CedrusHoodedMentorSummonedEternalPantheon"], ["Act5PantheonSpeakToInnocence"]),
        new("G5_7", ["object:/5_7/Objects/.*Innocence"], [], ["Act5PantheonSpeakToInnocence", "InnocenceMetSequenceSeen", "InnocenceTempleDialogueComplete"], 15, "/InnocenceTemple"),
        Entrance("G5_8_1", "G5_9", "GardensOfCeciliaEntranceSeen"),
        Entrance("G5_9", "G5_10", "FallenEstatesEntranceSeen"),
        new("G5_10", ["npc:/CedrusEstates", "exit:G5_11"], [], ["FallenEstatesCedrusElwynianSummonSeen", "CedrusSummonedEstates"]),
        new("G5_10", ["exit:G5_11"], ["CedrusSummonedEstates"], ["CedrusEstatesTalkSeen"], 20, "/CedrusEstates"),
        // Elwynian opens the gate once Cedrus has spoken.
        new("G5_10", ["exit:G5_11"], [], ["FallenEstatesCedrusElwynianSummonSeen", "CedrusSummonedEstates", "CedrusEstatesTalkSeen", "ElwynianDoorSequenceSeen"], 15),
        Entrance("G5_10", "G5_11", "EstateOfTheHighTemplarEntranceSeen", "ElwynianDoorSequenceSeen"),
        Entrance("G5_10", "G5_4", "DenOfPleasureEntranceSeen", "ReadEstatesBedroomBook"),
        new("G5_11", [], [], ["ElwynianOnSecretPassageSeen"], 15, "/ElwynianDominusSummon"),
        Entrance("G5_12", "G5_13", "CradleOfTheNineEntranceSeen"),
        new("G5_13", ["npc:/CedrusCradleOfTheNine"], [], ["CradleOfTheNineCedrusSummonSeen", "SummonedCedrusCradleOfTheNine"]),
        new("G5_13", [], ["SummonedCedrusCradleOfTheNine"], ["CedrusOnTheCradleSeen"], 15, "/CedrusCradleOfTheNine"),
        // The ceremony is watched and Essie met on the way to Paulius.
        new("G5_13", ["boss"], ["SummonedCedrusCradleOfTheNine"], ["Act5CradleFoundCeremony", "Act5CradleWitnessCeremony", "CradleEssieSeen"], 60),
        new("G5_13", ["object:/5_13/Objects/.*Sarcophagus", "boss"], ["CradleOfTheNineBossDefeated"], ["Act5CradleSarcophagusInteracted"], 15),
        new("G5_13", ["boss"], ["Act5CradleSarcophagusInteracted"], ["Act5CradleInnocenceTalkSeen"], 15, "/InnocenceCradle"),
        new("G5_13", ["boss"], ["Act5CradleInnocenceTalkSeen"], ["Act5CradleSequenceComplete"], 15, "/HoodedMentorCradle"),
        Entrance("G5_14", "G5_15", "NobleTerracesEntranceSeen", "ProcessionBossDefeated"),
        new("G5_15", ["boss"], [], ["LumeriusSpeechBegun", "LumeriusSpeechEnded"], 80),
        // "Use the lever to open the Sea Gate."
        new("G5_15", ["object:/5_15/Objects/.*Lever", "exit:G5_16", "boss"], ["NobleTerracesBossDefeated"], ["Act5SeaGateOpened"], 15),
        new("G5_16", [], [], ["A5HoodedMentorOnFacingBeastSeen"], 20, "/HoodedMentorSquare"),
    ];
}
