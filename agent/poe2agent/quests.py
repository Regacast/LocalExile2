"""Act 1's quests as steps: where each is done, at which level, and what it gives. The server's quest flags say how far it is."""
import heapq
from typing import NamedTuple


class Step(NamedTuple):
    id: str
    area: str
    kind: str           # a landmark's kind in the feed
    targets: tuple      # the ends of the landmark types it is done at
    level: int          # the character's, to start it
    done: tuple         # any one of these groups of flags means it is done
    words: str
    needs: tuple = ()   # flags without which it cannot be done yet
    main: bool = False  # the way through the act is closed until it is done; the main steps come one after the other
    bonus: str = ""     # what stays with the character


POINTS = "2 passive points and 2 weapon set points for good"
RUNES = tuple(f"TreeOfSoulsRedValeRunesPickedUp{k}" for k in (1, 2, 3))
FREED = ("TreeOfSoulsMentorReleased",)

# In the order they are taken when several can be done.
STEPS = [
    Step("runes", "G1_5", "use", ("/QuestChestBase",), 4, (RUNES, ("TreeOfSoulsRedValeRunesForged",), FREED),
         "take the runes from the three obelisks of the Red Vale", main=True),
    # The server gives the runes without him, but the quest is his too.
    Step("rust_king", "G1_5", "boss", ("/TheRustKingBoss", "/TheRustKingBossCampaignSTANDALONE"), 5, (("TreeOfSoulsRedValeBossSlain",),),
         "kill the Rust King in the Red Vale", needs=("TreeOfSoulsRedValeObeliskSeenThree",), bonus="experience only"),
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
    Step("king", "G1_12", "boss", ("/VoodooKingBoss2", "/VoodooKingBoss3"), 12, (("CanopyQuestBossDefeated",),),
         "kill the King in the Mists in Freythorn", needs=("BitterGuyDestroyed",), bonus="a charm from Finn"),
    Step("king_reward", "G1_town", "npc", ("/Finn", "/FinnHoodedMentorInjured"), 1, (("OminousAltarsQuestRewardTaken",),),
         "take Finn's reward for the King in the Mists", needs=("CanopyQuestBossDefeated",), bonus="a charm"),
    Step("executioner", "G1_13_2", "boss", ("/GuillotineExecutioner",), 12, (("ExecutionerSlain",),),
         "kill the Executioner in Ogham Village", needs=("BitterGuyDestroyed",), bonus="a level 5 uncut skill gem from Leitis"),
    Step("leitis", "G1_13_2", "npc", ("/ExecutionerFemaleNPC",), 1,
         (("ExecutionerFemaleNPCIntroduction",), ("ExecutionerFemaleNPCReturnToClearfell",), ("TheExecutionerRewardTaken",)),
         "talk to Leitis in Ogham Village", needs=("ExecutionerSlain",)),
    Step("leitis_reward", "G1_town", "npc", ("/ExecutionerFemaleNPCTown",), 1, (("TheExecutionerRewardTaken",),),
         "take Leitis's reward", needs=("ExecutionerFemaleNPCIntroduction",), bonus="a level 5 uncut skill gem"),
    Step("geonor", "G1_15", "boss", ("/BaronBossHumanForm", "/BaronBossCorruptedWolfForm"), 14, (("IronCountKilled",),),
         "kill Count Geonor in Ogham Manor, the end of Act 1", needs=("BitterGuyDestroyed",)),
]
BY_ID = {s.id: s for s in STEPS}

NEXT_TO = {
    "G1_town": ("G1_2",), "G1_2": ("G1_town", "G1_3", "G1_4"), "G1_3": ("G1_2",), "G1_4": ("G1_2", "G1_5", "G1_6"), "G1_5": ("G1_4",),
    "G1_6": ("G1_4", "G1_7"), "G1_7": ("G1_6", "G1_8", "G1_9", "G1_11"), "G1_8": ("G1_7",), "G1_9": ("G1_7",),
    "G1_11": ("G1_7", "G1_12", "G1_13_1"), "G1_12": ("G1_11",), "G1_13_1": ("G1_11", "G1_13_2"), "G1_13_2": ("G1_13_1", "G1_14"),
    "G1_14": ("G1_13_2", "G1_15"), "G1_15": ("G1_14",),
}
CLOSED_UNTIL = {("G1_6", "G1_7"): "GrimTangleRootsUnblocked", ("G1_7", "G1_11"): "BitterGuyDestroyed"}
AREA_COST = 400     # cells: about what crossing one more area takes


def finished(step, flags):
    return any(all(f in flags for f in group) for group in step.done)


def open_steps(flags, side=True):
    """The steps whose turn it is: the first main one not done, and every other one that can be done."""
    found, main = [], False
    for step in STEPS:
        if finished(step, flags) or not all(f in flags for f in step.needs):
            continue
        if step.main:
            if main:
                continue
            main = True
        elif not side:
            continue
        found.append(step)
    return found


def needed_level(step, memory):
    """The level to start it at: its own, or one more than it died at again and again."""
    deaths, at = memory.get("quest_deaths", {}).get(step.id, (0, 0))
    return max(step.level, at + deaths // 3) if deaths >= 3 else step.level


def _passable(a, b, flags):
    flag = CLOSED_UNTIL.get((a, b)) or CLOSED_UNTIL.get((b, a))
    return flag is None or flag in flags


def hops_to(target, flags, without=None):
    """How many areas each area is away from the target, on foot, through the ways that are open but not through one area."""
    hops, queue = {target: 0}, [(0, target)]
    while queue:
        far, here = heapq.heappop(queue)
        for there in NEXT_TO.get(here, ()):
            if there not in hops and there != without and _passable(here, there, flags):
                hops[there] = far + 1
                heapq.heappush(queue, (far + 1, there))
    return hops


def way_to(state, target):
    """The next move to another area: ("exit" or "waypoint", the area it leads to), or None without a way."""
    flags, here = set(state["quest_flags"]), state["area"]["id"]
    hops, ways = hops_to(target, flags, here), []       # never a way that leads back through here
    for exit_ in state["exits"]:
        there = exit_["destination"]
        if there in hops and _passable(here, there, flags):
            ways.append((exit_["distance"] + AREA_COST * hops[there], "exit", there))
    waypoint = next((l for l in state["landmarks"] if l["kind"] == "waypoint"), None)
    if waypoint:
        ways += [(waypoint["distance"] + AREA_COST * hops[a], "waypoint", a) for a in state["waypoints"] if a in hops and a != here]
    return min(ways)[1:] if ways else None


def places(step, state):
    """The landmarks the step is done at that are ready now, nearest first."""
    return [l for l in state["landmarks"] if l["kind"] == step.kind and l["ready"] and l["type"].endswith(step.targets)]


def goals(state, explored_out, memory, route, side=True, waiting=()):
    """The goals while there are quests: those it is strong enough for, else where to get stronger. id -> the facts."""
    flags, level, here = set(state["quest_flags"]), state["player"]["level"], state["area"]
    steps = [s for s in open_steps(flags, side) if s.id not in waiting and (s.area == here["id"] or way_to(state, s.area))]

    def facts(step):
        deaths = memory.get("quest_deaths", {}).get(step.id, (0, 0))[0]
        return (step.words + (". Needed to go on" if step.main else "") + (f". It gives {step.bonus}" if step.bonus else "")
                + (f". You died at it {deaths} times" if deaths else ""))
    ready = [s for s in steps if needed_level(s, memory) <= level]
    if ready:       # what can be done here comes before the way elsewhere
        return {f"quest:{s.id}": facts(s) for s in [s for s in ready if s.area == here["id"]] or ready}
    found = {}
    # Too weak for every one of them: the furthest area of the route that suits it.
    deaths, died_at = memory.get("deaths_by_area", {}), memory.get("died_at", {})
    suits = [a for a, needs in route or () if max(needs, died_at.get(a, 0) + 1 if deaths.get(a, 0) >= 3 else 0) <= level
             and (a == here["id"] or way_to(state, a))]
    order = [a for a, _ in route or ()]
    if suits and suits[-1] != here["id"] and not (explored_out and here["id"] in order and order.index(here["id"]) > order.index(suits[-1])):
        found[f"area:{suits[-1]}"] = f"go to {suits[-1]}, the best place to gain levels for the next quest"
    if not here["town"] and not explored_out:
        found["explore"] = (f"stay in {here['id']} and fight for experience, {memory.get('kills_here', 0)} killed this visit, "
                            f"you died here {deaths.get(here['id'], 0)} times")
    # Nothing left to fight here and nowhere better: the quest it lacks least for.
    if not found and steps:
        step = min(steps, key=lambda s: needed_level(s, memory))
        found[f"quest:{step.id}"] = facts(step)
    return found
