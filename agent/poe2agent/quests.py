"""The campaign's quests as steps: where each is done, at which level, and what it gives. The server's quest flags say how far it is."""
import heapq

from .acts import act1, act2, act3, act4, act5, act6

ACTS = act1, act2, act3, act4, act5, act6
STEPS = [step for act in ACTS for step in act.STEPS]
BY_ID = {s.id: s for s in STEPS}
NEXT_TO = {area: to for act in ACTS for area, to in act.NEXT_TO.items()}
CLOSED_UNTIL = {way: flag for act in ACTS for way, flag in act.CLOSED_UNTIL.items()}
NAMES = {area: name for act in ACTS for area, name in act.NAMES.items()}
ROUTE = [row for act in ACTS for row in act.ROUTE]
AREA_COST = 400     # cells: about what crossing one more area takes


def finished(step, flags):
    return any(all(f in flags for f in group) for group in step.done)


def act_of(area):
    """The act an area belongs to, by its number, as in G2_4_1."""
    return next((act for act in ACTS if act.TOWN.split("_")[0] == (area or "").split("_")[0]), act1)


def opened(flags):
    """The acts that can be played."""
    return [act for act in ACTS if all(f in flags for f in act.OPEN)]


def open_steps(flags, side=True):
    """The steps whose turn it is: the first main one not done with those beside it, and every other one that can be done."""
    found, main = [], False
    for step in (step for act in opened(flags) for step in act.STEPS):
        if finished(step, flags) or not all(f in flags for f in step.needs):
            continue
        if step.main:
            if main and not step.beside:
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
