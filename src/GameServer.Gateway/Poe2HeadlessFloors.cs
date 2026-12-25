using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

/// <summary>Joins the floors of an Act 3 level for the headless run where the server cannot tell which stair leads to which, so that
/// the boss and every way out can be reached. The Temple of Kopec is the case: ten transitions for its one connection, none of
/// them in a room the level graph pairs by letter (Poe2InAreaExits), and seven served as gates to the camp, for that is all their
/// "entrance1" can name. On seed 1 the ground joins six of the seven, on seed 2 one (Agents/docs/re/011-level-generation.md).
/// INFERRED: that the spare ones are stairs within the area, and which two belong together (the nearest two on ground that is not
/// joined). It does nothing to a level that needs none of it, and says in the log what it did or could not do.</summary>
internal static class Poe2HeadlessFloors
{
    internal static IReadOnlyList<AreaTransitionObjectPoe2> Join(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits,
        List<string> notes)
    {
        if (area is not { Act: 3, Town: false } || layout is not { Walkable: { } walkable, Objects: { } objects }) return exits;
        var floors = new Floors(walkable, layout.Width, layout.Height);
        int FloorOf(int x, int y) => Poe2HeadlessLayouts.Ground(walkable, x, y) is { } at ? floors.At(at.X, at.Y) : 0;
        int Floor(AreaTransitionObjectPoe2 e) => FloorOf(e.GridX, e.GridY);
        var bosses = layout.Points.Where(p => p.Name == Program.MapBossPoint).Select(p => (p.X, p.Y)).ToArray();
        var links = exits.Where(e => e.InAreaTarget is not null).Select(e => (From: Floor(e), To: FloorOf(e.InAreaTarget!.Value.X, e.InAreaTarget.Value.Y)))
            .Concat(layout.Teleports.Select(t => (From: FloorOf(t.X, t.Y), To: FloorOf(t.ToX, t.ToY)))).ToList();
        HashSet<int> Reach(int start)
        {
            var seen = new HashSet<int> { start };
            while (links.Any(l => l.From != 0 && l.To != 0 && seen.Contains(l.From) && seen.Add(l.To))) { }
            return seen;
        }

        // One gate per time the area lists the connection; the rest are spare. The way in is a gate one gets on from.
        var gates = exits.Where(e => e.InAreaTarget is null).ToList();
        if (gates.Count == 0) return exits;
        bool Boss(AreaTransitionObjectPoe2 gate) => Reach(Floor(gate)) is var seen && bosses.All(b => seen.Contains(FloorOf(b.X, b.Y)));
        var kept = gates.GroupBy(g => g.DestinationHash16).SelectMany(to =>
        {
            int listed = Math.Max(1, area.Connections.Count(c => Poe2Areas.ById(c)?.Hash == to.Key));
            return to.Count() <= listed ? to : to.OrderByDescending(Boss).ThenByDescending(g => to.Count(o => Floor(o) == Floor(g)) > 1).ThenByDescending(g => floors.Size(Floor(g))).Take(listed);
        }).ToHashSet(ReferenceEqualityComparer.Instance);
        var spare = gates.Where(g => !kept.Contains(g))
            .Concat(objects.Where(o => Poe2Areas.ExitTypes.Contains(o.Type) && !exits.Any(e => (e.GridX, e.GridY) == (o.X, o.Y)) && !layout.Teleports.Any(t => (t.X, t.Y) == (o.X, o.Y)))
                .Select(o => new AreaTransitionObjectPoe2(o.X, o.Y, area.Hash, Rotation: o.Rotation, Model: o.Model))).ToList();
        int unused = gates.Count - kept.Count;
        gates = [.. gates.Where(kept.Contains)];
        var first = gates.FirstOrDefault(g => Poe2Areas.ByHash(g.DestinationHash16)?.Id == area.Connections.FirstOrDefault()) ?? gates[0];
        var goals = bosses.Select(b => (b.X, b.Y)).Concat(gates.Select(g => (X: g.GridX, Y: g.GridY))).ToArray();
        var stairs = new List<AreaTransitionObjectPoe2>();

        while (true)
        {
            var seen = Reach(Floor(first));
            var missing = goals.Where(g => !seen.Contains(FloorOf(g.X, g.Y))).ToArray();
            if (missing.Length == 0) break;
            var pair = (from a in spare where seen.Contains(Floor(a)) from b in spare where Floor(b) != 0 && !seen.Contains(Floor(b))
                        orderby Math.Pow(a.GridX - b.GridX, 2) + Math.Pow(a.GridY - b.GridY, 2) select (A: a, B: b)).FirstOrDefault();
            if (pair.A is null)
            {
                notes.Add($"no way within the area to {string.Join(", ", missing.Select(m => $"({m.X}, {m.Y})"))}: a stair or a lift of its own is not known");
                break;
            }
            spare.Remove(pair.A);
            spare.Remove(pair.B);
            stairs.Add(Stair(pair.A, pair.B));
            stairs.Add(Stair(pair.B, pair.A));
            links.Add((Floor(pair.A), Floor(pair.B)));
            links.Add((Floor(pair.B), Floor(pair.A)));
            notes.Add($"stairs ({pair.A.GridX}, {pair.A.GridY}) and ({pair.B.GridX}, {pair.B.GridY}) joined, the nearest two on ground of their own (inferred)");
        }
        if (unused == 0 && stairs.Count == 0) return exits;
        if (unused > 0) notes.Add($"{unused} transitions more than the area has connections: not gates (inferred)");
        return [.. gates, .. exits.Where(e => e.InAreaTarget is not null), .. stairs];

        AreaTransitionObjectPoe2 Stair(AreaTransitionObjectPoe2 at, AreaTransitionObjectPoe2 to) =>
            new(at.GridX, at.GridY, area.Hash, Rotation: at.Rotation, Model: at.Model, InAreaTarget: (to.GridX, to.GridY));
    }

    // The parts of the ground that are joined on foot, from 1 on.
    sealed class Floors(Func<int, int, bool> walkable, int width, int height)
    {
        readonly int[] _of = new int[width * height];
        readonly List<int> _sizes = [0];

        public int Size(int floor) => _sizes[floor];

        public int At(int x, int y)
        {
            if (_of[y * width + x] is not 0 and var known) return known;
            int floor = _sizes.Count, size = 0;
            var open = new Stack<(int X, int Y)>();
            void Visit(int cx, int cy)
            {
                if (cx < 0 || cy < 0 || cx >= width || cy >= height || _of[cy * width + cx] != 0 || !walkable(cx, cy)) return;
                _of[cy * width + cx] = floor;
                size++;
                open.Push((cx, cy));
            }
            Visit(x, y);
            while (open.TryPop(out var at)) { Visit(at.X + 1, at.Y); Visit(at.X - 1, at.Y); Visit(at.X, at.Y + 1); Visit(at.X, at.Y - 1); }
            _sizes.Add(size);
            return floor;
        }
    }
}
