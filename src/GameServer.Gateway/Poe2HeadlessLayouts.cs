using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

/// <summary>The headless run's areas: each keeps its layout (its seed) until a new one is asked for, and only the last few are
/// held, for a campaign has a hundred. A seed that does not generate, or whose exits cannot be walked to, gives way to another;
/// an area none works for is closed for a while.</summary>
internal sealed class Poe2HeadlessLayouts(Random seeds, Func<string, uint, Task<ServerLevelsPoe2.AreaData>> load,
    Func<Poe2Areas.Area, uint, ServerLevelsPoe2.AreaData, IReadOnlyList<AreaTransitionObjectPoe2>> exitsOf)
{
    internal sealed record Made(uint Seed, ulong Instance, ServerLevelsPoe2.AreaData Layout);

    const int Held = 6, RandomSeeds = 4, BetterSeeds = 3;
    // Seeds every area past Act 1 but a few was generated with (PORTING-POE2.md, waves 90 to 100; Poe2Areas.CampaignSeed).
    static readonly uint[] KnownSeeds = [1, 2, 3];
    public const double ClosedSeconds = 900;

    readonly Dictionary<ushort, (uint Seed, ulong Instance)> _seeds = [];
    readonly List<(ushort Area, Made Made)> _held = [];
    readonly Dictionary<ushort, double> _closed = [];
    ulong _instances;

    /// <summary>The areas that could not be made, until they are tried again.</summary>
    public IReadOnlyCollection<ushort> Closed(double now) => [.. _closed.Where(c => c.Value > now).Select(c => c.Key)];

    public void Close(ushort area, double now)
    {
        Fresh(area);
        _closed[area] = now + ClosedSeconds;
    }

    /// <summary>The next entry makes a new layout.</summary>
    public void Fresh(ushort area)
    {
        _seeds.Remove(area);
        _held.RemoveAll(h => h.Area == area);
    }

    public async Task<Made?> Get(ushort hash)
    {
        if (_held.FirstOrDefault(h => h.Area == hash) is { Made: { } held } hit)
        {
            _held.Remove(hit);
            _held.Add(hit);
            return held;
        }
        if (Poe2Areas.ByHash(hash) is not { } area) return null;
        if (_seeds.TryGetValue(hash, out var known) && await Try(area, known.Seed) is { } again) return Keep(hash, new(known.Seed, known.Instance, again));
        (uint Seed, ServerLevelsPoe2.AreaData Layout, int Missing)? best = null;
        int made = 0;
        foreach (uint seed in Seeds(area))
        {
            if (await Try(area, seed) is not { } layout) continue;
            int missing = Unreached(layout, exitsOf(area, seed, layout));
            if (best is null || missing < best.Value.Missing) best = (seed, layout, missing);
            if (missing == 0 || ++made == BetterSeeds) break;
        }
        if (best is not { } found) return null;
        if (found.Missing > 0) Console.WriteLine($"[headless] {area.Id}: {found.Missing} exits or bosses of the best layout (seed {found.Seed}) cannot be walked to");
        return Keep(hash, new(found.Seed, ++_instances, found.Layout));
    }

    // A town looks the same with every seed that works, so it takes the known ones first.
    IEnumerable<uint> Seeds(Poe2Areas.Area area)
    {
        IEnumerable<uint> any = Enumerable.Range(0, RandomSeeds).Select(_ => (uint)seeds.Next(4, int.MaxValue)), sure = KnownSeeds.Select(s => Poe2Areas.CampaignSeed(area.Hash, s)).Distinct();
        return area.Town ? [.. sure, .. any] : [.. any, .. sure];
    }

    async Task<ServerLevelsPoe2.AreaData?> Try(Poe2Areas.Area area, uint seed)
    {
        try
        {
            var layout = await load(area.Id, seed);
            if (layout is { Walkable: not null, Objects: not null }) return layout;
            Console.WriteLine($"[headless] {area.Id} seed {seed}: not generated ({layout.Source})");
        }
        catch (Exception e) when (e is not OperationCanceledException) { Console.WriteLine($"[headless] {area.Id} seed {seed}: {e.GetType().Name}: {e.Message}"); }
        return null;
    }

    Made Keep(ushort area, Made made)
    {
        _seeds[area] = (made.Seed, made.Instance);
        _closed.Remove(area);
        _held.Add((area, made));
        if (_held.Count > Held) _held.RemoveAt(0);
        return made;
    }

    /// <summary>How many exits out of the area and places of a boss the walkable ground does not join to the first of them, its stairs and lifts
    /// taken. What a quest or a boss closes counts as open.</summary>
    internal static int Unreached(ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        var walkable = layout.Walkable!;
        var ways = exits.Where(e => e.InAreaTarget is null).Select(e => (X: e.GridX, Y: e.GridY)).Concat(layout.Points.Where(p => p.Name == Program.MapBossPoint).Select(p => (p.X, p.Y)))
            .Select(e => Ground(walkable, e.X, e.Y)).ToArray();
        if (ways.Length < 2) return 0;
        if (ways[0] is not { } start) return ways.Length - 1;
        var seen = new bool[layout.Width * layout.Height];
        var queue = new Queue<(int X, int Y)>();
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= layout.Width || y >= layout.Height || seen[y * layout.Width + x] || !walkable(x, y)) return;
            seen[y * layout.Width + x] = true;
            queue.Enqueue((x, y));
        }
        bool Seen((int X, int Y) at) => seen[at.Y * layout.Width + at.X];
        void Flood()
        {
            while (queue.TryDequeue(out var at)) { Visit(at.X + 1, at.Y); Visit(at.X - 1, at.Y); Visit(at.X, at.Y + 1); Visit(at.X, at.Y - 1); }
        }
        Visit(start.X, start.Y);
        Flood();
        // A stair leads on to where its partner stands.
        for (bool more = true; more;)
        {
            more = false;
            foreach (var stair in exits.Where(e => e.InAreaTarget is not null))
                if (Ground(walkable, stair.GridX, stair.GridY) is { } foot && Seen(foot)
                    && Ground(walkable, stair.InAreaTarget!.Value.X, stair.InAreaTarget.Value.Y) is { } top && !Seen(top))
                {
                    Visit(top.X, top.Y);
                    Flood();
                    more = true;
                }
        }
        return ways.Count(w => w is not { } way || !Seen(way));
    }

    // Where an exit is taken: its own cell, or the walkable one nearest to it, as the session has it.
    internal static (int X, int Y)? Ground(Func<int, int, bool> walkable, int x, int y)
    {
        for (int r = 0; r <= InstanceSessionPoe2.MaxExitTriggerShift; r++)
        {
            (int X, int Y)? best = null;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && walkable(x + dx, y + dy)
                        && (best is not { } b || dx * dx + dy * dy < (b.X - x) * (b.X - x) + (b.Y - y) * (b.Y - y))) best = (x + dx, y + dy);
            if (best is not null) return best;
        }
        return null;
    }
}
