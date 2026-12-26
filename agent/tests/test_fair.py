"""Fair play: the agent finds what the server does not tell it."""
import unittest

from poe2agent import quests
from poe2agent.nav import AreaMap, distance
from poe2agent.player import Agent
from poe2agent.sim import Sim

from .campaign import Campaign, Place, play
from .test_agent import config, run

VIEW = 70


class Hidden(Sim):
    """The stand-in as a fair server shows it: an exit from when it was near once, monsters and things on the screen, little ground."""
    def enter(self, area, came_from):
        super().enter(area, came_from)
        self.seen = set()

    def state(self, radius=120):
        state = super().state(min(radius, VIEW))
        self.seen |= {e["id"] for e in state["exits"] if e["distance"] <= VIEW or state["area"]["town"]}
        return state | {"fair": True, "exits": [e for e in state["exits"] if e["id"] in self.seen]}

    def map(self, radius=150):
        return super().map(min(radius, VIEW))


class Ways(unittest.TestCase):
    def state(self, **more):
        return {"area": {"id": "G1_2", "town": False}, "quest_flags": [], "waypoints": [], "landmarks": [], "travel": [], "exits": [], "fair": True} | more

    def test_an_exit_not_seen_yet_is_looked_for(self):
        self.assertEqual(quests.way_to(self.state(), "G1_4"), ("look", "G1_4"))

    def test_an_exit_seen_is_taken(self):
        self.assertEqual(quests.way_to(self.state(exits=[{"id": 1, "destination": "G1_4", "distance": 300, "x": 0, "y": 0}]), "G1_4"), ("exit", "G1_4"))

    def test_what_all_the_ground_does_not_have_is_not_looked_for_again(self):
        self.assertNotEqual(quests.way_to(self.state(shut={("look", "G1_4")}), "G1_4"), ("look", "G1_4"))

    def test_without_fair_play_a_missing_exit_is_no_way(self):
        self.assertIsNone(quests.way_to(self.state(fair=False), "G1_4"))


class Floors(Campaign):
    """A place is told once it was near, on the floor it stands on."""

    def state(self):
        state = super().state()
        seen = self.__dict__.setdefault("told", set())
        seen |= {l["id"] for l in state["landmarks"] if l["distance"] <= VIEW}
        return state | {"fair": True, "player": state["player"] | {"level": 66}, "landmarks": [l for l in state["landmarks"] if l["id"] in seen]}


class Clicked(Floors):
    """Stairs are clicked, as with the live rules, and walking past them does nothing."""

    def state(self):
        return super().state() | {"exits_by_click": True}

    def step(self, seconds):
        marks, self.marks = self.marks, lambda: [m for m in type(self).marks(self) if m["kind"] != "way"]
        super().step(seconds)
        self.marks = marks

    def take(self, way):
        self.__dict__.setdefault("rides", []).append(way["id"])
        super().take(way)


class Seen(unittest.TestCase):
    def test_ground_on_the_screen_need_not_be_walked_to(self):
        def view(**more):
            return {"left": 0, "top": 0, "player_x": 70, "player_y": 70, "rows": ["." * 141] * 141} | more
        told, fair = AreaMap(), AreaMap()
        told.add(view())
        fair.add(view(seen=62))
        for area in told, fair:
            area.visit((70, 70))
        self.assertFalse(told.was_seen((114, 80)))
        self.assertTrue(fair.was_seen((114, 80)))
        self.assertGreater(distance(fair.unexplored((70, 70)), (70, 70)), 40)       # the edge of the screen is still to be looked past


class Several(unittest.TestCase):
    def test_a_used_obelisk_does_not_end_the_search_for_the_others(self):
        for kind, looks in ("use", True), ("npc", False):
            step = next(s for s in quests.STEPS if s.kind == kind)
            world = Sim()
            agent = Agent(config(), world, world, None, lambda *_, **__: None)
            agent.look_round = lambda at, now, what=None: looked.append(at) or True
            looked, agent.area = [], step.area
            used = {"id": 1, "kind": kind, "type": "x" + step.targets[0], "name": "", "x": 5, "y": 5, "ready": False}
            agent.pursue(step, {"fair": True, "area": {"town": False}, "landmarks": [used]}, (0, 0), 1.0)
            self.assertEqual(bool(looked), looks)


class Playing(unittest.TestCase):
    def test_what_is_on_no_floor_it_knows_is_looked_for_by_the_stairs(self):
        flags = {*quests.flags_before("G5_1"), "TwilightOrderBossBruteKilled", "Visited-G5_town"}
        rat = {"G5_3_1": [Place("boss", "/RatKing", ((), (), ("CisternRatKingDefeated",)), floor=2)]}
        world = Floors(rat, ("G5_town",), "G5_3_1", flags, floors={"G5_3_1": [("Stairs", 0, 1), ("Stairs", 1, 0), ("Lift", 1, 2), ("Lift", 2, 1)]})
        done, log = play(world, "CisternRatKingDefeated", 900)
        self.assertEqual(done[-1:], ["a5_ratking"], [e for e in log if e[0] != "goal_set"][-5:])

    def test_she_goes_on_up_and_never_back_down_the_stairs_she_came_by(self):
        """Upstairs she once took the same stairs down again at once, held both for looked at, and never came to the Count."""
        flags = {*quests.flags_before("G1_15", "geonor"), "Visited-G1_15"}
        count = {"G1_15": [Place("boss", "/BaronBossCorruptedWolfForm", ((), (), ("IronCountKilled",)), floor=2)]}
        world = Clicked(count, ("G1_town", "G2_town"), "G1_15", flags, floors={"G1_15": [("Stairs", 0, 1), ("Stairs", 1, 0), ("Stairs", 1, 2), ("Stairs", 2, 1)]})
        _, log = play(world, "IronCountKilled", 300)
        self.assertIn("IronCountKilled", world.flags, log[-5:])
        self.assertEqual(world.rides, ["G1_15/way0", "G1_15/way2"])
        self.assertTrue(quests.top_floor("G1_15", "geonor"))

    def test_a_long_walk_between_two_looks_is_not_the_stairs(self):
        """At twice the speed she once walked 80 cells between two looks, took that for the stairs and never went up."""
        stairs = {"id": 7, "kind": "way", "name": "Stairs", "x": 600, "y": 0}
        world = Sim()
        agent = Agent(config(), world, world, None, lambda *_, **__: None)
        agent.taking = 1, 7
        self.assertFalse(agent.took((100, 0), {"landmarks": [stairs]}))
        self.assertTrue(agent.took((590, 0), {"landmarks": [stairs]}))
        self.assertTrue(agent.took((400, 0), {"landmarks": [stairs | {"via": 8}]}))      # they are on another floor now

    def test_it_finds_the_way_to_the_grelwood(self):
        agent, _ = run(Hidden(), 6, route=quests.ROUTE)
        self.assertIn("G1_4", agent.memory["visits"])


if __name__ == "__main__":
    unittest.main()
