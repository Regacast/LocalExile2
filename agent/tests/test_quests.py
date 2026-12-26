"""The quests: which comes next, the way to it, and a chain played through in a small world."""
import math
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act1
from poe2agent.planner import Planner, by_rules
from poe2agent.player import Agent
from poe2agent.viewer import goal_in_words, in_words

from .test_agent import config

ROUTE = quests.ROUTE
FREED = ["TreeOfSoulsMentorReleased", "UnaHoodedOneInjuredGoToGrimTangle"]
OPENED = [*FREED, "MudBurrowerQuestRewardTaken", "MudBurrowerQuestDefeatedMudBurrower", "CroneDropUsed", "UnaGrimTangleSummonAllySummoned", "GrimTangleRootsUnblocked"]


def state(area="G1_4", level=4, flags=(), exits=("G1_2", "G1_5", "G1_6"), waypoints=("G1_town",), landmarks=(), town=False):
    return {"area": {"id": area, "level": 4, "town": town}, "player": {"level": level, "x": 0, "y": 0}, "quest_flags": list(flags),
            "exits": [{"destination": e, "distance": 100.0} for e in exits], "waypoints": list(waypoints), "landmarks": list(landmarks), "monsters": []}


def waypoint(far):
    return {"id": 9, "kind": "waypoint", "name": "Waypoint", "type": "x/Waypoint", "x": far, "y": 0, "distance": float(far), "ready": True}


class Order(unittest.TestCase):
    def ids(self, flags):
        return [s.id for s in quests.open_steps(set(flags))]

    def test_the_main_steps_come_one_after_the_other(self):
        self.assertEqual(self.ids([]), ["runes", "devourer", "beira"])
        self.assertEqual(self.ids(act1.RUNES), ["spikes", "devourer", "beira"])
        self.assertEqual(self.ids(["TreeOfSoulsRedValeRunesForged"]), ["spikes", "devourer", "beira"])     # the runes are handed in
        self.assertEqual(self.ids(OPENED), ["asinia"])
        self.assertEqual(self.ids([*OPENED, "GraveyardKey1Held"]), ["draven"])

    def test_the_points_for_good_open_with_the_hunting_grounds(self):
        found = {s.id: s.bonus for s in quests.open_steps({*OPENED, "GraveyardKeysUsed", "BitterGuyDestroyed"})}
        self.assertEqual([i for i, bonus in found.items() if bonus == acts.POINTS], ["crowbell", "lute"])

    def test_every_step_is_somewhere_it_can_get_to(self):
        flags = set(quests.CLOSED_UNTIL.values())
        for step in quests.STEPS:
            self.assertIn(quests.act_of(step.area).TOWN, quests.hops_to(step.area, flags), step.id)
        self.assertNotIn("G1_7", quests.hops_to("G1_town", set()))


class Goals(unittest.TestCase):
    def goals(self, memory=None, explored_out=False, **values):
        return list(quests.goals(state(**values), explored_out, memory or {}, ROUTE))

    def test_a_quest_it_is_strong_enough_for_comes_before_all_else(self):
        self.assertEqual(self.goals(), ["quest:runes", "quest:beira"])
        self.assertEqual(self.goals(level=5), ["quest:runes", "quest:devourer", "quest:beira"])

    def test_what_can_be_done_here_comes_before_the_way_elsewhere(self):
        self.assertEqual(self.goals(level=5, area="G1_5", exits=("G1_4",), flags=act1.RUNES), ["quest:spikes", "quest:devourer", "quest:beira"])
        self.assertEqual(self.goals(level=5, area="G1_town", exits=("G1_2",), flags=act1.RUNES), ["quest:spikes"])

    def test_too_weak_it_fights_where_the_route_would(self):
        self.assertEqual(self.goals(level=2), ["explore"])
        self.assertEqual(self.goals(area="G1_2", exits=("G1_town", "G1_4"), level=2), ["area:G1_4", "explore"])
        self.assertEqual(self.goals(level=6, flags=OPENED), ["area:G1_7", "explore"])

    def test_with_nothing_left_to_fight_it_tries_the_quest_all_the_same(self):
        self.assertEqual(self.goals(level=3, explored_out=True), ["quest:runes"])

    def test_what_kills_it_again_and_again_waits_for_a_level(self):
        memory = {"quest_deaths": {"devourer": (3, 5)}}
        self.assertEqual(self.goals(memory, level=5), ["quest:runes", "quest:beira"])
        self.assertEqual(self.goals(memory, level=6), ["quest:runes", "quest:devourer", "quest:beira"])

    def test_the_rules_take_the_first(self):
        choices = quests.goals(state(level=5), False, {}, ROUTE)
        self.assertEqual(by_rules(state(level=5), choices, {"visits": {}}, ROUTE), "quest:runes")


class Way(unittest.TestCase):
    def test_next_door_it_walks_and_far_away_it_takes_the_waypoint(self):
        here = {"area": "G1_6", "exits": ("G1_4", "G1_7"), "waypoints": ("G1_town", "G1_4", "G1_6"), "landmarks": [waypoint(150)]}
        self.assertEqual(quests.way_to(state(**here), "G1_town"), ("waypoint", "G1_town"))
        self.assertEqual(quests.way_to(state(**here), "G1_4"), ("exit", "G1_4"))
        self.assertIsNone(quests.way_to(state(**here), "G1_7"))        # the roots
        self.assertEqual(quests.way_to(state(**here, flags=OPENED), "G1_7"), ("exit", "G1_7"))

    def test_it_does_not_turn_back_because_the_way_on_is_far(self):
        here = state(area="G1_2", exits=(), waypoints=("G1_town", "G1_2"), landmarks=[waypoint(20)])
        here["exits"] = [{"destination": "G1_town", "distance": 3.0}, {"destination": "G1_3", "distance": 1500.0}]
        self.assertEqual(quests.way_to(here, "G1_3"), ("exit", "G1_3"))

    def test_without_a_waypoint_it_walks_the_way_back(self):
        self.assertEqual(quests.way_to(state(area="G1_5", exits=("G1_4",)), "G1_town"), ("exit", "G1_4"))


class World:
    """Open ground with the quest places of the first main steps. A click works from beside the place only."""
    vectors = {"w": (0.0, 1.0), "s": (0.0, -1.0), "a": (-1.0, 0.0), "d": (1.0, 0.0)}
    AREAS = {
        "G1_town": ({"G1_2": (0, 60)}, [("npc", "/Renly", 30, 0), ("npc", "/UnaHoodedOneInjured", -30, 0)]),
        "G1_2": ({"G1_town": (0, -60), "G1_4": (60, 0)}, []),
        "G1_4": ({"G1_2": (-60, 0), "G1_5": (0, 60)}, [("use", f"/TreeOfSoulsNailStake{k}", 20 * k, -40) for k in (1, 2, 3)]),
        "G1_5": ({"G1_4": (0, -60)}, [("use", "/QuestChestBase", x, 50) for x in (-40, 0, 40)]),
    }

    def __init__(self):
        self.now, self.flags, self.known, self.heading, self.used = 0.0, set(), {"G1_town"}, (0, 0), set()
        self.items, self.travels, self.clicked = [], [], []
        self.enter("G1_4", (0, 0))

    def enter(self, area, at):
        self.area, (self.x, self.y), self.items = area, at, []

    def marks(self):
        rows = [("waypoint", "x/Waypoint", 0, 0), *((k, "x" + t, x, y) for k, t, x, y in self.AREAS[self.area][1])]
        ready = {"/QuestChestBase": lambda i: i not in self.used,
                 "/Renly": lambda i: set(act1.RUNES) <= self.flags and "TreeOfSoulsRunesTakenFromRenly" not in self.flags,
                 "/UnaHoodedOneInjured": lambda i: "TreeOfSoulsMentorReleased" in self.flags and FREED[1] not in self.flags}
        return [{"id": f"{self.area}{n}", "kind": k, "name": t, "type": t, "x": x, "y": y, "distance": math.dist((self.x, self.y), (x, y)),
                 "ready": next((f(f"{self.area}{n}") for e, f in ready.items() if t.endswith(e)),
                               k == "waypoint" or "TreeOfSoulsRunesTakenFromRenly" in self.flags and f"{self.area}{n}" not in self.used)}
                for n, (k, t, x, y) in enumerate(rows)]

    def state(self):
        far = lambda x, y: math.dist((self.x, self.y), (x, y))
        return {"leaving": False, "area": {"id": self.area, "act": 1, "level": 4, "town": self.area == "G1_town"},
                "player": {"x": round(self.x), "y": round(self.y), "level": 4, "alive": True, "life": {"current": 9, "maximum": 9},
                           "mana": {"current": 9, "maximum": 9}, "flasks": []},
                "monsters": [], "items": [i | {"distance": far(i["x"], i["y"])} for i in self.items], "objects": [], "chests": [], "quests": [],
                "exits": [{"destination": d, "x": x, "y": y, "distance": far(x, y)} for d, (x, y) in self.AREAS[self.area][0].items()],
                "gear": [], "gems": [], "uncut": [], "minions": [], "raisable": 0, "scrolls": 0, "passives": None, "talking": False,
                "landmarks": self.marks(), "quest_flags": sorted(self.flags), "quest_items": [], "waypoints": sorted(self.known)}

    def map(self):
        x, y = round(self.x), round(self.y)
        return {"left": x - 90, "top": y - 90, "player_x": x, "player_y": y,
                "rows": ["".join("." if max(abs(i), abs(j)) <= 80 else "#" for i in range(x - 90, x + 91)) for j in range(y - 90, y + 91)]}

    def step(self, seconds):
        self.now += seconds
        length = math.hypot(*self.heading) or 1
        self.x, self.y = (min(80, max(-80, c + h * 37 * seconds / length)) for c, h in zip((self.x, self.y), self.heading))
        if math.hypot(self.x, self.y) < 25:
            self.known.add(self.area)
        for there, at in self.AREAS[self.area][0].items():
            if math.dist((self.x, self.y), at) < 3:
                return self.enter(there, (10, 10))

    def move(self, keys):
        self.heading = tuple(sum(self.vectors[k][i] for k in keys) for i in (0, 1))

    def use(self, place):
        mark = next(m for m in self.marks() if m["id"] == place)
        if mark["distance"] > 8 or not mark["ready"]:
            return
        self.clicked.append(mark["type"])
        if mark["kind"] == "waypoint":
            return
        self.used.add(place)
        if mark["type"].endswith("/QuestChestBase"):
            rune = sum(t.endswith("/QuestChestBase") for t in self.clicked)
            self.items.append({"id": rune, "name": "Runed Artifact", "x": mark["x"], "y": mark["y"] - 6, "rarity": "Normal", "gear": None, "quest": True})
        elif mark["type"].endswith("/Renly"):
            self.flags = {"TreeOfSoulsRunesTakenFromRenly", "TreeOfSoulsRedValeRunesForged"}
        elif mark["type"].endswith("/UnaHoodedOneInjured"):
            self.flags.add(FREED[1])
        elif len([u for u in self.used if u.startswith("G1_4")]) == 3:
            self.flags.add(FREED[0])

    def click(self, right, up):
        for item in self.items:
            self.flags.add(act1.RUNES[item["id"] - 1])
        self.items = []

    def travel(self, area):
        if area in self.known and math.hypot(self.x, self.y) < 20:
            self.travels.append((self.area, area))
            self.enter(area, (5, 5))

    def ignore(self, *_):
        pass
    attack = aim = tap = equip = drop = allocate = cut = identify = respawn = use_item = ignore

    def release(self):
        self.heading = 0, 0


class Chain(unittest.TestCase):
    def test_it_plays_the_first_main_steps_in_order(self):
        world, log, settings = World(), [], config()
        settings["quests"]["side"] = False
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=ROUTE), lambda event, **values: log.append((event, values)))
        while world.now < 240 and FREED[1] not in world.flags:
            agent.step(world.now)
            world.step(0.1)
        agent.step(world.now)
        self.assertEqual([v["name"] for e, v in log if e == "quest"], [quests.BY_ID[i].words for i in ("runes", "spikes", "stakes", "una")])
        self.assertIn("G1_town", [to for _, to in world.travels])       # back to the camp by a waypoint
        self.assertEqual(agent.memory["quests"], 4)


class Waiting(unittest.TestCase):
    def test_a_quest_that_cannot_go_on_does_not_stop_it(self):
        world, log, settings = World(), [], config()
        world.AREAS = World.AREAS | {"G1_6": ({"G1_4": (-75, 0), "G1_7": (75, 70)}, [("use", "/1_6/Objects/SummonAlly", 40, 0)])}
        world.flags = {*FREED, "MudBurrowerQuestRewardTaken", "MudBurrowerQuestDefeatedMudBurrower"}
        world.enter("G1_6", (-60, 0))
        world.used.add("G1_61")             # the place is there, but nothing can be done at it
        seen = World.state
        world.state = lambda: (s := seen(world)) | {"player": s["player"] | {"level": 5},
                                                    "landmarks": [l | {"ready": l["kind"] == "waypoint"} for l in s["landmarks"]]}
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=ROUTE), lambda event, **values: log.append((event, values)))
        places = []
        while world.now < 110:
            agent.step(world.now)
            world.step(0.1)
            if world.now > 40:
                places.append((world.x, world.y))
        self.assertIn((quests.BY_ID["summon"].words, "its place is there but not ready"), [(v["name"], v["why"]) for e, v in log if e == "quest_put_off"])
        self.assertFalse([v for e, v in log if e == "goal_set" and v["goal"] == "exit:G1_7"])      # the roots are closed
        self.assertGreater(max(math.dist(p, places[0]) for p in places), 60)


class Camp(unittest.TestCase):
    def test_who_is_not_in_this_copy_of_the_camp_is_looked_for_in_the_next(self):
        world, log, settings = World(), [], config()
        world.flags = {"TreeOfSoulsMentorReleased"}        # Una is asked next, and only the third copy of the camp has her
        world.enter("G1_4", (0, 0))
        copies, enter, marks = [], world.enter, world.marks
        world.enter = lambda area, at: (area == "G1_town" and world.area != area and copies.append(world.now), enter(area, at))[1]
        world.marks = lambda: [m for m in marks() if len(copies) >= 3 or not m["type"].endswith("/UnaHoodedOneInjured")]
        seen = World.state
        world.state = lambda: seen(world) | {"fair": True}
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=ROUTE), lambda event, **values: log.append((event, values)))
        while world.now < 200 and FREED[1] not in world.flags:
            agent.step(world.now)
            world.step(0.1)
        self.assertIn(FREED[1], world.flags, [(e, v) for e, v in log if e in ("quest_put_off", "goal_set")][-12:])
        self.assertLess(copies[2] - copies[0], 100)


class Opened(unittest.TestCase):
    def test_a_way_that_a_quest_opens_is_seen_without_going_away_first(self):
        world, settings = World(), config()
        world.AREAS = World.AREAS | {"G1_6": ({"G1_4": (-75, 0), "G1_7": (75, 0)}, []), "G1_7": ({"G1_6": (-60, 0)}, [])}
        world.flags = {*OPENED} - {"GrimTangleRootsUnblocked"}
        world.enter("G1_6", (0, 0))
        opened, seen, free = "GrimTangleRootsUnblocked", World.state, World.map
        world.state = lambda: (s := seen(world)) | {"player": s["player"] | {"level": 9}}

        def walls():
            view = free(world)      # a small place, nowhere far enough from the start for the walls to be read again
            shut = opened not in world.flags
            view["rows"] = ["".join("." if -30 <= x <= 80 and abs(y) <= 25 and not (shut and 10 <= x < 15) else "#" for x in range(view["left"], view["left"] + 181))
                            for y in range(view["top"], view["top"] + 181)]
            return view
        world.map = walls
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=ROUTE), lambda *_, **__: None)
        while world.now < 90 and world.area == "G1_6":
            if world.now > 20:
                world.flags.add(opened)
            agent.step(world.now)
            world.step(0.1)
            if opened not in world.flags and world.area == "G1_6":
                world.x, world.y = min(9, max(-30, world.x)), min(25, max(-25, world.y))
        self.assertEqual(world.area, "G1_7")


class Words(unittest.TestCase):
    def test_the_page_says_what_it_is_doing(self):
        self.assertEqual(goal_in_words("quest:crowbell"), "Quest: Kill the Crowbell in the Hunting Grounds")
        self.assertEqual(goal_in_words("area:G1_7"), "Go to Cemetery of the Eternals to gain levels")
        self.assertIn("Una", in_words("quest", {"name": quests.BY_ID["una"].words}))
        self.assertIn("passive", in_words("book", {"name": "Book of Specialisation"}))


if __name__ == "__main__":
    unittest.main()
