using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>An area the character can travel to from here now, besides the exits. <paramref name="By"/>: "waypoint" (its
/// pin on the World panel), "caravan" (a stop of the Act 2 caravan), "town" (a town's pin of one of its own connections: the
/// Act 4 islands, the Vastiri Outskirts from the first camp), "isle" (Kingsmarch's pin on an island), "portal" (a town portal,
/// cast on the spot) or "back" (the town's portal back).</summary>
/// <param name="At">The landmark to stand by, or null when it works anywhere in this area.</param>
/// <param name="Missing">The quest flags the game asks for there that the character has not: its client does not show the
/// pin yet. The server lets it travel all the same.</param>
public sealed record AgentTravel(string Area, string By, uint? At, IReadOnlyList<string> Missing);

/// <summary>What the headless server knows of the whole run: the character's deaths and seconds of play in each act, the
/// file it is saved in, and for a test start (never a campaign run) what it was given.</summary>
public sealed record AgentRun(string? TestStart, int Deaths, IReadOnlyDictionary<string, double> SecondsByAct, string? Save);

public sealed partial class InstanceSessionPoe2
{
    /// <summary>The areas the headless server could not make: no way there is listed (WorldAreas Ids).</summary>
    public IReadOnlyCollection<string> AgentClosed { get; set; } = [];

    /// <summary>The headless run the session belongs to, or null.</summary>
    public Func<AgentRun>? AgentRunOf { get; set; }

    // The later towns have waypoint types of their own (Act 3's WaypointTimePresent), which open the World panel as any.
    static bool AgentWaypoint(ServerObjectPoe2 o) =>
        o.IsWaypoint || o.TypePath[(o.TypePath.LastIndexOf('/') + 1)..].StartsWith("Waypoint", StringComparison.Ordinal);

    /// <summary>Where the character can travel to from here (<see cref="AgentTravel"/>), as the client's own messages do it.</summary>
    public IReadOnlyList<AgentTravel> AgentTravels(double now)
    {
        lock (_lock)
        {
            if (_area is not { } here || LeavingTo is not null) return [];
            var found = new List<AgentTravel>();
            // An area that asks for NEVER_SET is one the game never opens.
            bool Open(Poe2Areas.Area? to) => to is not null && to.Hash != here.Hash && !AgentClosed.Contains(to.Id) && !HubLocked(to.Hash)
                && !_quests.GrantedFlags(to.Id).Contains(Poe2LaterQuests.NeverSet);
            void Add(Poe2Areas.Area? to, string by, uint? at)
            {
                if (Open(to) && !found.Any(t => t.Area == to!.Id && t.By == by))
                    found.Add(new(to!.Id, by, at, [.. Poe2LaterQuests.Granted(_quests, to).Where(f => !_questFlags.Contains(f))]));
            }
            var known = _waypoints.Order(StringComparer.Ordinal).Select(Poe2Areas.ById).ToArray();
            var cell = Walk.Cell(now);
            uint? at = _objects.Select((o, i) => (Object: o, Id: ServerObjectId(i))).Where(o => AgentWaypoint(o.Object))
                .OrderBy(o => Math.Abs(o.Object.GridX - cell.X) + Math.Abs(o.Object.GridY - cell.Y)).Select(o => (uint?)o.Id).FirstOrDefault();
            var caravan = LaterActsTravel && Poe2Travel.Current is { } c && c.Town == here.Id ? c : null;
            // In the caravan the pin of a stop moves the caravan, whether its waypoint is known or not (Poe2Travel).
            foreach (var stop in caravan?.Stops ?? []) Add(Poe2Areas.ById(stop.Area), "caravan", null);
            if (at is not null || here.Town)
                foreach (var to in known.Where(a => caravan is null || !caravan.Stops.Any(s => s.Area == a?.Id))) Add(to, "waypoint", at);
            if (LaterActsTravel && here.Town)
                foreach (var to in here.Connections.Select(Poe2Areas.ById).Where(a => a is not null && !found.Any(t => t.Area == a.Id)
                             && !_exits.Any(e => e.InAreaTarget is null && e.DestinationHash16 == a.Hash)))
                    Add(to, "town", at);
            // An Act 4 island has no waypoint on the ground, and its way back to the port is the port's pin, from anywhere on it
            // (Agents/docs/poe2-island-travel.md).
            if (at is null && here is { Town: false, Act: 4 })
                foreach (var to in known.Where(a => a is { Town: true } && here.Connections.Contains(a.Id))) Add(to, "isle", null);
            if (TownPortalOn && PortalCharacter is not null && !here.Town) Add(Poe2TownPortals.TownFor(here, _waypoints), "portal", null);
            if (_portal is { Back: true } back) Add(Poe2Areas.ByHash(back.LeadsTo), "back", back.Id);
            return found;
        }
    }

    // The portal that stands here: the town's back, or the one just cast.
    AgentLandmark? AgentPortal(Func<double, double, double> from) =>
        _portal is { } p ? new(p.Id, "portal", "Portal", PortalObjectPoe2.MetadataPath, p.X, p.Y, from(p.X, p.Y), true) : null;
}
