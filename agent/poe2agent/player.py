"""The fast part: walks, fights, drinks and loots, about ten times a second. No LLM in here."""
import math

from . import quests
from .build import gem_key, junk, kind, next_buy, next_gem, next_orb, next_passive, next_socket, uncut_level, unseen_rare, upgrade, worth_a_scroll
from .fight import best_way, blows, struck
from .nav import NEAREST, STEP, AreaMap, distance
from .planner import by_rules, options

KEYS = ("w", "a", "s", "d")
EXIT_REACH = 4      # the server takes an exit within 6 cells, once the character has been away from every exit
SHUN = 45           # how far she keeps from a boss she is too weak for: about where one wakes


class Calibration:
    """Which way each movement key goes on the map: pressed once each and measured."""

    def __init__(self):
        self.vectors = {}

    @property
    def ready(self):
        return len(self.vectors) == 4

    def learn(self, key, before, after):
        moved = after[0] - before[0], after[1] - before[1]
        length = math.hypot(*moved)
        if length < 3:
            return False
        opposite = {"w": "s", "s": "w", "a": "d", "d": "a"}[key]
        self.vectors[key] = moved[0] / length, moved[1] / length
        self.vectors[opposite] = -moved[0] / length, -moved[1] / length
        return True

    def keys(self, dx, dy):
        """The key or two keys that go nearest the direction."""
        def fit(combo):
            x, y = (sum(self.vectors[k][i] for k in combo) for i in (0, 1))
            return (x * dx + y * dy) / math.hypot(x, y)
        return max([("w",), ("a",), ("s",), ("d",), ("w", "a"), ("w", "d"), ("s", "a"), ("s", "d")], key=fit)

    def screen(self, dx, dy):
        """Cells to the right of the character and up from it on the screen."""
        (rx, ry), (ux, uy) = self.vectors["d"], self.vectors["w"]
        turn = rx * uy - ry * ux
        return (dx * uy - dy * ux) / turn, (rx * dy - ry * dx) / turn


class Agent:
    def __init__(self, config, feed, body, planner, log):
        self.config, self.feed, self.body, self.planner, self.log = config, feed, body, planner, log
        self.calibration = Calibration()
        self.calibration.vectors.update(getattr(body, "vectors", {}))     # a body without a screen knows its directions
        self.maps, self.map = {}, None
        self.area, self.goal, self.path, self.path_to, self.path_at = None, None, [], None, float("-inf")
        self.memory = {"visits": {}, "deaths": 0, "deaths_by_area": {}, "kills": 0, "kills_here": 0, "seconds_here": 0.0,
                       "levels": {}}
        self.level, self.alive, self.entered = None, True, 0.0
        self.shops, self.shop_kind = {}, None       # vendor -> the level its stock was seen at
        self.dear = {}          # vendor -> the gold to come back with for what it could not pay there
        self.sold, self.sales, self.unsold = {}, 0, None        # this sale's things, the sales made, the camp visit that failed to sell
        self.gambled, self.left = False, set()      # an unseen weapon is in the bag; the kinds it dropped for room here
        self.flags = None       # the quest flags when the walls were last read
        self.state = None       # the last one read, for the map page
        self.monsters, self.ready_at, self.skipped_loot = {}, {}, {}
        self.trying, self.anchor, self.sidestep = None, None, None
        self.exploring, self.exploring_since, self.exploring_for, self.explored_at = None, 0.0, 30, 0.0
        self.fleeing_until = 0.0
        self.died, self.running, self.running_until = float("-inf"), False, 0.0
        self.at_exit, self.stepping_off = None, None
        self.refused, self.raising, self.sprint, self.sprinted = set(), 0.0, False, False
        self.retreat, self.stand_until, self.stood = None, 0.0, 0.0
        self.life, self.blow = 1.0, 0.15
        self.doing, self.did, self.spent, self.last = "wait", "wait", {}, []      # what it does now, the seconds of each in this area, its last seconds alive
        self.trail = []         # where it has walked in this area, for the way back
        self.quests = config.get("quests", {}).get("enabled", False) and hasattr(body, "use")
        self.finished, self.goal_deaths, self.waiting = None, 0, {}
        self.quest_since, self.idle_since, self.way, self.last_at = 0.0, None, None, None
        self.taking, self.ways_taken = None, set()      # the stairs it went by to look at another floor
        self.rares = {}                         # the rares seen here: id -> name, the nearest she came, the last distance
        self.shunned, self.leaving = {}, None   # the bosses here she is too weak for: id -> where; and since when she runs from one
        self.faced = set()                      # those that would not let her go
        self.passed = None      # (when she entered, where to) of the last place she went through on her way (quests.through)
        self.shut, self.no_way = set(), 0       # the ways out of this area that could not be reached, and how often in a row

    def start_over(self):
        """The world it comes back to is another one: the server went on from its save, or it has lost its way."""
        self.area, self.goal, self.way, self.level, self.alive = None, None, None, None, True
        self.maps, self.ready_at, self.waiting, self.last_at = {}, {}, {}, None

    # ---- one step -------------------------------------------------------------------------------------------------

    def step(self, now):
        self.sprinted, self.sprint, self.did = self.sprint, False, self.doing
        self.doing = "wait"
        since = now - self.ready_at.setdefault("step", now)
        self.ready_at["step"] = now
        try:
            self.act(now)
        finally:
            self.spent[self.did] = self.spent.get(self.did, 0.0) + min(since, 5)
        if hasattr(self.body, "sprint"):
            self.body.sprint(self.sprint)

    def act(self, now):
        self.state = state = self.feed.state()
        state["shut"] = self.shut
        player = state["player"]
        at = player["x"], player["y"]
        self.notice(state, now)
        if state["leaving"] or not player["alive"]:
            self.body.release()
            self.trying = None
            if not player["alive"]:
                self.once("respawn", now, 3, self.body.respawn)
            return
        if state.get("quest_flags") != self.flags:      # a quest may have opened a way: what it knew of the walls may be old
            self.flags = state.get("quest_flags")
            self.map.look_again()
        if self.last_at and distance(at, self.last_at) > 30:
            self.path = []          # stairs, a lift or a portal: the way it was on is somewhere else
            if self.taking and self.took(self.last_at, state):
                back = next((l.get("via") for l in state["landmarks"] if l["id"] == self.taking[1]), None)
                self.ways_taken |= {self.taking, (self.entered, back)}      # those here only lead back to where she was
                self.map.came_in, self.exploring = at, None       # another floor: she looks for the way on from here
                self.taking, self.quest_since = None, now       # she got on
        self.last_at = at
        self.watch_rares(state)
        if self.map.wants(at):
            view = self.feed.map()
            if state.get("fair"):
                view["seen"] = min(len(view["rows"][0]) // 2, 70) - 8
            self.map.add(view)
            self.path_at = float("-inf")
        self.map.visit(at)
        self.map.flags = {f for f in state.get("quest_flags", ()) if not f.startswith("Visited-")}
        self.map.places = {(e["destination"], e["x"], e["y"]) for e in state["exits"]}
        if self.map.keep_off([((e["x"], e["y"]), 6) for e in state["exits"] if not e.get("via") and not state.get("exits_by_click")]
                          + [((l["x"], l["y"]), 3) for l in state["landmarks"] if l["kind"] == "way" and l["name"] != "Lift" and not l.get("via") and not state.get("exits_by_click")]
                          + [(where, SHUN) for where in self.shun(state).values()]):
            self.path = []          # the way she was on may lead through one of them
        if not self.trail or distance(at, self.trail[-1]) >= 10:
            self.trail = [*self.trail[-40:], at]
        if not self.calibration.ready:
            return self.calibrate(at, now)
        self.choose(state, now)
        self.drink(player, now)
        self.improve(state, now)
        if state.get("shop") is not None:
            self.doing = "trade"
            return self.trade(state, now)
        if state.get("talking"):
            self.doing = "talk"
            self.body.attack(False)
            return self.body.move(())       # the dialogue goes on by itself
        if self.leave_alone(state, at, now) or self.out_of_blast(state, at, now):
            return
        if now >= self.running_until and (self.fight(state, at, now) or self.raise_dead(state, now) or self.loot(state, at, now)):
            return
        self.body.attack(False)
        self.doing = "way"
        if not self.visit_shop(state, at, now) and not self.shopping_trip(state, at, now) and not self.visit_waypoint(state, at, now):
            self.follow_goal(state, at, now)

    def once(self, name, now, wait, act):
        """Does something at most every so many seconds."""
        if now < self.ready_at.get(name, 0):
            return False
        self.ready_at[name] = now + wait
        act()
        return True

    def notice(self, state, now):
        """Area changes, deaths, levels and kills, for the log and the planner."""
        area, player = state["area"]["id"] or "unknown", state["player"]
        if area != self.area:
            self.log("area", area=area, level=player["level"], last_area_seconds=round(now - self.entered) if self.area else 0,
                     last_area_kills=self.memory["kills_here"], spent={k: round(v) for k, v in sorted(self.spent.items(), key=lambda i: -i[1]) if v >= 1})
            self.spent = {}
            self.area, self.entered, self.path, self.monsters = area, now, [], {}
            if self.step_of_goal() is None:
                self.goal = None        # a quest goes on in the next area
            self.quest_since, self.idle_since, self.way = now, None, None
            self.sold, self.left, self.trail = {}, set(), []
            for name, nearest, _ in self.rares.values():
                self.log("rare_left", name=name, nearest=nearest, level=player["level"])
            self.shunned, self.leaving, self.faced, self.rares = {}, None, set(), {}
            if state.get("no_way_to"):
                self.log("no_way_made", area=area, to=state["no_way_to"])
            self.shut, self.no_way = set(), 0
            state["shut"] = self.shut
            self.map = self.maps.setdefault(area, AreaMap())
            # Generated areas can come back with another layout: then the walls are read again. A far way out told of at once, where
            # it was, means the same one (fair play: of a new layout she knows only what is near). What a quest did since may have moved walls.
            flags = {f for f in state.get("quest_flags", ()) if not f.startswith("Visited-")}
            if state.get("fair") and self.map.flags == flags and any((e["destination"], e["x"], e["y"]) in self.map.places and e["distance"] > 100 for e in state["exits"]):
                self.map.come_back()
            else:
                version = self.map.version
                self.map.__init__()
                self.map.version = version + 1
            self.memory["levels"][area] = state["area"]["level"]
            self.memory["visits"][area] = self.memory["visits"].get(area, 0) + 1
            self.memory["kills_here"], self.anchor, self.sidestep, self.exploring = 0, None, None, None
            self.at_exit, self.stepping_off = None, None
            self.ready_at.pop("exit", None)
            self.planner.hurry()
        self.memory["seconds_here"] = now - self.entered
        life = player["life"]["current"] / max(1, player["life"]["maximum"])
        self.blow = min(1.0, max(self.blow * 0.999, self.life - life, 0.08))      # the hardest blow lately, as a share of her life
        self.life = life
        if player["alive"] and (not self.last or now - self.last[-1][0] >= 0.5):
            after = [m for m in state["monsters"] if m["on_you"]]
            self.last = [*self.last[-11:], (round(now, 1), round(life, 2), self.did, len(after), round(min((m["distance"] for m in after), default=0)), len(state["minions"]), len(state.get("dangers", ())))]
        if self.level != player["level"]:
            if self.level is not None:
                self.log("level", level=player["level"], area=area)
                self.planner.hurry()
            self.level = player["level"]
        if self.alive and not player["alive"]:
            self.memory["deaths"] += 1
            self.memory["deaths_by_area"][area] = self.memory["deaths_by_area"].get(area, 0) + 1
            self.memory.setdefault("died_at", {})[area] = player["level"]
            # Killed again soon after coming back: what waits there is too much, so the next time it runs.
            step = self.step_of_goal()
            self.running, self.died = now - self.died < 40 and not (step and step.kind == "boss" and step.area == area), now
            if step and step.area == area:
                deaths = self.memory.setdefault("quest_deaths", {})
                deaths[step.id] = deaths.get(step.id, (0, 0))[0] + 1, player["level"]
            self.goal = None
            self.planner.hurry()
            self.log("death", area=area, level=player["level"], deaths=self.memory["deaths"],
                     near=[m["name"] for m in state["monsters"][:5]], last=self.last[-12:], blow=round(self.blow, 2))
            self.last = []
        if player["alive"] and not self.alive:
            self.trail, self.stood = [], now
            self.monsters = {}      # it came back somewhere else: those monsters are far, not dead
            self.running_until = now + 10 if self.running else 0.0
        self.alive = player["alive"]
        if self.quests:
            done = {s.id for s in quests.STEPS if quests.finished(s, set(state["quest_flags"]))}
            for step in quests.STEPS if self.finished is not None else ():
                if step.id in done - self.finished:
                    self.log("quest", name=step.words, bonus=step.bonus, level=player["level"])
                    self.quest_since = now
            self.finished = done | (self.finished or set())
            self.memory["quests"] = len(done)
        here = {m["id"]: m for m in state["monsters"]}
        # Gone while it was near: dead. One that was far off may only have left the feed's radius.
        killed = sum(1 for i, m in self.monsters.items() if i not in here and m["distance"] < 60)
        self.memory["kills_here"] += killed
        self.memory["kills"] += killed
        self.monsters = here

    # ---- the start ------------------------------------------------------------------------------------------------

    def calibrate(self, at, now):
        if self.trying is None:
            key = next((k for k in ("w", "d", "s", "a") if k not in self.calibration.vectors), None)
            tries = self.ready_at.get("tries", 0)
            if tries and tries % 4 in (2, 3):
                key = {"w": "s", "d": "a"}.get(key, key)    # a wall that way: try the opposite
            self.ready_at["tries"] = tries + 1
            if tries >= 24:
                raise RuntimeError("the character does not move: turn on WASD movement in the game's options")
            self.trying = key, at, now
            self.body.move((key,))
            return
        key, before, since = self.trying
        if now - since >= 0.5:
            if self.calibration.learn(key, before, at):
                self.ready_at["tries"] = 0
            self.body.move(())
            self.trying = None
            if self.calibration.ready:
                self.log("calibrated", keys={k: [round(v, 2) for v in xy] for k, xy in self.calibration.vectors.items()})

    # ---- goals ----------------------------------------------------------------------------------------------------

    def step_of_goal(self):
        return quests.BY_ID.get(self.goal[6:]) if self.goal and self.goal.startswith("quest:") else None

    def choose(self, state, now):
        explored_out = self.goal in (None, "explore") and self.map.unexplored((state["player"]["x"], state["player"]["y"])) is None
        choices = {}
        if self.quests:
            waiting = {step for step, until in self.waiting.items() if until > now}
            choices = quests.goals(state, explored_out, self.memory, self.planner.route, self.config["quests"]["side"], waiting)
            # A quest begun is finished first, unless it died at it or could not go on.
            if self.goal and self.goal.startswith("quest:") and self.goal_deaths == self.memory["deaths"]:
                step = self.step_of_goal()
                if step.id not in waiting and step in quests.open_steps(set(state["quest_flags"])):
                    return
            if not choices:
                # Every quest waits and all is seen here: another round, for what came since. The ways on may be closed.
                self.map.another_round()
                choices = {"explore": "look round once more, the quests cannot go on yet"}
        choices = choices or options(state, explored_out, self.memory, self.planner.route)
        picked = self.planner.poll(state, choices, self.memory)
        if self.goal is not None and self.goal not in choices:
            self.goal = None
        if picked is None and (self.goal is None or self.planner.due(now)):
            if self.planner.due(now):
                picked = self.planner.start(state, choices, self.memory, now)
            if picked is None and self.goal is None:
                picked = by_rules(state, choices, self.memory, self.planner.route)     # something to do until the LLM answers
        if picked is not None and picked != self.goal:
            self.log("goal_set", goal=picked, area=self.area)
            self.goal, self.path = picked, []
            self.goal_deaths, self.quest_since, self.idle_since, self.way = self.memory["deaths"], now, None, None

    def follow_goal(self, state, at, now):
        if self.goal is None or self.goal == "explore":
            return self.explore(at, now)
        if step := self.step_of_goal():
            return self.pursue(step, state, at, now) if step.area == self.area else self.journey(step.area, state, at, now)
        if self.goal.startswith("area:"):
            return self.journey(self.goal[5:], state, at, now)
        self.leave_by(self.goal[5:], state, at, now)

    def took(self, was, state):
        """Whether the stairs or the lift she was taking brought her here. In a fast game she also walks this far between two looks."""
        way = next((l for l in state["landmarks"] if l["id"] == self.taking[1]), None)
        return way is None or way.get("via") is not None or distance(was, (way["x"], way["y"])) <= 25

    def by_way(self, place, state, at, now):
        """Takes the stairs or the lift first when a place is on another floor. True while it does."""
        way = next((l for l in state["landmarks"] if l["id"] == place.get("via")), None)
        if way is None:
            return False
        if way["name"] == "Lift" or state.get("exits_by_click") or not self.step_off(at, [way], now):      # stairs work again once it has been away from them
            self.click(way, at, now)
        return True

    def leave_by(self, where, state, at, now):
        exits = [e for e in state["exits"] if e["destination"] == where]
        if exits and self.by_way(exits[0], state, at, now):
            return
        if exits and state.get("exits_by_click"):
            door = exits[0]["x"], exits[0]["y"]
            if distance(at, door) > EXIT_REACH + 1:
                return self.go(at, door, now, near=EXIT_REACH)
            self.body.move(())
            return self.once("exit click", now, 0.5, lambda: self.body.use(exits[0]["id"]))
        if self.step_off(at, exits, now):
            return
        if not exits:
            self.goal = None
        else:
            self.go(at, (exits[0]["x"], exits[0]["y"]), now, near=0)

    def go(self, at, target, now, near):
        """Walks to a place that may be far off."""
        looking = now < self.ready_at.get("exit", 0)
        if not looking and self.map.blocked and not self.map.path(at, target, now, near if near > 10 else 0):
            self.map.blocked.clear()        # where it got stuck a moment ago was the one way there
        if looking or not self.walk(at, target, now, near):
            # No way there on the ground seen so far: look round for a while, then try again.
            if not looking:
                self.ready_at["exit"] = now + (10 if self.map.unexplored(at, goal=target) else 2)
            goal = self.goal
            self.explore(at, now, goal=target)
            self.goal = goal if goal and goal.startswith(("quest:", "area:")) else self.goal     # all seen: it only waits

    # ---- quests ---------------------------------------------------------------------------------------------------

    def put_off(self, step, why, now, seconds):
        self.log("quest_put_off", name=step.words, why=why, seen=[(l["type"].rsplit("/", 1)[-1], l["ready"]) for l in self.state["landmarks"] if l["kind"] == step.kind][:12],
                 cut_off=[(*door, nodes) for door, nodes in self.map.cut_off(self.last_at).items() if door] if self.last_at and step.area == self.area else [],
                 not_reached=len(self.map.unreachable))
        tries = self.memory.setdefault("put_off", {})
        tries[step.id] = tries.get(step.id, 0) + 1
        if (tries[step.id] % 2 == 0 or self.state["area"]["town"]) and step.area == self.area:
            self.another_layout()       # its place may not be reached in this one
        self.waiting[step.id] = now + seconds
        self.goal, self.idle_since = None, None

    def pursue(self, step, state, at, now):
        """Does the quest's step in this area: goes to its place and fights, clicks or talks there."""
        if now - self.quest_since > self.config["quests"]["patience"]:
            return self.put_off(step, "it takes too long", now, 300)
        ready = quests.places(step, state) or [l for l in state["landmarks"] if l["kind"] == "item"]     # what a boss dropped and it left there
        if not ready:
            there = any(l["kind"] == step.kind and l["type"].endswith(step.targets) for l in state["landmarks"])
            # Of several obelisks the ones already used stay in sight: the others are still to be found.
            # A camp's places are all known from the start: who is not there now is in another copy of it, so she comes back soon.
            elsewhere = state["area"]["town"] and not there
            if state.get("fair") and not elsewhere and not (there and step.kind in ("npc", "boss")) and self.look_round(at, now, step.id):
                return
            # Una is on her way, or a boss's item is still to be picked up.
            self.idle_since = self.idle_since or now
            if now - self.idle_since > (3 if elsewhere else 20):
                soon = elsewhere and self.memory.get("put_off", {}).get(step.id, 0) < 5
                return self.put_off(step, "its place is there but not ready" if there else "its place is not in this area", now, 10 if soon else 120)
            return self.body.move(())
        self.idle_since, place = None, ready[0]
        if self.by_way(place, state, at, now):
            return
        if step.kind in ("boss", "gate", "spot") and place["kind"] != "item":
            return self.go(at, (place["x"], place["y"]), now, near=4 if step.kind == "boss" else 17 if step.id == "gate" else 10)     # the memorial gate opens within 20 cells
        self.click(place, at, now)

    def look_round(self, at, now, what=None):
        """Fair play: the place is not known yet, so it looks for it, as runners look for what it wants: an area or a quest step.
        False once all is seen, by every stair and lift it came upon too."""
        door = quests.through(self.area, what, self.state["landmarks"])
        if door and self.passed != (self.entered, what):
            where = door["x"], door["y"]
            if distance(at, where) > 6 and now < self.ready_at.setdefault(("through", self.entered, what), now + 60 + distance(at, where) / 8):
                self.go(at, where, now, near=4)
                self.idle_since = None
                return True
            self.passed, self.map.came_in, self.exploring = (self.entered, what), at, None      # from here on she looks for it
        tell, looking = quests.tell(self.area, what), self.exploring and not self.map.was_seen(self.exploring)
        new = [l for l in self.state["landmarks"] if l["kind"] == "way" and (self.entered, l["id"]) not in self.ways_taken]
        onward = quests.top_floor(self.area, what) and any(l.get("via") is None for l in new)       # up at once, not all over this floor first
        if onward or (not looking and self.map.unexplored(at, NEAREST) is None):
            if not new:
                if self.map.unreachable and self.first_time("try again", self.entered, now):
                    self.map.look_again()
                    return True
                if self.map.before and self.first_time("look all over", self.entered, now):
                    self.map.before = set()     # what she only passed on an earlier visit may hold it after all
                    self.map.version += 1
                    return True
                return False
            way = min(new, key=lambda l: l.get("via") is not None)      # one on this floor first, else the way to its floor
            way = way.get("via") or way["id"]
            self.taking, self.idle_since, self.ready_at["looked"] = (self.entered, way), None, now
            return self.by_way({"via": way}, self.state, at, now)
        goal, passed = self.goal, now - self.ready_at.get("looked", now)
        self.explore(at, now, tell)
        self.goal, self.idle_since, self.ready_at["looked"] = goal, None, now
        self.quest_since += min(passed, 1)      # patience is for the quest itself
        return True

    def click(self, place, at, now):
        """Walks up to a place and clicks it. True once it has clicked."""
        far = distance(at, (place["x"], place["y"]))
        key = "beside", self.entered, place["id"]
        beside = self.ready_at.setdefault(key, now) if far <= 25 else now
        if far > 25:
            self.ready_at.pop(key, None)        # it counts anew the next time it comes here
        if far > 7 and now - beside < 6:     # some stand in a wall: the last cells are the click's own
            self.go(at, (place["x"], place["y"]), now, near=5)
            return False
        self.anchor = None
        self.body.move(())
        self.once(("click", place["id"]), now, 2.5, lambda: self.body.use(place["id"]))
        return True

    def journey(self, target, state, at, now):
        """On to another area, by an exit or as the feed says one can travel from here."""
        if target == self.area:
            self.goal = None
            return self.body.move(())
        self.way = self.way or quests.way_to(state, target)
        if self.way is None:
            self.goal = None
            return self.body.move(())
        how, where = self.way
        if how == "look":
            if any(e["destination"] == where for e in state["exits"]):
                self.way = None
            elif not self.look_round(at, now, where):
                self.log("way_shut", area=self.area, by=how, to=where, why="all is seen and there is no way out to it")
                self.shut.add(self.way)
                self.way = None
                self.another_layout()
            return
        if how == "exit":
            place = next((e for e in state["exits"] if e["destination"] == where), None)
            return self.leave_by(where, state, at, now) if place is None or not self.lost(place, at, now) else None
        travel = next((t for t in quests.travels(state) if (t["by"], t["area"]) == (how, where)), None)
        if travel is None:      # no longer: the portal is gone, or the server could not make that area
            self.way = None
            return self.body.move(())
        place = next((l for l in state["landmarks"] if l["id"] == travel["at"]), None)
        if self.lost(place, at, now):
            return
        if place is None:
            self.body.move(())
        elif self.by_way(place, state, at, now) or not self.click(place, at, now):
            return
        go = (lambda: self.body.travel(where)) if how == "waypoint" else (lambda: self.body.travel(where, how))
        self.once("travel", now, 8.0 if how == "portal" else 1.0, go)

    def lost(self, place, at, now):
        """Whether the way it takes leads nowhere: all is seen and there is no way to the place, or it takes for ever. Then it
        is left, and the area gets another layout before the next visit."""
        since = self.ready_at.setdefault(("way", self.entered, self.way), now)
        if now < self.ready_at.get("lost", 0):
            return False
        self.ready_at["lost"] = now + 5
        nowhere = place and distance(at, (place["x"], place["y"])) > 25 and self.map.unexplored(at, goal=(place["x"], place["y"])) is None and not self.map.path(at, (place["x"], place["y"]), now)
        self.no_way = self.no_way + 1 if nowhere else 0
        key = "at way", self.entered, self.way
        if place and distance(at, (place["x"], place["y"])) <= 40:
            there = now - self.ready_at.setdefault(key, now) > 90       # it stands before it, and it does not let it through
        else:
            there = False
            self.ready_at.pop(key, None)
        if self.no_way < 3 and not there and now - since < 3 * self.config["quests"]["patience"]:
            return False
        self.log("way_shut", area=self.area, by=self.way[0], to=self.way[1], why="there is no way to it" if self.no_way >= 3 else "it does not let it through" if there else "it takes too long")
        self.shut.add(self.way)
        self.way, self.no_way = None, 0
        self.another_layout()
        return True

    def another_layout(self):
        if hasattr(self.body, "fresh"):
            self.body.fresh(self.area)

    def visit_waypoint(self, state, at, now):
        """A waypoint it has not been at yet, when it is not too far: the way back to the camp and on again."""
        if not self.quests or state["area"]["town"] or self.area in state["waypoints"] or now - self.entered > 120:
            return False
        waypoint = next((l for l in state["landmarks"] if l["kind"] == "waypoint" and not l.get("via")), None)
        if waypoint is None or waypoint["distance"] > self.config["quests"]["waypoint_within"]:
            return False
        self.go(at, (waypoint["x"], waypoint["y"]), now, near=8)
        return True

    # ---- the camp's vendors ---------------------------------------------------------------------------------------

    def visit_shop(self, state, at, now):
        """Goes to a vendor whose stock may have changed since it saw it, or with the gold for the weapon it saves for."""
        rules = self.config["shop"]
        if not rules["enabled"] or not state["area"]["town"] or not hasattr(self.body, "buy"):
            return False
        selling = any(self.sells(g) and ("sell", (self.entered, g["id"])) not in self.refused for g in self.junk(state)) and self.unsold != self.entered
        if state["player"]["gold"] < rules["from_gold"] and not selling:
            return False
        gold, level = state["player"]["gold"], state["player"]["level"]
        saving = self.memory.get("saving", 0)
        for kind in rules["vendors"]:       # in this order: the weapons first
            vendor = next((l for l in state["landmarks"] if l.get("shop") == kind), None)
            if vendor is None or kind == "Gamble" and gold < rules["gamble_from"] or not self.new_stock(kind, level) and gold < self.dear.get(kind, float("inf")) and not (kind == rules["vendors"][0] and (selling or saving and gold >= saving)):
                continue
            since = self.ready_at.setdefault(("shop", kind, self.entered, gold), now)
            if now - since > 60:            # no way to it, or its window does not open
                self.shops[kind], self.unsold = level, self.entered
                self.dear.pop(kind, None)
                self.log("shop_missed", vendor=vendor["name"])
                continue
            if distance(at, (vendor["x"], vendor["y"])) > 7 and now - since < 40:
                self.go(at, (vendor["x"], vendor["y"]), now, near=5)
            else:
                self.anchor = None
                self.body.move(())
                self.once(("click", vendor["id"]), now, 2.5, lambda: self.body.shop(vendor["id"]))
            self.shop_kind = kind
            return True
        return False

    def new_stock(self, vendor, level):
        """Whether a look at a vendor pays again: a level with better bases, flasks or boots is reached, or enough others have passed."""
        rules, seen = self.config["shop"], self.shops.get(vendor, 0)
        return self.better_stock(vendor, level) or level >= seen + rules["again_after"]

    def better_stock(self, vendor, level):
        return any(self.shops.get(vendor, 0) < mark <= level for mark in self.config["shop"]["trip_levels"])

    def shopping_trip(self, state, at, now):
        """Back to the camp by a waypoint, at the levels that sell something better, or when the bag is full of what pays for the way."""
        rules, level = self.config["shop"], state["player"]["level"]
        if not rules["enabled"] or not self.quests or state["area"]["town"] or not hasattr(self.body, "buy") or quests.act_of(self.area).TOWN not in state["waypoints"]:
            return False
        sale = sum(self.price(g) for g in [*self.junk(state), *(g for g in state["gear"] if unseen_rare(g) and state["scrolls"])] if self.sells(g))
        pays = state["player"]["gold"] + sale >= rules["return_with"] * level
        full = state["bag_free"] < rules["return_full"] and sale >= rules["return_with"] * level
        if not full and not (pays and self.better_stock(rules["vendors"][0], level)):
            return False
        waypoint = next((l for l in state["landmarks"] if l["kind"] == "waypoint" and not l.get("via")), None)
        since = self.ready_at.setdefault(("trip", self.area, level, self.sales), now)
        if waypoint is None or waypoint["distance"] > self.config["quests"]["waypoint_within"] or now - since > 90:
            return False
        if self.click(waypoint, at, now) and self.once("travel", now, 1.0, lambda: None):
            self.body.travel(quests.act_of(self.area).TOWN)
        return True

    @classmethod
    def of_offer(cls, offer):
        """What an offer is, whatever its id. Each random one is another."""
        return kind(offer["gear"]) if offer["gear"] else (offer["name"], offer["id"])

    def trade(self, state, now):
        """The vendor window is open: sells its junk, buys what is better than what it wears, then leaves."""
        self.body.attack(False)
        self.body.move(())
        if now < self.ready_at.get("trade", 0):
            return
        unseen = {g["id"] for g in state["gear"] if unseen_rare(g) and ("identify", (self.entered, g["id"])) not in self.refused}
        if unseen and state["scrolls"] and now - self.ready_at.setdefault(("unseen", self.entered, len(unseen)), now) < 5:
            return          # improve() reads the scrolls: what is seen sells for more
        refused = {what for kind, what in self.refused if kind == "buy"}
        offers = [o for o in state["shop"] if self.of_offer(o) not in refused]
        scroll = min((o["gold"] for o in offers if o["name"] == "Scroll of Wisdom"), default=float("inf"))
        for item in self.junk(state):
            if item["id"] in unseen and state["player"]["gold"] >= scroll:
                continue        # it buys a scroll for it here
            if self.sells(item) and self.first_time("sell", (self.entered, item["id"]), now):      # another area counts the ids anew
                self.sold[item["id"]] = item["sells"]
                self.ready_at["trade"] = now + 0.3
                return self.body.sell(item["id"])
        if self.sold:
            self.log("sold", things=len(self.sold), gold=sum(self.sold.values()), now=state["player"]["gold"], level=state["player"]["level"])
            self.sold, self.sales = {}, self.sales + 1
        self.ready_at["trade"] = now + 1
        player = state["player"]
        offer, self.memory["saving"] = next_buy(offers, state["gear"], player["gold"], self.gear_rules(state), self.config["shop"],
                                                 0 if self.shop_kind == self.config["shop"]["vendors"][0] else self.memory.get("saving", 0), state["scrolls"])
        if offer is None:
            self.shops[self.shop_kind] = player["level"]
            better, _ = next_buy([o for o in offers if o["gear"]], state["gear"], 1e9, self.gear_rules(state), self.config["shop"])
            self.dear[self.shop_kind] = max(better["gold"], 2 * player["gold"]) if better else float("inf")
            self.log("shop", vendor=self.shop_kind, gold=player["gold"], saving_for_weapon=self.memory["saving"], level=player["level"])
            return self.body.leave_shop()
        if self.first_time("buy", self.of_offer(offer), now):
            self.log("buy", name=offer["name"], rarity=offer["gear"]["rarity"] if offer["gear"] else None, price=offer["gold"], gold=player["gold"],
                     level=player["level"])
            self.gambled = self.gambled or offer["name"] in self.config["shop"]["gamble"]
            self.body.buy(offer["id"])

    def step_off(self, at, exits, now):
        """An exit the character came in by only works again after it has walked away from it."""
        if self.stepping_off and (distance(at, self.stepping_off[0]) < 4 or now > self.stepping_off[1]):
            self.stepping_off = None
        if not self.stepping_off:
            if not exits or distance(at, (exits[0]["x"], exits[0]["y"])) > EXIT_REACH:
                self.at_exit = None
                return False
            self.at_exit = self.at_exit or now
            # The server wants more than 12 cells along x or y, and it stops 4 short of the place.
            clear = (self.map.away(at, 26) or self.map.away(at, 18)) if now - self.at_exit > 1 else None
            if clear is None:
                return False
            self.at_exit, self.stepping_off, self.path = None, (clear, now + 8), []
        return self.walk(at, self.stepping_off[0], now)

    def explore(self, at, now, tell=None, goal=None):
        self.doing = "look"
        if now - self.explored_at > 0.5:        # it fought or looted: that is no sign of a place it cannot reach
            self.exploring_since += now - self.explored_at
        self.explored_at = now
        if self.exploring is None or distance(at, self.exploring) < 8 or self.map.was_seen(self.exploring) or now - self.exploring_since > self.exploring_for:
            if self.exploring and distance(at, self.exploring) >= 8 and not self.map.was_seen(self.exploring):
                self.map.give_up(self.exploring)       # half a minute and more for a far one was not enough to get there
            self.exploring, self.exploring_since = self.map.unexplored(at, tell, goal), now
            self.exploring_for = 30 + (max(0, distance(at, self.exploring) - 100) / 15 if self.exploring else 0)
            if self.exploring is None:
                self.goal = None
                return self.body.move(())
        if not self.walk(at, self.exploring, now):
            if self.map.blocked:        # only where it got stuck a moment ago is in the way: a gap is the one way there
                return self.map.blocked.clear()
            self.map.give_up(self.exploring)
            self.exploring = None

    def walk(self, at, target, now, near=2, sprint=None):
        """One step of the way to a cell. False when there is no way."""
        target = tuple(target)
        if self.sidestep and now < self.sidestep[1]:
            self.body.move(self.sidestep[0])
            return True
        moved = self.path_to is None or distance(self.path_to, target) > 6
        if not self.path or moved or now - self.path_at > 4:
            self.path, self.path_to, self.path_at = self.map.path(at, target, now, near if near > 10 else 0) or [], target, now
            if not self.path:
                self.body.move(())
                return False
        while len(self.path) > 1 and distance(at, self.path[0]) < 4:
            self.path.pop(0)
        # Straight to the farthest place of the next ones it sees: fewer turns, and none is run past.
        ahead = next((k for k in range(min(len(self.path) - 1, 14), 0, -1) if distance(at, self.path[k]) < 45 and self.map.sees(at, self.path[k])), 0)
        del self.path[:ahead]
        if distance(at, target) <= near:
            self.body.move(())
            return True
        # Stuck: the walls are not the only thing in the way.
        if self.anchor is None or distance(self.anchor[0], at) > 3:
            self.anchor = at, now
        elif now - self.anchor[1] > 1.2:
            self.map.blocked[self.map.node(self.path[0])] = now + 10
            side = self.calibration.keys(at[1] - self.path[0][1], self.path[0][0] - at[0])
            self.sidestep, self.anchor, self.path = (side, now + 0.4), None, []
            self.body.move(side)
            return True
        self.body.move(self.calibration.keys(self.path[0][0] - at[0], self.path[0][1] - at[1]))
        left = distance(at, self.path[0]) + STEP * len(self.path)
        self.sprint = left > (8 if self.sprinted else 30) and (sprint or not any(m["distance"] < (60 if m["on_you"] else 48) for m in self.state["monsters"]))
        return True

    # ---- gear, passives and gems ----------------------------------------------------------------------------------

    def improve(self, state, now):
        """Puts on what is better, spends the points and cuts the gems, one thing at a time. Only a body that can."""
        if not hasattr(self.body, "equip") or now < self.ready_at.get("improve", 0):
            return
        self.ready_at["improve"] = now + 0.35
        level = state["player"]["level"]
        book = next(iter(state.get("quest_items", ())), None)
        if book and self.first_time("quest_item", book["name"], now):
            self.log("book", name=book["name"], level=level)
            return self.body.use_item(book["id"])
        passive = next_passive(state["passives"], self.config["passives"], {what for kind, what in self.refused if kind == "passive"})
        if passive:
            name = next(n["name"] for n in state["passives"]["nodes"] if n["id"] == passive[0])
            if self.first_time("passive", passive[0], now):
                self.log("passive", name=name, level=level)
                return self.body.allocate(*passive)
        socket = next_socket(state.get("supports", ()), state["gems"], self.config["gems"], {what for name, what in self.refused if name == "socket"})
        if socket:
            support = next(s["name"] for s in state["supports"] if s["id"] == socket[0])
            if self.first_time("socket", (support, socket[1]), now):
                self.log("socket", support=support, gem=socket[1], level=level)
                return self.body.socket(*socket)
        spirit = state["player"].get("spirit", {"current": 0})["current"]
        gem = next_gem(state["uncut"], state["gems"], level, self.config["gems"], spirit, {what for name, what in self.refused if name == "gem"})
        if gem:
            uncut = next(u for u in state["uncut"] if u["id"] == gem[0])
            if self.first_time("gem", gem_key(uncut, gem[1]), now):
                self.log("gem", name=gem[1], gem_level=uncut["level"], level=level)
                return self.body.cut(*gem)
        spare = self.junk(state)
        unknown = next((g for g in state["gear"] if not g["identified"] and g not in spare and ("identify", (self.entered, g["id"])) not in self.refused), None)
        if unknown and state["scrolls"] and self.first_time("identify", (self.entered, unknown["id"]), now):
            self.log("identify", name=unknown["name"], rarity=unknown["rarity"])
            self.gambled = False
            return self.body.identify(unknown["id"])
        # What comes off is dropped, which the game allows nowhere in a town; and nobody changes in a fight.
        if state["area"]["town"] or any(m["distance"] < 30 for m in state["monsters"]):
            return
        for orb, item in next_orb(state.get("orbs", ()), state["gear"], level, self.config["gear"]):
            if self.once(("orb", orb["kind"], kind(item)), now, 1e9, lambda: self.body.use_orb(orb["id"], item["slot"])):       # one that did nothing is not used on it again
                return self.log("orb", name=orb["name"], on=item["name"], level=level)
        worn = {g["slot"]: g for g in state["gear"] if g["slot"]}
        for item in state["gear"]:
            slot = None if item["slot"] else upgrade(item, worn, self.gear_rules(state))
            if slot and self.first_time("gear", kind(item), now):
                self.log("equip", name=item["name"], rarity=item["rarity"], slot=slot, level=level,
                         instead_of=worn[slot]["name"] if slot in worn else None)
                return self.body.equip(item["id"], slot)
            # What is worth nothing to it or a vendor does not stay: the bag is small.
            if item in spare and not self.sells(item) and self.once(("drop", item["id"]), now, 30, lambda: self.body.drop(item["id"])):
                return

    def gear_rules(self, state):
        """[gear], with the resistances that still help and the weights of armour and the like: none where the server does not
        count them (its combat rules are off)."""
        rules = self.config["gear"]
        if state["player"].get("resists"):
            rules = rules | {"weights": rules["weights"] | rules["weights_in_combat"]}
        needed = rules["resist_to"] + (rules["resist_later"] if state["area"].get("act", 1) > 3 else 0) if state["player"].get("resists") else 0
        return rules | {"resist_needed": needed}

    def first_time(self, kind, what, now):
        """Whether to try it. What the server did not take after three tries is left alone."""
        tries = self.ready_at.get(("tries", kind, what), 0) + 1
        self.ready_at["tries", kind, what] = tries
        if tries <= 3:
            return True
        if (kind, what) not in self.refused:
            self.refused.add((kind, what))
            self.log("refused", kind=kind, what=str(what))
        return False

    def raise_dead(self, state, now):
        """Once the fight is over: Bone Constructs from what lies there, for the next one."""
        if state["area"]["town"] or state["raisable"] < self.config["fight"]["raise_at"] or now < self.ready_at.get("raise", 0):
            self.raising = 0.0
            return False
        self.doing, self.raising = "raise", self.raising or now
        if now - self.raising > 3:
            self.ready_at["raise"] = now + 10
        self.body.move(())
        self.body.aim(0, 0)
        self.body.attack(True)
        return True

    # ---- fighting, flasks, loot -----------------------------------------------------------------------------------

    def drink(self, player, now):
        rules = self.config["fight"]
        for pool, slot in (("life", 1), ("mana", 2)):
            full = max(1, player[pool]["maximum"])
            flask = next((f for f in player["flasks"] if f["slot"] == slot), None)
            if player[pool]["current"] / full < rules[f"{pool}_flask_below"] and (
                    flask is None or flask["charges"] >= flask["charges_per_use"]):
                self.once(f"{pool}_flask", now, 2.5, lambda pool=pool: self.body.tap(self.config["keys"][f"{pool}_flask"]))

    def fight(self, state, at, now):
        rules, player = self.config["fight"], state["player"]
        # A wand's spell is used from afar, any other weapon next to the monster.
        caster = any(g["slot"] == "weapon" and "spell_hit" in g["stats"] for g in state["gear"])
        rules = rules | rules["caster"] if caster else rules
        # On the way to an exit it runs past what does not stand in the way.
        step = self.step_of_goal()
        # Where a quest is done it fights its way: what it runs past there would gather at the quest's place.
        notice = rules["notice"] if self.goal == "explore" or step and step.area == self.area else rules["notice_running"]
        near = [m for m in state["monsters"] if m["distance"] <= notice
                and self.skipped_loot.get(m["id"], 0) <= now and m["id"] not in self.shunned]
        if not near or state["area"]["town"]:
            self.fleeing_until = 0.0
            return False
        target = min(near, key=lambda m: m["distance"] - (8 if m["aggro"] else 0))
        away = at[0] - target["x"], at[1] - target["y"]
        if self.flee(state, at, near, away, rules, caster, now):
            return True
        if caster and "dangers" in state and self.stand_clear(state, at, target, rules, now):
            return True
        if target["distance"] > rules["reach"] or caster and not self.map.sees(at, (target["x"], target["y"]), walking=False):
            self.doing = "to monster"
            self.body.attack(False)
            if not self.walk(at, (target["x"], target["y"]), now):
                self.skipped_loot[target["id"]] = now + 15     # behind a wall
                return False
            if len(self.path) * STEP > max(60, 3 * target["distance"]):
                self.skipped_loot[target["id"]], self.path = now + 15, []      # a long way round
                return False
            return True
        self.doing, self.anchor = "cast", None
        self.body.aim(*self.calibration.screen(-away[0], -away[1]))
        self.body.attack(True)
        back = not caster and any(away) and target["distance"] < rules["keep_distance"]
        self.body.move(self.calibration.keys(*away) if back else ())
        return True

    def shun(self, state):
        """The bosses seen here whose quest is for a higher level than hers, and that are not her goal: she walks round them."""
        flags, level = set(state.get("quest_flags", ())), state["player"]["level"]
        ends = tuple(end for s in quests.STEPS if s.kind == "boss" and s.area == self.area and s.id != (self.goal or "")[6:]
                     and quests.needed_level(s, self.memory) > level and not quests.finished(s, flags) for end in s.targets)
        if not ends:
            self.shunned = {}
        for m in state["monsters"] if ends else ():
            if m["type"].endswith(ends) and m["id"] not in self.faced:
                where = round(m["x"]), round(m["y"])
                if m["id"] not in self.shunned:
                    self.log("too_strong", name=m["name"], level=level)
                    self.path = []
                if distance(self.shunned.get(m["id"], (-1e9, 0)), where) > 8:
                    self.shunned[m["id"]] = where
        return self.shunned

    def leave_alone(self, state, at, now):
        """A boss she is too weak for has seen her: away from it the way she came. When that does not end it, she fights."""
        after = [m for m in state["monsters"] if m["id"] in self.shunned and m["on_you"] and m["distance"] < SHUN + 30]
        if not after:
            self.leaving = None
            return False
        self.leaving = self.leaving if self.leaving is not None else now
        if now - self.leaving > 25:
            self.faced.update(self.shunned)
            self.shunned = {}
            return False
        boss = min(after, key=lambda m: m["distance"])
        self.doing = "leave alone"
        self.body.attack(False)
        back = next((p for p in reversed(self.trail) if distance(p, (boss["x"], boss["y"])) > SHUN + 40), None)
        if back is None or not self.walk(at, back, now, sprint=True):
            self.body.move(self.calibration.keys(at[0] - boss["x"], at[1] - boss["y"]))
        return True

    def out_of_blast(self, state, at, now):
        """The ground marked for a wide blast: out of it the nearest way, whatever else goes on. The small ones stand_clear steps away from."""
        speed = self.config["fight"]["caster"]["speed"]
        wide = [d for d in state.get("dangers", ()) if d["shape"] == "circle" and d["radius"] > 12 and d["in"] > 0]
        over = [d for d in wide if struck(d, at, d["in"])]
        if not over:
            return False
        ways = []
        for k in range(16):
            x, y = math.cos(k * math.pi / 8), math.sin(k * math.pi / 8)
            far = next((f for f in range(4, 64, 4) if not any(struck(d, (at[0] + x * f, at[1] + y * f), d["in"]) for d in wide)), None)
            there = at[0] + x * (far or 0), at[1] + y * (far or 0)
            if far and self.map.clear(at, there):
                woken = sum(not m["aggro"] and distance(there, (m["x"], m["y"])) < 30 for m in state["monsters"])
                ways.append((far + 3 * woken, x, y, far))
        soon = min(d["in"] for d in over)
        if not ways or min(ways)[3] / (1.5 * speed) > soon + 0.1:
            return False            # no way out in time: better to fight on
        _, x, y, far = min(ways)
        self.doing, self.path = "out of blast", []
        self.body.attack(False)
        self.body.move(self.calibration.keys(x * far, y * far))
        self.sprint = far / speed > soon - 0.4
        if state["player"]["busy"] > 0.2 and self.sprint and self.once("roll", now, 1.0, lambda: None):
            self.body.tap(self.config["keys"]["dodge"])         # a roll breaks off a cast
        return True

    def flee(self, state, at, near, away, rules, caster, now):
        """Little life left: back the way it came, where nothing sleeps, until a flask has worked."""
        life = state["player"]["life"]["current"] / max(1, state["player"]["life"]["maximum"])
        close = [m for m in near if m["distance"] < (30 if caster else 12) and (m.get("on_you", True) or m["distance"] < 12)]
        if life < rules["dodge_below"] and len(close) >= (1 if caster else 2) and self.once("flee", now, rules["flee_again"], lambda: None):
            self.fleeing_until = now + rules["flee_seconds"]
        if now >= self.fleeing_until or not any(away) or life > rules["flee_until"]:
            self.fleeing_until = min(self.fleeing_until, now)
            return False
        self.doing = "flee"
        self.body.attack(False)
        back = next((p for p in reversed(self.trail) if distance(p, at) >= 60 and all(distance(p, (m["x"], m["y"])) > 25 for m in near)), None) if caster else None
        if back is None or not self.walk(at, back, now, sprint=True):
            self.body.move(self.calibration.keys(*away))
            self.once("dodge", now, 1.0, lambda: self.body.tap(self.config["keys"]["dodge"]))
        return True

    def stand_clear(self, state, at, target, rules, now):
        """A caster keeps off: it goes on casting while nothing can strike it before the cast is over, and else goes where least does."""
        player = state["player"]
        life, full = player["life"]["current"] + player["energy_shield"]["current"], max(1, player["life"]["maximum"])
        coming = blows(state["monsters"], state["dangers"], at)
        free = coming[0] if coming else 9.0

        def left(seconds):
            """The share of her life left if she stands here so long, by the hardest blow she knows."""
            return (life - self.blow * full * sum(t < seconds for t in coming)) / full
        # A blow is worth a cast now and then: without one she would only run.
        risk = now - self.stood >= rules["cast_every"] and left(rules["cast_seconds"]) > rules["risk_down_to"]
        if now < self.stand_until or free >= rules["cast_seconds"] or risk:
            if now >= self.stand_until:
                self.stand_until = now + min(rules["cast_seconds"], max(0.2, free - 0.1))
            self.stood, self.retreat = now, None
            return False
        # Too many for her walk to get away from: she rolls and sprints, farther, and stands still for none of them.
        crowd = sum(m["on_you"] and m["distance"] < 30 for m in state["monsters"]) >= rules["crowd"]
        steps = rules | rules["crowded"] if crowd else rules
        way = best_way(at, state, steps["speed"], self.map.clear, steps, (target["x"], target["y"]), self.retreat)
        if way is None:
            return False
        self.sprint = crowd
        self.doing, self.retreat = "step clear", way
        self.body.attack(False)
        self.body.move(self.calibration.keys(*way))
        if player["busy"] > 0.2 and left(player["busy"] + 0.3) < rules["roll_below"] and self.once("roll", now, 1.0, lambda: None):
            self.body.tap(self.config["keys"]["dodge"])         # a roll breaks off a cast
        return True

    def wants(self, item, state):
        """Gear it would put on, uncut gems it has a use for, and scrolls to see what the better gear is."""
        if not hasattr(self.body, "equip"):
            return False
        if item["name"] == "Scroll of Wisdom":
            return state["scrolls"] < 10
        if item["name"] in self.config["gear"]["orb_names"]:
            return True
        uncut = uncut_level(item["name"])
        if uncut and self.config["gems"]["enabled"]:
            return self.wants_uncut(*uncut, item["id"], state)
        worn = {g["slot"]: g for g in state["gear"] if g["slot"]}
        if item["gear"] and not item["gear"]["identified"]:
            waiting = sum(not g["identified"] and worth_a_scroll(g, worn, self.gear_rules(state)) for g in state["gear"])
            return state["scrolls"] > waiting and worth_a_scroll(item["gear"], worn, self.gear_rules(state))
        return item["gear"] is not None and ("gear", kind(item["gear"])) not in self.refused and \
            upgrade(item["gear"], worn, self.gear_rules(state)) is not None

    def wants_uncut(self, kind, level, id, state):
        if any(u["level"] == level and u.get("kind", "skill") == kind for u in state["uncut"]):
            return False        # one of them waits already
        if kind == "support":
            return any(g.get("sockets") for g in state["gems"])
        # What it could become that stays on the feed only says in the bag: a spirit gem is worth a look, and any while there is Spirit for a minion.
        have = {g["name"] for g in state["gems"]}
        if state["player"].get("spirit", {"current": 0})["current"] >= 40 and any(new["name"] not in have and level >= new["from"] for new in self.config["gems"]["persistent"]):
            return True
        return kind == "spirit" or next_gem([{"id": id, "level": level, "required_level": 0}], state["gems"], 0, self.config["gems"]) is not None

    def sells(self, item):
        """Whether it carries a thing it would not wear to the camp for the gold."""
        rules = self.config["shop"]
        return rules["enabled"] and hasattr(self.body, "sell") and item is not None and \
            self.price(item) >= max(rules["sell_from"], rules["sell_per_level"] * (self.level or 1)) and rules["sell_from"] > 0

    def price(self, item):
        """What a vendor may pay for it: for a rare, once a scroll has shown it."""
        return max(item["sells"], self.config["shop"]["unseen_rare"] if unseen_rare(item) and item["sells"] else 0)

    def junk(self, state):
        worn = {g["slot"]: g for g in state["gear"] if g["slot"]}
        return junk(state["gear"], worn, self.gear_rules(state), state["scrolls"], self.gambled, {what for name, what in self.refused if name == "gear"})

    def make_room(self, state):
        """The bag is full and something better lies there: the cheapest junk goes."""
        spare = self.junk(state)
        if not spare or state["area"]["town"]:
            return False
        self.left.add(kind(spare[0]))
        self.body.drop(spare[0]["id"])
        return True

    def watch_rares(self, state):
        """For the log: each rare that lay there, and whether she took it."""
        seen = {i["id"]: i for i in state["items"] if i["rarity"] == "Rare" and i.get("gear")} if state["area"]["id"] == self.area else {}
        for id, item in seen.items():
            if id not in self.rares:
                self.log("rare_seen", name=item["name"], distance=item["distance"])
            self.rares[id] = item["name"], min(item["distance"], self.rares.get(id, (0, 1e9))[1]), item["distance"]
        for id in [id for id, (_, _, last) in self.rares.items() if id not in seen and last <= 6]:
            self.log("rare_taken", name=self.rares.pop(id)[0])

    def loot(self, state, at, now):
        rules = self.config["loot"]
        if not rules["enabled"]:
            return False
        within = rules["within"] if self.goal == "explore" else rules["within_running"]
        for item in state["items"]:
            quest = self.quests and item.get("quest")
            near = 120 if quest else within
            rare = item.get("gear") and unseen_rare(item["gear"])
            worth = rules["within_rare" if rare else "within_worth"]
            if near < item["distance"] <= worth and item["name"] not in rules["only"] and item.get("fits", True) and (rare or self.wants(item, state)):
                near = worth        # better gear, a rare, an orb or a gem is worth a few steps more than gold
            if item["distance"] > near or self.skipped_loot.get(item["id"], 0) > now:
                continue
            if quest:
                if not item.get("fits", True) and item["distance"] <= 5 and hasattr(self.body, "drop"):
                    self.once("room", now, 1.0, lambda: self.make_room(state))
            elif item["name"] in rules["skip"]:
                continue
            elif rules["only"] and item["name"] not in rules["only"] and not self.wants(item, state):
                if item["distance"] > rules["within_rare" if rare else "within_to_sell"] or not item["fits"] or not self.sells(item["gear"]) or kind(item["gear"]) in self.left:
                    continue
            elif not item["fits"] and item["name"] not in rules["only"] and item["distance"] <= 5 and hasattr(self.body, "drop"):
                self.once("room", now, 1.0, lambda: self.make_room(state))
            self.body.attack(False)
            if now - self.ready_at.get(f"looted{item['id']}", now) > 1:       # a fight came between: it begins again
                self.ready_at.pop(f"loot{item['id']}", None)
                self.ready_at.pop(f"reached{item['id']}", None)
            self.ready_at[f"looted{item['id']}"] = now
            first = self.ready_at.setdefault(f"loot{item['id']}", now)
            reached = self.ready_at.setdefault(f"reached{item['id']}", now) if item["distance"] <= 5 else now
            if now - first > 10 or now - reached > 2 or not self.walk(at, (item["x"], item["y"]), now, near=3):
                self.ready_at.pop(f"loot{item['id']}", None)
                self.ready_at.pop(f"reached{item['id']}", None)
                self.skipped_loot[item["id"]] = now + 60       # out of reach, or the bag is full
                continue
            self.doing = "loot"
            if item["distance"] <= 5:
                self.body.move(())
                self.once("click", now, 0.6, lambda: self.body.click(*self.calibration.screen(item["x"] - at[0], item["y"] - at[1])))
            return True
        return False
