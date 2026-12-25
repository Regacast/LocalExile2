"""A stand-in for the headless game that a whole act can be played in: open ground, with the act's places in each area and the
rules by which the server's flags change. It fights nothing: whoever comes up to a boss has killed it a second later."""
import math

from poe2agent import quests
from poe2agent.planner import Planner
from poe2agent.player import Agent

from .test_agent import config
from .test_quests import World

FLOOR = 1000        # how far apart the floors of an area lie


class Place:
    """Something to click, kill or come near to. Each rule is (needs, unless, gives): flags, or for "gives" also "item:Flag"
    for a thing on the ground that sets the flag when it is picked up, and "go:Area"."""

    def __init__(self, kind, type_, *rules, floor=0):
        self.kind, self.type, self.rules, self.floor = kind, type_, rules, floor


class Campaign(World):
    def __init__(self, places, towns, area, flags, *, waypoints=(), entering=None, floors=None, books=None):
        self.places, self.towns, self.entering, self.floors, self.books = places, towns, entering or {}, floors or {}, books or {}
        self.gone, self.stood, self.visits, self.travels_made = set(), {}, [], []
        self.AREAS = {a: self.around(a) for a in {*quests.NEXT_TO, *(b for to in quests.NEXT_TO.values() for b in to)}}
        super().__init__()
        self.flags, self.known, self.now = set(flags), {area, *waypoints}, 0.0
        self.enter(area, (0, 0))

    def around(self, area):
        """The exits in a circle, on the ground floor. The caravan has none: it goes to its stops itself."""
        to = [b for b in quests.NEXT_TO.get(area, ()) if area not in self.towns[1:] and {area, b} != {"G1_town", "G2_1"} and (b not in self.towns[1:] or area == "G2_1")]
        return {b: self.ring(k, len(to), 60) for k, b in enumerate(to)}, []

    def ways_on(self):
        """As the server lists them: the waypoints that were seen, and the caravan's stops, whether the story is there or not."""
        ways = [{"area": a, "by": "waypoint", "at": f"{self.area}/way", "missing": []} for a in sorted(self.known) if a != self.area]
        if self.area == "G2_town":
            ways = [w for w in ways if w["area"] not in quests.NEXT_TO[self.area]]
            ways += [{"area": a, "by": "caravan", "at": None, "missing": [] if quests._passable(self.area, a, self.flags) else ["?"]} for a in quests.NEXT_TO[self.area] if a[:2] == "G2"]
        return ways

    @staticmethod
    def ring(k, of, far):
        return round(far * math.cos(2 * math.pi * k / of + 0.6)), round(far * math.sin(2 * math.pi * k / of + 0.6))

    def enter(self, area, at):
        super().enter(area, at)
        self.floor = 0
        self.flags |= {f"Visited-{area}", *self.entering.get(area, ())}
        self.visits.append(area)

    def allowed(self, rule):
        needs, unless, _ = rule
        return all(f in self.flags for f in needs) and not any(f in self.flags for f in unless)

    def marks(self):
        here, ways = self.places.get(self.area, ()), self.floors.get(self.area, ())
        found = [{"id": f"{self.area}/way", "kind": "waypoint", "name": "Waypoint", "type": "x/Waypoint", "x": 0, "y": 0, "ready": True, "floor": 0}]
        for k, place in enumerate(here):
            if (self.area, k) not in self.gone:
                x, y = self.ring(k, len(here), 35)
                found.append({"id": f"{self.area}/{k}", "kind": place.kind, "name": place.type, "type": "x" + place.type, "x": x, "y": y, "floor": place.floor,
                              "ready": any(self.allowed(r) for r in place.rules) if place.kind != "boss" else True})
        for k, (name, floor, to) in enumerate(ways):
            found.append({"id": f"{self.area}/way{k}", "kind": "way", "name": name, "type": "way", "x": 0, "y": -50 if to > floor else 50, "ready": True, "floor": floor, "to": to})
        found += [{"id": i["id"], "kind": "item", "name": i["name"], "type": i["name"], "x": i["x"], "y": i["y"], "ready": True, "floor": self.floor} for i in self.items]
        for mark in found:
            mark["via"] = self.via(mark["floor"])
            mark["x"] += FLOOR * mark["floor"] if mark["kind"] != "item" else 0
            mark["distance"] = math.dist((self.x, self.y), (mark["x"], mark["y"]))
        return found

    def via(self, floor):
        """The way to take first. The floors of these areas lie in a row."""
        if floor == self.floor:
            return None
        up = floor > self.floor
        return next(f"{self.area}/way{k}" for k, (_, a, b) in enumerate(self.floors[self.area]) if a == self.floor and (b > a) == up)

    def state(self):
        seen = super().state()
        far = {"distance": 0.0, "fits": True, "quest": True, "gear": None}
        for exit_ in seen["exits"]:
            exit_["via"] = self.via(0)
        return seen | {"area": {"id": self.area, "act": quests._act(self.area), "level": 4, "town": self.area in self.towns}, "travel": self.ways_on(),
                       "player": seen["player"] | {"level": 40}, "items": [far | i for i in seen["items"]],
                       "quest_items": [{"id": held, "name": held} for held in self.books if held in self.flags and self.books[held] not in self.flags]}

    def map(self):
        self.x -= FLOOR * self.floor
        view = super().map()
        self.x += FLOOR * self.floor
        return view | {"left": view["left"] + FLOOR * self.floor, "player_x": view["player_x"] + FLOOR * self.floor}

    def step(self, seconds):
        self.now += seconds
        length = math.hypot(*self.heading) or 1
        self.x, self.y = (c + h * 37 * seconds / length for c, h in zip((self.x, self.y), self.heading))
        middle = FLOOR * self.floor
        self.x, self.y = min(middle + 80, max(middle - 80, self.x)), min(80, max(-80, self.y))
        if self.floor == 0 and math.hypot(self.x, self.y) < 25:
            self.known.add(self.area)
        for mark in self.marks():
            near = mark["distance"] < (12 if mark["kind"] == "gate" else 8) and mark["floor"] == self.floor
            if mark["kind"] == "way" and mark["name"] == "Stairs" and mark["distance"] < 3:
                return self.take(mark)
            if mark["kind"] in ("boss", "spot", "gate") and near and mark["ready"]:
                since = self.stood.setdefault((self.area, mark["id"], len(self.visits)), self.now)
                if self.now - since > 1:
                    self.happen(mark)
        if self.floor == 0:
            for there, at in self.AREAS[self.area][0].items():
                if math.dist((self.x, self.y), at) < 3 and quests._passable(self.area, there, self.flags):
                    return self.enter(there, (10, 10))

    def take(self, way):
        self.floor = way["to"]
        self.x, self.y = FLOOR * self.floor + 10, 0

    def happen(self, mark):
        """All that can be done at a place now, one thing after the other as the headless player talks."""
        k = int(mark["id"].split("/")[1])
        place = self.places[self.area][k]
        for _ in range(9):
            rule = next((r for r in place.rules if self.allowed(r) and any(g not in self.flags for g in r[2])), None)
            if rule is None:
                break
            for gives in rule[2]:
                if gives.startswith("item:"):
                    self.items.append({"id": f"item{len(self.stood)}{gives}", "name": gives[5:], "x": mark["x"] + 6, "y": mark["y"], "rarity": "Normal", "flag": gives[5:]})
                elif gives.startswith("go:"):
                    self.known.add(gives[3:])
                    return self.enter(gives[3:], (5, 5))
                else:
                    self.flags.add(gives)
            if place.kind in ("boss", "chest", "gate", "use", "spot"):
                self.gone.add((self.area, k))
                break

    def use(self, place):
        mark = next((m for m in self.marks() if m["id"] == place), None)
        if mark is None or mark["distance"] > 8 or not mark["ready"] or mark["floor"] != self.floor:
            return
        self.clicked.append(mark["type"])
        if mark["kind"] == "way":
            self.take(mark)
        elif mark["kind"] == "item":
            self.pick()
        elif mark["kind"] in ("npc", "use", "chest"):
            self.happen(mark)

    def pick(self):
        self.flags |= {i["flag"] for i in self.items}
        self.items = []

    def click(self, right, up):
        self.pick()

    def use_item(self, held):
        self.flags.add(self.books[held])

    def travel(self, area, how="waypoint"):
        way = next((w for w in self.ways_on() if (w["area"], w["by"]) == (area, how)), None)
        if way and (way["at"] is None or self.floor == 0 and math.hypot(self.x, self.y) < 20):
            self.travels_made.append((self.area, how, area, way["missing"]))
            self.enter(area, (5, 5))


def play(world, until, seconds):
    """Plays until a flag is there. The names of the steps in the order they were done."""
    log, settings = [], config()
    settings["quests"]["side"] = True
    agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=quests.ROUTE), lambda event, **values: log.append((event, values)))
    while world.now < seconds and until not in world.flags:
        agent.step(world.now)
        world.step(0.1)
    agent.step(world.now)
    by_words = {s.words: s.id for s in quests.STEPS}
    return [by_words[v["name"]] for e, v in log if e == "quest"], log
