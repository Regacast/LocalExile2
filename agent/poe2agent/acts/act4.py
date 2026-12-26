"""Act 4, the islands. The ship goes from Kingsmarch straight to every island and back."""
from ..nav import STRAIGHT_ON
from . import POINTS, Step

TOWN, OPEN = "G4_town", ("DoryaniDefeated",)
SAILED, PIECES, FORGED = ("MakoruSetSail",), ("Act4WeaponPiecesObtained3",), ("ExcavationHoodedMentorWeaponForged",)
NIGHTMARE_OVER, COIN_GIVEN = ("Act4DeliriumEncounterComplete",), ("BlankTattoo4Given",)
ALVA = "/AlvaKingsmarch", "/AlvaKingsmarchIntro", "/AlvaKingsmarchIntroOverBridge"
ROG = "/Expedition/Rog", "/RogKingsmarchIntro", "/RogKingsmarchIntroMissed"
TUJEN = "/Expedition/Tujen", "/TujenKingsmarchIntro"

# In the order they are taken when several can be done. Three of the four bosses that hold a piece of the weapon are enough, in
# any order: the fourth stands in for one that cannot be reached. The talks no reward and no way depend on are not main steps: the act goes on without them.
# A step's last way to be done is the one that leaves the next steps open (quests.flags_before, for test starts).
# No step for Kaimana's Shark Fin: the server has no lasting reward for the two totems she offers.
STEPS = [
    Step("a4_search", "G4_town", "npc", ("/DoryaniTown", "/DoryaniTownKingsmarchIntro"), 1, (SAILED, ("KingsmarchDoryaniTheSearchSeen",)),
         "hear Doryani out about the weapon"),
    Step("a4_alva", "G4_town", "npc", ALVA, 1, (("BoatCharterHeld",), SAILED, ("AlvaKingsmarchCharterGiveSeen",)),
         "ask Alva for a ship", needs=("KingsmarchDoryaniTheSearchSeen",)),
    Step("a4_charter", "G4_town", "npc", (*ROG, *ALVA), 1, (("BoatCharterHeld",), SAILED),
         "take the ship's charter", needs=("AlvaKingsmarchCharterGiveSeen",)),
    Step("a4_krutog", "G4_1_2", "boss", ("/GoblinGiantBoss",), 45, (PIECES, ("Act4VolcanicWarrensHoodedMentorSeenBefore", "Act4GoblinGiantBossKilledJustNow")),
         "kill Krutog in the Volcanic Warrens for a piece of the weapon", main=True),
    Step("a4_matiki", "G4_1_2", "npc", ("/KaruiElderTrappedVolcanicWarrens",), 1, (("G4AscendancyIslandRevealed",),),
         "free Matiki from Krutog's cage: he knows the way to the Eye of Hinekora", needs=("Act4GoblinGiantBossKilledJustNow",), bonus=POINTS),
    Step("a4_scourge", "G4_7", "boss", ("/MutantBird2NOUltimatum",), 45, (PIECES, ("Act4ShrikeIslandHoodedMentorSeenBefore", "G4_7-ScourgeSkiesTrophyKilledJustNow")),
         "kill the Scourge of the Skies on Shrike Island for a piece of the weapon", main=True, beside=True),
    Step("a4_matiki_shrike", "G4_7", "npc", ("/KaruiElderTrappedShrikeIsland",), 1, (("G4AscendancyIslandRevealed",),),
         "free Matiki from the nest on Shrike Island: he knows the way to the Eye of Hinekora",
         needs=("G4_7-ScourgeSkiesTrophyKilledJustNow",), bonus=POINTS),
    Step("a4_hartlin", "G4_2_2", "boss", ("/CaptainRothBoss",), 46, (("Act4KalguuranVerisiumHeld",), ("Act4KalguuranVerisiumGiven",)),
         "kill Captain Hartlin in Journey's End for his Verisium", bonus=POINTS),
    Step("a4_dannig", "G4_town", "npc", ("/Expedition/Dannig",), 1, (("Act4KalguuranVerisiumGiven",),),
         "bring Dannig the Verisium", needs=("Act4KalguuranVerisiumHeld",), bonus=POINTS),
    Step("a4_spikes", "G4_town", "npc", ("/Expedition/Dannig",), 1, (("Act4DannigRuneSpikesHeld",), NIGHTMARE_OVER, ("Act4DeliriumEncounterStarted",)),
         "take Dannig's runed spikes", needs=("Act4KalguuranVerisiumGiven",), bonus=POINTS),
    Step("a4_freya", "G4_2_2", "npc", ("/LilyRothMum",), 47, (NIGHTMARE_OVER, ("Act4DeliriumEncounterStarted",), ("Act4FreyaSpokenToWithRuneSpikes",)),
         "show Freya Hartlin the spikes in Journey's End: her nightmare begins", needs=("Act4DannigRuneSpikesHeld",), bonus=POINTS),
    Step("a4_omniphobia", "G4_2_2", "boss", ("/JourneyEndAfflictionDemonBoss",), 47, (NIGHTMARE_OVER,),
         "kill Omniphobia in Freya's nightmare", needs=("Act4FreyaSpokenToWithRuneSpikes",), bonus=POINTS),
    Step("a4_tujen", "G4_town", "npc", TUJEN, 1, (("BlindBeastSkillBookHeld",), ("A4BlindBeastSkillBookUsed",), ("TujenA4DarkMistsCompleteSeen",)),
         "tell Tujen that Freya is free", needs=NIGHTMARE_OVER, bonus=POINTS),
    Step("a4_book", "G4_town", "npc", TUJEN, 1, (("BlindBeastSkillBookHeld",), ("A4BlindBeastSkillBookUsed",)),
         "take Tujen's book for it", needs=("TujenA4DarkMistsCompleteSeen",), bonus=POINTS),
    Step("a4_prisoner", "G4_5_2", "boss", ("/PrisonerBoss",), 46, (PIECES, ("Act4PrisonerHoodedMentorSeenBefore",)),
         "kill the Prisoner in Solitary Confinement for a piece of the weapon", main=True, beside=True),
    Step("a4_diamora", "G4_3_2", "boss", ("/SirenBoss",), 47, (("Act4SirenHoodedMentorSeenBefore",), PIECES),
         "kill Diamora in the Singing Caverns, who also holds a piece of the weapon: any three will do", main=True, beside=True),
    Step("a4_yama", "G4_4_2", "boss", ("/YamaBoss",), 47, (("BlankTattoo4Held",), ("A4Tattoo4Used",), COIN_GIVEN),
         "kill Yama the White in the Halls of the Dead for his Silver Coin", needs=("G4AscendancyIslandRevealed",), bonus=POINTS),
    Step("a4_navali", "G4_4_3", "npc", ("/NavaliHallsOfTheDead",), 1, (("A4Tattoo4Used",), COIN_GIVEN),
         "bring Navali the Silver Coin, through the portal behind Yama", needs=("BlankTattoo4Held",), bonus=POINTS),
    Step("a4_tattoo", "G4_4_3", "npc", ("/NavaliHallsOfTheDead",), 1, (("Tattoo4Held",), ("A4Tattoo4Used",)),
         "take Navali's tattoo", needs=COIN_GIVEN, bonus=POINTS),
    Step("a4_pieces", "G4_town", "npc", ("/HoodedMentorKingsmarch",), 1, (("ArastasGuardBossKilled",), FORGED, ("Act4HoodedMentorSummonThirdPieceConvoSeen",)),
         "show the Hooded One the three pieces", needs=PIECES),
    Step("a4_torvian", "G4_8b", "boss", ("/TwilightOrderGuardBoss",), 49, (FORGED, ("ArastasGuardBossKilled",)),
         "kill Torvian in Arastas", needs=PIECES, main=True),
    Step("a4_benedictus", "G4_10", "boss", ("/TwilightOrderOverlord",), 50, (FORGED,),
         "kill Benedictus in the Excavation, where the weapon is forged", needs=PIECES, main=True),
    Step("a4_tavakai", "G4_11_2", "boss", ("/KaruiCaptainBoss", "/KaruiCaptainBoss_2", "/KaruiCaptainBoss_3"), 51, (("Act4BossDefeated",),),
         "kill Tavakai in the Heart of the Tribe, three times over: the end of Act 4", needs=FORGED, main=True),
    Step("a4_cured", "G4_town", "npc", ("/HoodedMentorKingsmarch",), 1, (("Act4HoodedMentorOnTavakaiCured",), ("Visited-G5_1",)),
         "tell the Hooded One about Tavakai", needs=("Act4BossDefeated",)),
]

NEXT_TO = {
    "G4_town": ("G4_1_1", "G4_2_1", "G4_3_1", "G4_4_1", "G4_5_1", "G4_7", "G4_8a", "G4_8b", "G4_11_1a", "G4_11_1b"),
    "G4_1_1": ("G4_town", "G4_1_2"), "G4_1_2": ("G4_1_1",), "G4_2_1": ("G4_town", "G4_2_2"), "G4_2_2": ("G4_2_1",),
    "G4_3_1": ("G4_town", "G4_3_2"), "G4_3_2": ("G4_3_1",), "G4_4_1": ("G4_town", "G4_4_2"), "G4_4_2": ("G4_4_1", "G4_4_3"),
    "G4_4_3": ("G4_4_2",), "G4_5_1": ("G4_town", "G4_5_2"), "G4_5_2": ("G4_5_1",), "G4_7": ("G4_town",), "G4_8a": ("G4_town",),
    "G4_8b": ("G4_town", "G4_10"), "G4_10": ("G4_8b",), "G4_11_1a": ("G4_town",), "G4_11_1b": ("G4_town", "G4_11_2"), "G4_11_2": ("G4_11_1b",),
}
CLOSED_UNTIL = {
    ("G4_town", "G4_4_1"): "G4AscendancyIslandRevealed", ("G4_4_2", "G4_4_3"): "HallsOfDeadContinueForward",
    ("G4_town", "G4_8b"): "Act4WeaponPiecesObtained3", ("G4_town", "G4_11_1b"): "ExcavationHoodedMentorWeaponForged",
}
# The islands' monsters are level 46 and 47, those of Arastas and beyond 52 and 53.
ROUTE = [
    ("G4_1_1", 41),
    ("G4_1_2", 44),
    ("G4_7", 45),
    ("G4_5_1", 46),
    ("G4_4_1", 47),
    ("G4_8b", 48),
    ("G4_10", 49),
    ("G4_11_1b", 50),
]
# How runners find the way where it is not along the wall (quests.tell). None of it was measured on this server's layouts yet.
# note: note.com, poe2_tyayura. cc: conquestcapped.com's speedrun guide. act_helper: zhmiao's poe_act_helper.
TELLS = {
    "G4_1_1": STRAIGHT_ON,      # note: "the direction the pier points, continuing in it leads to the exit"
    "G4_2_1": STRAIGHT_ON, "G4_2_2": STRAIGHT_ON, "G4_4_1": STRAIGHT_ON, "G4_4_2": STRAIGHT_ON,      # note: "linear paths"
    "G4_8b": STRAIGHT_ON,       # note: "in the direction the entrances face"
    "G4_10": STRAIGHT_ON,       # cc: "one long dig site"
    "G4_11_2": STRAIGHT_ON,     # note: "a linear path after the first checkpoint"
}
NAMES = {
    "G4_town": "Kingsmarch", "G4_1_1": "Isle of Kin", "G4_1_2": "Volcanic Warrens", "G4_2_1": "Kedge Bay", "G4_2_2": "Journey's End",
    "G4_3_1": "Whakapanu Island", "G4_3_2": "Singing Caverns", "G4_4_1": "Eye of Hinekora", "G4_4_2": "Halls of the Dead",
    "G4_4_3": "Trial of the Ancestors", "G4_5_1": "Abandoned Prison", "G4_5_2": "Solitary Confinement", "G4_7": "Shrike Island",
    "G4_8a": "Arastas", "G4_8b": "Arastas", "G4_9_": "Isle of Decay", "G4_10": "The Excavation", "G4_11_1a": "Ngakanu", "G4_11_1b": "Ngakanu",
    "G4_11_2": "Heart of the Tribe", "G4_13": "Plunder's Point", "G4_14": "Brinerot Cove",
}
