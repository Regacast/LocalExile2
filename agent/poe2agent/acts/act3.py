"""Act 3, the jungle and the Vaal's past."""
from ..nav import STRAIGHT_ON
from . import POINTS, Step

TOWN, OPEN = "G3_town", ("A2PerennialKingSlain",)
CAMP = "ZigguratEncampment"
ALVA = tuple(f"/Alva{CAMP}{part}" for part in ("", "SunkenCityEntered", "ZigguratKeyHeld", "ZigguratEntered", "NearTimePortal",
                                               "AfterTimePortalEntered", "CapturedDoryani", "VisitedAct4"))
OSWALD = ("/OswaldIntro",) + tuple(f"/Oswald{CAMP}{part}" for part in ("", "NearTimePortal", "AfterTimePortalEntered"))
SERVI = tuple(f"/Servi{CAMP}{part}" for part in ("", "NearTimePortal", "AfterTimePortalEntered"))
HEART = (("SacrificialHeartHeld",), ("SacrificialHeartPlaced",), ("SacrificialHeartDestroyed",))
ACT_4 = ("Visited-G4_Town",)

# In the order they are taken when several can be done. What the server lets one pass without is never a main step: the main
# ones are the bosses and the lever, which are always there.
STEPS = [
    Step("silverfist", "G3_3", "boss", ("/QuadrillaBoss",), 33, (("QuadrillaBossSkillBookHeld",), ("QuadrillaBossSkillBookUsed",)),
         "kill Mighty Silverfist in the Jungle Ruins", bonus=POINTS),
    Step("venom", "G3_4", "chest", ("/SnakeLadyPotionChest",), 34, (("CrazySnakeLadyPotionAcquired",), ("CrazySnakeLadyPotionDelivered",)),
         "find the corpse-snake's venom in the Venom Crypts", bonus="a draught that stays, from Servi"),
    Step("venom_back", "G3_town", "npc", SERVI, 1, (("CrazySnakeLadyPotionDelivered",),),
         "bring Servi the venom", needs=("CrazySnakeLadyPotionAcquired",), bonus="a draught that stays"),
    Step("venom_draught", "G3_town", "npc", SERVI, 1,
         (("SnakeLadyPotionHeld",), ("SnakeLadyPotionHeld2",), ("SnakeLadyPotionHeld3",), ("SnakeLadyPotionUsedMaster",)),
         "take one of Servi's draughts", needs=("CrazySnakeLadyPotionDelivered",), bonus="a draught that stays"),
    Step("venom_orb", "G3_town", "npc", SERVI, 1, (("CrazySnakeLadyArtificersOrbRewardTaken",),),
         "take Servi's thanks for the venom", needs=("CrazySnakeLadyPotionDelivered",), bonus="an artificer's orb"),
    Step("chimera", "G3_5", "boss", ("/ChimeraWetlandsBoss",), 35, (("Visited-G3_6_1",), ("ChimeralWetlandsBossDefeated",)),
         "kill Xyclucian in the Chimeral Wetlands"),
    Step("blackjaw", "G3_6_1", "boss", ("/BlackJaw",), 36, (("SoulCoreConsumableHeld",), ("SoulCoreConsumableUsed",), ("G3_6_1BlackJawKilled",)),
         "kill Blackjaw in Jiquani's Machinarium", bonus="the Flame Core"),
    Step("zicoatl", "G3_6_2", "boss", ("/VaalStatueBoss",), 37, (("MachinariumBossDefeated",),),
         "kill Zicoatl in Jiquani's Sanctum for the Large Soul Core", main=True),
    Step("soul_core", "G3_3", "gate", ("/WaterwaysAltarTitle",), 37, (("G3_2_2EntranceOpened",),),
         "open the Matlan Waterways with the Large Soul Core", needs=("VaalCrystalHeld",)),
    Step("lever", "G3_2_2", "gate", ("/WaterLevelLever_FinalLever",), 38, (("WaterLevelLowered",),),
         "drain the Drowned City with the last lever of the Matlan Waterways", main=True),
    Step("bog_witch", "G3_7", "boss", ("/IgnagdukBogWitch",), 39, (("SpiritDraught2Held",), ("SpiritDraught2Used",), ("BogWitchBroomGiven",)),
         "kill Ignagduk in the Azak Bog", bonus="30 spirit, and a charm from Servi"),
    Step("bog_witch_back", "G3_town", "npc", SERVI, 1, (("BogWitchBroomGiven",),),
         "bring Servi Ignagduk's spear", needs=("BogWitchBroomHeld",), bonus="a charm"),
    Step("bog_witch_charm", "G3_town", "npc", SERVI, 1, (("KillTheBogWitchRewardTaken",),),
         "take Servi's charm for Ignagduk", needs=("BogWitchBroomGiven",), bonus="a charm"),
    Step("mektul", "G3_9", "boss", ("/VaalForgemaster",), 40, (("TreasureVaultBossDefeated",),),
         "kill Mektul in the Molten Vault for his hammer", needs=("WaterLevelLowered",), bonus="1000 gold, a level 13 uncut skill gem and an orb from Oswald"),
    Step("mektul_back", "G3_town", "npc", OSWALD, 1, (("TreasureVaultHamerDelivered",),),
         "bring Oswald the Hammer of Kamasa", needs=("TreasureVaultHamerHeld",), bonus="1000 gold, an uncut skill gem and an orb"),
    Step("mektul_reward", "G3_town", "npc", OSWALD, 1, (("RaidTheTreasureVaultRewardTaken", "RaidTheTreasureVaultArtificersOrbRewardTaken"),),
         "take Oswald's rewards for the hammer", needs=("TreasureVaultHamerDelivered",), bonus="1000 gold, an uncut skill gem and an orb"),
    Step("queen", "G3_11", "boss", ("/QueenofFilfthBoss_",), 40, (("QueenOfFilthDefeated",),),
         "kill the Queen of Filth for the Temple Door Idol", main=True),
    Step("temple_door", "G3_town", "gate", ("/LowerDoorTransition",), 1, (("Visited-G3_12",), ("G3_12EntranceOpened",)),
         "open the Temple of Kopec with the idol", needs=("ZigguratDoorKeyHeld",)),
    Step("ketzuli", "G3_12", "boss", ("/VaalSunWorshipperBoss",), 41, (("G3_12KilledBoss",),),
         "kill Ketzuli at the top of the Temple of Kopec", main=True),
    Step("heart", "G3_14", "gate", ("/SacrificialHeartDrop",), 42, HEART, "find the Sacrificial Heart in Utzaal", needs=("G3_12KilledBoss",), bonus=POINTS),
    Step("viper", "G3_14", "boss", ("/ViperNapuatzi",), 42, (("ViperNapuatziKilled",),),
         "kill Viper Napuatzi in Utzaal", main=True),
    Step("heart_aggorat", "G3_16", "gate", ("/SacrificialHeartDrop",), 43, HEART, "find the Sacrificial Heart in Aggorat", needs=("ViperNapuatziKilled",), bonus=POINTS),
    Step("dagger", "G3_16", "chest", ("/AggoratQuestItemChest",), 43, (("AggoratDaggerHeld",), ("AggoratDaggerUsed",)),
         "take the Sacrificial Dagger from the altar in Aggorat", needs=("ViperNapuatziKilled",), bonus=POINTS),
    Step("sacrifice", "G3_16", "gate", ("/SacrificialHeartDestroy",), 43, (("SacrificialHeartDestroyed",),),
         "sacrifice the heart on the altar in Aggorat", needs=("SacrificialHeartHeld", "AggoratDaggerHeld"), bonus=POINTS),
    Step("doryani", "G3_17", "boss", ("/DoryaniPast", "/DoryaniMech"), 44, (("DoryaniDefeated",),),
         "defeat Doryani and his machine in the Black Chambers, the end of Act 3", main=True),
    Step("doryani_talk", "G3_town", "npc", (f"/Doryani{CAMP}",), 1, (ACT_4, ("DoryaniPresentRuinedUtzaalSeen",)),
         "hear Doryani in the camp", needs=("DoryaniDefeated",)),
    Step("alva_act_4", "G3_town", "npc", ALVA, 1, (ACT_4, ("Act4Unlocked",)),
         "ask Alva for the way to Kingsmarch", needs=("DoryaniPresentRuinedUtzaalSeen",)),
]

# The levels' own exits name most of these ways. That the Azak Bog lies behind the Infested Barrens, and the Molten Vault and the
# Apex of Filth behind the Drowned City, is as players know the act.
NEXT_TO = {
    "G3_1": ("G3_town",), "G3_town": ("G3_1", "G3_3", "G3_8", "G3_12", "G3_14"), "G3_3": ("G3_town", "G3_2_1", "G3_2_2", "G3_4"),
    "G3_4": ("G3_3",), "G3_2_1": ("G3_3", "G3_5", "G3_7"), "G3_2_2": ("G3_3",), "G3_5": ("G3_2_1", "G3_6_1"), "G3_6_1": ("G3_5", "G3_6_2"),
    "G3_6_2": ("G3_6_1",), "G3_7": ("G3_2_1",), "G3_8": ("G3_town", "G3_9", "G3_11"), "G3_9": ("G3_8",), "G3_11": ("G3_8",), "G3_12": ("G3_town",),
    "G3_14": ("G3_town", "G3_16"), "G3_16": ("G3_14", "G3_17"), "G3_17": ("G3_16",),
}
CLOSED_UNTIL = {
    ("G3_3", "G3_2_2"): "MachinariumBossDefeated", ("G3_2_1", "G3_2_2"): "MachinariumBossDefeated",
    ("G3_town", "G3_8"): "WaterLevelLowered", ("G3_2_2", "G3_8"): "WaterLevelLowered",
    ("G3_town", "G3_12"): "QueenOfFilthDefeated", ("G3_town", "G3_14"): "G3_12KilledBoss", ("G3_14", "G3_16"): "ViperNapuatziKilled",
}
ROUTE = [
    ("G3_1", 30),
    ("G3_3", 32),
    ("G3_2_1", 33),
    ("G3_5", 34),
    ("G3_6_1", 35),
    ("G3_6_2", 36),
    ("G3_2_2", 37),
    ("G3_8", 38),
    ("G3_11", 39),
    ("G3_12", 40),
    ("G3_14", 41),
    ("G3_16", 42),
]
# How runners find the way where it is not along the wall (quests.tell). None of it was measured on this server's layouts yet.
# note: note.com, poe2_tyayura. cc: conquestcapped.com's speedrun guide. act_helper: zhmiao's poe_act_helper.
TELLS = {
    "G3_6_1": STRAIGHT_ON,      # note: "almost a direct beeline to the back"
    "G3_11": STRAIGHT_ON,       # cc: "head straight for the centre"
    "G3_12": STRAIGHT_ON,       # note: "push straight ahead on the first floor"
    "G3_14": STRAIGHT_ON,       # cc: "follow the main road, do not explore the side streets"
    ("G3_16", "G3_17"): STRAIGHT_ON,        # note: plaza, then the hourglass, then on
    "G3_17": STRAIGHT_ON,       # note: "directly opposite the entrance"
}
NAMES = {
    "G3_town": "Ziggurat Encampment", "G3_1": "Sandswept Marsh", "G3_2_1": "Infested Barrens", "G3_2_2": "The Matlan Waterways",
    "G3_3": "Jungle Ruins", "G3_4": "The Venom Crypts", "G3_5": "Chimeral Wetlands", "G3_6_1": "Jiquani's Machinarium",
    "G3_6_2": "Jiquani's Sanctum", "G3_7": "The Azak Bog", "G3_8": "The Drowned City", "G3_9": "The Molten Vault",
    "G3_10": "The Temple of Chaos", "G3_10_Airlock": "The Trial of Chaos", "G3_11": "Apex of Filth", "G3_12": "Temple of Kopec",
    "G3_14": "Utzaal", "G3_16": "Aggorat", "G3_17": "The Black Chambers",
}
