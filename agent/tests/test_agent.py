"""py -m unittest discover -s agent/tests -t agent   (from the repository root)"""
import http.server
import json
import pathlib
import threading
import time
import tomllib
import unittest

from poe2agent.feed import Feed, FeedError
from poe2agent.guard import Blocked, Guard, judge
from poe2agent.nav import AreaMap
from poe2agent.planner import Ollama, Planner, options
from poe2agent.player import Agent
from poe2agent.sim import Sim

HERE = pathlib.Path(__file__).resolve().parent
SAMPLE = json.loads((HERE / "server_sample.json").read_text(encoding="utf-8"))     # written by the server's own AgentView


def config():
    settings = tomllib.loads((HERE.parent / "config.toml").read_text(encoding="utf-8"))
    settings["llm"]["enabled"] = False
    return settings


def serve(test, answer):
    """A local HTTP server; answer(method, path, body) -> (status, object)."""
    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            length = int(self.headers.get("Content-Length") or 0)
            status, value = answer(self.command, self.path, self.rfile.read(length))
            body = json.dumps(value).encode()
            self.send_response(status)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
        do_POST = do_GET

        def log_message(self, *_):
            pass
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    test.addCleanup(server.server_close)
    test.addCleanup(server.shutdown)
    return f"http://127.0.0.1:{server.server_port}"


def run(world, minutes, ask=None, settings=None):
    settings, events = settings or config(), []
    def log(event, **values):
        events.append({"t": round(world.now, 1), "event": event, **values})
    agent = Agent(settings, world, world, Planner(settings["llm"], log, ask), log)
    while world.now < minutes * 60:
        agent.step(world.now)
        world.step(0.1)
    return agent, events


class Playing(unittest.TestCase):
    # One test an angle, so that they can run side by side: each plays four minutes of game time.
    def clears_areas(self, seed, turn):
        agent, _ = run(Sim(seed, turn), 4)
        self.assertGreaterEqual(agent.level, 4)
        self.assertIn("G1_4", agent.memory["visits"])

    def test_clears_areas_with_the_screen_at_45_degrees(self):
        self.clears_areas(1, 45)

    def test_clears_areas_with_the_screen_at_minus_45_degrees(self):
        self.clears_areas(2, -45)

    def test_clears_areas_with_the_screen_at_135_degrees(self):
        self.clears_areas(3, 135)

    def test_clears_areas_with_the_screen_straight(self):
        self.clears_areas(4, 0)

    def test_clears_areas_with_the_screen_at_225_degrees(self):
        self.clears_areas(5, 225)

    def test_drinks_dies_respawns_and_goes_on(self):
        world = Sim(seed=2, damage=30)
        agent, events = run(world, 4)
        self.assertIn("1", {key for _, key in world.taps})
        self.assertGreater(agent.memory["deaths"], 0)
        first = next(e["t"] for e in events if e["event"] == "death")
        self.assertTrue(any(e["event"] == "area" and e["area"] != "G1_town" and e["t"] > first for e in events))

    def test_says_so_when_the_keys_move_nothing(self):
        world = Sim()
        world.move = lambda keys: None
        with self.assertRaisesRegex(RuntimeError, "WASD"):
            run(world, 2)


class Paths(unittest.TestCase):
    def test_goes_round_a_wall_and_never_through_it(self):
        rows = [["."] * 121 for _ in range(121)]
        for y in range(0, 100):
            for x in range(58, 62):
                rows[y][x] = "#"
        area = AreaMap()
        area.add({"left": 0, "top": 0, "player_x": 30, "player_y": 80, "rows": ["".join(r) for r in rows]})
        path = area.path((30, 80), (90, 80), 0)     # the other way round leaves the seen map
        self.assertTrue(path)
        self.assertTrue(all(rows[y][x] == "." for x, y in path))
        self.assertGreaterEqual(max(y for _, y in path), 99)


class ServerFormat(unittest.TestCase):
    def shape(self, value):
        if isinstance(value, dict):
            return {k: self.shape(v) for k, v in value.items()}
        if isinstance(value, list):
            return [self.shape(value[0])] if value else []
        return None

    def test_the_simulator_answers_as_the_server_does(self):
        world = Sim()
        world.enter("G1_2", None)
        simulated = world.state(1000)
        self.assertEqual(simulated.keys(), SAMPLE["state"].keys())
        for part in ("area", "player"):
            self.assertEqual(simulated[part].keys(), SAMPLE["state"][part].keys())
        for part in ("life", "mana"):
            self.assertEqual(simulated["player"][part].keys(), SAMPLE["state"]["player"][part].keys())
        self.assertEqual(simulated["player"]["flasks"][0].keys(), SAMPLE["state"]["player"]["flasks"][0].keys())
        for part in ("monsters", "exits"):
            self.assertEqual(simulated[part][0].keys(), SAMPLE["state"][part][0].keys())
        self.assertEqual(world.map(5).keys(), SAMPLE["map"].keys())

    def test_the_agent_runs_on_the_servers_own_answer_over_http(self):
        url = serve(self, lambda method, path, body: (200, SAMPLE["map" if path.startswith("/map") else "state"]))
        world = Sim()
        settings, log = config(), lambda event, **values: None
        agent = Agent(settings, Feed(url), world, Planner(settings["llm"], log), log)
        agent.step(0.0)
        self.assertEqual(len(world.keys), 1)       # it has begun to try the keys


class Goals(unittest.TestCase):
    def setUp(self):
        self.world = Sim()
        self.world.enter("G1_2", None)
        self.requests = []

    def ollama(self, content, status=200):
        def answer(method, path, body):
            self.requests.append((method, path, json.loads(body)))
            return status, {"message": {"role": "assistant", "content": content}}
        settings = config()["llm"] | {"enabled": True, "url": serve(self, answer)}
        return settings

    def decide(self, settings):
        events = []
        planner = Planner(settings, lambda event, **values: events.append((event, values)))
        state, memory = self.world.state(), {"visits": {"G1_2": 1}, "deaths": 0, "deaths_by_area": {}, "kills_here": 0, "seconds_here": 0}
        choices = options(state, False)
        self.assertIsNone(planner.start(state, choices, memory, 0.0))
        planner._thread.join(5)
        return planner.poll(state, choices, memory), events, planner

    def test_the_llm_picks_from_the_possible_goals_only(self):
        picked, events, _ = self.decide(self.ollama('{"choice": "exit:G1_4", "reason": "stronger area"}'))
        self.assertEqual(picked, "exit:G1_4")
        self.assertEqual(events[0][1]["reason"], "stronger area")
        method, path, body = self.requests[0]
        self.assertEqual((method, path), ("POST", "/api/chat"))
        self.assertEqual(body["format"]["properties"]["choice"]["enum"], ["explore", "exit:G1_town", "exit:G1_4"])
        self.assertNotIn("num_gpu", body["options"])

    def test_the_cpu_setting_keeps_the_model_off_the_gpu(self):
        self.decide(self.ollama('{"choice": "explore", "reason": ""}') | {"device": "cpu"})
        self.assertEqual(self.requests[0][2]["options"]["num_gpu"], 0)

    def test_rules_take_over_when_the_llm_fails_or_makes_something_up(self):
        for content, status in (('{"choice": "exit:Moon", "reason": ""}', 200), ("not json", 200), ("", 500)):
            with self.subTest(content=content, status=status):
                picked, events, _ = self.decide(self.ollama(content, status))
                self.assertEqual((picked, events[0][0]), ("explore", "llm_ignored"))

    def test_waits_longer_only_while_the_model_loads(self):
        settings = self.ollama('{"choice": "explore", "reason": ""}')
        llm = Ollama(settings)
        self.assertEqual(llm.timeout(), 180)
        llm.ask("", {"explore": ""})
        self.assertEqual(llm.timeout(), settings["timeout_seconds"])

    def test_a_missing_ollama_is_asked_less_and_less(self):
        settings = config()["llm"] | {"enabled": True, "url": "http://127.0.0.1:9"}
        picked, _, planner = self.decide(settings)
        self.assertEqual(picked, "explore")
        self.assertFalse(planner.due(settings["every_seconds"]))
        self.assertTrue(planner.due(settings["every_seconds"] * 2))

    def test_the_character_plays_on_while_the_llm_thinks(self):
        def slow(text, choices):
            time.sleep(1)
            return "explore", ""
        agent, _ = run(Sim(), 1.5, ask=slow, settings=config())
        self.assertGreater(agent.memory["kills_here"], 0)


class Safety(unittest.TestCase):
    LOCAL = ("127.0.0.1", 6112)

    def test_only_a_game_on_the_local_server_is_played(self):
        self.assertIsNone(judge([self.LOCAL], 6112))
        self.assertIsNone(judge([("::ffff:127.0.0.1", 6112), ("203.0.113.5", 443)], 6112))
        for connections in ([], [("203.0.113.5", 6112)], [self.LOCAL, ("203.0.113.5", 6112)], [("203.0.113.5", 20481), self.LOCAL],
                            [("127.0.0.1", 27060)], [("192.168.1.5", 6112)]):
            with self.subTest(connections=connections):
                self.assertIsNotNone(judge(connections, 6112))

    def test_the_guard_asks_again_when_another_window_comes_to_the_front(self):
        front = [1]
        guard = Guard(Sim(), 6112, lambda: front[0], lambda process: [self.LOCAL] if process == 1 else [("203.0.113.5", 6112)])
        guard.allow(0.0)
        front[0] = 2
        with self.assertRaises(Blocked):
            guard.allow(0.1)

    def test_no_key_without_the_local_server(self):
        off = Guard(Feed("http://127.0.0.1:9"), 6112, lambda: 1, lambda process: [self.LOCAL])
        with self.assertRaises(FeedError):
            off.allow(0.0)
        class Empty(Sim):
            def health(self):
                return {"server": "LocalExile2", "in_world": False}
        with self.assertRaises(Blocked):
            Guard(Empty(), 6112, lambda: 1, lambda process: [self.LOCAL]).allow(0.0)

    def test_the_feed_is_never_read_from_another_machine(self):
        for url in ("http://203.0.113.5:8790", "https://127.0.0.1:8790", "http://example.com"):
            with self.assertRaises(ValueError):
                Feed(url)


if __name__ == "__main__":
    unittest.main()
