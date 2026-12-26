"""The campaign's quests as steps: where each is done, at which level, and what it gives. The server's quest flags say how far it is."""
import heapq

from .acts import act1, act2, act3, act4, act5, act6
from .nav import ALONG_THE_WALL

ACTS = act1, act2, act3, act4, act5, act6
STEPS = [step for act in ACTS for step in act.STEPS]
BY_ID = {s.id: s for s in STEPS}
NEXT_TO = {area: to for act in ACTS for area, to in act.NEXT_TO.items()}
CLOSED_UNTIL = {way: flag for act in ACTS for way, flag in act.CLOSED_UNTIL.items()}
NAMES = {area: name for act in ACTS for area, name in act.NAMES.items()}
TELLS = {way: tell for act in ACTS for way, tell in act.TELLS.items()}
ROUTE = [row for act in ACTS for row in act.ROUTE]
AREA_COST = 400     # cells: about what crossing one more area takes
LOOK_COST = 600     # to find an exit not seen yet (fair play)
PORTAL_COST = 500   # the cast and the way through the town, dearer than a waypoint near by
ACT_WAYS = (("G1_town", "G2_1"), ("G2_town", "G3_1"), ("G3_town", "G4_town"), ("G4_town", "G5_1"), ("G5_16", "G6_town"))

# Each gives 2 passive points and 2 weapon set points for good (the game's QuestFlags with both rewards), act by act.
BOOKS = (
    "FinalLetterSkillBookUsed", "CrowbellSkillBookUsed", "UnaSkillBookUsed",
    "SerpentClanCasterBossDropUsed", "QuadrillaBossSkillBookUsed", "SacrificialHeartDestroyed",
    "A4BlindBeastSkillBookUsed", "A4Tattoo4Used",
    "CyclopsBoss-InterludePart1SkillBookUsed", "DwarvenPipeBoss-InterludePart2SkillBookUsed",
    "Oriana-InterludePart3SkillBookUsed", "BeastKilled-InterludeFinalSkillBookUsed",
)


def progress(state):
    """How far the campaign is: act, area, level, deaths and minutes of play over all its sessions, the books, and what a test
    start was given (None for a campaign)."""
    flags, run = set(state["quest_flags"]), state.get("run") or {}
    return {"act": max(ACTS.index(opened(flags)[-1]) + 1, _act(state["area"]["id"])), "area": state["area"]["id"], "level": state["player"]["level"],
            "deaths": run.get("deaths"), "minutes_by_act": {act: round(s / 60) for act, s in sorted((run.get("seconds_by_act") or {}).items())},
            "books": sum(b in flags for b in BOOKS), "books_in_all": len(BOOKS), "test_start": run.get("test_start")}


def flags_before(area, until=None):
    """The quest flags of a character that has done the acts before an area's, and of that act the steps listed before one. For test starts."""
    number = ACTS.index(act_of(area))
    steps = [step for act in ACTS[:number] for step in act.STEPS]
    if until is not None:
        here = [step.id for step in ACTS[number].STEPS]
        if until not in here:
            raise ValueError(f"no step {until} in the act of {area}: {', '.join(here) or 'none written yet'}")
        steps += ACTS[number].STEPS[:here.index(until)]
    flags = {f for act in ACTS[:number + 1] for f in act.OPEN}
    for step in steps:
        # What it carried then is long used up, where the step can be over that way.
        spent = [group for group in step.done if not any(f.endswith("Held") for f in group)]
        flags.update((spent or step.done)[-1], (f for f in step.needs if not f.endswith("Held")))
    return sorted(flags)


def tell(area, what):
    """How she looks for a way out or a quest step's place in an area: the guides' word for it, for the area, else along the wall."""
    return TELLS.get((area, what)) or TELLS.get(area) or ALONG_THE_WALL


def through(area, what, landmarks):
    """The place she knows of that the way to an area leads through, or None."""
    kind = next((act.THROUGH[area, what] for act in ACTS if (area, what) in getattr(act, "THROUGH", ())), None)
    return next((l for l in landmarks if kind and l["type"].endswith(kind)), None)


def top_floor(area, what):
    """Whether it is known to be on the area's last floor."""
    return any((area, what) in getattr(act, "TOP_FLOOR", ()) for act in ACTS)


def finished(step, flags):
    return any(all(f in flags for f in group) for group in step.done)


def act_of(area):
    """The act an area belongs to, by its number, as in G2_4_1, or the one whose list has it: the Ziggurat Refuge has no number."""
    return next((act for act in ACTS if act.TOWN.split("_")[0] == (area or "").split("_")[0] or area in act.NEXT_TO), act1)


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


def _act(area):
    """An area's act by its number, or 0."""
    number = (area or "").split("_")[0][1:]
    return int(number) if number.isdigit() else 0


def _passable(a, b, flags):
    """Whether the way between two areas is open: no quest closes it, and a way to another act once that act can be played."""
    flag = CLOSED_UNTIL.get((a, b)) or CLOSED_UNTIL.get((b, a))
    if flag is not None and flag not in flags:
        return False
    return act_of(a) is act_of(b) or all(f in flags for f in act_of(max(a, b, key=_act)).OPEN)


def graph(rows=()):
    """The areas next to each: as the acts' files have it, the server's own list for what they leave out, and the ways between acts.
    A way to an area the files say nothing more of is a guess, which the server's list overrules."""
    listed = {row["id"]: row["connections"] for row in rows}
    ways = [(a, b) for a, to in NEXT_TO.items() for b in to
            if b in NEXT_TO or _act(a) != _act(b) or a not in listed or b not in listed or b in listed[a] or a in listed[b]] + list(ACT_WAYS)
    ways += [(row["id"], b) for row in rows for b in row["connections"]
             if _act(row["id"]) != _act(b) or row["id"] not in NEXT_TO or b not in NEXT_TO]
    found = {}
    for a, b in ways:
        if a != b:
            found.setdefault(a, set()).add(b)
            found.setdefault(b, set()).add(a)
    return {area: tuple(sorted(to)) for area, to in found.items()}


GRAPH = graph()


def hops_to(target, flags, without=None, world=None, waypoints=(), closed=()):
    """How many areas each area is away from the target through the ways that are open, on foot and by a town's World panel,
    but not through one area or those the server could not make."""
    world, towns = world or GRAPH, [act.TOWN for act in ACTS if act.TOWN in waypoints]
    hops, queue = {target: 0}, [(0, target)]
    while queue:
        far, here = heapq.heappop(queue)
        for there in (*(a for a in world.get(here, ()) if _passable(here, a, flags)), *(towns if here in waypoints else ())):
            if there not in hops and there != without and there not in closed:
                hops[there] = far + 1
                heapq.heappush(queue, (far + 1, there))
    return hops


def travels(state):
    """The ways to travel from here besides the exits, as the feed lists them."""
    if "travel" in state:
        return state["travel"]
    waypoint = next((l for l in state["landmarks"] if l["kind"] == "waypoint"), None)
    return [{"area": a, "by": "waypoint", "at": waypoint["id"], "missing": []} for a in state["waypoints"] if a != state["area"]["id"]] if waypoint else []


def way_to(state, target):
    """The next move to another area: (how, the area it leads to), or None without a way. How is "exit", or what the feed says
    under "travel": "waypoint", "caravan", "town", "isle", "portal", "back"; or "look" for an exit it has not seen yet."""
    flags, here, shut = set(state["quest_flags"]), state["area"]["id"], state.get("shut", ())
    if target in state.get("closed", ()):
        return None
    # Never a way that leads back through here.
    hops, ways = hops_to(target, flags, here, state.get("world"), state["waypoints"], state.get("closed", ())), []
    for exit_ in state["exits"]:
        there = exit_["destination"]
        if there in hops and _passable(here, there, flags) and ("exit", there) not in shut:
            ways.append((exit_["distance"] + AREA_COST * hops[there], "exit", there))
    if state.get("fair") and not state["area"]["town"]:     # which areas lie beside this one the World map tells, not where the way is
        seen = {e["destination"] for e in state["exits"]}
        ways += [(LOOK_COST + AREA_COST * hops[there], "look", there) for there in (state.get("world") or GRAPH).get(here, ())
                 if there in hops and there not in seen and _passable(here, there, flags) and ("look", there) not in shut]
    places = {l["id"]: l.get("distance", 0) for l in state["landmarks"]}
    for travel in travels(state):
        there, by = travel["area"], travel["by"]
        if there not in hops or (by, there) in shut or by in ("town", "caravan") and not _passable(here, there, flags):
            continue
        # A pin the game does not show yet is the last thing to try.
        dearer = PORTAL_COST if by == "portal" else 5 * AREA_COST if travel["missing"] and by in ("town", "caravan") else 0
        ways.append((places.get(travel["at"], 0) + dearer + AREA_COST * hops[there], by, there))
    if ways:
        return min(ways)[1:]
    # The way on from here cannot be reached: out of the area and in again, to a new layout.
    town = act_of(here).TOWN
    return way_to(state, town) if shut and here != town and target != town else None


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
