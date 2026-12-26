"""Act 5, Oriath: through the city to Lumerius, and past him to Act 6."""
from ..nav import STRAIGHT_ON
from . import POINTS, Step

TOWN, OPEN = "G5_town", ("Act4BossDefeated",)
CEDRUS = "/CedrusTown", "/CedrusTownAfterFirstConvo", "/CedrusTownIntro"
VERONICA_BOOK = ("CyclopsBossSkillBookHeld",), ("Act5GladiatorArenaRewardTaken",), ("CyclopsBoss-InterludePart1SkillBookUsed",)
GATE_OPEN = ("Act5SeaGateOpened",)

# "gate" places are scenes of the story the server plays when one comes near (Poe2Act5Quests.Scenes); so are the NPCs it does not serve.
# The talks that open no way and give nothing have no step. Nor have the Dominus library's book and busts: what drops them is not known.
STEPS = [
    Step("a5_odyg", "G5_1", "boss", ("/HarbourGuardBoss",), 51, (("TwilightOrderBossBruteKilled",),),
         "kill Odyg at the harbour of Oriath, who bars the way to the Hideaway", main=True),
    Step("a5_ratking", "G5_3_1", "boss", ("/RatKing",), 52, (("CisternRatKingDefeated",),),
         "kill the Rat King in the Cisterns", main=True),
    Step("a5_thrax", "G5_6", "boss", ("/CyclopsBoss_",), 53, (("CyclopsBossDropHeld",), *VERONICA_BOOK, ("CyclopsBossDropGiven",)),
         "kill Thrax in the Grand Arena and take Veronica from him", bonus=POINTS),
    Step("a5_veronica", "G5_town", "npc", CEDRUS, 1, (*VERONICA_BOOK, ("CyclopsBossDropGiven",)),
         "bring Veronica back to Cedrus", needs=("CyclopsBossDropHeld",), bonus=POINTS),
    Step("a5_veronica_book", "G5_town", "npc", CEDRUS, 1, VERONICA_BOOK,
         "take Cedrus' book for it", needs=("CyclopsBossDropGiven",), bonus=POINTS),
    Step("a5_innocence", "G5_7", "npc", ("/InnocenceTemple",), 1, (("InnocenceEstatesDialogueSeen",),),
         "speak to Innocence in the Eternal Pantheon", main=True),
    Step("a5_door", "G5_10", "gate", ("/ElwynianDoorSequenceSeen",), 1, (("ElwynianDoorSequenceSeen",),),
         "meet Elwynian at the gate to the High Templar's estate, who opens it", main=True),
    Step("a5_armando", "G5_4", "boss", ("/DwarvenPipeBoss",), 56, (("DwarvenPipeBossSkillBookHeld",), ("DwarvenPipeBoss-InterludePart2SkillBookUsed",)),
         "kill Armando in the Den of Pleasure and take his book", bonus=POINTS),
    Step("a5_siro", "G5_11", "boss", ("/GemlingBoss",), 56, (("DominusEstateGemlingDefeated",),),
         "kill Siro in the estate of the High Templar", main=True),
    Step("a5_paulius", "G5_13", "boss", ("/EssiePaulius_Paulius",), 57, (("CradleOfTheNineBossDefeated",),),
         "kill Paulius in the Cradle of the Nine", main=True),
    Step("a5_nero", "G5_14", "boss", ("/TwilightOrderHighPriestBoss",), 57, (("ProcessionBossDefeated",),),
         "kill Nero in the Procession Hall", main=True),
    # A server that cannot make the Terraces leads past them to the Square, where the gate's flag is had (Poe2HeadlessWays.Past).
    Step("a5_magnus", "G5_15", "boss", ("/TwilightOrderTenderizer",), 58, (GATE_OPEN, ("NobleTerracesBossDefeated",)),
         "kill Magnus on the Noble Terraces", main=True),
    Step("a5_seagate", "G5_15", "gate", ("/Act5SeaGateOpened",), 1, (GATE_OPEN,),
         "open the Sea Gate with the lever behind him", main=True),
    Step("a5_lumerius", "G5_16", "boss", ("/LumeriusBoss",), 59, (("Act5BossDefeated",),),
         "kill Lumerius in the Square of the Saviour: the end of Act 5", main=True),
]

# The Den of Pleasure is told of by a book in the Fallen Estates, so its way in is taken to be there; it has no list of its own,
# so that the server's word on where it lies goes first (quests.graph).
NEXT_TO = {
    "G5_1": ("G5_town",), "G5_town": ("G5_1", "G5_2"), "G5_2": ("G5_town", "G5_3_1"), "G5_3_1": ("G5_2", "G5_5"),
    "G5_5": ("G5_3_1", "G5_6", "G5_7"), "G5_6": ("G5_5",), "G5_7": ("G5_5", "G5_8_1"), "G5_8_1": ("G5_7", "G5_9"), "G5_9": ("G5_8_1", "G5_10"),
    "G5_10": ("G5_9", "G5_11", "G5_4"), "G5_11": ("G5_10", "G5_12"), "G5_12": ("G5_11", "G5_13"), "G5_13": ("G5_12", "G5_14"),
    "G5_14": ("G5_13", "G5_15"), "G5_15": ("G5_14", "G5_16"), "G5_16": ("G5_15",),
}
# The flags the areas ask for (WorldAreas RequiredFlags). This server lets one in without them and sets them then, so the player keeps to them.
CLOSED_UNTIL = {
    ("G5_1", "G5_town"): "TwilightOrderBossBruteKilled", ("G5_3_1", "G5_5"): "CisternRatKingDefeated", ("G5_7", "G5_8_1"): "InnocenceEstatesDialogueSeen",
    ("G5_10", "G5_11"): "ElwynianDoorSequenceSeen", ("G5_11", "G5_12"): "DominusEstateGemlingDefeated", ("G5_13", "G5_14"): "CradleOfTheNineBossDefeated",
    ("G5_14", "G5_15"): "ProcessionBossDefeated", ("G5_15", "G5_16"): "Act5SeaGateOpened",
}
# The monsters are level 54 at the harbour and 60 on the Terraces.
ROUTE = [
    ("G5_1", 50),
    ("G5_2", 51),
    ("G5_5", 53),
    ("G5_8_1", 54),
    ("G5_10", 55),
    ("G5_12", 56),
    ("G5_14", 57),
    ("G5_16", 58),
]
# How runners find the way where it is not along the wall (quests.tell). None of it was measured on this server's layouts yet.
# note: note.com, poe2_tyayura. cc: conquestcapped.com's speedrun guide. act_helper: zhmiao's poe_act_helper.
TELLS = {
    "G5_13": STRAIGHT_ON, "G5_14": STRAIGHT_ON,     # cc: "two short boss zones"
    "G5_16": STRAIGHT_ON,       # act_helper: "reach the end"
}
NAMES = {
    "G5_1": "harbour of Oriath", "G5_town": "The Hideaway", "G5_2": "Slums of Theopolis", "G5_3_1": "The Cisterns", "G5_4": "Den of Pleasure",
    "G5_5": "Plaza of Patrons", "G5_6": "The Grand Arena", "G5_7": "The Eternal Pantheon", "G5_8_1": "The Hallowed Tombs", "G5_8_2": "The Blighted Crypt",
    "G5_9": "Gardens of Cecilia", "G5_10": "The Fallen Estates", "G5_11": "Estate of the High Templar", "G5_12": "The Undercroft",
    "G5_13": "The Cradle of the Nine", "G5_14": "The Procession Hall", "G5_15": "The Noble Terraces", "G5_16": "Square of the Saviour",
}
