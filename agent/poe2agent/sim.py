"""A small stand-in for the server and the game, to try the agent and the LLM without either. Not the game's rules."""
import math
import random

AREAS = {   # id: level, size, monsters, exits (destination, where)
    "G1_town": (1, 120, 0, [("G1_2", (60, 112))]),
    "G1_2": (2, 240, 22, [("G1_town", (120, 8)), ("G1_4", (228, 200))]),
    "G1_4": (4, 280, 30, [("G1_2", (10, 140))]),
}
SPEED = 37


class Sim:
    """The feed's three answers, and a body whose keys act in it. Time is what step() adds."""

    def __init__(self, seed=1, turn=45, damage=6):
        self.random, self.now, self.damage = random.Random(seed), 0.0, damage
        angle = math.radians(turn)      # the screen's up on the map, which the agent has to find out
        self.up = (math.sin(angle), math.cos(angle))
        self.right = (self.up[1], -self.up[0])
        self.level, self.experience, self.gold = 1, 0, 0
        self.life, self.mana, self.charges = 60.0, 40, [30, 30]
        self.keys, self.attacking, self.aiming, self.dead_at, self.swing = (), False, (0, 1), None, 0.0
        self.taps, self.next_id = [], 0x2000
        self.enter("G1_town", None)

    maximum = property(lambda self: 60 + 12 * (self.level - 1))

    def enter(self, area, came_from):
        self.area = area
        _, self.size, count, exits = AREAS[area]
        self.exits, size = exits, self.size
        self.walls = {(x, y) for x in range(size) for y in range(size) if min(x, y) < 4 or max(x, y) >= size - 4}
        for _ in range(size // 24):
            x, y = self.random.randrange(20, size - 50), self.random.randrange(20, size - 50)
            w, h = self.random.choice([(6, 40), (40, 6), (16, 16)])
            self.walls |= {(i, j) for i in range(x, x + w) for j in range(y, y + h)}
        for _, (x, y) in exits:
            self.walls -= {(i, j) for i in range(x - 9, x + 10) for j in range(y - 9, y + 10)}
        start = next((at for to, at in exits if to == came_from), None)
        self.x, self.y = start or (size / 2, size / 2)
        self.walls -= {(i, j) for i in range(int(self.x) - 14, int(self.x) + 15) for j in range(int(self.y) - 14, int(self.y) + 15)}
        self.armed_exits = False
        self.monsters, self.items = {}, {}
        while len(self.monsters) < count:
            x, y = self.random.randrange(5, size - 5), self.random.randrange(5, size - 5)
            if (x, y) not in self.walls and math.dist((x, y), (self.x, self.y)) > 45:
                self.next_id += 1
                life = 14 + 6 * AREAS[area][0]
                self.monsters[self.next_id] = {"x": x, "y": y, "life": life, "maximum": life, "aggro": False, "hit": 0.0}

    # ---- the feed
    def health(self):
        return {"server": "LocalExile2", "in_world": True}

    def _far(self, x, y):
        return round(math.dist((int(self.x), int(self.y)), (x, y)), 1)

    def state(self, radius=120):
        def near(rows):
            return sorted((r for r in rows if r["distance"] <= radius), key=lambda r: r["distance"])
        return {
            "time": self.now, "leaving": False,
            "area": {"id": self.area, "act": 1, "level": AREAS[self.area][0], "town": self.area == "G1_town"},
            "player": {
                "name": "Sim", "level": self.level, "experience": self.experience, "gold": self.gold, "alive": self.dead_at is None,
                "x": int(self.x), "y": int(self.y), "walking": bool(self.keys),
                "life": {"current": int(self.life), "maximum": self.maximum}, "mana": {"current": self.mana, "maximum": 40},
                "energy_shield": {"current": 0, "maximum": 0},
                "flasks": [{"slot": i + 1, "name": n, "charges": c, "maximum_charges": 30, "charges_per_use": 10}
                           for i, (n, c) in enumerate(zip(("Lesser Life Flask", "Lesser Mana Flask"), self.charges))],
                "skills": [], "spirit": {"current": 0, "maximum": 0}, "busy": 0, "resists": None},
            "monsters": near([{"id": i, "name": "Sim Zombie", "type": "Sim", "rarity": "Normal", "level": AREAS[self.area][0],
                               "life": m["life"], "maximum_life": m["maximum"], "x": m["x"], "y": m["y"],
                               "distance": self._far(m["x"], m["y"]), "aggro": m["aggro"], "on_you": m["aggro"], "reach": 5, "speed": 20, "cursed": False} for i, m in self.monsters.items()]),
            "items": near([{"id": i, "name": n, "class": None, "rarity": "Normal", "stack": 1, "x": x, "y": y,
                            "distance": self._far(x, y), "gear": None, "quest": False, "fits": True} for i, (n, x, y) in self.items.items()]),
            "exits": [{"id": k, "destination": to, "x": x, "y": y, "distance": self._far(x, y)}
                      for k, (to, (x, y)) in enumerate(self.exits)],
            "objects": [], "chests": [], "quests": [], "gear": [], "passives": None, "gems": [], "uncut": [], "supports": [], "orbs": [], "dangers": [], "minions": [], "raisable": 0, "scrolls": 0,
                "landmarks": [], "quest_flags": [], "quest_items": [], "waypoints": [], "talking": False, "shop": None, "bag_free": 60}

    def map(self, radius=150):
        left, top = int(self.x) - radius, int(self.y) - radius

        def cell(x, y):
            return "." if 0 <= x < self.size and 0 <= y < self.size and (x, y) not in self.walls else "#"
        return {"left": left, "top": top, "player_x": int(self.x), "player_y": int(self.y),
                "rows": ["".join(cell(x, y) for x in range(left, left + 2 * radius + 1)) for y in range(top, top + 2 * radius + 1)]}

    # ---- the body
    def move(self, keys):
        self.keys = tuple(keys)

    def attack(self, on):
        self.attacking = on

    def _cells(self, right, up):
        return right * self.right[0] + up * self.up[0], right * self.right[1] + up * self.up[1]

    def aim(self, right, up):
        self.aiming = self._cells(right, up)

    def click(self, right, up):
        dx, dy = self._cells(right, up)
        for i, (name, x, y) in list(self.items.items()):
            if math.dist((x, y), (int(self.x) + dx, int(self.y) + dy)) < 2 and self._far(x, y) < 20:
                del self.items[i]
                self.gold += 5
                return

    def tap(self, key):
        self.taps.append((round(self.now, 1), key))
        if key == "1" and self.charges[0] >= 10:
            self.charges[0] -= 10
            self.life = min(self.maximum, self.life + 40)

    def respawn(self):
        self.dead_at, self.life, self.charges = None, float(self.maximum), [30, 30]
        self.enter("G1_town", None)

    def release(self):
        self.keys, self.attacking = (), False

    # ---- the world
    def step(self, seconds):
        self.now += seconds
        if self.dead_at is not None:
            return
        dx = sum({"d": 1, "a": -1}.get(k, 0) for k in self.keys)
        dy = sum({"w": 1, "s": -1}.get(k, 0) for k in self.keys)
        if dx or dy:
            mx, my = self._cells(dx, dy)
            length = math.hypot(mx, my)
            for _ in range(8):      # slides along walls, as the server's walk does
                sx, sy = mx / length * SPEED * seconds / 8, my / length * SPEED * seconds / 8
                if (int(self.x + sx), int(self.y + sy)) not in self.walls:
                    self.x, self.y = self.x + sx, self.y + sy
                elif (int(self.x + sx), int(self.y)) not in self.walls:
                    self.x += sx
                elif (int(self.x), int(self.y + sy)) not in self.walls:
                    self.y += sy
        for i, m in list(self.monsters.items()):
            far = math.dist((m["x"], m["y"]), (self.x, self.y))
            m["aggro"] = m["aggro"] or far < 35
            if m["aggro"] and far > 5:
                sx, sy = (self.x - m["x"]) / far * 20 * seconds, (self.y - m["y"]) / far * 20 * seconds
                if (int(m["x"] + sx), int(m["y"] + sy)) not in self.walls:
                    m["x"], m["y"] = round(m["x"] + sx, 2), round(m["y"] + sy, 2)
            elif m["aggro"] and self.now >= m["hit"]:
                m["hit"] = self.now + 1.5
                self.life -= self.damage
        if self.attacking and self.now >= self.swing:
            self.swing = self.now + 0.6
            reach = math.hypot(*self.aiming) or 1
            for i, m in list(self.monsters.items()):
                to = m["x"] - self.x, m["y"] - self.y
                far = math.hypot(*to) or 1
                if far < 11 and (to[0] * self.aiming[0] + to[1] * self.aiming[1]) / far / reach > 0.8:
                    m["life"] -= 12
                    if m["life"] <= 0:
                        self.killed(i, m)
        if self.life <= 0:
            self.life, self.dead_at = 0, self.now
            return
        near = [to for to, at in self.exits if math.dist(at, (self.x, self.y)) < 6]
        if near and self.armed_exits:
            self.enter(near[0], self.area)
        elif not near:
            self.armed_exits = self.armed_exits or all(max(abs(x - self.x), abs(y - self.y)) > 12 for _, (x, y) in self.exits)

    def killed(self, i, m):
        del self.monsters[i]
        self.charges = [min(30, c + 2) for c in self.charges]
        self.experience += 10 * AREAS[self.area][0]
        while self.experience >= 60 * self.level * self.level:
            self.level += 1
            self.life = self.maximum
        if self.random.random() < 0.3:
            self.next_id += 1
            self.items[self.next_id] = (self.random.choice(["Gold", "Scroll of Wisdom"]), int(m["x"]), int(m["y"]))
