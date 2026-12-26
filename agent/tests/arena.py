"""How well the agent fights: the real server session with made-up packs (tests/GameServer.Gateway.Tests/Poe2HeadlessArena.cs),
as fast as this machine can. Run it from anywhere, with other checkouts to compare with:

    python agent/tests/arena.py [--seeds 3] [--strength 1.5] [--packs wolves,boss] [--log] [--set room=8] [other checkout ...]

Build tests/GameServer.Gateway.Tests in Release first, in each checkout. For each pack it prints the deaths and the game
seconds until all are dead. The monsters are guesses of the right size: the numbers compare two versions, nothing more."""
import argparse
import copy
import json
import math
import os
import pathlib
import re
import socket
import subprocess
import sys
import time
import tomllib

PACKS = "wolves", "ancients", "mixed", "swarm", "boss"
LONGEST = 240       # game seconds a pack may take


class Wire:
    """The test process that holds the session, one line of JSON for each question."""

    def __init__(self, root):
        with socket.create_server(("127.0.0.1", 0)) as door:
            door.settimeout(120)
            self.process = subprocess.Popen(
                ["dotnet", "test", "tests/GameServer.Gateway.Tests", "-c", "Release", "--no-build", "--nologo", "--filter", "FullyQualifiedName~Poe2HeadlessArena"],
                cwd=root, env=os.environ | {"AGENT_ARENA": str(door.getsockname()[1])}, stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)
            self.link, _ = door.accept()
        self.link.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.lines = self.link.makefile("rw", encoding="utf-8", newline="\n")

    def ask(self, op, **more):
        self.lines.write(json.dumps({"op": op, **more}) + "\n")
        self.lines.flush()
        return json.loads(self.lines.readline())

    def close(self):
        self.lines.close()
        self.link.close()
        self.process.wait(30)


def play(root, packs, seeds, strength, show, settings=(), fair=True, first=1, later=False):
    """One checkout's results, a line of JSON for each fight."""
    sys.path.insert(0, str(root / "agent"))
    from poe2agent.offline import OfflineWorld
    from poe2agent.planner import Planner
    from poe2agent.player import Agent
    config = tomllib.loads((root / "agent/config.toml").read_text(encoding="utf-8"))
    config["llm"]["enabled"] = config["quests"]["enabled"] = config["shop"]["enabled"] = False
    for setting in settings:
        name, value = setting.split("=")
        config["fight"]["caster"][name] = float(value)
    wire = Wire(root)

    class World(OfflineWorld):
        def _ask(self, method, path, body=None):
            if method == "POST":
                return wire.ask("act", command=body)
            op, _, query = path.partition("?")
            if op == "/areas":
                return []
            radius = re.search(r"radius=(\d+)", query)
            return wire.ask(op.strip("/"), **({"radius": int(radius[1])} if radius else {}))

    for pack in packs:
        for seed in range(first, first + seeds):
            wire.ask("start", pack=pack, seed=seed, strength=strength, fair=fair, later=later)
            now, lowest = 0.0, 1.0

            def log(what, **more):
                if show:
                    print(f"  {now:6.1f} {what} {more}", file=sys.stderr)
                    if what == "death":
                        print("\n".join(trail[-40:]), file=sys.stderr)
            trail = []
            world = World("http://127.0.0.1:1", config["keys"])
            agent = Agent(copy.deepcopy(config), world, world, Planner(config["llm"], log, route=None), log)
            agent.choose = lambda state, now: setattr(agent, "goal", "explore")
            left = 1
            while now < LONGEST and left:
                agent.step(now)
                wire.ask("step", seconds=0.1)
                now += 0.1
                player = agent.state["player"]
                trail.append(f"{now:6.1f} life {player['life']['current']:4} mana {player['mana']['current']:3} busy {player.get('busy', 0):.1f} minions {len(agent.state['minions'])} "
                             f"raisable {agent.state['raisable']} at {player['x']},{player['y']} {dict((k, v) for k, v in world.sent.items() if k != 'aim')} "
                             f"on her {[(m['name'][:3], round(m['distance'])) for m in agent.state['monsters'] if m.get('on_you')]} "
                             f"dangers {[(d['shape'][:2], d['in'], round(d['radius'])) for d in agent.state.get('dangers', [])]}")
                lowest = min(lowest, player["life"]["current"] / player["life"]["maximum"])
                if agent.map.unexplored((player["x"], player["y"])) is None:
                    agent.map.visited.clear()
                if round(now * 10) % 10 == 0:
                    left = wire.ask("left")
                    if left is None:        # a checkout from before fair play
                        left = len(wire.ask("state", radius=1000)["monsters"])
            print(json.dumps({"pack": pack, "seed": seed, "seconds": round(now), "deaths": agent.memory["deaths"], "left": left, "lowest": round(lowest, 2)}), flush=True)
    wire.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("others", nargs="*", type=pathlib.Path)
    parser.add_argument("--seeds", type=int, default=3)
    parser.add_argument("--first", type=int, default=1, help="the first seed: settings tried on some seeds are measured on others")
    parser.add_argument("--strength", type=float, default=1.5, help="the monsters' life and damage, times this")
    parser.add_argument("--packs", default=",".join(PACKS))
    parser.add_argument("--log", action="store_true")
    parser.add_argument("--unfair", action="store_true", help="tell her all the server knows, not only what is on the screen")
    parser.add_argument("--later", action="store_true", help="with Essence Drain, and Raging Spirits and the Flame Wall that brings them")
    parser.add_argument("--set", action="append", default=[], help="another value for a setting of [fight.caster], as cast_every=1.5")
    parser.add_argument("--play", type=pathlib.Path, help=argparse.SUPPRESS)
    given = parser.parse_args()
    packs = given.packs.split(",")
    if given.play:
        return play(given.play, packs, given.seeds, given.strength, given.log, given.set, not given.unfair, given.first, given.later)
    began, roots = time.monotonic(), [pathlib.Path(__file__).resolve().parents[2], *(o.resolve() for o in given.others)]
    runs = {(root, pack): subprocess.Popen([sys.executable, __file__, "--play", root, "--packs", pack, "--seeds", str(given.seeds), "--first", str(given.first), "--strength", str(given.strength)] + ["--log"] * given.log + ["--unfair"] * given.unfair + ["--later"] * given.later + [f"--set={s}" for s in given.set],
                                           stdout=subprocess.PIPE, text=True) for root in roots for pack in packs}
    for (root, pack), run in runs.items():
        rows = [json.loads(line) for line in run.communicate()[0].splitlines()]
        if run.returncode:
            sys.exit(f"{root.name} {pack}: the run failed")
        print(f"{root.name:12} {pack:9} deaths {sum(r['deaths'] for r in rows):3} in {len(rows)} fights, seconds {[r['seconds'] for r in rows]}, "
              f"monsters left {sum(r['left'] for r in rows)}, lowest life {[r['lowest'] for r in rows]}")
    print(f"took {time.monotonic() - began:.0f} s")


if __name__ == "__main__":
    main()
