using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

// Travel between areas besides the exits (AgentTravel): each way with the message the client sends for it.
internal sealed partial class Poe2HeadlessPlayer
{
    // The World panel opens at a waypoint only; a portal is cast where the character stands, and stands for a moment first.
    const double WaypointReach = 20, PortalSeconds = 8, PortalClick = 2;
    double _portalUntil, _nextPortalClick;

    void Travel(string area, string? by, double now)
    {
        if (session.AgentView(now, 0) is not { } view) return;
        bool Beside(AgentTravel t) => t.At is null || view.Landmarks.Any(l => l.Id == t.At && l.Distance <= WaypointReach);
        var to = Poe2Areas.ById(area)!;
        if (view.Travel.FirstOrDefault(t => t.Area == area && (by is null || t.By == by) && Beside(t)) is not { } way)
        {
            Console.WriteLine($"[headless] no travel to {area}{(by is null ? "" : $" by {by}")} from here");
            return;
        }
        switch (way.By)
        {
            case "caravan":
                if (Poe2Travel.Current?.Stops.FirstOrDefault(s => s.Area == area) is { } stop)
                    session.Handle(new LoginWriter().U16(Poe2Travel.CaravanStopId).U8(0).U8((byte)stop.Index).ToArray(), now);
                break;
            case "portal":
                // One that still stands near serves again.
                if (!view.Landmarks.Any(l => l.Kind == "portal" && l.Distance <= WaypointReach)) session.Handle([0, (byte)TownPortalPoe2.CreateId, 0], now);
                _portalUntil = now + PortalSeconds;
                break;
            case "back":
                _portalUntil = now + PortalSeconds;
                break;
            default:
                session.Handle(new LoginWriter().U16(InstanceWaypointsPoe2.TravelId).U8(0).U16(to.Hash).U32(way.At ?? 0).U8(0).ToArray(), now);
                break;
        }
    }

    void TakePortal(double now)
    {
        if (now >= _portalUntil || now < _nextPortalClick || session.TownPortal is not { } portal) return;
        _nextPortalClick = now + PortalClick;
        var at = session.Walk.Cell(now);
        if (Math.Max(Math.Abs(portal.X - at.X), Math.Abs(portal.Y - at.Y)) > WaypointReach) return;
        session.Handle(Use(0x20000000u | InstanceSessionPoe2.InteractionActionId, portal.Id, portal.X, portal.Y), now);
        session.Handle(ReleaseButton, now);
    }
}
