"""The live map: a page on this PC that shows what the agent sees and does. It only shows; nothing can be sent to it."""
import http.server
import json
import os
import pathlib
import threading
import urllib.parse

from . import quests

PAGE = pathlib.Path(__file__).with_name("map.html")
TRAIL = 600
NAMES = {
    "G1_town": "Clearfell Encampment", "G1_1": "The Riverbank", "G1_2": "Clearfell", "G1_3": "Mud Burrow", "G1_4": "The Grelwood",
    "G1_5": "The Red Vale", "G1_6": "The Grim Tangle", "G1_7": "Cemetery of the Eternals", "G1_8": "Mausoleum of the Praetor",
    "G1_9": "Tomb of the Consort", "G1_11": "Hunting Grounds", "G1_12": "Freythorn", "G1_13_1": "Ogham Farmlands",
    "G1_13_2": "Ogham Village", "G1_14": "The Manor Ramparts", "G1_15": "Ogham Manor",
}


def name(area):
    return NAMES.get(area, area or "Unknown area")


def in_words(event, values):
    """A log line for the page, or None for what only the log needs."""
    if event == "area":
        return f"Entered {name(values['area'])}"
    if event == "level":
        return f"Reached level {values['level']}"
    if event == "death":
        return f"Died at level {values['level']} in {name(values['area'])}"
    if event == "passive":
        return f"Took the passive {values['name']}"
    if event == "gem":
        return f"Cut {values['name']}, level {values['gem_level']}"
    if event == "equip":
        return f"Put on {values['name']}" + (f" instead of {values['instead_of']}" if values["instead_of"] else "")
    if event == "buy":
        return f"Bought {values['name']} for {values['price']} gold"
    if event == "shop" and values["saving_for_weapon"]:
        return f"Saving {values['saving_for_weapon']} gold for a better weapon"
    if event == "identify":
        return f"Identified {values['name']}"
    if event == "quest":
        return f"Quest step done: {values['name']}"
    if event == "book":
        return f"Used {values['name']}: passive points for good"
    if event == "llm_ignored":
        return "The AI gave no usable answer, so the built-in rules chose"
    if event == "goal_set":
        return goal_in_words(values["goal"])
    return None


def goal_in_words(goal):
    if goal and goal.startswith("quest:"):
        words = quests.BY_ID[goal[6:]].words
        return f"Quest: {words[0].upper()}{words[1:]}"
    if goal and goal.startswith("area:"):
        return f"Go to {name(goal[5:])} to gain levels"
    return "Choosing" if not goal else f"Go to {name(goal[5:])}" if goal.startswith("exit:") else "Explore this area"


class Viewer:
    def __init__(self, port):
        self.view, self.map, self.trail, self.trail_area = b"{}", (None, b"null"), [], None
        viewer = self

        class Handler(http.server.BaseHTTPRequestHandler):
            timeout = 10

            def do_GET(self):
                # A web page can reach this port under its own host name (DNS rebinding): only a local name is served.
                if self.headers.get("Host", "").split(":")[0].lower() not in ("127.0.0.1", "localhost"):
                    return self.answer(403, b"local requests only", "text/plain")
                path = urllib.parse.urlsplit(self.path).path
                if path == "/":
                    return self.answer(200, PAGE.read_bytes(), "text/html; charset=utf-8")
                if path == "/view":
                    return self.answer(200, viewer.view, "application/json")
                if path == "/map":
                    return self.answer(200, viewer.map[1], "application/json")
                self.answer(404, b"not found", "text/plain")

            def answer(self, status, body, kind):
                self.send_response(status)
                self.send_header("Content-Type", kind)
                self.send_header("Content-Length", str(len(body)))
                self.send_header("Cache-Control", "no-store")
                self.end_headers()
                self.wfile.write(body)

            def log_message(self, *_):
                pass

        class Server(http.server.ThreadingHTTPServer):
            daemon_threads = True
            allow_reuse_address = os.name != "nt"      # on Windows it would let two programs share the port

        self.server = Server(("127.0.0.1", port), Handler)
        self.url = f"http://127.0.0.1:{self.server.server_address[1]}/"
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def update(self, agent, seconds, events):
        """What the page shows from now, made on the agent's own thread."""
        state = agent.state
        if state is None:
            return
        player, area = state["player"], state["area"]
        at = [player["x"], player["y"]]
        if self.trail_area != area["id"]:
            self.trail, self.trail_area = [], area["id"]
        if not self.trail or abs(self.trail[-1][0] - at[0]) + abs(self.trail[-1][1] - at[1]) >= 4:
            self.trail = [*self.trail[1 - TRAIL:], at]
        key = f"{area['id']}:{agent.map.version}"
        if self.map[0] != key:
            self.map = key, json.dumps({"key": key, "map": agent.map.picture()}).encode()
        memory = agent.memory
        self.view = json.dumps({
            "map": key, "seconds": round(seconds), "name": name(area["id"]), "area": area, "player": player, "trail": self.trail, "path": agent.path[:80],
            "goal": goal_in_words(agent.goal), "why": agent.planner.reason, "deaths": memory["deaths"], "kills": memory["kills"], "areas": len(memory["visits"]),
            "monsters": [[m["x"], m["y"], m["rarity"], m["name"], m["life"] / max(1, m["maximum_life"])] for m in state["monsters"]],
            "minions": [[m["x"], m["y"], m["name"]] for m in state["minions"]],
            "gear": [g["name"] for g in state["gear"] if g["slot"]], "gems": [f"{g['name']} {g['level']}" for g in state["gems"]],
            "items": [[i["x"], i["y"], i["rarity"], i["name"]] for i in state["items"]],
            "exits": [[e["x"], e["y"], name(e["destination"])] for e in state["exits"]],
            "chests": [[c["x"], c["y"]] for c in state["chests"]],
            "objects": [[o["x"], o["y"], o["type"].rsplit("/", 1)[-1]] for o in state["objects"]],
            "landmarks": [[l["x"], l["y"], l["kind"], l["name"], l["ready"]] for l in state.get("landmarks", [])],
            "quests": [s.words for s in quests.open_steps(set(state["quest_flags"]))] if agent.quests else [],
            "events": list(events),
        }).encode()

    def close(self):
        self.server.shutdown()
        self.server.server_close()
