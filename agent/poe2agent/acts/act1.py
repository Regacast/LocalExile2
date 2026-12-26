"""Act 1, Ogham."""
from ..nav import NEAREST, STRAIGHT_ON
from . import POINTS, Step, past

TOWN, OPEN = "G1_town", ()
RUNES = tuple(f"TreeOfSoulsRedValeRunesPickedUp{k}" for k in (1, 2, 3))
FREED = ("TreeOfSoulsMentorReleased",)

# In the order they are taken when several can be done.
STEPS = [
    Step("runes", "G1_5", "use", ("/QuestChestBase",), 4, (RUNES, ("TreeOfSoulsRedValeRunesForged",), FREED),
         "take the runes from the three obelisks of the Red Vale", main=True),
    # No step for the Rust King: this server does not place him (Agents/docs/poe2-act1-bosses.md), and gives the runes without him.
    Step("spikes", "G1_town", "npc", ("/Renly", "/RenlyIntro"), 4, (("TreeOfSoulsRunesTakenFromRenly",), FREED),
         "have Renly forge the runes into spikes", main=True),
    Step("stakes", "G1_4", "use", ("/TreeOfSoulsNailStake1", "/TreeOfSoulsNailStake2", "/TreeOfSoulsNailStake3"), 4, (FREED,),
         "free the Hooded One at the Tree of Souls", main=True),
    Step("una", "G1_town", "npc", ("/UnaHoodedOneInjured",), 4, (("UnaHoodedOneInjuredGoToGrimTangle",),),
         "ask Una for help with the Grim Tangle's roots", main=True),
    Step("devourer", "G1_3", "boss", ("/MudBurrowerHeadBoss",), 5, (("MudBurrowerQuestDefeatedMudBurrower",),),
         "kill the Devourer in the Mud Burrow", bonus="100 gold and a support gem from Renly"),
    Step("devourer_reward", "G1_town", "npc", ("/Renly", "/RenlyIntro"), 1, (("MudBurrowerQuestRewardTaken",),),
         "take Renly's reward for the Devourer", needs=("MudBurrowerQuestDefeatedMudBurrower",), bonus="100 gold and a support gem"),
    Step("beira", "G1_2", "boss", ("/UrchinHagBoss",), 4, (("CroneDropHeld",), ("CroneDropUsed",)),
         "kill Beira in Clearfell", bonus="10 % cold resistance for good"),
    Step("summon", "G1_6", "use", ("/1_6/Objects/SummonAlly",), 5, (("UnaGrimTangleSummonAllySummoned",),),
         "call Una to the Grim Tangle's roots", main=True),
    Step("roots", "G1_6", "npc", ("/UnaGrimTangleSummon",), 5, (("GrimTangleRootsUnblocked",),),
         "let Una sing the roots open", main=True),
    Step("asinia", "G1_9", "boss", ("/WifeMonster",), 7, (("GraveyardKey1Held",), ("GraveyardKeysUsed",)),
         "kill Asinia in the Tomb of the Consort for her key", main=True),
    Step("draven", "G1_8", "boss", ("/HusbandMonster",), 7, (("GraveyardKey2Held",), ("GraveyardKeysUsed",)),
         "kill Draven in the Mausoleum of the Praetor for his key", main=True),
    Step("gate", "G1_7", "gate", ("/GraveyardArenaDoorBlocker",), 7, (("GraveyardKeysUsed",),),
         "open the Cemetery's memorial gate", main=True),
    Step("lachlann", "G1_7", "boss", ("/BitterGuyBoss",), 8, (("BitterGuyDestroyed",),),
         "kill Lachlann in the Cemetery", main=True),
    # Again, if it was left there: the way on is open without it.
    Step("ring_left", "G1_7", "boss", ("/BitterGuyBoss",), 8, (("RingOfTheCountHeld",), ("RingOfTheCountUsed",), ("UnaFindTheSeedSeen",)),
         "get the Count's ring from Lachlann", needs=("BitterGuyDestroyed",)),
    Step("ring", "G1_town", "npc", ("/UnaHoodedOneInjured", "/HoodedMentorInjured"), 1, (("UnaFindTheSeedSeen",),),
         "wake the Hooded One with the Count's ring", needs=("RingOfTheCountHeld",)),
    Step("ring_talk", "G1_town", "npc", ("/UnaHoodedOneInjured", "/HoodedMentorInjured"), 1, (("UnaFindTheSeedSeen",),),
         "hear the Hooded One out", needs=("RingOfTheCountUsed",)),
    Step("crowbell", "G1_11", "boss", ("/CrowBellBoss_", "/CrowBellBoss"), 10, (("CrowbellSkillBookHeld",), ("CrowbellSkillBookUsed",)),
         "kill the Crowbell in the Hunting Grounds", needs=("BitterGuyDestroyed",), bonus=POINTS),
    Step("lute", "G1_13_1", "chest", ("/Lutebox",), 10, (("UnaLuteQuestHaveLute",), ("UnaLuteQuestDeliveredLute",)),
         "find Una's lute in the Ogham Farmlands", needs=("BitterGuyDestroyed",), bonus=POINTS),
    Step("lute_back", "G1_town", "npc", ("/Una", "/UnaHoodedOneInjured", "/UnaAfterHealHoodedMentor", "/UnaAfterIronCount"), 1,
         (("UnaSkillBookHeld",), ("UnaSkillBookUsed",)), "bring Una her lute", needs=("UnaLuteQuestHaveLute",), bonus=POINTS),
    Step("lute_book", "G1_town", "npc", ("/Una", "/UnaHoodedOneInjured", "/UnaAfterHealHoodedMentor", "/UnaAfterIronCount"), 1,
         (("UnaSkillBookHeld",), ("UnaSkillBookUsed",)), "take Una's book for the lute", needs=("UnaLuteQuestDeliveredLute",), bonus=POINTS),
    Step("king", "G1_12", "boss", ("/VoodooKingBoss2", "/VoodooKingBoss3"), 12,
         (("SpiritDraught1Held", "CanopyQuestBossDefeated"), ("SpiritDraught1Used", "CanopyQuestBossDefeated")),
         "kill the King in the Mists in Freythorn", needs=("BitterGuyDestroyed",), bonus="30 spirit for good, and a charm from Finn"),
    Step("king_reward", "G1_town", "npc", ("/Finn", "/FinnHoodedMentorInjured"), 1, (("OminousAltarsQuestRewardTaken",),),
         "take Finn's reward for the King in the Mists", needs=("CanopyQuestBossDefeated",), bonus="a charm"),
    Step("executioner", "G1_13_2", "boss", ("/GuillotineExecutioner",), 12, (("ExecutionerSlain",),),
         "kill the Executioner in Ogham Village", needs=("BitterGuyDestroyed",), bonus="a level 5 uncut skill gem from Leitis"),
    Step("leitis", "G1_13_2", "npc", ("/ExecutionerFemaleNPC",), 1,
         (("ExecutionerFemaleNPCIntroduction",), ("ExecutionerFemaleNPCReturnToClearfell",), ("TheExecutionerRewardTaken",)),
         "talk to Leitis in Ogham Village", needs=("ExecutionerSlain",)),
    Step("leitis_reward", "G1_town", "npc", ("/ExecutionerFemaleNPCTown",), 1, (("TheExecutionerRewardTaken",),),
         "take Leitis's reward", needs=("ExecutionerFemaleNPCIntroduction",), bonus="a level 5 uncut skill gem"),
    Step("candlemass", "G1_15", "boss", ("/ManorGargoyleBoss",), 14, (("ManorGargoyleHeld",), ("ManorGargoyleUsed",)),
         "kill Candlemass in Ogham Manor", needs=("BitterGuyDestroyed",), bonus="20 life for good"),
    Step("geonor", "G1_15", "boss", ("/BaronBossHumanForm", "/BaronBossCorruptedWolfForm"), 14, (("IronCountKilled",),),
         "kill Count Geonor in Ogham Manor, the end of Act 1", needs=("BitterGuyDestroyed",), main=True),
    # Not a main step: the World panel goes there too, once the Count is dead.
    Step("east", "G1_town", "npc", ("/HoodedMentorAfterIronCount", "/HoodedMentor"), 1, (("TravelledToPlainsOfVastiri",), ("Visited-G2_1",)),
         "travel east with the Hooded One", needs=("IronCountKilled",)),
]
STEPS = past(STEPS, "geonor", "IronCountKilled")

NEXT_TO = {
    "G1_town": ("G1_2", "G2_1"), "G1_2": ("G1_town", "G1_3", "G1_4"), "G1_3": ("G1_2",), "G1_4": ("G1_2", "G1_5", "G1_6"), "G1_5": ("G1_4",),
    "G1_6": ("G1_4", "G1_7"), "G1_7": ("G1_6", "G1_8", "G1_9", "G1_11"), "G1_8": ("G1_7",), "G1_9": ("G1_7",),
    "G1_11": ("G1_7", "G1_12", "G1_13_1"), "G1_12": ("G1_11",), "G1_13_1": ("G1_11", "G1_13_2"), "G1_13_2": ("G1_13_1", "G1_14"),
    "G1_14": ("G1_13_2", "G1_15"), "G1_15": ("G1_14",),
}
CLOSED_UNTIL = {("G1_6", "G1_7"): "GrimTangleRootsUnblocked", ("G1_7", "G1_11"): "BitterGuyDestroyed", ("G1_town", "G2_1"): "IronCountKilled"}
ROUTE = [
    ("G1_2", 1),
    ("G1_4", 2),
    ("G1_6", 4),
    ("G1_7", 5),
    ("G1_11", 7),
    ("G1_13_1", 9),
    ("G1_13_2", 10),
    ("G1_14", 11),
    ("G1_15", 13),
]
# How runners find the way (quests.tell). What has no line here is looked for along the wall, as they do where they know nothing better:
# "pick one wall and follow it" (conquestcapped.com, PoE 2 Campaign Speedrun Guide), "hug the walls for the rest" (note.com, poe2_tyayura).
TELLS = {
    ("G1_4", "G1_6"): NEAREST,      # orange mushrooms lead there (note.com): the feed has none. The nearest unseen place first did best of all
    "G1_6": STRAIGHT_ON,            # "straight or spiral: keep pushing forward along open paths" (note.com)
    ("G1_7", "G1_11"): STRAIGHT_ON,
}
# The way on leads through the memorial gate and Lachlann's arena behind it.
THROUGH = {("G1_7", "G1_11"): "/GraveyardArenaDoorBlocker"}
# "Candlemass is on the first floor, Count Geonor on the top floor" (conquestcapped.com, PoE 2 Campaign Speedrun Guide).
TOP_FLOOR = {("G1_15", "geonor")}
NAMES = {
    "G1_town": "Clearfell Encampment", "G1_1": "The Riverbank", "G1_2": "Clearfell", "G1_3": "Mud Burrow", "G1_4": "The Grelwood",
    "G1_5": "The Red Vale", "G1_6": "The Grim Tangle", "G1_7": "Cemetery of the Eternals", "G1_8": "Mausoleum of the Praetor",
    "G1_9": "Tomb of the Consort", "G1_11": "Hunting Grounds", "G1_12": "Freythorn", "G1_13_1": "Ogham Farmlands",
    "G1_13_2": "Ogham Village", "G1_14": "The Manor Ramparts", "G1_15": "Ogham Manor",
}
