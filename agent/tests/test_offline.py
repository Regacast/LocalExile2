"""The body without a game window, and the live map page."""
import http.client
import json
import unittest

from poe2agent.offline import OfflineWorld
from poe2agent.planner import Planner
from poe2agent.player import Agent
from poe2agent.sim import Sim
from poe2agent.viewer import Viewer

from .test_agent import config, serve

CONFIG = config()


class Body(unittest.TestCase):
    def setUp(self):
        self.commands = []

        def answer(method, path, body):
            self.assertEqual((method, path), ("POST", "/act"))
            self.commands.append(json.loads(body))
            return 200, {}
        self.world = OfflineWorld(serve(self, answer), CONFIG["keys"])

    def test_keys_become_commands_and_a_held_key_is_sent_once(self):
        self.world.move(("w", "d"))
        self.world.move(("w", "d"))
        self.world.attack(True)
        self.world.aim(5.04, -2)
        self.world.tap(CONFIG["keys"]["life_flask"])
        self.world.tap(CONFIG["keys"]["dodge"])
        self.world.respawn()
        self.world.move(())
        self.assertEqual(self.commands, [{"move": [1, 1]}, {"attack": True}, {"aim": [5.0, -2]}, {"flask": 1},
                                              {"dodge": [1, 1]}, {"respawn": True}, {"move": [0, 0]}])

    def test_a_click_names_the_item_it_is_on(self):
        self.world.at = 100, 100
        self.world.items = [{"id": 7, "x": 97, "y": 104}, {"id": 8, "x": 103, "y": 104}]      # as far away as each other
        self.world.click(3, 4)
        self.assertEqual(self.commands, [{"pick_up": 8}])
        self.world.items = []
        self.world.click(3, 4)
        self.assertEqual(len(self.commands), 1)

    def test_it_needs_no_calibration(self):
        agent = Agent(CONFIG, self.world, self.world, Planner(CONFIG["llm"], print), print)
        self.assertTrue(agent.calibration.ready)
        self.assertEqual(agent.calibration.screen(3, 4), (3, 4))
        self.assertEqual(set(agent.calibration.keys(-5, 5)), {"w", "a"})


class Page(unittest.TestCase):
    def setUp(self):
        self.viewer = Viewer(0)
        self.addCleanup(self.viewer.close)
        self.port = self.viewer.server.server_address[1]

    def get(self, path, host=None):
        connection = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        connection.request("GET", path, headers={"Host": host} if host else {})
        answer = connection.getresponse()
        body = answer.read()
        connection.close()
        return answer.status, body

    def test_it_shows_the_agents_view_and_the_walls_it_knows(self):
        world, events = Sim(), []
        agent = Agent(CONFIG, world, world, Planner(CONFIG["llm"], lambda *_, **__: None), lambda *_, **__: None)
        self.viewer.update(agent, 0, events)
        self.assertEqual(self.get("/view"), (200, b"{}"))
        for _ in range(100):
            agent.step(world.now)
            world.step(0.1)
        self.viewer.update(agent, 10, ["0:01 area"])
        view, ground = json.loads(self.get("/view")[1]), json.loads(self.get("/map")[1])
        self.assertEqual((view["map"], view["area"]["id"], view["events"]), (ground["key"], agent.area, ["0:01 area"]))
        rows, step = ground["map"]["rows"], ground["map"]["step"]
        x, y = view["player"]["x"], view["player"]["y"]
        near = [rows[(y - ground["map"]["low"]) // step + i][(x - ground["map"]["left"]) // step + j] for i in (0, 1) for j in (0, 1)]
        self.assertIn(".", near)
        self.assertTrue(any("#" in row for row in rows))

    def test_only_this_pc_and_only_the_page_is_served(self):
        self.assertEqual(self.get("/")[0], 200)
        self.assertEqual(self.get("/", "evil.example")[0], 403)
        self.assertEqual(self.get("/../config.toml")[0], 404)


if __name__ == "__main__":
    unittest.main()
