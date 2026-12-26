"""What the agent knows of the area's walls, and paths through it."""
import heapq
import math
from typing import NamedTuple

STEP = 3                    # cells between two path nodes
UNKNOWN_COST = 2.5          # an unseen node may be a wall: walk through known ground first
VISIT = 12                  # cells of one exploration tile
NARROW_COST = 4             # through a gap of a cell or two: any wider way is better
_NEIGHBOURS = [(dx, dy, math.hypot(dx, dy)) for dx in (-1, 0, 1) for dy in (-1, 0, 1) if dx or dy]


class Tell(NamedTuple):
    """How a runner looks for a way out not seen yet. All but turn in cells of walking: what a place may be farther off for it."""
    away: float = 0     # for each cell it lies farther from the way in
    onward: float = 0   # for lying the way she is going, turned by
    turn: float = 0     # degrees, + from x towards y: she bears to that side, so she follows the wall there
    dead_end: float = 0     # what a last bit of ground with walls all round it counts as farther off


# Tried on 12 layouts each of nine ways through Act 1: six to choose the numbers, six others to check them (README, "Finding the way").
NEAREST = Tell()
ALONG_THE_WALL = Tell(away=0.5, onward=60, turn=60, dead_end=50)
STRAIGHT_ON = Tell(away=0.8, onward=60, dead_end=50)


def distance(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


class AreaMap:
    """The walkable cells seen so far of one area. Nodes are every STEP cells."""

    def __init__(self):
        self.nodes = {}         # (node x, node y) -> walkable
        self.edges = {}         # node -> the walkable neighbours, from the cells between them
        self.narrow = {}        # node whose own cell is a wall -> the open cell beside it that stands for it
        self.blocked = {}       # node -> until when it is avoided (the agent got stuck there)
        self.visited = set()
        self.unreachable = set()
        self.centre, self.margin = None, 50
        self.version = 0        # counts the readings, for the map page
        self.came_in, self.heading, self.last = None, (0.0, 0.0), None      # where she entered, and the way she went lately
        self.through = set()    # of these, the nodes that do take her through
        self.doors, self.beside = (), set()     # the ways out and stairs she does not want to take by chance, and the nodes that would
        self.all_seen = None    # what the map was like when nothing was left to look at
        self.places, self.flags, self.before = set(), set(), set()      # the ways out told of here, the quest flags then, and what was seen on earlier visits
        self.told = False       # the readings say themselves how far she saw (fair play)

    def wants(self, at):
        return self.centre is None or distance(self.centre, at) > self.margin

    def look_again(self):
        """The walls may have changed: reads them anew, and tries again where there was no way."""
        self.centre = None
        self.unreachable.clear()
        self.blocked.clear()

    def keep_off(self, doors):
        """Places to walk round: (cell, how near takes her through). True when they are others than before."""
        doors = tuple(sorted(doors))
        changed = doors != self.doors
        if changed:
            self.doors, self.beside, self.through = doors, set(), set()
            for at, near in doors:
                x, y = self.node(at)
                reach = math.ceil((near + 4) / STEP) + 1
                for node in ((x + i, y + j) for i in range(-reach, reach + 1) for j in range(-reach, reach + 1)):
                    dx, dy = abs(node[0] * STEP - at[0]), abs(node[1] * STEP - at[1])
                    if near > 6:        # a boss: round about
                        if math.hypot(dx, dy) <= near + 2:
                            self.beside.add(node)
                    elif max(dx, dy) <= near + 4:       # an exit or a stair takes her within a square
                        self.beside.add(node)
                        if max(dx, dy) <= near + 1:     # what lies behind is never reached through it
                            self.through.add(node)
        return changed

    def come_back(self):
        """The same instance once more: she knows its walls, and what she saw then need not be looked at again to find a way."""
        self.before |= self.visited
        self.another_round()
        self.unreachable, self.blocked = set(), {}
        self.came_in, self.heading, self.last, self.all_seen = None, (0.0, 0.0), None, None
        self.version += 1

    def another_round(self):
        """What came since is looked for: nothing counts as seen."""
        self.visited.clear()
        self.centre = None

    def add(self, view):
        rows, left, top = view["rows"], view["left"], view["top"]
        height, width = len(rows), len(rows[0])

        def open_cell(x, y):
            return 0 <= y - top < height and 0 <= x - left < width and rows[y - top][x - left] == "."

        for ny in range(math.ceil(top / STEP) + 1, (top + height - 1) // STEP):
            for nx in range(math.ceil(left / STEP) + 1, (left + width - 1) // STEP):
                x, y = nx * STEP, ny * STEP
                self.nodes[nx, ny] = here = open_cell(x, y)
                self.edges[nx, ny] = [
                    (dx, dy, cost) for dx, dy, cost in _NEIGHBOURS
                    if all(open_cell(x + dx * k, y + dy * k) and open_cell(x + dx * k, y) and open_cell(x, y + dy * k)
                           for k in range(1, STEP + 1))
                ] if here else []
        self._gaps(open_cell, range(math.ceil(left / STEP) + 1, (left + width - 1) // STEP), range(math.ceil(top / STEP) + 1, (top + height - 1) // STEP))
        self.centre, self.margin = (view["player_x"], view["player_y"]), width / 6     # what is seen ahead stays wide enough to plan on
        self.version += 1
        self.told = bool(view.get("seen"))
        if self.told:        # fair play: from here every way out and place so near was seen, so none of it need be walked to
            reach, (x, y) = view["seen"], self.centre
            low, high = (int((x - reach) // VISIT), int((y - reach) // VISIT)), (int((x + reach) // VISIT), int((y + reach) // VISIT))
            for tx in range(low[0], high[0] + 1):
                for ty in range(low[1], high[1] + 1):
                    if max(distance((x, y), ((tx + i) * VISIT, (ty + j) * VISIT)) for i in (0, 1) for j in (0, 1)) <= reach:
                        self.visited.add((tx, ty))

    def _gaps(self, open_cell, across, down):
        """Joins the nodes that only a gap joins: one goes cell by cell, so a way too narrow for the nodes is a way too."""
        def block(node):
            x, y = node[0] * STEP, node[1] * STEP
            return {(x + i, y + j) for i in (-1, 0, 1) for j in (-1, 0, 1) if open_cell(x + i, y + j)}

        blocks = {}
        for nx in across:
            for ny in down:
                node = nx, ny
                self.narrow.pop(node, None)
                if self.nodes[node] and len(self.edges[node]) == 8:
                    continue
                blocks[node] = cells = block(node)
                if cells and not self.nodes[node]:
                    self.nodes[node], centre = True, (nx * STEP, ny * STEP)
                    self.narrow[node] = min(cells, key=lambda c: (distance(c, centre), c))
        for node, cells in blocks.items():
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                other = node[0] + dx, node[1] + dy
                if not cells or not self.nodes.get(other) or any(e[:2] == (dx, dy) for e in self.edges[node]):
                    continue
                ground, goal = cells | (blocks.get(other) or block(other)), self.cell(other)
                queue = [self.cell(node)]
                done = set(queue)
                for x, y in queue:
                    for there in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
                        if there in ground and there not in done:
                            done.add(there)
                            queue.append(there)
                if goal in done:
                    self.edges[node].append((dx, dy, NARROW_COST))

    def cell(self, node):
        """The cell one walks to for a node."""
        return self.narrow.get(node) or (node[0] * STEP, node[1] * STEP)

    def picture(self):
        """The known nodes as text rows for the map page: '.' open, '#' wall, ' ' not seen."""
        if not self.nodes:
            return None
        left, right = min(x for x, _ in self.nodes), max(x for x, _ in self.nodes)
        low, high = min(y for _, y in self.nodes), max(y for _, y in self.nodes)
        signs = {None: " ", True: ".", False: "#"}
        return {"left": left * STEP, "low": low * STEP, "step": STEP,
                "rows": ["".join(signs[self.nodes.get((x, y))] for x in range(left, right + 1)) for y in range(low, high + 1)]}

    @staticmethod
    def node(at):
        return round(at[0] / STEP), round(at[1] / STEP)

    def is_open(self, at):
        node = self.node(at)
        return bool(self.nodes.get(node)) and node not in self.narrow

    def sees(self, start, goal, walking=True):
        """Whether no known wall is on the straight line between two cells, nor, to walk it, a way out she does not want."""
        steps = max(1, math.ceil(distance(start, goal) / STEP))
        way = [self.node((start[0] + (goal[0] - start[0]) * k / steps, start[1] + (goal[1] - start[1]) * k / steps)) for k in range(steps)]
        for near in (self.beside, self.through):       # beside a door she may be, and still not cut the corner through it
            if walking and near and self.node(goal) not in near and any(n in near for n in way):
                return False
        return all(a == b or a not in self.edges or (b[0] - a[0], b[1] - a[1]) in {(dx, dy) for dx, dy, cost in self.edges[a] if cost < NARROW_COST}
                   for a, b in zip(way, way[1:]))

    def clear(self, start, goal):
        """Whether she can dodge straight to a cell: no wall on the line and no way out that would take her."""
        if not self.is_open(goal) or not self.sees(start, goal, walking=False):
            return False
        if self.node(start) in self.through:
            return self.node(goal) not in self.through
        steps = max(1, math.ceil(distance(start, goal) / STEP))
        return not any(self.node((start[0] + (goal[0] - start[0]) * k / steps, start[1] + (goal[1] - start[1]) * k / steps)) in self.through for k in range(steps + 1))

    def _nearest(self, at):
        """The walkable node nearest a cell (the player can stand beside a wall)."""
        nx, ny = self.node(at)
        for ring in range(5):
            near = [(nx + dx, ny + dy) for dx in range(-ring, ring + 1) for dy in range(-ring, ring + 1)
                    if max(abs(dx), abs(dy)) == ring and self.nodes.get((nx + dx, ny + dy))]
            if near:
                return min(near, key=lambda n: distance(self.cell(n), at))
        return nx, ny

    def path(self, start, goal, now, within=0):
        """Cells to walk through, or None: well round the doors on the way, or close past them when there is no other.
        within: so near the goal is there, as at a gate that is shut: the ground nearest to it may lie behind it."""
        beside, through = ({n for n in nodes if distance((n[0] * STEP, n[1] * STEP), goal) > 15} for nodes in (self.beside, self.through))
        return self._path(start, goal, now, beside, within) or (self._path(start, goal, now, through, within) if beside else None)

    def _path(self, start, goal, now, beside, within=0):
        """Searches the seen ground only. From its edge the rest counts as a straight
        line, dearer than seen ground: the real areas are too large to search what nobody has seen."""
        first, last = self._nearest(start), self._nearest(goal)
        if self.nodes.get(last) is False and not within:
            return None
        best, came, queue, done = {first: 0.0}, {}, [(0.0, first)], set()

        def reach(there, total, here):
            if total < best.get(there, math.inf):
                best[there], came[there] = total, here
                heapq.heappush(queue, (total + distance(there, last), there))
        while queue:
            _, here = heapq.heappop(queue)
            if here == last or within and here in self.nodes and distance(self.cell(here), goal) <= within:
                cells = [tuple(goal) if here == last else self.cell(here)]
                while here != first:
                    cells.append(self.cell(here))
                    here = came[here]
                return cells[::-1]
            if here in done:
                continue
            done.add(here)
            if here not in self.nodes or any((here[0] + dx, here[1] + dy) not in self.nodes for dx, dy, _ in _NEIGHBOURS):
                reach(last, best[here] + UNKNOWN_COST * distance(here, last), here)
            for dx, dy, cost in self.edges.get(here, ()):
                there = here[0] + dx, here[1] + dy
                if self.nodes.get(there) and self.blocked.get(there, 0) <= now and not (there in beside and here not in beside):
                    reach(there, best[here] + cost, here)
        return None

    def visit(self, at):
        self.came_in, step = self.came_in or at, distance(self.last or at, at)
        if 0 < step < 30:       # farther was no walking
            new = min(1.0, step / 25)
            self.heading = tuple(h * (1 - new) + (b - a) / step * new for h, a, b in zip(self.heading, self.last, at))
        elif step:
            self.all_seen = None        # she may be on another floor
        self.last = at
        tx, ty = int(at[0] // VISIT), int(at[1] // VISIT)
        near = 1 if self.told else 3        # more would write off ground beyond the last reading that nobody has seen
        self.visited |= {(tx + dx, ty + dy) for dx in range(-near, near + 1) for dy in range(-near, near + 1)}

    def was_seen(self, cell):
        return (int(cell[0] // VISIT), int(cell[1] // VISIT)) in self.visited

    def unexplored(self, at, tell=None, goal=None):
        """The tile not seen yet that she looks at next, as a cell, or None when all that can be reached was seen. Without a tell
        the nearest she was not at this time, for its monsters; to find something, the one with the shortest walk less what the
        tell gives for it, and never what she saw on an earlier visit. With a goal, one she knows no way to, the nearer to it the better."""
        now = len(self.visited), len(self.unreachable), self.version, self.doors, tell is None and goal is None
        if self.all_seen == now:
            return None
        found = self._unexplored(at, tell, goal, self.beside) or (self._unexplored(at, tell, goal, self.through) if self.beside else None)
        self.all_seen = None if found else now
        return found

    def _unexplored(self, at, tell, goal, beside):
        before = self.before if tell or goal else ()
        nearest, tell = goal is None and tell in (None, NEAREST), tell or NEAREST
        first, best, found = self._nearest(at), math.inf, None
        came_in, turn = self.came_in or at, math.radians(tell.turn)
        ahead = (self.heading[0] * math.cos(turn) - self.heading[1] * math.sin(turn), self.heading[0] * math.sin(turn) + self.heading[1] * math.cos(turn))
        least = 0.25 if goal is not None else 1 - min(tell.away, 0.95)      # a cell more of walking costs at least so much: the search can end early
        queue, costs, tiles, pieces = [(0.0, first)], {first: 0.0}, set(), {}
        while queue:
            cost, here = heapq.heappop(queue)
            if cost * STEP * least - tell.onward > best:
                break
            if cost > costs[here]:
                continue
            cell = self.cell(here)
            tile = int(cell[0] // VISIT), int(cell[1] // VISIT)
            if tile not in self.visited and tile not in before and tile not in self.unreachable and tile not in tiles and here not in self.beside:
                tiles.add(tile)
                if nearest:
                    return cell
                there = cell[0] - at[0], cell[1] - at[1]
                score = (cost * STEP - tell.away * (distance(cell, came_in) - distance(at, came_in))
                         - tell.onward * (there[0] * ahead[0] + there[1] * ahead[1]) / (math.hypot(*there) or 1))
                if goal is not None:
                    score = cost * STEP + 0.75 * (distance(cell, goal) - distance(at, goal))
                if score < best and tell.dead_end and self._walled_in(here, pieces):
                    score += tell.dead_end
                if score < best:
                    best, found = score, cell
            for dx, dy, step in self.edges.get(here, ()):
                there = here[0] + dx, here[1] + dy
                if self.nodes.get(there) and cost + step < costs.get(there, math.inf) and not (there in beside and here not in beside):
                    costs[there] = cost + step
                    heapq.heappush(queue, (cost + step, there))
        return found

    def _walled_in(self, node, pieces):
        """Whether the unseen ground round a node ends at walls on all sides. pieces: node -> the answers found so far."""
        if node not in pieces:
            piece, done, shut = [node], {node}, True
            for x, y in piece:
                for there in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
                    if there not in self.nodes:
                        shut = False
                    elif self.nodes[there] and there not in done and not self.was_seen(self.cell(there)):
                        done.add(there)
                        piece.append(there)
            pieces.update(dict.fromkeys(piece, shut))
        return pieces[node]

    def away(self, at, far):
        """The nearest cell one can walk to that is so far from here, or None."""
        first = self._nearest(at)
        queue, done = [first], {first}
        for here in queue:
            if distance(self.cell(here), at) >= far:
                return self.cell(here)
            for dx, dy, _ in self.edges.get(here, ()):
                there = here[0] + dx, here[1] + dy
                if there not in done and self.nodes.get(there):
                    done.add(there)
                    queue.append(there)
        return None

    def cut_off(self, at):
        """The ground she saw and can only walk to through a way out: that way out -> how many nodes lie behind it."""
        def reached(shut):
            queue = [self._nearest(at)]
            done = set(queue)
            for here in queue:
                for dx, dy, _ in self.edges.get(here, ()):
                    there = here[0] + dx, here[1] + dy
                    if there not in done and self.nodes.get(there) and there not in shut:
                        done.add(there)
                        queue.append(there)
            return done
        behind, found = reached(()) - reached(self.through) - self.through, {}
        for node in behind:
            door = min((d for d, near in self.doors if near <= 6), key=lambda d: distance(d, self.cell(node)), default=None)
            found[door] = found.get(door, 0) + 1
        return found

    def give_up(self, cell):
        self.unreachable.add((int(cell[0] // VISIT), int(cell[1] // VISIT)))
