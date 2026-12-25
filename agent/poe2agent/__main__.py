"""py -m poe2agent [play|sim|check] [--minutes N]"""
import argparse
import json
import pathlib
import sys
import time
import tomllib

from .feed import Feed, FeedError
from .guard import Blocked, Guard
from .planner import Ollama, Planner
from .player import Agent

HOME = pathlib.Path(__file__).resolve().parent.parent


class RunLog:
    """One JSON line per event in agent/runs, and the same on the screen."""

    def __init__(self, clock, folder=HOME / "runs"):
        folder.mkdir(exist_ok=True)
        self.path, self.clock, self.start = folder / time.strftime("run-%Y%m%d-%H%M%S.jsonl"), clock, clock()
        self.file = self.path.open("a", encoding="utf-8")

    def __call__(self, event, **values):
        seconds = round(self.clock() - self.start, 1)
        self.file.write(json.dumps({"t": seconds, "event": event, **values}) + "\n")
        self.file.flush()
        print(f"{seconds:8.1f}s  {event:12} " + "  ".join(f"{k}={v}" for k, v in values.items()))


def play(config, minutes):
    if sys.platform != "win32":
        sys.exit("play needs Windows, where the game runs. 'sim' works anywhere.")
    from .windows import WindowsBody, established, foreground_process
    feed = Feed(config["feed"]["url"])
    guard = Guard(feed, config["feed"]["gateway_port"], foreground_process, established)
    body, log = WindowsBody(config, guard), RunLog(time.monotonic)
    agent = Agent(config, feed, body, Planner(config["llm"], log), log)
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


def sim(config, minutes):
    """The agent in the stand-in world. With the LLM on it runs in real time, so that the LLM's speed counts."""
    from .sim import Sim
    world = Sim()
    log = RunLog(lambda: world.now)
    agent = Agent(config, world, world, Planner(config["llm"], log), log)
    pause = 0.1 if config["llm"]["enabled"] else 0
    try:
        while world.now < (minutes or 3) * 60:
            agent.step(world.now)
            world.step(0.1)
            time.sleep(pause)
    except KeyboardInterrupt:
        pass
    summary(log, agent)


def summary(log, agent):
    log("end", level=agent.level, areas=sorted(agent.memory["visits"]), deaths=agent.memory["deaths"])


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
        choice, reason = Ollama(config["llm"]).ask(json.dumps({"state": {"area": "G1_2", "kills_here": 3}, "options": choices}), choices)
        print(f"LLM: {config['llm']['model']} chose {choice!r} ({reason}) in {time.monotonic() - started:.1f} s, loading included")
    except Exception as error:
        print(f"LLM: {type(error).__name__}: {error}. Is Ollama running, and the model pulled (ollama pull {config['llm']['model']})?")


def main():
    parser = argparse.ArgumentParser(prog="poe2agent")
    parser.add_argument("mode", choices=("play", "sim", "check"))
    parser.add_argument("--minutes", type=float, default=0)
    parser.add_argument("--config", type=pathlib.Path, default=HOME / "config.toml")
    parser.add_argument("--no-llm", action="store_true")
    given = parser.parse_args()
    config = tomllib.loads(given.config.read_text(encoding="utf-8"))
    config["llm"]["enabled"] &= not given.no_llm
    {"play": lambda: play(config, given.minutes), "sim": lambda: sim(config, given.minutes), "check": lambda: check(config)}[given.mode]()


if __name__ == "__main__":
    main()
