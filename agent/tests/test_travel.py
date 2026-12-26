"""The ways between areas and acts, and a way that turns out to be shut."""
import json
import unittest

from poe2agent import quests
from poe2agent.acts import act2
from poe2agent.offline import OfflineWorld, switches
from poe2agent.planner import Planner
from poe2agent.player import Agent

from .test_agent import config, serve
from .test_quests import ROUTE, World, state, waypoint

SERVED = [{"id": "G2_town", "connections": ["G2_1", "G2_2", "G2_2"]}, {"id": "G2_2", "connections": ["G2_town", "G2_3"]}, {"id": "G2_3", "connections": ["G2_2"]},
          {"id": "G1_town", "connections": ["G1_15"]}, {"id": "G4_town", "connections": ["G4_1_1"]}]


def goes(area, by, at=None, missing=()):
    return {"area": area, "by": by, "at": at, "missing": list(missing)}


def there(travel, **values):
    return state(**({"exits": (), "waypoints": ("G1_town",)} | values)) | {"travel": travel, "world": quests.graph(SERVED)}


class Ways(unittest.TestCase):
    def test_the_next_act_is_a_pin_of_the_town_once_the_act_before_is_done(self):
        camp = lambda *flags: there([goes("G2_1", "town", 9)], area="G1_town", town=True, landmarks=[waypoint(30)], flags=flags)
        self.assertIsNone(quests.way_to(camp(), "G2_1"))
        self.assertEqual(quests.way_to(camp("IronCountKilled"), "G2_1"), ("town", "G2_1"))
        story = act2.UNLOCKED, "RisuRevealedTraitorsPassage"
        self.assertEqual(quests.way_to(camp("IronCountKilled", *story), "G2_3"), ("town", "G2_1"))      # on through it and the caravan

    def test_the_caravan_takes_it_to_the_stop_next_to_where_it_goes(self):
        caravan = lambda *flags: there([goes("G2_1", "caravan"), goes("G2_2", "caravan")], area="G2_town", town=True, flags=("IronCountKilled", *flags))
        self.assertEqual(quests.way_to(caravan("RisuRevealedTraitorsPassage"), "G2_3"), ("caravan", "G2_2"))
        self.assertIsNone(quests.way_to(caravan(), "G2_3"))       # nobody has told it of that way yet

    def test_a_portal_is_taken_when_the_way_back_on_foot_is_long(self):
        far = lambda exits: there([goes("G1_town", "portal")], area="G1_15", exits=exits)
        self.assertEqual(quests.way_to(far(("G1_14",)), "G1_town"), ("portal", "G1_town"))
        self.assertEqual(quests.way_to(far(("G1_14",)), "G1_14"), ("exit", "G1_14"))
        back = there([goes("G1_15", "back", 5)], area="G1_town", town=True, exits=("G1_2",), flags=("GrimTangleRootsUnblocked", "BitterGuyDestroyed"))
        self.assertEqual(quests.way_to(back, "G1_14"), ("back", "G1_15"))

    def test_from_an_isle_the_way_to_another_is_the_port(self):
        self.assertEqual(quests.way_to(there([goes("G4_town", "isle"), goes("G4_town", "portal")], area="G4_1_1", waypoints=("G4_town",)), "G4_town"), ("isle", "G4_town"))

    def test_a_shut_way_and_an_area_that_was_not_made_are_not_taken(self):
        here = there([goes("G1_town", "waypoint", 9)], area="G1_4", exits=("G1_2", "G1_6"), landmarks=[waypoint(500)])
        self.assertEqual(quests.way_to(here, "G1_6"), ("exit", "G1_6"))
        # Only this area leads there: out of it, to come back to another layout.
        self.assertEqual(quests.way_to(here | {"shut": {("exit", "G1_6")}}, "G1_6"), ("exit", "G1_2"))
        self.assertIsNone(quests.way_to(here | {"closed": ["G1_6"]}, "G1_6"))

    def test_the_servers_list_fills_in_what_the_acts_files_leave_out(self):
        world = quests.graph([*SERVED, {"id": "G9_2", "connections": ["G9_1"]}])
        self.assertEqual(world["G9_1"], ("G9_2",))
        self.assertNotIn("G1_15", world["G1_town"])      # the act's own file knows better
        self.assertIn("G2_1", world["G1_town"])


class Shut(unittest.TestCase):
    def test_an_exit_behind_a_wall_is_given_up_and_reached_in_another_layout(self):
        self.reaches_the_next_layout(walled=True, patience=60)

    def test_a_gate_that_does_not_let_it_through_is_given_up_long_before_its_patience_ends(self):
        self.reaches_the_next_layout(walled=False, patience=420)

    def reaches_the_next_layout(self, walled, patience):
        world, log, settings = World(), [], config()
        settings["quests"]["patience"] = patience
        world.layout, world.asked = 0, []
        seen, enter = World.state, world.enter

        def state():
            known = [goes(a, "waypoint", world.area + "0") for a in sorted(world.known) if a != world.area]
            return seen(world) | {"travel": known + ([goes("G1_town", "portal")] if world.area != "G1_town" else [])}

        def walls():
            view = World.map(world)
            if walled and world.area == "G1_4" and world.layout == 0:
                view["rows"] = [row if view["top"] + i < 30 else "#" * len(row) for i, row in enumerate(view["rows"])]
            return view

        def travel(area, by=None):
            world.travels.append((world.area, area))
            enter(area, (5, 5))

        def fresh(area):
            world.asked.append(area)
            world.layout += 1
        world.state, world.map, world.travel, world.fresh = state, walls, travel, fresh
        if not walled:
            world.enter = lambda area, at: enter(area, at) if "G1_4" in world.asked else None
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None, route=ROUTE), lambda event, **values: log.append((event, values)))
        while world.now < 400 and world.area != "G1_5":
            agent.step(world.now)
            world.step(0.1)
            if walled and world.area == "G1_4" and "G1_4" not in world.asked:
                world.y = min(28, world.y)
        self.assertEqual(world.area, "G1_5")
        self.assertEqual([(v["by"], v["to"]) for e, v in log if e == "way_shut"], [("exit", "G1_5")])
        self.assertEqual(world.asked, ["G1_4"])


class Body(unittest.TestCase):
    def test_travel_names_its_way_and_the_state_has_the_servers_areas(self):
        asked, commands = [], []

        def answer(method, path, body):
            asked.append(path)
            if method == "POST":
                commands.append(json.loads(body))
                return 200, {}
            return 200, SERVED if path == "/areas" else {"items": [], "player": {"x": 1, "y": 2}, "area": {"id": "G1_2"}}
        world = OfflineWorld(serve(self, answer), config()["keys"])
        world.travel("G1_4")
        world.travel("G2_2", "caravan")
        world.fresh("G1_4")
        self.assertEqual(commands, [{"travel": "G1_4"}, {"travel": "G2_2", "by": "caravan"}, {"fresh": "G1_4"}])
        self.assertEqual(world.state()["world"], quests.graph(SERVED))
        world.state()
        self.assertEqual(asked.count("/areas"), 1)

    def test_the_later_acts_are_on_when_their_data_is_there(self):
        settings = config()["offline"]
        names = "Game_POE2_LATER_ACTS", "Game_POE2_QUEST_TRAVEL"
        for later, value in ((True, "1"), (False, "0")):
            self.assertEqual([switches(settings, later)[n] for n in names], [value] * 2)
        settings["server"]["Game_POE2_BUNDLES"] = ""       # one's own folder may stand there
        self.assertNotIn("Game_POE2_BUNDLES", switches(settings, True))


if __name__ == "__main__":
    unittest.main()
