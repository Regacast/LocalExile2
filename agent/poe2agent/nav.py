"""What the agent knows of the area's walls, and paths through it."""
import heapq
import math

STEP = 3                    # cells between two path nodes
UNKNOWN_COST = 2.5          # an unseen node may be a wall: walk through known ground first
VISIT = 12                  # cells of one exploration tile
NARROW_COST = 4             # through a gap of a cell or two: any wider way is better
_NEIGHBOURS = [(dx, dy, math.hypot(dx, dy)) for dx in (-1, 0, 1) for dy in (-1, 0, 1) if dx or dy]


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

    def wants(self, at):
        return self.centre is None or distance(self.centre, at) > self.margin

    def look_again(self):
        """The walls may have changed: reads them anew, and tries again where there was no way."""
        self.centre = None
        self.unreachable.clear()
        self.blocked.clear()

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
        if view.get("seen"):        # fair play: from here every way out and place so near was seen, so none of it need be walked to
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

    def sees(self, start, goal):
        """Whether no known wall is on the straight line between two cells."""
        steps = max(1, math.ceil(distance(start, goal) / STEP))
        way = [self.node((start[0] + (goal[0] - start[0]) * k / steps, start[1] + (goal[1] - start[1]) * k / steps)) for k in range(steps)]
        return all(a == b or a not in self.edges or (b[0] - a[0], b[1] - a[1]) in {(dx, dy) for dx, dy, cost in self.edges[a] if cost < NARROW_COST}
                   for a, b in zip(way, way[1:]))

    def _nearest(self, at):
        """The walkable node nearest a cell (the player can stand beside a wall)."""
        nx, ny = self.node(at)
        for ring in range(5):
            near = [(nx + dx, ny + dy) for dx in range(-ring, ring + 1) for dy in range(-ring, ring + 1)
                    if max(abs(dx), abs(dy)) == ring and self.nodes.get((nx + dx, ny + dy))]
            if near:
                return min(near, key=lambda n: distance(self.cell(n), at))
        return nx, ny

    def path(self, start, goal, now):
        """Cells to walk through, or None. Searches the seen ground only. From its edge the rest counts as a straight
        line, dearer than seen ground: the real areas are too large to search what nobody has seen."""
        first, last = self._nearest(start), self._nearest(goal)
        if self.nodes.get(last) is False:
            return None
        best, came, queue, done = {first: 0.0}, {}, [(0.0, first)], set()

        def reach(there, total, here):
            if total < best.get(there, math.inf):
                best[there], came[there] = total, here
                heapq.heappush(queue, (total + distance(there, last), there))
        while queue:
            _, here = heapq.heappop(queue)
            if here == last:
                cells = [tuple(goal)]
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
                if self.nodes.get(there) and self.blocked.get(there, 0) <= now:
                    reach(there, best[here] + cost, here)
        return None

    def visit(self, at):
        tx, ty = int(at[0] // VISIT), int(at[1] // VISIT)
        self.visited |= {(tx + dx, ty + dy) for dx in range(-3, 4) for dy in range(-3, 4)}

    def was_seen(self, cell):
        return (int(cell[0] // VISIT), int(cell[1] // VISIT)) in self.visited

    def unexplored(self, at):
        """The nearest reachable tile not visited yet, as a cell, or None."""
        first = self._nearest(at)
        queue, done = [(0.0, first)], {first}
        while queue:
            cost, here = heapq.heappop(queue)
            cell = self.cell(here)
            tile = int(cell[0] // VISIT), int(cell[1] // VISIT)
            if tile not in self.visited and tile not in self.unreachable:
                return cell
            for dx, dy, step in self.edges.get(here, ()):
                there = here[0] + dx, here[1] + dy
                if there not in done and self.nodes.get(there):
                    done.add(there)
                    heapq.heappush(queue, (cost + step, there))
        return None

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

    def give_up(self, cell):
        self.unreachable.add((int(cell[0] // VISIT), int(cell[1] // VISIT)))
