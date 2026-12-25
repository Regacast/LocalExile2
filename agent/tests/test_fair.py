"""Fair play: the agent finds what the server does not tell it."""
import unittest

from poe2agent import quests
from poe2agent.sim import Sim

from .campaign import Campaign, Place, play
from .test_agent import run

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


class Playing(unittest.TestCase):
    def test_what_is_on_no_floor_it_knows_is_looked_for_by_the_stairs(self):
        flags = {*quests.flags_before("G5_1"), "TwilightOrderBossBruteKilled", "Visited-G5_town"}
        rat = {"G5_3_1": [Place("boss", "/RatKing", ((), (), ("CisternRatKingDefeated",)), floor=2)]}
        world = Floors(rat, ("G5_town",), "G5_3_1", flags, floors={"G5_3_1": [("Stairs", 0, 1), ("Stairs", 1, 0), ("Lift", 1, 2), ("Lift", 2, 1)]})
        done, log = play(world, "CisternRatKingDefeated", 900)
        self.assertEqual(done[-1:], ["a5_ratking"], [e for e in log if e[0] != "goal_set"][-5:])

    def test_it_finds_the_way_to_the_grelwood(self):
        agent, _ = run(Hidden(), 6, route=quests.ROUTE)
        self.assertIn("G1_4", agent.memory["visits"])


if __name__ == "__main__":
    unittest.main()
