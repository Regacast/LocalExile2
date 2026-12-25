"""What the agent knows of the area's walls, and paths through it."""
import heapq
import math

STEP = 3                    # cells between two path nodes
UNKNOWN_COST = 2.5          # an unseen node may be a wall: walk through known ground first
VISIT = 24                  # cells of one exploration tile
_NEIGHBOURS = [(dx, dy, math.hypot(dx, dy)) for dx in (-1, 0, 1) for dy in (-1, 0, 1) if dx or dy]


def distance(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


class AreaMap:
    """The walkable cells seen so far of one area. Nodes are every STEP cells."""

    def __init__(self):
        self.nodes = {}         # (node x, node y) -> walkable
        self.edges = {}         # node -> the walkable neighbours, from the cells between them
        self.blocked = {}       # node -> until when it is avoided (the agent got stuck there)
        self.visited = set()
        self.unreachable = set()
        self.centre = None
        self.version = 0        # counts the readings, for the map page

    def wants(self, at):
        return self.centre is None or distance(self.centre, at) > 50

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
        self.centre = (view["player_x"], view["player_y"])
        self.version += 1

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

    def _nearest(self, at):
        """The walkable node nearest a cell (the player can stand beside a wall)."""
        nx, ny = self.node(at)
        for ring in range(5):
            near = [(nx + dx, ny + dy) for dx in range(-ring, ring + 1) for dy in range(-ring, ring + 1)
                    if max(abs(dx), abs(dy)) == ring and self.nodes.get((nx + dx, ny + dy))]
            if near:
                return min(near, key=lambda n: distance((n[0] * STEP, n[1] * STEP), at))
        return nx, ny

    def path(self, start, goal, now, limit=60_000):
        """Cells to walk through, or None. Unseen ground counts as open but dearer."""
        first, last = self._nearest(start), self._nearest(goal)
        best, came, queue = {first: 0.0}, {}, [(0.0, first)]
        done = set()
        while queue and len(done) < limit:
            _, here = heapq.heappop(queue)
            if here == last:
                cells = [tuple(goal)] if self.nodes.get(last) or last not in self.nodes else []
                while here != first:
                    cells.append((here[0] * STEP, here[1] * STEP))
                    here = came[here]
                return cells[::-1]
            if here in done:
                continue
            done.add(here)
            seen = here in self.nodes
            for dx, dy, cost in self.edges[here] if seen else _NEIGHBOURS:
                there = here[0] + dx, here[1] + dy
                if self.nodes.get(there) is False or self.blocked.get(there, 0) > now:
                    continue
                if not (seen and there in self.nodes):
                    cost *= UNKNOWN_COST
                total = best[here] + cost
                if total < best.get(there, math.inf):
                    best[there], came[there] = total, here
                    heapq.heappush(queue, (total + distance(there, last), there))
        return None

    def visit(self, at):
        tx, ty = int(at[0] // VISIT), int(at[1] // VISIT)
        self.visited |= {(tx + dx, ty + dy) for dx in (-1, 0, 1) for dy in (-1, 0, 1)}

    def unexplored(self, at):
        """The nearest reachable tile not visited yet, as a cell, or None."""
        first = self._nearest(at)
        queue, done = [(0.0, first)], {first}
        while queue:
            cost, here = heapq.heappop(queue)
            cell = here[0] * STEP, here[1] * STEP
            tile = int(cell[0] // VISIT), int(cell[1] // VISIT)
            if tile not in self.visited and tile not in self.unreachable:
                return cell
            for dx, dy, step in self.edges.get(here, ()):
                there = here[0] + dx, here[1] + dy
                if there not in done and self.nodes.get(there):
                    done.add(there)
                    heapq.heappush(queue, (cost + step, there))
        return None

    def give_up(self, cell):
        self.unreachable.add((int(cell[0] // VISIT), int(cell[1] // VISIT)))
