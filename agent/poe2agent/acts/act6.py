"""Act 6: three dreams, Oriana, the Beast. The last book waits in the Ziggurat Refuge."""
from ..nav import STRAIGHT_ON
from . import POINTS, Step

TOWN, OPEN = "G6_town", ("Act5BossDefeated",)
ALL_FREE = ("A6NightmareNPCsRescued",)
DORYANI_AFTER = "/DoryaniEndgameTown", "/DoryaniEndgameTownPostDivinity_", "/DoryaniEndgameAfterFirstMap", "/DoryaniEndgameNextToCorruptedNexus"


def dream(area, name, title, boss, killed, rescued, last=False):
    """One of the three: its boss, then the cocoon it guards. The last of the list leaves all three free (quests.flags_before)."""
    free = ((rescued,), ALL_FREE) if last else (ALL_FREE, (rescued,))
    return [
        Step(f"a6_{name}", area, "boss", (boss,), 60, (*free, (killed,)), f"kill the nightmare in {title}", main=True, beside=True),
        Step(f"a6_{name}_free", area, "gate", ("/" + rescued,), 1, free, f"free {name.title()} from the cocoon", needs=(killed,), main=True, beside=True),
    ]


# "gate" places as in act5: scenes the server plays when one comes near (Poe2Act6Quests.Scenes).
STEPS = [
    *dream("G6_2", "asala", "Asala's Dream", "/AsalaDreamBoss", "AsalasNightmareBossKilled", "AsalasNightmareRescued"),
    *dream("G6_3", "doryani", "Doryani's Dream", "/DreamDoryani", "DoryaniNightmareBossKilled", "DoryaniRedRealmRescued"),
    *dream("G6_4", "tavakai", "Tavakai's Dream", "/TavakaiDreamBoss", "TavakaiNightmareBossKilled", "TavakaiNightmareRescued", last=True),
    Step("a6_growth", "G6_1", "npc", ("/HoodedMentorPathOfExileSummon",), 1, (("Act6OrianasDreamGrowthDestroyed",),),
         "tell the Hooded One in the Corrupted Expanse that all three are free: the way to Oriana's Dream opens", needs=ALL_FREE, main=True),
    Step("a6_oriana", "G6_5", "boss", ("/CountessDreamBoss",), 62, (("Act6OrianaBossDefeated",),),
         "kill Oriana in her dream", main=True),
    # Her book is a step of its own: she may have died before it could be picked up.
    Step("a6_oriana_book", "G6_5", "boss", ("/CountessDreamBoss",), 62, (("OrianaSkillBookHeld",), ("Oriana-InterludePart3SkillBookUsed",)),
         "take the book Oriana drops", needs=("Act6OrianaBossDefeated",), bonus=POINTS),
    Step("a6_beast", "G6_6_2", "boss", ("/TheBeastPhase1", "/TheBeastPhase2_"), 64, (("Beast_Killed",),),
         "kill the Beast in both its forms in the Nexus of Nightmare: the end of the campaign", main=True),
    Step("a6_refuge", "G6_6_2", "npc", ("/DoryaniEndgameTransition",), 1, (("DoryaniGoToZigguratEndgameSeen",),),
         "speak to Doryani by the Beast: he opens the Ziggurat Refuge", needs=("Beast_Killed",), main=True),
    Step("a6_book", "G_Endgame_Town", "npc", DORYANI_AFTER, 1, (("BeastKilledSkillBookHeld",), ("BeastKilled-InterludeFinalSkillBookUsed",)),
         "take Doryani's book in the Ziggurat Refuge", needs=("DoryaniGoToZigguratEndgameSeen",), bonus=POINTS),
]

NEXT_TO = {
    "G6_town": ("G6_1",), "G6_1": ("G6_town", "G6_2", "G6_3", "G6_4", "G6_5"), "G6_2": ("G6_1",), "G6_3": ("G6_1",), "G6_4": ("G6_1",),
    "G6_5": ("G6_1", "G6_6_1"), "G6_6_1": ("G6_5", "G6_6_2"), "G6_6_2": ("G6_6_1", "G_Endgame_Town"), "G_Endgame_Town": ("G6_6_2",),
}
CLOSED_UNTIL = {
    ("G6_1", "G6_5"): "Act6OrianasDreamGrowthDestroyed", ("G6_5", "G6_6_1"): "Act6OrianaBossDefeated",
    ("G6_6_2", "G_Endgame_Town"): "DoryaniGoToZigguratEndgameSeen",
}
# The monsters are level 61 in the dreams and 64 by the Beast, for whom the guides want one to be 64 to 66.
ROUTE = [
    ("G6_1", 58),
    ("G6_2", 59),
    ("G6_5", 61),
    ("G6_6_1", 62),
]
# How runners find the way where it is not along the wall (quests.tell). None of it was measured on this server's layouts yet.
# note: note.com, poe2_tyayura. cc: conquestcapped.com's speedrun guide. act_helper: zhmiao's poe_act_helper.
TELLS = {
    "G6_6_1": STRAIGHT_ON, "G6_6_2": STRAIGHT_ON,       # cc: "essence crystals line the way to the Beast"; act_helper: "reach the end"
}
NAMES = {
    "G6_1": "The Corrupted Expanse", "G6_2": "Asala's Dream", "G6_3": "Doryani's Dream", "G6_4": "Tavakai's Dream", "G6_5": "Oriana's Dream",
    "G6_6_1": "Domain of the Beast", "G6_6_2": "Nexus of Nightmare", "G6_town": "the camp by the Corrupted Expanse", "G_Endgame_Town": "The Ziggurat Refuge",
}
