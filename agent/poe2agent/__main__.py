"""py -m poe2agent [offline|play|sim|check] [--minutes N]"""
import argparse
import collections
import json
import pathlib
import sys
import time
import tomllib
import webbrowser

from . import quests
from .feed import Feed, FeedError
from .guard import Blocked, Guard
from .planner import Ollama, Planner
from .player import Agent
from .viewer import Viewer, in_words

HOME = pathlib.Path(__file__).resolve().parent.parent


class RunLog:
    """One JSON line per event in agent/runs, and the same on the screen."""

    def __init__(self, clock, folder=HOME / "runs"):
        folder.mkdir(exist_ok=True)
        self.path, self.clock, self.start = folder / time.strftime("run-%Y%m%d-%H%M%S.jsonl"), clock, clock()
        self.file = self.path.open("a", encoding="utf-8")
        self.latest = collections.deque(maxlen=12)      # for the map page

    def __call__(self, event, **values):
        seconds = round(self.clock() - self.start, 1)
        self.file.write(json.dumps({"t": seconds, "event": event, **values}) + "\n")
        self.file.flush()
        text = f"{event:12} " + "  ".join(f"{k}={v}" for k, v in values.items())
        if words := in_words(event, values):
            self.latest.appendleft(f"{int(seconds) // 60}:{int(seconds) % 60:02} {words}")
        print(f"{seconds:8.1f}s  {text}")


def play(config, minutes):
    if sys.platform != "win32":
        sys.exit("play needs Windows, where the game runs. 'sim' works anywhere.")
    from .windows import WindowsBody, established, foreground_process
    feed = Feed(config["feed"]["url"])
    guard = Guard(feed, config["feed"]["gateway_port"], foreground_process, established)
    body, log = WindowsBody(config, guard), RunLog(time.monotonic)
    agent = Agent(config, feed, body, Planner(config["llm"], log, route=route(config)), log)
    print(f"Click on the game to start. {config['keys']['stop'].upper()} stops the agent. Log: {log.path}")
    waiting, end = None, time.monotonic() + minutes * 60 if minutes else float("inf")
    body.stop_pressed()     # forget an earlier press
    try:
        while time.monotonic() < end and not body.stop_pressed():
            started = time.monotonic()
            try:
                guard.allow(started)
                agent.step(started)
                if waiting is not None:
                    waiting = None
                    log("playing")
            except (Blocked, FeedError) as why:
                body.release()
                if str(why) != waiting:
                    waiting = str(why)
                    log("waiting", why=waiting)
                time.sleep(0.5)
            time.sleep(max(0.0, 0.1 - (time.monotonic() - started)))
    except KeyboardInterrupt:
        pass
    finally:
        body.release()
        summary(log, agent)


def route(config):
    return quests.ROUTE if config["route"]["enabled"] else None


def open_view(config, browser):
    if not config["view"]["enabled"]:
        return None
    try:
        view = Viewer(config["view"]["port"])
    except OSError as error:
        print(f"no live map: port {config['view']['port']}: {error}")
        return None
    print(f"Live map: {view.url}")
    if browser:
        webbrowser.open(view.url)
    return view


def offline(config, minutes, browser=False):
    """The agent on this PC's server without the game's window: real areas and monsters, and the map page to watch."""
    from .offline import OfflineWorld, Server
    url, speed = config["feed"]["url"], min(10, max(1, config["offline"].get("speed", 1)))
    clock = lambda: time.monotonic() * speed        # the game's, as the server runs it
    log = RunLog(clock)
    print("Starting the server. The first area takes a while.")
    with Server(config["offline"], url, log.path.with_suffix(".server.log")) as server:
        world = OfflineWorld(url, config["keys"])
        agent, view = Agent(config, world, world, Planner(config["llm"], log, route=route(config)), log), open_view(config, browser)
        print(f"Playing. Ctrl+C stops. Log: {log.path}")
        began, end, waiting = clock(), clock() + minutes * 60 if minutes else float("inf"), False
        try:
            while clock() < end and server.running:
                started = clock()
                try:
                    agent.step(started)
                    waiting = False
                except FeedError as why:        # the next area is being made
                    if not waiting:
                        log("waiting", why=str(why))
                    waiting = True
                    world.release()
                if view:
                    view.update(agent, started - began, log.latest)
                time.sleep(max(0.0, 0.1 - (clock() - started)) / speed)
            if not server.running:
                print(f"The server stopped. Its log: {server.log_file}")
        except KeyboardInterrupt:
            pass
        finally:
            summary(log, agent)
            if view:
                view.close()


def sim(config, minutes, browser=False):
    """The agent in the stand-in world. With the LLM on it runs in real time, so that the LLM's speed counts."""
    from .sim import Sim
    world = Sim()
    log = RunLog(lambda: world.now)
    agent = Agent(config, world, world, Planner(config["llm"], log, route=route(config)), log)
    view = open_view(config, browser) if config["llm"]["enabled"] else None
    pause = 0.1 if config["llm"]["enabled"] else 0
    try:
        while world.now < (minutes or 3) * 60:
            agent.step(world.now)
            world.step(0.1)
            if view:
                view.update(agent, world.now, log.latest)
            time.sleep(pause)
    except KeyboardInterrupt:
        pass
    summary(log, agent)
    if view:
        view.close()


def summary(log, agent):
    log("end", level=agent.level, areas=sorted(agent.memory["visits"]), kills=agent.memory["kills"], deaths=agent.memory["deaths"])


def check(config):
    """What works and what is missing, without pressing a key."""
    feed = Feed(config["feed"]["url"])
    try:
        health = feed.health()
        print(f"server: {health['server']}, player in the world: {health['in_world']}")
        if health["in_world"]:
            state = feed.state()
            print(f"  {state['player']['name']}, level {state['player']['level']}, in {state['area']['id']}, "
                  f"{len(state['monsters'])} monsters near")
    except FeedError as error:
        print(f"server: not reachable ({error}). Start it with Game_POE2_AGENT_FEED_PORT set.")
    if not config["llm"]["enabled"]:
        return print("LLM: off, rules choose the goals")
    choices, started = {"explore": "keep exploring", "exit:G1_4": "walk to the exit to G1_4"}, time.monotonic()
    try:
        choice, reason = Ollama(config["llm"]).ask(f"Character: level 2. Options: {choices}", choices)
        print(f"LLM: {config['llm']['model']} chose {choice!r} ({reason}) in {time.monotonic() - started:.1f} s, loading included")
    except Exception as error:
        print(f"LLM: {type(error).__name__}: {error}. Is Ollama running, and the model pulled (ollama pull {config['llm']['model']})?")


def main():
    parser = argparse.ArgumentParser(prog="poe2agent")
    parser.add_argument("mode", choices=("offline", "play", "sim", "check"))
    parser.add_argument("--minutes", type=float, default=0)
    parser.add_argument("--config", type=pathlib.Path, default=HOME / "config.toml")
    parser.add_argument("--no-llm", action="store_true")
    parser.add_argument("--no-browser", action="store_true", help="do not open the live map")
    given = parser.parse_args()
    config = tomllib.loads(given.config.read_text(encoding="utf-8"))
    config["llm"]["enabled"] &= not given.no_llm
    browser = not given.no_browser
    {"offline": lambda: offline(config, given.minutes, browser), "play": lambda: play(config, given.minutes),
     "sim": lambda: sim(config, given.minutes, browser), "check": lambda: check(config)}[given.mode]()


if __name__ == "__main__":
    main()
