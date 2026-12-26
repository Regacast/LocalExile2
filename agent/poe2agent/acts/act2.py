"""Act 2, the Vastiri Desert. The Ardura Caravan goes from any of its stops to any other: the areas at its door are not joined."""
from ..nav import STRAIGHT_ON
from . import POINTS, Step, past

TOWN, OPEN = "G2_town", ("IronCountKilled",)
UNLOCKED, KING_FLED, HORN_WANTED = "MarakethMysticVastiriOutskirtsArduraCaravanUnlocked", "OpenTheDesertGatesKilledBoss", "ZarkaHornQuestGiven"
GATHERED = "ZarkaA2AllComponentsGatheredSeen"
HAVE_HORN = ("AncientGateKeyHeld",)
ZARKA, ASALA, SHAMBRIN = ("/MarakethMystic",), ("/MarakethMatriarchCouncil", "/MarakethMatriarchWalk"), ("/MarakethTrader",)
RISU = "/RisuCaravan", "/RisuCouncil"
GODDESS = "/WaterGoddess", "/WaterGoddessUnnamed", "/WaterGoddessNamed"
BURNED = ("ZarkaA2EssenceReceived",), ("EssenceOfTheWaterGodHeld",), ("WaterGoddessBurned",)

# In the order they are taken when several can be done.
STEPS = [
    Step("rathbreaker", "G2_1", "boss", ("/RathbreakerBoss",), 15, ((UNLOCKED,), ("RathbreakerDefeated",)),
         "kill Rathbreaker in the Vastiri Outskirts", main=True),
    Step("caravan", "G2_1", "npc", ("/MarakethVastiriOutskirts",), 1, ((UNLOCKED,),),
         "have Zarka let down the caravan's ramp", main=True),
    Step("caravan_reward", "G2_town", "npc", (*ZARKA, *ASALA), 1, (("MatriarchGatesRewardTaken",),),
         "take the caravan's thanks for Rathbreaker", needs=(UNLOCKED,), bonus="an uncut skill gem and 200 gold"),
    # The camp as it is served has no Asala at the council: then Risu tells of the passage without her.
    Step("asala", "G2_town", "npc", (*ASALA[:1], *RISU), 1, (("RisuRevealedTraitorsPassage",), ("AsalaA2PursuingTheBeastSeen",)),
         "ask Asala the way after the Beast", main=True),
    Step("rudja", "G2_10_2", "boss", ("/RudjaDreadEngineer",), 17, (("RudjaFoundryDefeated",),),
         "kill Rudja in the Mawdun Mine", needs=("AsalaA2PursuingTheBeastSeen",)),
    Step("risu", "G2_town", "npc", RISU, 1, (("RisuRevealedTraitorsPassage",),),
         "have Risu tell of the Traitor's Passage", main=True),
    Step("halani", "G2_3", "boss", ("/PerennialKingHumanBoss",), 19, ((KING_FLED, "DesertSandstormSeen"),),
         "beat Jamanra at the Halani Gates", main=True),
    Step("zarka", "G2_town", "npc", ZARKA, 1, ((HORN_WANTED,),),
         "ask Zarka what stills the sandstorm", main=True),
    Step("halani_reward", "G2_town", "npc", ZARKA, 1, (("OpenTheDesertGatesRewardTaken",),),
         "take Zarka's reward for the Halani Gates", needs=("DesertSandstormSeen",), bonus="an uncut skill gem"),
    Step("kabala", "G2_4_1", "boss", ("/SerpentClanCasterBoss",), 20, (("SerpentClanCasterBossDropHeld",), ("SerpentClanCasterBossDropUsed",)),
         "kill Kabala in Keth for her book", needs=(HORN_WANTED,), bonus=POINTS),
    Step("tusks", "G2_5_2", "boss", ("/MastodonBoss",), 21, (("MastodonTusksHeld",), ("ZarkaA2TusksReceived",), HAVE_HORN),
         "kill Ekbab in the Bone Pits for the Mastodon Tusks", main=True),
    Step("ruby", "G2_7", "boss", ("/TitanBoss",), 21, (("FlameRubyHeld",), ("ZarkaA2RubyReceived",), HAVE_HORN),
         "kill Zalmarath in the Titan Grotto for the Flame Ruby", main=True),
    Step("goddess", "G2_4_3", "npc", GODDESS, 21, (HAVE_HORN, *BURNED, ("WaterGoddessPleaMade",)),
         "hear the Water Goddess in the Buried Shrines", main=True),
    Step("burn", "G2_4_3", "use", ("/WaterGoddess_BurnInteract",), 21, (HAVE_HORN, *BURNED),
         "burn the Water Goddess, as she asks", main=True),
    # It falls when she has burned for ten seconds, and only while someone is near.
    Step("essence", "G2_4_3", "spot", ("/EssenceOfTheWaterGod",), 21, (HAVE_HORN, *BURNED[:2]),
         "pick up the Essence of Water", main=True),
    Step("hand_over", "G2_town", "npc", ZARKA, 1, ((GATHERED,), HAVE_HORN),
         "bring Zarka the tusks, the ruby and the essence", main=True, bonus="three uncut support gems and 1200 gold"),
    Step("horn", "G2_town", "npc", ZARKA, 1, (HAVE_HORN,),
         "take the Horn of the Vastiri from Zarka", main=True),
    Step("letter", "G2_8", "chest", ("/SpireCorpseChest",), 26, (("SuicideNoteHeld",), ("SuicideNoteUnavailable",), ("SuicideNoteDelivered",)),
         "find the final letter with the dead of Deshar", needs=(GATHERED,), bonus=POINTS),
    Step("letter_back", "G2_town", "npc", SHAMBRIN, 1, (("SuicideNoteUnavailable",), ("SuicideNoteDelivered",)),
         "bring Shambrin the final letter", needs=("SuicideNoteHeld",), bonus=POINTS),
    Step("letter_book", "G2_town", "npc", SHAMBRIN, 1, (("FinalLetterSkillBookHeld",), ("FinalLetterSkillBookUsed",)),
         "take Shambrin's book for the letter", needs=("SuicideNoteDelivered",), bonus=POINTS),
    Step("torgul", "G2_9_2", "boss", ("/GiantSkeletonSnakeBoss_", "/GiantSkeletonSnakeBoss"), 28, (("GiantSkeletonSnakeBossDefeated",),),
         "kill Tor Gul in the Spires of Deshar", main=True),
    Step("dreadnought", "G2_town", "npc", ASALA[:1], 1, (("Visited-G2_12_2",), ("MatriarchGrantedArea_G2_12_1",)),
         "have Asala take the caravan to the Dreadnought", main=True),
    Step("jamanra", "G2_12", "boss", ("/PerennialKingStage2/PerennialKing",), 29, (("A2PerennialKingSlain",),),
         "kill Jamanra on the Dreadnought, the end of Act 2", main=True),
    Step("reveal", "G2_town", "npc", ("/HoodedMentorReveal",), 1, (("TravelledToAct3",), ("HoodedOneA2Revealed",)),
         "hear who the Hooded One is", main=True),
    # Not a main step: the World panel goes there too.
    Step("jungle", "G2_town", "npc", ASALA[:1], 1, (("TravelledToAct3",), ("Visited-G3_1",)),
         "travel to the jungle with Asala", needs=("HoodedOneA2Revealed",)),
]
STEPS = past(past(STEPS, "horn", "SandstormHornUsed"), "jamanra", "A2PerennialKingSlain")

STOPS = ("G2_1", "G2_10_1", "G2_2", "G2_4_1", "G2_5_1", "G2_6", "G2_8", "G2_12")
NEXT_TO = {stop: ("G2_town",) for stop in STOPS} | {
    "G2_town": (*STOPS, "G3_1"), "G2_1": ("G1_town", "G2_town"), "G2_10_1": ("G2_town", "G2_10_2"), "G2_10_2": ("G2_10_1",),
    "G2_2": ("G2_town", "G2_3"), "G2_3": ("G2_2",), "G2_4_1": ("G2_town", "G2_4_2"), "G2_4_2": ("G2_4_1", "G2_4_3"), "G2_4_3": ("G2_4_2",),
    "G2_5_1": ("G2_town", "G2_5_2"), "G2_5_2": ("G2_5_1",), "G2_6": ("G2_town", "G2_7"), "G2_7": ("G2_6",),
    "G2_8": ("G2_town", "G2_9_1"), "G2_9_1": ("G2_8", "G2_9_2"), "G2_9_2": ("G2_9_1",),
}
CLOSED_UNTIL = {
    ("G2_1", "G2_town"): UNLOCKED,
    ("G2_town", "G2_10_1"): "AsalaA2PursuingTheBeastSeen",
    ("G2_town", "G2_2"): "RisuRevealedTraitorsPassage",
    **{("G2_town", stop): HORN_WANTED for stop in ("G2_4_1", "G2_5_1", "G2_6")},
    ("G2_town", "G2_8"): GATHERED,      # with the last of the three Zarka makes the horn that parts the sandstorm
    ("G2_town", "G2_12"): "GiantSkeletonSnakeBossDefeated",
    ("G2_town", "G3_1"): "HoodedOneA2Revealed",
}
# The areas' own levels are 16 to 23, then 28 to 31: before Deshar it takes some fighting in the last of them.
ROUTE = [
    ("G2_1", 13),
    ("G2_10_1", 15),
    ("G2_10_2", 16),
    ("G2_2", 17),
    ("G2_3", 18),
    ("G2_4_1", 19),
    ("G2_4_2", 20),
    ("G2_4_3", 21),
    ("G2_8", 24),
    ("G2_9_1", 26),
    ("G2_9_2", 27),
    ("G2_12", 29),
]
# How runners find the way where it is not along the wall (quests.tell). None of it was measured on this server's layouts yet.
# note: note.com, poe2_tyayura. cc: conquestcapped.com's speedrun guide. act_helper: zhmiao's poe_act_helper.
TELLS = {
    "G2_10_1": STRAIGHT_ON,     # note: "cross diagonally through the open area past the bridge"
    "G2_3": STRAIGHT_ON,        # cc: "three gates in a row"
    "G2_5_2": STRAIGHT_ON,      # note: "along the opposite wall, almost in a straight line with the bone arch" of the way in
    ("G2_4_1", "G2_4_2"): STRAIGHT_ON,      # cc: "head the way the entrance faces: across the zone past a big bridge"
    "G2_7": STRAIGHT_ON,        # poe2-leveling-overlay: "opposite the entry point"
    ("G2_8", "G2_9_1"): STRAIGHT_ON,        # note: the corridor "splits into a diamond and merges back together"
    "G2_9_1": STRAIGHT_ON,      # poe2-leveling-overlay: "single path"
    "G2_9_2": STRAIGHT_ON,      # note: Tor Gul "straight across from the entrance"
    "G2_12": STRAIGHT_ON,       # note: "a linear path"
}
NAMES = {
    "G2_town": "The Ardura Caravan", "G2_1": "Vastiri Outskirts", "G2_10_1": "Mawdun Quarry", "G2_10_2": "Mawdun Mine",
    "G2_2": "Traitor's Passage", "G2_3": "The Halani Gates", "G2_4_1": "Keth", "G2_4_2": "The Lost City", "G2_4_3": "Buried Shrines",
    "G2_5_1": "Mastodon Badlands", "G2_5_2": "The Bone Pits", "G2_6": "Valley of the Titans", "G2_7": "The Titan Grotto",
    "G2_8": "Deshar", "G2_9_1": "Path of Mourning", "G2_9_2": "The Spires of Deshar", "G2_12": "The Dreadnought",
}
