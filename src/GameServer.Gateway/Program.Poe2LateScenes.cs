using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

// Act 5 and the interludes (Game_POE2_LATER_ACTS=1): the scenes of their quests in the generated level, and the Beast's two places.
partial class Program
{
    /// <summary>The cells an area's bosses can stand at, the Beast's own first.</summary>
    internal static IReadOnlyList<(int X, int Y, float Angle)> Poe2LateBossSpots(string area, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        IReadOnlyList<Poe2RoomPoint> points, ServerLevelsPoe2.AreaData? map) =>
        [.. Poe2InterludeQuests.BossPoints.Where(b => b.Area == area).SelectMany(b => points.Where(p => p.Name == b.Point)).Select(p => Poe2BossSpot(p, map)),
            .. points.Where(p => p.Name == MapBossPoint).Select(p => Poe2BossSpot(p, map)),
            .. objects.Where(o => o.Type.EndsWith("BossRoomMinimapIcon", StringComparison.Ordinal)).Select(o => (o.X, o.Y, o.Rotation))];

    /// <summary>The objects with the bosses that have a room point of their own (<see cref="Poe2InterludeQuests.BossPoints"/>), but for the killed ones.</summary>
    internal static IReadOnlyList<Poe2Areas.PlacedObject> Poe2WithPointBosses(string area, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        IReadOnlyList<Poe2RoomPoint> points, ServerLevelsPoe2.AreaData? map, IReadOnlySet<string> killed)
    {
        var added = new List<Poe2Areas.PlacedObject>();
        foreach (var (_, variety, name) in Poe2InterludeQuests.BossPoints.Where(b => b.Area == area))
            if (points.FirstOrDefault(p => p.Name == name) is { } point && !killed.Contains(variety) && !killed.Contains(variety + "#1")
                && !objects.Any(o => string.Equals(o.Type, variety, StringComparison.OrdinalIgnoreCase)))
            {
                var (x, y, angle) = Poe2BossSpot(point, map);
                added.Add(new(variety, null, null, x, y, angle, Placement: variety + "#1"));
            }
        return added.Count == 0 ? objects : [.. objects, .. added];
    }

    /// <summary>The area's scenes (<see cref="Poe2LateScenes"/>) at their places in this level.</summary>
    internal static IReadOnlyList<Poe2LateScenes.Placed> Poe2Scenes(string remote, ushort hash, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        IReadOnlyList<AreaTransitionObjectPoe2> exits, ServerLevelsPoe2.AreaData layout, bool? on = null)
    {
        string id = Poe2AreaId(hash);
        if (!(on ?? Poe2LaterActsOn) || !Poe2LateScenes.In(id).Any()) return [];
        var known = Poe2WaysIn(hash, layout);
        foreach (var exit in exits.Where(e => e.InAreaTarget is null)) known.TryAdd("exit:" + Poe2AreaId(exit.DestinationHash16), (exit.GridX, exit.GridY));
        if (Poe2LateBossSpots(id, objects, layout.Points, layout) is [var spot, ..]) known["boss"] = (spot.X, spot.Y);
        var placed = Poe2LateScenes.Place(id, objects, known);
        Console.WriteLine($"[gateway] {remote} {id}: scenes " + string.Join(", ", placed.Select(p => $"{p.Scene.Sets[^1]} {(p.At is { } at ? $"({at.X}, {at.Y})" : "anywhere")}")));
        return placed;
    }

    // "entrance:G6_5" and so on: where one arrives in the level from each area it is connected to, for those it has a room of.
    static Dictionary<string, (int X, int Y)> Poe2WaysIn(ushort hash, ServerLevelsPoe2.AreaData layout)
    {
        var known = new Dictionary<string, (int X, int Y)>();
        if (Poe2Areas.ByHash(hash) is { } area)
            foreach (var p in Poe2Campaign.EntrancePoints(layout.Points))
                if (p.Index >= 1 && p.Index <= area.Connections.Length) known.TryAdd("entrance:" + area.Connections[p.Index - 1], (p.X, p.Y));
        return known;
    }

    // The headless player's exits, with the ways the levels of Act 5 and the interludes lack (Poe2HeadlessWays).
    static IReadOnlyList<AreaTransitionObjectPoe2> Poe2LateWays(ushort hash, IReadOnlyList<AreaTransitionObjectPoe2> exits, ServerLevelsPoe2.AreaData layout, (int X, int Y) spawn,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, IReadOnlyList<(int X, int Y)> places) =>
        Poe2LaterActsOn && Poe2Areas.ByHash(hash) is { } area
            ? Poe2HeadlessWays.Add(area, exits, layout.Walkable!, layout.Width, layout.Height, spawn, Poe2WaysIn(hash, layout),
                [.. places, .. Poe2LateBossSpots(area.Id, objects, layout.Points, layout).Select(b => (b.X, b.Y))], line => Console.WriteLine($"[headless] {area.Id}: {line}"))
            : exits;
}
