"""The agent's map: ways only a few cells wide are ways too."""
import unittest
from types import SimpleNamespace

from poe2agent import quests
from poe2agent.nav import ALONG_THE_WALL, NEAREST, STRAIGHT_ON, AreaMap, Tell, distance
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


def ground(size, *halls):
    """A field of walls with halls (left, top, right, bottom) cut out of it."""
    rows = [["#"] * size for _ in range(size)]
    for left, top, right, bottom in halls:
        for y in range(top, bottom):
            rows[y][left:right] = "." * (right - left)
    return ["".join(row) for row in rows]


def looked_at(rows, start, tell, goal, sight=70, limit=6000):
    """Walks there with a player's view alone: the cells walked until the goal was near, and the places she looked at."""
    area, at, walked, places = AreaMap(), start, 0.0, []
    while walked < limit:
        if distance(at, goal) <= sight:
            return walked, places
        if area.wants(at):
            size, left, top = 2 * sight + 1, at[0] - sight, at[1] - sight
            seen = [("#" * max(0, -left) + rows[y][max(0, left):max(0, left + size)]).ljust(size, "#") if 0 <= y < len(rows) else "#" * size for y in range(top, top + size)]
            area.add({"rows": seen, "left": left, "top": top, "player_x": at[0], "player_y": at[1], "seen": sight - 8})
        area.visit(at)
        if not places or area.was_seen(places[-1]) or distance(at, places[-1]) < 8:
            there = area.unexplored(at, tell)
            if there is None:
                return None, places
            places.append(there)
        way = area.path(at, places[-1], 0)
        walked += distance(at, way[1] if len(way) > 1 else way[0])
        at = way[1] if len(way) > 1 else way[0]
    return None, places


class Tells(unittest.TestCase):
    def test_straight_on_does_not_look_into_every_side_hall(self):
        halls = [(20, 180, 1000, 220)] + [(x, 20, x + 24, 180) for x in range(80, 900, 120)] + [(x, 220, x + 24, 380) for x in range(120, 900, 120)]
        rows = ground(1040, *halls)
        self.assertLess(looked_at(rows, (30, 200), STRAIGHT_ON, (990, 200))[0], 1000)

    def test_along_the_wall_goes_round_a_hall_on_one_side(self):
        rows = ground(840, (20, 20, 820, 820))
        turned = {}
        for turn in (60, -60):
            _, places = looked_at(rows, (420, 30), ALONG_THE_WALL._replace(turn=turn), (-500, -500), limit=700)
            first = next(p for p in places if abs(p[0] - 420) > 200)
            turned[turn] = first[0] > 420
        self.assertNotEqual(turned[60], turned[-60])

    def test_all_is_seen_in_the_end_whatever_the_tell(self):
        rows = ground(420, (20, 20, 400, 60), (20, 60, 60, 400), (60, 200, 400, 240), (360, 60, 400, 200), (60, 360, 300, 400))
        for tell in (NEAREST, ALONG_THE_WALL, STRAIGHT_ON):
            with self.subTest(tell=tell):
                found, places = looked_at(rows, (30, 30), tell, (-500, -500))
                self.assertIsNone(found)
                for corner in ((390, 230), (290, 390), (390, 50)):
                    self.assertTrue(any(distance(p, corner) < 90 for p in places), corner)

    def test_a_narrow_corridor_is_not_seen_to_its_end_before_it_is(self):
        rows = ground(700, (10, 340, 690, 352))
        for start in range(20, 60, 7):
            with self.subTest(start=start):
                self.assertIsNotNone(looked_at(rows, (start, 346), ALONG_THE_WALL, (680, 346))[0])

    def test_it_goes_round_a_way_out_it_does_not_want(self):
        area = AreaMap()
        area.add({"rows": ground(141, (10, 40, 130, 100)), "left": 0, "top": 0, "player_x": 70, "player_y": 70})
        door = (70, 70)
        area.keep_off([(door, 6)])
        way = area.path((20, 70), (120, 70), 0)
        self.assertGreater(min(distance(c, door) for c in way), 7)
        self.assertFalse(area.sees((20, 70), (120, 70)))
        self.assertEqual(area.path((20, 70), door, 0)[-1], door)      # wanted, it is walked to
        self.assertLess(len(area.path(door, (120, 70), 0)), 30)       # and left again
        area.keep_off([((70, y), 6) for y in range(40, 101, 5)])
        self.assertIsNone(area.path((20, 70), (120, 70), 0))            # through them she would only be out of the area

    def test_close_past_a_way_out_where_there_is_little_room(self):
        area, door = AreaMap(), (70, 58)
        area.add({"rows": ground(141, (10, 52, 130, 73)), "left": 0, "top": 0, "player_x": 30, "player_y": 62})
        self.assertTrue(area.keep_off([(door, 6)]))
        self.assertFalse(area.keep_off([(door, 6)]))
        way = area.path((20, 62), (120, 62), 0)
        self.assertGreater(min(max(abs(x - door[0]), abs(y - door[1])) for x, y in way), 6)
        self.assertFalse(area.sees((55, 60), (79, 60)))                 # both are beside the door, and it is between them
        self.assertTrue(area.sees((55, 60), (79, 60), walking=False))   # a spell flies past it
        self.assertFalse(area.clear((55, 60), (72, 60)))                # nor does she dodge into it or through it
        self.assertFalse(area.clear((55, 60), (85, 60)))
        self.assertTrue(area.clear((60, 69), (80, 69)))                 # but past it
        self.assertTrue(area.clear((68, 60), (50, 60)))                 # and away from it
        area.visit((30, 62))
        self.assertGreater(area.unexplored((30, 62))[0], 70)            # and it looks beyond

    def test_the_straight_line_to_a_place_beside_a_way_out_does_not_cross_it(self):
        """Round a bend with a way out in it, as she walks: to the farthest place in sight, a step late."""
        for door in ((150, 155), (155, 155), (150, 165), (155, 170), (150, 170)):
            with self.subTest(door=door):
                area, at, nearest, late = AreaMap(), (20, 155), 99, (0, 0)
                area.add({"rows": ground(301, (10, 140, 180, 170), (150, 140, 180, 290)), "left": 0, "top": 0, "player_x": 20, "player_y": 155})
                area.keep_off([(door, 6)])
                way = area.path(at, (165, 280), 0)
                while distance(at, way[-1]) > 5:
                    while len(way) > 1 and distance(at, way[0]) < 4:
                        way.pop(0)
                    del way[:next((k for k in range(min(len(way) - 1, 14), 0, -1) if distance(at, way[k]) < 45 and area.sees(at, way[k])), 0)]
                    far = max(distance(at, way[0]), 0.1)
                    at, late = (at[0] + late[0], at[1] + late[1]), tuple((b - a) * 4 / far for a, b in zip(at, way[0]))
                    nearest = min(nearest, max(abs(at[0] - door[0]), abs(at[1] - door[1])))
                self.assertGreater(nearest, 7)

    def test_a_way_out_taken_by_a_click_is_walked_up_to_and_clicked(self):
        did = []
        body = SimpleNamespace(move=lambda keys: did.append("stand"), use=lambda place: did.append(place))
        agent = SimpleNamespace(body=body, by_way=lambda *a: False, go=lambda at, to, now, near: did.append((to, near)),
                                once=lambda name, now, wait, act: act() or True)
        state = {"exits": [{"id": 9, "destination": "G1_7", "x": 100, "y": 50}], "exits_by_click": True}
        Agent.leave_by(agent, "G1_7", state, (60, 50), 1.0)
        self.assertEqual(did, [((100, 50), 4)])
        Agent.leave_by(agent, "G1_7", state, (97, 50), 2.0)
        self.assertEqual(did[1:], ["stand", 9])

    def test_it_walks_up_to_a_shut_gate_and_not_round_to_its_other_side(self):
        rows = ground(141, (10, 10, 60, 130), (60, 10, 130, 62), (60, 75, 130, 130))        # the wall with the gate, thicker on her side
        area, gate = AreaMap(), (100, 66)
        area.add({"rows": rows, "left": 0, "top": 0, "player_x": 100, "player_y": 120})
        self.assertLess(area.path((100, 120), gate, 0)[-2][1], 66)          # the ground nearest to it is behind it
        way = area.path((100, 120), gate, 0, 17)
        self.assertLessEqual(distance(way[-1], gate), 17)
        self.assertTrue(all(y > 70 for _, y in way))

    def test_it_knows_what_lies_behind_a_way_out(self):
        area = AreaMap()
        area.add({"rows": ground(141, (10, 60, 130, 72)), "left": 0, "top": 0, "player_x": 30, "player_y": 66})
        area.keep_off([((70, 66), 6)])
        self.assertEqual(list(area.cut_off((30, 66))), [(70, 66)])
        area.keep_off([])
        self.assertEqual(area.cut_off((30, 66)), {})

    def test_before_it_says_a_place_is_not_here_it_looks_where_it_only_passed(self):
        area = AreaMap()
        area.add({"rows": ground(141, (0, 60, 141, 80)), "left": 0, "top": 0, "player_x": 70, "player_y": 70, "seen": 62})
        area.visit((70, 70))
        area.before = {(x, y) for x in range(12) for y in range(12)}
        tried = []
        agent = SimpleNamespace(map=area, area="G1_9", exploring=None, state={"landmarks": []}, ways_taken=set(), entered=0, refused=set(), ready_at={},
                                first_time=lambda kind, what, now: tried.append(kind) or tried.count(kind) == 1)
        self.assertIsNone(area.unexplored((70, 70), NEAREST))
        self.assertTrue(Agent.look_round(agent, (70, 70), 1.0, "asinia"))
        self.assertIsNotNone(area.unexplored((70, 70), NEAREST))
        self.assertIn("look all over", tried)

    def test_it_looks_for_the_hunting_grounds_behind_the_memorial_gate(self):
        gate = {"id": 9, "kind": "gate", "type": "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoorBlocker", "x": 70, "y": 40}
        self.assertEqual(quests.through("G1_7", "G1_11", [gate]), gate)
        self.assertIsNone(quests.through("G1_7", "G1_8", [gate]))
        self.assertIsNone(quests.through("G1_7", "G1_11", []))
        area, went, looked = AreaMap(), [], []
        area.add({"rows": ground(141, (0, 0, 141, 141)), "left": 0, "top": 0, "player_x": 70, "player_y": 120, "seen": 30})
        agent = SimpleNamespace(map=area, area="G1_7", exploring=None, state={"landmarks": [gate]}, entered=5, ready_at={}, passed=None, goal="quest:crowbell",
                                quest_since=0, idle_since=None, go=lambda at, to, now, near: went.append(to), explore=lambda at, now, tell: looked.append((at, tell)))
        self.assertTrue(Agent.look_round(agent, (70, 120), 1.0, "G1_11"))
        self.assertEqual((went, looked), ([(70, 40)], []))
        self.assertTrue(Agent.look_round(agent, (70, 45), 9.0, "G1_11"))
        self.assertTrue(Agent.look_round(agent, (70, 20), 12.0, "G1_11"))       # once through she does not go back to it
        self.assertEqual((len(went), looked), (1, [((70, 45), STRAIGHT_ON), ((70, 20), STRAIGHT_ON)]))
        self.assertEqual(area.came_in, (70, 45))
        agent.passed, agent.entered = None, 6
        Agent.look_round(agent, (70, 120), 20.0, "G1_11")
        Agent.look_round(agent, (70, 120), 200.0, "G1_11")      # it cannot get there: she looks everywhere, as before
        self.assertEqual((len(went), len(looked)), (2, 3))

    def test_on_a_second_visit_it_does_not_look_where_it_looked_before(self):
        rows = ground(141, (0, 60, 141, 80))
        area, view = AreaMap(), {"rows": rows, "left": 0, "top": 0, "player_x": 70, "player_y": 70, "seen": 62}
        area.add(view)
        area.visit((70, 70))
        area.before = {(x, y) for x in range(6) for y in range(12)}
        self.assertGreater(area.unexplored((40, 70), NEAREST)[0], 100)
        area.come_back()
        self.assertTrue(area.wants((70, 70)))
        self.assertTrue(area.path((20, 70), (120, 70), 0))      # the walls are known
        self.assertIsNotNone(area.unexplored((70, 70)))         # there may be monsters again
        self.assertNotIn((5, 5), area.visited)
        self.assertIn((5, 5), area.before)

    def test_a_place_with_no_known_way_is_looked_for_on_its_side(self):
        area = AreaMap()
        area.add({"rows": ground(141, (0, 60, 141, 80)), "left": 0, "top": 0, "player_x": 70, "player_y": 70, "seen": 40})
        area.visit((70, 70))
        self.assertGreater(area.unexplored((70, 70), goal=(900, 70))[0], 90)
        self.assertLess(area.unexplored((70, 70), goal=(-900, 70))[0], 40)

    def test_an_area_without_a_note_is_looked_through_along_the_wall(self):
        self.assertEqual(quests.tell("G1_2", "G1_4"), ALONG_THE_WALL)
        self.assertEqual(quests.tell("G1_6", "roots"), STRAIGHT_ON)
        self.assertEqual(quests.tell("G1_4", "G1_6"), NEAREST)
        for way, tell in quests.TELLS.items():
            area, what = way if isinstance(way, tuple) else (way, None)
            self.assertIn(area, quests.NAMES)
            self.assertIsInstance(tell, Tell)
            self.assertTrue(what is None or what in quests.BY_ID or what in quests.GRAPH.get(area, ()), way)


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

    def test_a_goal_in_another_area_is_kept_while_there_is_no_way_to_it(self):
        world, settings = Sim(), config()
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while not agent.calibration.ready:
            agent.step(world.now)
            world.step(0.1)
        at, agent.map, agent.goal = (70, 40), AreaMap(), "area:G1_2"
        agent.map.add(two_rooms(0, False))
        agent.map.visited = {(x, y) for x in range(12) for y in range(12)}      # a town: all of it was seen
        for tenth in range(30):
            agent.go(at, (70, 110), 1000 + tenth / 10, 0)
            self.assertEqual(agent.goal, "area:G1_2")
        agent.map.add(two_rooms(4, False))
        for y in range(60, 80, 3):
            for x in range(57, 70, 3):
                agent.map.blocked[agent.map.node((x, y))] = 1020.0
        agent.go(at, (70, 110), 1010.0, 0)      # stuck in the one way there a moment ago: it goes on at once
        self.assertTrue(agent.path)

    def test_it_knows_an_area_again_by_a_far_way_out_told_at_once(self):
        def back(exits, flags=()):
            world, settings = Sim(), config()
            agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None), lambda *_, **__: None)
            agent.area, agent.maps["G1_2"] = "G1_town", AreaMap()
            known = agent.maps["G1_2"]
            known.add(two_rooms(8, False) | {"seen": 62})
            known.places, known.flags = {("G1_4", 900, 40)}, {"A"}
            state = world.state()
            agent.notice(state | {"fair": True, "area": state["area"] | {"id": "G1_2"}, "quest_flags": ["A", "Visited-G1_town", *flags],
                                  "exits": [{"destination": "G1_4", "x": x, "y": 40, "distance": x - 70} for x in exits]}, 5.0)
            return bool(agent.map.nodes)
        self.assertTrue(back([900]))
        self.assertFalse(back([]))          # a new layout: it knows none of it
        self.assertFalse(back([905]))
        self.assertFalse(back([900], ["B"]))        # a quest may have opened a gate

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
