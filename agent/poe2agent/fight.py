"""Where to be in a fight: out of what is about to strike, away from what comes for her, not at packs that sleep, and
within reach of the target. No state in here: the feed's monsters and dangers in, a way to go or None out."""
import math

SOON = 0.9              # seconds ahead it looks
SAMPLES = (0.15, 0.3, 0.45, 0.6, 0.75, 0.9)
TURNS = 0.3
WINDUP = 0.35           # a monster that has come up still needs so long to strike


def struck(danger, at, when):
    """How deep in the danger's shape a place is, 0 outside. when: the seconds from now."""
    x, y = danger["x"], danger["y"]
    if danger["shape"] == "circle":
        return max(0.0, danger["radius"] - math.hypot(at[0] - x, at[1] - y))
    dx, dy = danger["to_x"] - x, danger["to_y"] - y
    length = math.hypot(dx, dy) or 1e-6
    along, off = ((at[0] - x) * dx + (at[1] - y) * dy) / length, abs((at[0] - x) * dy - (at[1] - y) * dx) / length
    if danger["shape"] == "cone":
        far = math.hypot(at[0] - x, at[1] - y)
        return max(0.0, danger["radius"] - far) if along > 0 and math.degrees(math.atan2(off, along)) <= danger["angle"] else 0.0
    return max(0.0, danger["radius"] - off) if -danger["radius"] <= along <= length + danger["radius"] else 0.0


def strikes_at(danger, at):
    """The seconds until it strikes at a place: what flies comes later to the end of its line."""
    if not danger["speed"]:
        return danger["in"]
    x, y = danger["x"], danger["y"]
    dx, dy = danger["to_x"] - x, danger["to_y"] - y
    along = ((at[0] - x) * dx + (at[1] - y) * dy) / (math.hypot(dx, dy) or 1e-6)
    return danger["in"] + along / danger["speed"] if along >= -danger["radius"] else -1.0


def hits(dangers, where):
    """What a way through the next moments costs in blows. where: seconds from now -> the place then."""
    cost = 0.0
    for d in dangers:
        if d["shape"] == "circle" and d["in"] == 0:         # the ground burns all the time
            cost += sum(struck(d, where(t), t) > 0 for t in SAMPLES) / len(SAMPLES)
            continue
        at = where(d["in"])
        when = strikes_at(d, at)
        at = where(max(0.0, when))
        when = strikes_at(d, at)
        if 0 <= when <= SOON and struck(d, at, when):
            cost += 1
    return cost


def arrival(monster, at):
    """The seconds until a monster could have struck her at a place, were she to stay there."""
    return max(0.0, math.dist((monster["x"], monster["y"]), at) - monster["reach"]) / max(1.0, monster["speed"]) + WINDUP


def blows(monsters, dangers, at):
    """When she would be struck if she stood here: the seconds from now, the next first."""
    # One at a minion beside her may turn on her at any moment.
    coming = [arrival(m, at) + (0 if m["on_you"] else TURNS) for m in monsters if m["reach"] < 25 and (m["on_you"] or m["aggro"] and m["distance"] < m["reach"] + 4)]
    for d in dangers:
        when = strikes_at(d, at)
        if when >= 0 and struck(d, at, when):
            coming.append(when)
    return sorted(coming)


def best_way(at, state, speed, open_way, rules, target=None, last=None):
    """The direction (cells to go) that costs least, or None where standing still is as good. open_way(at, there): no wall between."""
    monsters, dangers = state["monsters"], state["dangers"]
    comers = [m for m in monsters if m["on_you"] and m["distance"] < 60]
    near = [m for m in monsters if m["distance"] < 60]
    minions = [(m["x"], m["y"]) for m in state["minions"]]

    def cost(way):
        length = math.hypot(*way)

        def where(t):
            share = min(1.0, speed * t / length) if length else 0.0
            return at[0] + way[0] * share, at[1] + way[1] * share
        end = where(9)
        total = rules["blow"] * hits(dangers, where)
        for m in near:
            # A comer walks on at her while she goes; the rest stand about where they are.
            far = math.dist(end, (m["x"], m["y"]))
            if m["on_you"]:
                far -= m["speed"] * length / speed * 0.5
            if m["reach"] < 25 and far < m["reach"] + rules["room"]:
                total += (m["reach"] + rules["room"] - far) / rules["room"] * (1.0 if m["on_you"] else 0.5)
            elif not m["aggro"] and far < rules["asleep"]:
                total += (rules["asleep"] - far) / rules["asleep"] * 2
        if target:
            far = math.dist(end, target)
            total += max(0.0, far - rules["reach"]) / 10 + (0 if open_way(end, target) else 0.4)
        if minions:         # the minions hold what comes past them
            total += max(0.0, min(math.dist(end, m) for m in minions) - 12) / 40
        if last and length:
            total += 0.3 * (1 - (way[0] * last[0] + way[1] * last[1]) / length / (math.hypot(*last) or 1))
        return total
    ways = [(0.0, 0.0)] + [(far * math.cos(k * math.pi / 4), far * math.sin(k * math.pi / 4)) for k in range(8) for far in rules["steps"]]
    ways = [w for w in ways if w == (0.0, 0.0) or open_way(at, (at[0] + w[0], at[1] + w[1]))]
    costs = {w: cost(w) for w in ways}
    best = min(costs, key=costs.get)
    return best if best != (0.0, 0.0) and costs[best] < costs[0.0, 0.0] - 0.15 else None
