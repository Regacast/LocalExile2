"""The game without its client: this PC's server plays one character for the agent (Game_POE2_HEADLESS=1)."""
import json
import math
import os
import pathlib
import shutil
import subprocess
import time
import traceback
import urllib.parse

from . import quests
from .feed import Feed, FeedError

ROOT = pathlib.Path(__file__).resolve().parents[2]
GATEWAY = ROOT / "src/GameServer.Gateway/bin/Release/net10.0/GameServer.Gateway.dll"
# What scripts/re/poe2/install_data.py --later-acts makes: without it the towns past Act 1 are empty and so are their areas.
LATER_DATA = [ROOT / "data/poe2" / name for name in ("monster-varieties-later.json", "monster-packs-later.json", "server-objects-later.json")]


class OfflineWorld(Feed):
    """The feed and the body in one, as sim.Sim is. The keys go to the server as directions on the map."""

    vectors = {"w": (0.0, 1.0), "s": (0.0, -1.0), "a": (-1.0, 0.0), "d": (1.0, 0.0)}

    def __init__(self, url, keys):
        super().__init__(url)
        self.keys, self.items, self.sent, self.heading, self.area = keys, [], {}, (0, 0), None
        self.at, self.world = (0, 0), None

    def state(self, radius=120):
        state = super().state(radius)
        if self.world is None:
            self.world = quests.graph(self.areas())
        state["world"] = self.world
        self.items, self.at = state["items"], (state["player"]["x"], state["player"]["y"])
        if state["area"]["id"] != self.area:
            self.area, self.sent = state["area"]["id"], {}      # a new area starts with nothing held
        return state

    def _act(self, **command):
        self._ask("POST", "/act", command)

    def _hold(self, name, value):
        if self.sent.get(name) != value:
            self._act(**{name: value})
            self.sent[name] = value

    def move(self, keys):
        self.heading = tuple(int(sum(self.vectors[k][i] for k in keys)) for i in (0, 1))
        self._hold("move", self.heading)

    def attack(self, on):
        self._hold("attack", on)

    def sprint(self, on):
        """Holds the dodge roll's key while it walks: a roll, then half as fast again."""
        self._hold("sprint", on)

    def aim(self, right, up):
        self._hold("aim", (round(right, 1), round(up, 1)))

    def click(self, right, up):
        """Picks up the item under the cursor. The offsets are the item's own cells from the player."""
        near = min(self.items, key=lambda i: math.hypot(i["x"] - self.at[0] - right, i["y"] - self.at[1] - up), default=None)
        if near:
            self._act(pick_up=near["id"])

    def tap(self, key):
        if key == self.keys["dodge"]:
            self._act(dodge=self.heading)
        else:
            self._act(flask=1 if key == self.keys["life_flask"] else 2)

    def equip(self, item, slot):
        self._act(equip=item, slot=slot)

    def identify(self, item):
        self._act(identify=item)

    def drop(self, item):
        self._act(drop=item)

    def allocate(self, node, choice):
        self._act(passive=[node, choice])

    def cut(self, uncut, name):
        self._act(cut=uncut, gem=name)

    def socket(self, support, name):
        """Puts a support gem of the bag into the socketed gem of this name."""
        self._act(socket=support, gem=name)

    def use_orb(self, orb, slot):
        self._act(orb=orb, on=slot)

    def use(self, place):
        """Clicks an NPC, a quest's object or chest, or a waypoint. The server's player follows a dialogue to its end."""
        self._act(use=place)

    def shop(self, vendor):
        """Walks up to a vendor and opens its window, after what its dialogue has for a quest."""
        self._act(shop=vendor)

    def buy(self, offer):
        self._act(buy=offer)

    def sell(self, item):
        self._act(sell=item)

    def leave_shop(self):
        self._act(leave=True)

    def use_item(self, item):
        self._act(use_item=item)

    def travel(self, area, by=None):
        self._act(travel=area, **({"by": by} if by else {}))

    def fresh(self, area):
        """The next visit to the area finds another layout, as a new instance does in the game."""
        self._act(fresh=area)

    def leave(self):
        """Stops, and has the server write the save before it is ended."""
        self.release()
        try:
            self._act(save=True)
            time.sleep(0.3)     # it writes in its next frame
        except FeedError:       # it wrote one at the last area change and every half minute since
            pass

    def respawn(self):
        self._act(respawn=True)

    def release(self):
        try:
            self.move(())
            self.attack(False)
            self.sprint(False)
        except FeedError:       # between two areas, or the server has stopped
            pass
        self.sent = {}


def switches(settings, later=None):
    """The server's switches for a run. "auto" is on when the data of the acts past the first is there."""
    later = all(path.is_file() for path in LATER_DATA) if later is None else later
    return {k: ("1" if later else "0") if v == "auto" else str(v) for k, v in settings.get("server", {}).items() if str(v) != ""}


def test_start(where, until=None, flags=""):
    """The server's variables for a test start at "AREA:LEVEL"."""
    given = [f for f in flags.split(",") if f.strip()]
    return {"Game_POE2_HEADLESS_TEST_START": where, "Game_POE2_HEADLESS_TEST_FLAGS": ",".join(quests.flags_before(where.split(":")[0], until) + given)}


class Server:
    """Starts the server for one run and stops it afterwards."""

    def __init__(self, settings, url, log_file, save, resume=False, test=None):
        """test: what a test start is made of, the server's variables from test_start()."""
        self.settings, self.url, self.log_file, self.process = settings, url, log_file, None
        self.save, self.resume, self.test, self.started = save, resume, test or {}, 0.0

    def __enter__(self):
        try:
            Feed(self.url).health()
            raise SystemExit(f"a server already answers at {self.url}: stop it first")
        except FeedError:
            pass
        if not GATEWAY.is_file():
            raise SystemExit("the server is not built: dotnet build GameServer.slnx -c Release")
        return self.start()

    def start(self, in_town=False):
        environment = os.environ | switches(self.settings)
        environment |= {"Game_POE2_HEADLESS": "1", "Game_POE2_AGENT_FEED_PORT": str(urllib.parse.urlsplit(self.url).port),
                        "Game_POE2_HEADLESS_CLASS": self.settings["class"], "Game_POE2_HEADLESS_AREA": self.settings["area"],
                        "Game_POE2_HEADLESS_SPEED": str(self.settings.get("speed", 1)), "Game_POE2_HEADLESS_SAVE": str(self.save),
                        "Game_POE2_HEADLESS_RESUME": "1" if self.resume else "", "Game_POE2_HEADLESS_RESUME_IN_TOWN": "1" if in_town else ""}
        environment |= {"Game_POE2_HEADLESS_TEST_START": "", "Game_POE2_HEADLESS_TEST_FLAGS": ""} | self.test
        node = pathlib.Path(os.environ.get("ProgramFiles", ""), "nodejs")
        if shutil.which("node") is None and node.is_dir():
            environment["PATH"] = f"{node}{os.pathsep}{environment.get('PATH', '')}"
        with self.log_file.open("ab") as output:
            self.process = subprocess.Popen(["dotnet", str(GATEWAY)], cwd=ROOT, env=environment, stdin=subprocess.DEVNULL,
                                            stdout=output, stderr=subprocess.STDOUT)
        self.started = time.monotonic()
        try:
            self.wait()
        except BaseException:
            self.__exit__()
            raise
        return self

    def again(self, in_town=False):
        """Starts it once more from its save."""
        self.__exit__()
        self.resume = self.resume or self.save.is_file()
        return self.start(in_town)

    def wait(self, seconds=240):
        """Until the character is in the world: the first area is made from the game's files."""
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            if self.process.poll() is not None:
                raise SystemExit(f"the server stopped (code {self.process.returncode}). Its log: {self.log_file}")
            try:
                if Feed(self.url).health()["in_world"]:
                    return
            except FeedError:
                pass
            time.sleep(0.5)
        raise SystemExit(f"no character in the world after {seconds} s. The server's log: {self.log_file}")

    @property
    def running(self):
        return self.process.poll() is None

    def __exit__(self, *_):
        self.process.terminate()
        try:
            self.process.wait(10)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()


class Keeper:
    """Keeps a run going: starts a server that stopped or no longer answers again from its save, and lets the agent go on after
    a fault of its own. Raises SystemExit when neither helps."""

    SILENT = 600        # seconds on the PC's clock without an answer: longer than the slowest area takes to be made
    STEADY = 600        # a server that ran this long was no quick failure
    RESTARTS = 5        # quick failures in a row; from the second on it starts in the act's town
    FAULTS = 100        # steps in a row that failed in the agent itself

    def __init__(self, server, agent, world, log, clock=time.monotonic):
        self.server, self.agent, self.world, self.log, self.clock = server, agent, world, log, clock
        self.silent, self.quick, self.faults = None, 0, 0

    def step(self, now):
        if not self.server.running:
            return self.restart(f"it stopped, code {self.server.process.returncode}")
        try:
            self.agent.step(now)
            self.silent, self.faults = None, 0
        except FeedError as why:        # the next area is being made
            if self.silent is None:
                self.silent = self.clock()
                self.log("waiting", why=str(why))
            self.world.release()
            if self.clock() - self.silent > self.SILENT:
                self.restart(f"no answer for {self.SILENT} s")
        except Exception as fault:
            self.faults += 1
            if self.faults in (1, 10):
                self.log("agent_fault", what=f"{type(fault).__name__}: {fault}", where=traceback.format_exc(limit=-4))
            if self.faults >= self.FAULTS:
                raise SystemExit(f"the agent fails at every step: {type(fault).__name__}: {fault}") from fault
            self.world.release()
            if self.faults % 10 == 0:
                self.agent.start_over()

    def restart(self, why):
        self.silent = None
        while True:
            self.quick = 1 if self.clock() - self.server.started > self.STEADY else self.quick + 1
            self.log("server_stopped", why=why, tries=self.quick)
            if self.quick > self.RESTARTS:
                raise SystemExit(f"the server failed {self.RESTARTS} times in a row. Its log: {self.server.log_file}. The save stays: {self.server.save}")
            try:
                self.server.again(in_town=self.quick > 1)
                break
            except SystemExit as failed:
                why = str(failed)
        self.world.sent = {}
        self.agent.start_over()
        self.log("server_back", save=str(self.server.save))


def newest_save(folder):
    """The last campaign's save. A test start's is only taken by its name."""
    return max(folder.glob("run-*.save.json"), key=lambda p: p.stat().st_mtime, default=None)


def keep_memory(path, memory):
    """What the agent learnt (where it died, what it could not reach), beside the character's save."""
    try:
        new = path.with_suffix(".tmp")
        new.write_text(json.dumps(memory, default=list), encoding="utf-8")
        os.replace(new, path)
    except (OSError, TypeError, ValueError):       # it plays on without
        pass


def recall(path):
    try:
        memory = json.loads(path.read_text(encoding="utf-8"))
        return memory if isinstance(memory, dict) else {}
    except (OSError, ValueError):
        return {}
