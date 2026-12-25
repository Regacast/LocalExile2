"""py -m unittest discover -s agent/tests -t agent   (from the repository root)"""
import http.server
import json
import math
import pathlib
import threading
import time
import tomllib
import unittest

from poe2agent import quests
from poe2agent.feed import Feed, FeedError
from poe2agent.guard import Blocked, Guard, judge
from poe2agent.nav import AreaMap
from poe2agent.planner import Ollama, Planner, by_rules, options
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


def run(world, minutes, ask=None, settings=None, route=None):
    settings, events = settings or config(), []
    def log(event, **values):
        events.append({"t": round(world.now, 1), "event": event, **values})
    agent = Agent(settings, world, world, Planner(settings["llm"], log, ask, route), log)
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


    def test_goes_far_over_unseen_ground_of_a_real_areas_size(self):
        size = 1656
        def cell(x, y):
            return "." if 0 < x < size and 0 < y < size and not (x % 160 < 100 and y % 160 < 100) else "#"
        def seen(at, radius=150):
            left, top = at[0] - radius, at[1] - radius
            return {"left": left, "top": top, "player_x": at[0], "player_y": at[1],
                    "rows": ["".join(cell(x, y) for x in range(left, at[0] + radius + 1)) for y in range(top, at[1] + radius + 1)]}
        area, at, goal, walked, slowest = AreaMap(), (1400, 770), (610, 1500), 0, 0.0
        while at != goal and walked < 4000:
            if area.wants(at):
                area.add(seen(at))
            began = time.perf_counter()
            path = area.path(at, goal, 0)
            slowest = max(slowest, time.perf_counter() - began)
            self.assertTrue(path, at)
            for step in path[:16]:
                if cell(*step) == "#" or area.wants(at):
                    break
                walked, at = walked + math.dist(at, step), step
        self.assertEqual(at, goal)
        self.assertLess(slowest, 1.0)


class Fighting(unittest.TestCase):
    def test_it_fights_on_when_running_does_not_help(self):
        world = Sim(damage=0)
        world.enter("G1_2", None)
        world.charges = [0, 0]
        agent = Agent(config(), world, world, Planner(config()["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while world.now < 60:
            world.life = 15.0       # low all the time, and nothing to drink
            for m in list(world.monsters.values())[:4]:
                m["aggro"] = True
            agent.step(world.now)
            world.step(0.1)
        self.assertGreater(agent.memory["kills"], 3)


class Route(unittest.TestCase):
    ROUTE = quests.ROUTE

    def goals(self, area, level, exits, deaths=0, explored_out=False, town=False):
        state = {"area": {"id": area, "town": town}, "player": {"level": level}, "exits": [{"destination": e} for e in exits]}
        memory = {"visits": {}, "deaths_by_area": {area: deaths}, "died_at": {area: level} if deaths else {}}
        choices = options(state, explored_out, memory, self.ROUTE)
        return by_rules(state, choices, memory, self.ROUTE), list(choices)

    def test_it_goes_on_at_the_runners_level_and_not_before(self):
        clearfell = ["G1_town", "G1_3", "G1_4"]
        self.assertEqual(self.goals("G1_town", 1, ["G1_1", "G1_2"], town=True), ("exit:G1_2", ["exit:G1_2"]))
        self.assertEqual(self.goals("G1_2", 1, clearfell), ("explore", ["explore"]))
        self.assertEqual(self.goals("G1_2", 2, clearfell), ("exit:G1_4", ["exit:G1_4", "explore"]))
        self.assertEqual(self.goals("G1_2", 1, clearfell, explored_out=True), ("exit:G1_4", ["exit:G1_4"]))

    def test_it_comes_back_from_a_side_area_and_turns_back_only_when_it_is_too_hard(self):
        self.assertEqual(self.goals("G1_3", 9, ["G1_2"])[0], "exit:G1_2")
        self.assertNotIn("exit:G1_2", self.goals("G1_4", 2, ["G1_2", "G1_5", "G1_6"], deaths=2)[1])
        self.assertIn("exit:G1_2", self.goals("G1_4", 2, ["G1_2", "G1_5", "G1_6"], deaths=3)[1])

    def test_it_does_not_go_too_early_or_straight_back_to_where_it_kept_dying(self):
        grelwood = {"area": {"id": "G1_4", "town": False}, "player": {"level": 2}, "exits": [{"destination": e} for e in ("G1_2", "G1_6")]}
        tangle = {"area": {"id": "G1_6", "town": False}, "player": {"level": 4}, "exits": [{"destination": e} for e in ("G1_4", "G1_7")]}
        self.assertEqual(list(options(grelwood, False, {}, self.ROUTE)), ["explore"])
        self.assertEqual(list(options(grelwood, True, {}, self.ROUTE)), ["exit:G1_6"])
        grelwood["player"]["level"] = 3         # one level short is too early too
        self.assertEqual(list(options(grelwood, False, {}, self.ROUTE)), ["explore"])
        died = {"deaths_by_area": {"G1_6": 3}, "died_at": {"G1_6": 4}}
        self.assertIn("exit:G1_4", options(tangle, False, died, self.ROUTE))
        grelwood["player"]["level"] = 4
        self.assertEqual(list(options(grelwood, False, died, self.ROUTE)), ["explore"])
        grelwood["player"]["level"] = tangle["player"]["level"] = 5
        self.assertEqual(next(iter(options(grelwood, False, died, self.ROUTE))), "exit:G1_6")
        self.assertNotIn("exit:G1_4", options(tangle, False, died, self.ROUTE))

    def test_killed_twice_in_a_row_it_runs_before_it_fights(self):
        world = Sim()
        agent = Agent(config(), world, world, Planner(config()["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while world.area == "G1_town" or world.now < 1:
            agent.step(world.now)
            world.step(0.1)
        for expected in (False, True):
            world.dead_at = world.now
            agent.step(world.now)
            world.dead_at = None
            agent.step(world.now)
            self.assertEqual(agent.running_until > world.now, expected)

    def test_where_the_route_ends_or_has_no_way_the_other_exits_count(self):
        self.assertEqual(self.goals("G1_4", 9, ["G1_2", "G1_5"], explored_out=True)[1], ["exit:G1_2", "exit:G1_5"])

    def test_it_plays_the_route(self):
        agent, events = run(Sim(), 4, route=self.ROUTE)
        areas = [(e["area"], e["level"]) for e in events if e["event"] == "area"]
        self.assertIn("G1_4", dict(areas))
        self.assertGreaterEqual(dict(areas)["G1_4"], 2)

    def test_an_exit_it_stands_on_is_left_and_taken_again(self):
        world = Sim()
        agent = Agent(config(), world, world, Planner(config()["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while world.area == "G1_town" or world.now < 1:
            agent.step(world.now)
            world.step(0.1)
        agent.planner.start = lambda *_: "exit:G1_town"
        agent.planner.due = lambda now: agent.goal != "exit:G1_town"
        world.monsters, until = {}, world.now + 15
        while world.area != "G1_town" and world.now < until:
            agent.step(world.now)
            world.step(0.1)
        self.assertEqual(world.area, "G1_town")


class Loot(unittest.TestCase):
    def seconds_with(self, only, taken):
        """How long it stays with six items it has walked up to."""
        world, settings = Sim(), config()
        settings["loot"]["only"] = only
        agent = Agent(settings, world, world, Planner(settings["llm"], lambda *_, **__: None), lambda *_, **__: None)
        while world.area == "G1_town" or world.now < 1:
            agent.step(world.now)
            world.step(0.1)
        world.monsters = {}
        world.items = {900 + i: ("Rusted Mace", int(world.x), int(world.y)) for i in range(6)}
        if not taken:
            world.click = lambda *_: None
        began, at = world.now, (world.x, world.y)
        while abs(world.x - at[0]) + abs(world.y - at[1]) < 12 and world.now - began < 90:
            agent.step(world.now)
            world.step(0.1)
        return world.now - began, len(world.items)

    def test_it_leaves_what_it_cannot_use(self):
        seconds, left = self.seconds_with(["Gold"], True)
        self.assertLess(seconds, 5)
        self.assertEqual(left, 6)

    def test_a_full_bag_does_not_hold_it_up(self):
        self.assertEqual(self.seconds_with([], True)[1], 0)
        self.assertLess(self.seconds_with([], False)[0], 20)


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

    def test_the_llm_is_asked_again_when_something_happens(self):
        planner = Planner(config()["llm"] | {"enabled": True}, lambda *_, **__: None, lambda text, choices: ("explore", ""))
        state, memory = self.world.state(), {"visits": {}, "deaths": 0, "deaths_by_area": {}}
        planner.start(state, {"explore": "", "exit:G1_4": ""}, memory, 0.0)
        planner._thread.join(5)
        planner.poll(state, {"explore": ""}, memory)
        self.assertFalse(planner.due(30.0))
        planner.hurry()
        self.assertTrue(planner.due(30.0))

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
