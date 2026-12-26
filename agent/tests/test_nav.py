"""The agent's map: ways only a few cells wide are ways too."""
import unittest

from poe2agent.nav import AreaMap
from poe2agent.planner import Planner
from poe2agent.player import Agent
from poe2agent.sim import Sim

from .test_agent import config


def two_rooms(width, slanted, shift=0):
    """Two rooms, one above the other, and a passage between them."""
    rows = [["#"] * 141 for _ in range(141)]
    for y in [*range(10, 60), *range(80, 130)]:
        rows[y][10:130] = "." * 120
    for y in range(60, 80):
        left = 60 + shift + (y - 60 if slanted else 0)
        rows[y][left:left + width] = "." * width
    return {"rows": ["".join(row) for row in rows], "left": 0, "top": 0, "player_x": 70, "player_y": 40}


class Gaps(unittest.TestCase):
    def test_a_narrow_passage_is_a_way(self):
        for width, slanted in ((1, False), (2, False), (3, True), (5, True)):
            for shift in range(3):
                with self.subTest(width=width, slanted=slanted, shift=shift):
                    view, area = two_rooms(width, slanted, shift), AreaMap()
                    area.add(view)
                    way = area.path((70, 40), (70, 110), 0)
                    self.assertIsNotNone(way)
                    self.assertTrue(all(view["rows"][y][x] == "." for x, y in way))

    def test_a_wall_without_a_gap_is_none(self):
        area = AreaMap()
        area.add(two_rooms(0, False))
        self.assertIsNone(area.path((70, 40), (70, 110), 0))

    def test_a_wide_way_is_taken_before_a_gap(self):
        view = two_rooms(2, False, shift=1)
        view["rows"] = [row[:85] + "." * 12 + row[97:] if 60 <= y < 80 else row for y, row in enumerate(view["rows"])]
        area = AreaMap()
        area.add(view)
        self.assertTrue(all(x >= 85 for x, y in area.path((70, 40), (70, 110), 0) if 60 <= y < 80))


class Fighting(unittest.TestCase):
    def test_a_fight_on_the_way_does_not_write_off_where_it_leads(self):
        world, settings = Sim(), config()
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while not agent.calibration.ready:      # it learns the keys first
            agent.step(world.now)
            world.step(0.1)
        at, agent.map = (70, 40), AreaMap()
        agent.map.add(two_rooms(8, False))
        agent.map.visit(at)
        agent.explore(at, 1000.0)
        place = agent.exploring
        agent.explore(at, 1090.0)         # the fight took a minute and a half
        self.assertEqual((agent.exploring, agent.map.unreachable), (place, set()))
        for tenth in range(320):        # now it walks there and does not get on
            agent.explore(at, 1090 + tenth / 10)
        self.assertTrue(agent.map.unreachable)

    def test_where_it_got_stuck_in_a_gap_does_not_write_off_what_lies_behind(self):
        world, settings = Sim(), config()
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while not agent.calibration.ready:
            agent.step(world.now)
            world.step(0.1)
        at, agent.map = (70, 40), AreaMap()
        agent.map.add(two_rooms(4, False))
        agent.map.visited = {(x, y) for x in range(12) for y in range(7)}      # only the other room is left
        for y in range(60, 80, 3):
            for x in range(57, 70, 3):
                agent.map.blocked[agent.map.node((x, y))] = 1010.0
        for tenth in range(5):
            agent.explore(at, 1000 + tenth / 10)
        self.assertEqual(agent.map.unreachable, set())
        self.assertGreater(agent.exploring[1], 80)


if __name__ == "__main__":
    unittest.main()
