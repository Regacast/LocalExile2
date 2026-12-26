using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

/// <summary>
/// Ways on through Acts 5 and 6 that this server's levels lack, for the headless player only: no client is told of them.
/// What a way leads to is from the quests' stages and WorldAreas' connections; where it stands is the best guess the level allows. A way
/// is only a way: nobody's fight, flag or level is skipped by it, and the agent keeps to its CLOSED_UNTIL.
/// </summary>
internal static class Poe2HeadlessWays
{
    // The act on foot, in the order of its quest's stages ("Enter the Corrupted Expanse" ...).
    static readonly (string From, string To)[] Main =
    [
        ("G5_1", "G5_town"), ("G5_town", "G5_2"), ("G5_2", "G5_3_1"), ("G5_3_1", "G5_5"), ("G5_5", "G5_7"), ("G5_7", "G5_8_1"), ("G5_8_1", "G5_9"),
        ("G5_9", "G5_10"), ("G5_10", "G5_11"), ("G5_11", "G5_12"), ("G5_12", "G5_13"), ("G5_13", "G5_14"), ("G5_14", "G5_15"), ("G5_15", "G5_16"),
        ("G5_16", "G6_town"), ("G6_town", "G6_1"), ("G6_1", "G6_5"), ("G6_5", "G6_6_1"), ("G6_6_1", "G6_6_2"),
    ];

    // Beside it; only between areas WorldAreas connects.
    static readonly (string From, string To)[] Side = [("G5_5", "G5_6"), ("G5_10", "G5_4"), ("G5_9", "G5_4"), ("G6_1", "G6_2"), ("G6_1", "G6_3"), ("G6_1", "G6_4")];

    static readonly string[] Barred = ["G5_15"];

    // Before Act 5 a way is only made where the level has the place one arrives at from there: behind Lachlann's arena.
    static readonly (string From, string To)[] AtEntrance = [("G1_7", "G1_11")];

    /// <summary>The exits with the ones the level lacks although it has the place one arrives at from there.</summary>
    /// <param name="known">"entrance:G1_11" (where one arrives from there) → cell.</param>
    public static IReadOnlyList<AreaTransitionObjectPoe2> AddAtEntrances(Poe2Areas.Area? area, IReadOnlyList<AreaTransitionObjectPoe2> exits,
        IReadOnlyDictionary<string, (int X, int Y)> known, Action<string> log)
    {
        var all = exits.ToList();
        foreach (var to in NoWayTo(area, exits).Where(to => AtEntrance.Contains((area!.Id, to.Id))))
        {
            bool made = known.TryGetValue("entrance:" + to.Id, out var at);
            if (made) all.Add(new(at.X, at.Y, to.Hash));
            log($"no way to {to.Id}" + (made ? $": one made at ({at.X}, {at.Y})" : ", and no place for one"));
        }
        return all;
    }

    /// <summary>The areas an area is connected to that no exit of its level leads to.</summary>
    public static IEnumerable<Poe2Areas.Area> NoWayTo(Poe2Areas.Area? area, IReadOnlyList<AreaTransitionObjectPoe2> exits) =>
        (area?.Connections ?? []).Distinct().Select(Poe2Areas.ById).OfType<Poe2Areas.Area>()
            .Where(to => exits.All(e => e.InAreaTarget is not null || e.DestinationHash16 != to.Hash));

    public static bool Serves(Poe2Areas.Area? area) => area is { Act: 5 or 6 };

    /// <summary>Where the player comes out who walks into an area that cannot be made: its other neighbour on the way through the act
    /// (the Noble Terraces lead from the Procession Hall to the Square of the Saviour), or null.</summary>
    public static ushort? Past(ushort failed, ushort from)
    {
        string? there = Poe2Areas.ByHash(failed)?.Id, here = Poe2Areas.ByHash(from)?.Id;
        if (here is null || !Barred.Contains(there)) return null;
        string before = Main.First(w => w.To == there).From, after = Main.First(w => w.From == there).To;
        return Poe2Areas.ById(here == before ? after : here == after ? before : "")?.Hash;
    }

    /// <summary>Whether an area leads on even when it cannot be made.</summary>
    public static bool LeadsOn(ushort area) => Barred.Contains(Poe2Areas.ByHash(area)?.Id);

    /// <summary>The areas the player should be able to walk to from here but no exit leads to.</summary>
    public static IEnumerable<Poe2Areas.Area> Missing(Poe2Areas.Area area, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        bool Connected(string to) => area.Connections.Contains(to) || Poe2Areas.ById(to)?.Connections.Contains(area.Id) == true;
        return Main.Where(w => w.From == area.Id).Select(w => w.To)
            .Concat(Main.Where(w => w.To == area.Id).Select(w => w.From).Where(Connected))
            .Concat(Side.SelectMany(w => w.From == area.Id ? new[] { w.To } : w.To == area.Id ? [w.From] : []).Where(Connected))
            .Distinct().Select(Poe2Areas.ById).OfType<Poe2Areas.Area>().Where(to => exits.All(e => e.InAreaTarget is not null || e.DestinationHash16 != to.Hash));
    }

    /// <summary>The walkable ground that can be reached, part by part, and the ways between its parts.</summary>
    public sealed class Ground
    {
        const int Beside = 8, Near = 12, Apart = 34, Off = 40;    // cells; an exit is taken within 6 of it, and the agent knows by the length of the leap that it took a way
        static readonly (int X, int Y)[] Steps = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        readonly Func<int, int, bool> _open;
        readonly int _width, _height;
        readonly bool[] _reached;
        readonly List<(int X, int Y)> _order = [];

        public Ground(Func<int, int, bool> open, int width, int height, (int X, int Y) start)
        {
            (_open, _width, _height, _reached) = (open, width, height, new bool[width * height]);
            if (Nearest(start, 20) is { } cell) Flood(cell, _reached, _order);
        }

        bool Inside(int x, int y) => x >= 0 && y >= 0 && x < _width && y < _height;

        public bool Reaches((int X, int Y) at) => Round(at, Beside).Any(c => _reached[c.Y * _width + c.X]);

        /// <summary>The cell furthest on foot from where the player comes in that is not near any of these, or null.</summary>
        public (int X, int Y)? FarEnd(IReadOnlyList<(int X, int Y)> clearOf)
        {
            for (int i = _order.Count; i-- > 0;)
                if (clearOf.All(p => Math.Max(Math.Abs(p.X - _order[i].X), Math.Abs(p.Y - _order[i].Y)) >= Off)) return _order[i];
            return null;
        }

        /// <summary>Joins the part another way inside the area already leads to.</summary>
        public void Join((int X, int Y) at)
        {
            if (Nearest(at, Near) is { } cell && !_reached[cell.Y * _width + cell.X]) Flood(cell, _reached);
        }

        /// <summary>A way to the part of the ground a place stands in, where that part comes nearest to what can be reached: its two ends. Null
        /// when it can be reached already or stands on no ground.</summary>
        public ((int X, int Y) From, (int X, int Y) To)? WayTo((int X, int Y) place)
        {
            if (Reaches(place) || Nearest(place, Near) is not { } cell) return null;
            var other = new bool[_reached.Length];
            Flood(cell, other);
            // Out from all that is reached, over the walls, to the first cell of the other part.
            var origin = new int[_reached.Length];
            Array.Fill(origin, -1);
            var queue = new Queue<int>();
            for (int i = 0; i < _reached.Length; i++) if (_reached[i]) { origin[i] = i; queue.Enqueue(i); }
            while (queue.TryDequeue(out int i))
            {
                if (other[i])
                {
                    (int X, int Y) to = (i % _width, i / _width), from = Clear((origin[i] % _width, origin[i] / _width), to);
                    for (int k = 0; k < other.Length; k++) _reached[k] |= other[k];
                    return (from, to);
                }
                foreach (var (dx, dy) in Steps)
                    if (Inside(i % _width + dx, i / _width + dy) && origin[i + dy * _width + dx] < 0) { origin[i + dy * _width + dx] = origin[i]; queue.Enqueue(i + dy * _width + dx); }
            }
            return null;
        }

        // The near end back from the wall, so that the two ends are not within reach of one spot.
        (int X, int Y) Clear((int X, int Y) from, (int X, int Y) to)
        {
            var seen = new HashSet<(int, int)> { from };
            var queue = new Queue<(int X, int Y)>([from]);
            while (queue.TryDequeue(out var c) && seen.Count < 20000)
            {
                if (Math.Max(Math.Abs(c.X - to.X), Math.Abs(c.Y - to.Y)) >= Apart) return c;
                foreach (var (dx, dy) in Steps)
                    if (Inside(c.X + dx, c.Y + dy) && _reached[(c.Y + dy) * _width + c.X + dx] && seen.Add((c.X + dx, c.Y + dy))) queue.Enqueue((c.X + dx, c.Y + dy));
            }
            return from;
        }

        void Flood((int X, int Y) start, bool[] into, List<(int X, int Y)>? order = null)
        {
            var queue = new Queue<(int X, int Y)>([start]);
            into[start.Y * _width + start.X] = true;
            while (queue.TryDequeue(out var c))
            {
                order?.Add(c);
                foreach (var (dx, dy) in Steps)
                    if (Inside(c.X + dx, c.Y + dy) && !into[(c.Y + dy) * _width + c.X + dx] && _open(c.X + dx, c.Y + dy))
                    {
                        into[(c.Y + dy) * _width + c.X + dx] = true;
                        queue.Enqueue((c.X + dx, c.Y + dy));
                    }
            }
        }

        IEnumerable<(int X, int Y)> Round((int X, int Y) at, int reach) =>
            Enumerable.Range(at.Y - reach, 2 * reach + 1).SelectMany(y => Enumerable.Range(at.X - reach, 2 * reach + 1).Select(x => (X: x, Y: y))).Where(c => Inside(c.X, c.Y));

        (int X, int Y)? Nearest((int X, int Y) at, int reach) =>
            Round(at, reach).Where(c => _open(c.X, c.Y)).OrderBy(c => (c.X - at.X) * (c.X - at.X) + (c.Y - at.Y) * (c.Y - at.Y)).Select(c => ((int, int)?)c).FirstOrDefault();
    }

    /// <summary>The exits with what the level lacks: first the ways to the next areas, then those between parts of the ground the walk map leaves
    /// apart (the Cradle of the Nine's gate, the Nexus of Nightmare's portals).</summary>
    /// <param name="known">"entrance:G6_5" (where one arrives from there) → cell.</param>
    /// <param name="places">What must be in reach besides the exits: the bosses, the waypoint, those a quest needs.</param>
    public static IReadOnlyList<AreaTransitionObjectPoe2> Add(Poe2Areas.Area area, IReadOnlyList<AreaTransitionObjectPoe2> exits, Func<int, int, bool> open, int width, int height,
        (int X, int Y) spawn, IReadOnlyDictionary<string, (int X, int Y)> known, IReadOnlyList<(int X, int Y)> places, Action<string> log)
    {
        if (!Serves(area)) return exits;
        var all = exits.ToList();
        var ground = new Ground(open, width, height, spawn);
        for (bool grown = true; grown;)
        {
            grown = false;
            foreach (var stair in exits)
                if (stair is { InAreaTarget: { } target, Lift: null } && ground.Reaches((stair.GridX, stair.GridY)) && !ground.Reaches(target)) { ground.Join(target); grown = ground.Reaches(target); }
        }
        foreach (var to in Missing(area, exits))
        {
            // Where one arrives from there; else, for the way on, the far end of the level, away from its boss: nobody should walk out of a fight.
            if ((known.TryGetValue("entrance:" + to.Id, out var at) ? at : Main.Contains((area.Id, to.Id)) ? ground.FarEnd([spawn, .. places, .. all.Select(e => (e.GridX, e.GridY))]) : null) is not { } cell)
            {
                log($"no way to {to.Id}, and no place for one");
                continue;
            }
            all.Add(new(cell.X, cell.Y, to.Hash));
            log($"no way to {to.Id}: one made at ({cell.X}, {cell.Y})");
        }
        foreach (var place in all.Where(e => e.InAreaTarget is null).Select(e => (e.GridX, e.GridY)).Concat(places).ToList())
            if (ground.WayTo(place) is var (from, to))
            {
                all.Add(new(from.X, from.Y, area.Hash, InAreaTarget: to));
                all.Add(new(to.X, to.Y, area.Hash, InAreaTarget: from));
                log($"({place.Item1}, {place.Item2}) is on ground of its own: a way made from ({from.X}, {from.Y}) to ({to.X}, {to.Y})");
            }
        return all;
    }
}
