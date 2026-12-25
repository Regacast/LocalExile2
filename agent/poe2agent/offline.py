"""The game without its client: this PC's server plays one character for the agent (Game_POE2_HEADLESS=1)."""
import math
import os
import pathlib
import shutil
import subprocess
import time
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

    def save(self):
        self._act(save=True)

    def respawn(self):
        self._act(respawn=True)

    def release(self):
        try:
            self.move(())
            self.attack(False)
        except FeedError:       # between two areas, or the server has stopped
            pass
        self.sent = {}


def switches(settings, later=None):
    """The server's switches for a run. "auto" is on when the data of the acts past the first is there."""
    later = all(path.is_file() for path in LATER_DATA) if later is None else later
    return {k: ("1" if later else "0") if v == "auto" else str(v) for k, v in settings.get("server", {}).items() if str(v) != ""}


class Server:
    """Starts the server for one run and stops it afterwards."""

    def __init__(self, settings, url, log_file):
        self.settings, self.url, self.log_file, self.process = settings, url, log_file, None

    def __enter__(self):
        try:
            Feed(self.url).health()
            raise SystemExit(f"a server already answers at {self.url}: stop it first")
        except FeedError:
            pass
        if not GATEWAY.is_file():
            raise SystemExit("the server is not built: dotnet build GameServer.slnx -c Release")
        environment = os.environ | switches(self.settings)
        environment |= {"Game_POE2_HEADLESS": "1", "Game_POE2_AGENT_FEED_PORT": str(urllib.parse.urlsplit(self.url).port),
                        "Game_POE2_HEADLESS_CLASS": self.settings["class"], "Game_POE2_HEADLESS_AREA": self.settings["area"],
                        "Game_POE2_HEADLESS_SPEED": str(self.settings.get("speed", 1))}
        node = pathlib.Path(os.environ.get("ProgramFiles", ""), "nodejs")
        if shutil.which("node") is None and node.is_dir():
            environment["PATH"] = f"{node}{os.pathsep}{environment.get('PATH', '')}"
        with self.log_file.open("wb") as output:
            self.process = subprocess.Popen(["dotnet", str(GATEWAY)], cwd=ROOT, env=environment, stdin=subprocess.DEVNULL,
                                            stdout=output, stderr=subprocess.STDOUT)
        try:
            self.wait()
        except BaseException:
            self.__exit__()
            raise
        return self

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
