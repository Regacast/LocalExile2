"""Picks the next goal: a small local LLM through Ollama, or plain rules when it is off or fails."""
import http.client
import json
import threading
import urllib.parse

SYSTEM = (
    "You guide a Path of Exile 2 character that should get as far as possible. Another program fights and walks. "
    "You choose the next goal from the options, by the facts given with each. "
    "Several deaths in an area mean it is too hard now: leave for an easier or lower-level area. "
    "Monsters well below the character's level give almost nothing: leave for a higher-level or new area. "
    "Otherwise stay and explore while the area suits the character. A town has nothing to fight. "
    'Answer with JSON: {"reason": "<at most 15 words, from the facts>", "choice": "<option id>"}.'
)


def _suits(level, player_level):
    gap = level - player_level
    return ("far too weak for you" if gap <= -4 else "a bit weak for you" if gap <= -2 else
            "right for you" if gap <= 1 else "stronger than you")


def options(state, explored_out, memory=None):
    """Every goal that is possible now, as id -> what is known about it."""
    area, level = state["area"], state["player"]["level"]
    memory = memory or {}
    deaths, visits, levels = (memory.get(k, {}) for k in ("deaths_by_area", "visits", "levels"))

    def died(where):
        return f"you died there {deaths[where]} times" if deaths.get(where) else "no deaths there"
    found = {}
    if not area["town"] and not explored_out:
        found["explore"] = (f"stay in {area['id']}: level {area['level']}, {_suits(area['level'], level)}, "
                            f"{died(area['id'])}, {memory.get('kills_here', 0)} killed this visit")
    for exit_ in state["exits"]:
        where = exit_["destination"]
        if not where:
            continue
        if where.endswith("_town"):
            facts = "a town, nothing to fight"
        elif where in visits:
            facts = f"level {levels.get(where, '?')}, " + (f"{_suits(levels[where], level)}, " if where in levels else "") + died(where)
        else:
            facts = "new, never visited"
        found.setdefault(f"exit:{where}", f"go to {where}: {facts}")
    return found or {"explore": "look for a way on"}


def by_rules(state, choices, memory):
    """The goal without an LLM: explore, then the least visited area."""
    if "explore" in choices:
        return "explore"
    exits = [c for c in choices if c.startswith("exit:")]
    return min(exits, key=lambda c: (memory["visits"].get(c[5:], 0), c)) if exits else next(iter(choices))


def prompt(state, choices, memory):
    player, quests = state["player"], [q["objective"] for q in state["quests"][:3] if q["objective"]]
    lines = [f"Character: level {player['level']}, {memory['deaths']} deaths in all."]
    if quests:
        lines.append("Quests: " + "; ".join(quests))
    return "\n".join([*lines, "Options:", *(f"- {key} = {facts}" for key, facts in choices.items())])


class Ollama:
    def __init__(self, settings):
        parts = urllib.parse.urlsplit(settings["url"])
        self.host, self.port = parts.hostname, parts.port or 11434
        self.settings, self.loaded = settings, False

    def ask(self, text, choices):
        run = {"num_ctx": self.settings["context"], "num_predict": 120, "temperature": 0.2}
        if self.settings["device"] == "cpu":
            run["num_gpu"] = 0
        body = {
            "model": self.settings["model"], "stream": False, "think": False, "keep_alive": "30m", "options": run,
            "messages": [{"role": "system", "content": SYSTEM}, {"role": "user", "content": text}],
            "format": {
                "type": "object", "required": ["reason", "choice"],
                "properties": {"reason": {"type": "string"}, "choice": {"type": "string", "enum": list(choices)}},
            },
        }
        connection = http.client.HTTPConnection(self.host, self.port, timeout=self.timeout())
        try:
            connection.request("POST", "/api/chat", json.dumps(body), {"Content-Type": "application/json"})
            answer = connection.getresponse()
            raw = answer.read()
            if answer.status != 200:
                raise ValueError(f"Ollama answered {answer.status}: {raw[:200].decode(errors='replace')}")
            self.loaded = True
            picked = json.loads(json.loads(raw)["message"]["content"])
            return picked["choice"], str(picked.get("reason", ""))[:120]
        finally:
            connection.close()

    def timeout(self):
        # Loading the model from disk can take over a minute. The rules play until it is there.
        return self.settings["timeout_seconds"] if self.loaded else max(180, self.settings["timeout_seconds"])


class Planner:
    """Asks in the background: the character never waits for the LLM."""

    def __init__(self, settings, log, ask=None):
        self.settings, self.log = settings, log
        self.reason = ""        # the LLM's for its last goal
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
            self._failures, self.reason = 0, reason
            self.log("goal", source="llm", choice=choice, reason=reason)
            return choice
        if error is not None:
            self._failures += 1
        self.reason = ""
        self.log("llm_ignored", why=error or f"{choice!r} is not possible now")
        return by_rules(state, choices, memory)
