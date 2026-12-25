namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Fair play: what the agent may know of an area, a player's knowledge and no more (<see cref="InstanceSessionPoe2.AgentSight"/>).
/// It holds what was seen in one instance of an area, as the client's map does, so that a second visit finds it known.
/// </summary>
/// <param name="View">How far a player sees, in cells: about half the width of the screen. Estimated, not read from the client.</param>
public sealed record AgentSight(int View = AgentSight.DefaultView)
{
    public const int DefaultView = 70;
    internal Dictionary<uint, AgentLandmark> Places { get; } = [];
    internal HashSet<uint> Exits { get; } = [];

    /// <summary>What she has seen of the monsters' kinds, the same for every area.</summary>
    public AgentKinds Kinds { get; init; } = new();
}

/// <summary>The kinds of monsters seen to come for someone, and those seen to strike: only then their speed and their reach are told.</summary>
public sealed class AgentKinds
{
    /// <summary>What a player would take a monster for that does nothing yet: one that walks up and hits.</summary>
    public const double Speed = 25, Reach = 8;

    internal HashSet<string> Coming { get; } = [];
    internal HashSet<string> Striking { get; } = [];
}

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Fair play for this session, or null: the feed then tells all the server knows.</summary>
    public AgentSight? AgentSight { get; set; }

    // What is so near is seen round a corner; and a chest or a gate stands in the wall it is seen against.
    const int AgentNear = 12, AgentInWall = 4;

    AgentSnapshot Fair(AgentSnapshot all, AgentSight sight)
    {
        var at = ((double)all.Player.X, (double)all.Player.Y);
        bool OnScreen(double distance) => distance <= sight.View;
        bool Sees(double x, double y, double distance) => OnScreen(distance) && (distance <= AgentNear || AgentClearLine(at, (x, y)));

        // The map shows ways and places once she has been near, and a camp's from the start.
        foreach (var exit in all.Exits) if (all.Area.Town || OnScreen(exit.Distance)) sight.Exits.Add(exit.Id);
        var places = new List<AgentLandmark>();
        foreach (var place in all.Landmarks)
        {
            if (all.Area.Town || OnScreen(place.Distance)) sight.Places[place.Id] = place;
            if (!sight.Places.TryGetValue(place.Id, out var known)) continue;
            // Out of sight it is where, and as, she last saw it; the way there is from where she is now.
            places.Add(known with { Via = place.Via, Distance = Math.Round(Math.Sqrt(Math.Pow(known.X - at.Item1, 2) + Math.Pow(known.Y - at.Item2, 2)), 1) });
        }
        double Far(double x, double y) => Math.Sqrt(Math.Pow(x - at.Item1, 2) + Math.Pow(y - at.Item2, 2));
        var monsters = all.Monsters.Where(m => Sees(m.X, m.Y, m.Distance)).ToList();
        // A swing or a move shows in who makes it, a shot in flight and burning ground by themselves.
        var dangers = all.Dangers.Where(d => d.By is { } by ? Sees(by.X, by.Y, Far(by.X, by.Y)) : Sees(d.X, d.Y, Far(d.X, d.Y))).ToList();
        sight.Kinds.Coming.UnionWith(monsters.Where(m => m.Aggro).Select(m => m.Type));
        sight.Kinds.Striking.UnionWith(dangers.Where(d => d.By is not null).Select(d => d.By!.Value.Type));
        return all with
        {
            Fair = true,
            Monsters = [.. monsters.Select(m => m with
            {
                Speed = sight.Kinds.Coming.Contains(m.Type) ? m.Speed : AgentKinds.Speed, Reach = sight.Kinds.Striking.Contains(m.Type) ? m.Reach : AgentKinds.Reach,
            })],
            Dangers = dangers,
            Items = [.. all.Items.Where(i => Sees(i.X, i.Y, i.Distance))],
            Objects = [.. all.Objects.Where(o => Sees(o.X, o.Y, o.Distance))],
            Chests = [.. all.Chests.Where(c => Sees(c.X, c.Y, c.Distance))],
            Exits = [.. all.Exits.Where(e => sight.Exits.Contains(e.Id))],
            Landmarks = [.. places.OrderBy(p => p.Distance)],
            QuestFlags = [.. all.QuestFlags.Where(_quests.PlayerKnows)],
            Travel = [.. all.Travel.Where(t => t.At is not { } id || sight.Places.ContainsKey(id)).Select(t => t with { Missing = [.. t.Missing.Where(_quests.PlayerKnows)] })],
        };
    }

    // Whether no wall stands between two cells, but for the wall the second one is in.
    bool AgentClearLine((double X, double Y) from, (double X, double Y) to)
    {
        if (_playerWalkable is not { } walkable) return true;
        double dx = to.X - from.X, dy = to.Y - from.Y;
        int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)));
        for (int i = 1; i <= steps - AgentInWall; i++)
            if (!walkable((int)Math.Round(from.X + dx * i / steps), (int)Math.Round(from.Y + dy * i / steps))) return false;
        return true;
    }
}
