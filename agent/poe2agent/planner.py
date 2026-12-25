"""Picks the next goal: a small local LLM through Ollama, or plain rules when it is off or fails."""
import http.client
import json
import threading
import urllib.parse

SYSTEM = (
    "You guide a Path of Exile 2 character that explores areas in order to get as far as possible. "
    "Another program does the fighting and walking. You only choose the next goal from the options. "
    "Exploring an area gives experience and loot. Move on once the area is mostly explored or its monsters are "
    "clearly below the character's level. After several deaths, choose an easier area first. "
    'Answer with JSON: {"choice": "<option id>", "reason": "<at most 12 words>"}.'
)


def options(state, explored_out):
    """Every goal that is possible now, as id -> description."""
    area = state["area"]
    found = {}
    if not area["town"] and not explored_out:
        found["explore"] = "keep exploring this area and fight what is there"
    for exit_ in state["exits"]:
        if exit_["destination"]:
            found.setdefault(f"exit:{exit_['destination']}", f"walk to the exit to {exit_['destination']}")
    return found or {"explore": "look for a way on"}


def by_rules(state, choices, memory):
    """The goal without an LLM: explore, then the least visited area."""
    if "explore" in choices:
        return "explore"
    exits = [c for c in choices if c.startswith("exit:")]
    return min(exits, key=lambda c: (memory["visits"].get(c[5:], 0), c)) if exits else next(iter(choices))


def prompt(state, choices, memory):
    player, area = state["player"], state["area"]
    summary = {
        "area": area["id"], "area_level": area["level"], "town": area["town"],
        "character_level": player["level"], "life": f"{player['life']['current']}/{player['life']['maximum']}",
        "monsters_near": len(state["monsters"]), "kills_here": memory["kills_here"],
        "seconds_here": round(memory["seconds_here"]), "deaths_total": memory["deaths"],
        "deaths_here": memory["deaths_by_area"].get(area["id"], 0), "times_visited": memory["visits"],
        "quests": [q["objective"] for q in state["quests"][:4]],
    }
    return json.dumps({"state": summary, "options": choices}, separators=(",", ":"))


class Ollama:
    def __init__(self, settings):
        parts = urllib.parse.urlsplit(settings["url"])
        self.host, self.port = parts.hostname, parts.port or 11434
        self.settings = settings

    def ask(self, text, choices):
        run = {"num_ctx": self.settings["context"], "num_predict": 120, "temperature": 0.2}
        if self.settings["device"] == "cpu":
            run["num_gpu"] = 0
        body = {
            "model": self.settings["model"], "stream": False, "keep_alive": "30m", "options": run,
            "messages": [{"role": "system", "content": SYSTEM}, {"role": "user", "content": text}],
            "format": {
                "type": "object", "required": ["choice", "reason"],
                "properties": {"choice": {"type": "string", "enum": list(choices)}, "reason": {"type": "string"}},
            },
        }
        connection = http.client.HTTPConnection(self.host, self.port, timeout=self.settings["timeout_seconds"])
        try:
            connection.request("POST", "/api/chat", json.dumps(body), {"Content-Type": "application/json"})
            answer = connection.getresponse()
            raw = answer.read()
            if answer.status != 200:
                raise ValueError(f"Ollama answered {answer.status}: {raw[:200].decode(errors='replace')}")
            picked = json.loads(json.loads(raw)["message"]["content"])
            return picked["choice"], str(picked.get("reason", ""))[:120]
        finally:
            connection.close()


class Planner:
    """Asks in the background: the character never waits for the LLM."""

    def __init__(self, settings, log, ask=None):
        self.settings, self.log = settings, log
        self._ask = ask or (Ollama(settings).ask if settings["enabled"] else None)
        self._thread, self._result, self._asked_at, self._failures = None, None, float("-inf"), 0

    def due(self, now):
        # After failures it asks less often, so a missing Ollama costs nothing.
        wait = self.settings["every_seconds"] * min(8, 2 ** self._failures)
        return self._thread is None and now - self._asked_at >= wait

    def start(self, state, choices, memory, now):
        """Asks for a goal. Returns one at once only when there is no LLM."""
        self._asked_at = now
        if self._ask is None or len(choices) == 1:
            return by_rules(state, choices, memory)
        text, area = prompt(state, choices, memory), state["area"]["id"]

        def work():
            try:
                choice, reason = self._ask(text, choices)
                self._result = (area, choice, reason, None)
            except Exception as error:   # whatever the LLM does, the rules take over
                self._result = (area, None, "", f"{type(error).__name__}: {error}")

        self._thread = threading.Thread(target=work, daemon=True)
        self._thread.start()
        return None

    def poll(self, state, choices, memory):
        """The LLM's goal once it has answered, checked against what is possible now."""
        if self._thread is None or self._thread.is_alive():
            return None
        self._thread = None
        area, choice, reason, error = self._result
        if error is None and area == state["area"]["id"] and choice in choices:
            self._failures = 0
            self.log("goal", source="llm", choice=choice, reason=reason)
            return choice
        if error is not None:
            self._failures += 1
        self.log("llm_ignored", why=error or f"{choice!r} is not possible now")
        return by_rules(state, choices, memory)
