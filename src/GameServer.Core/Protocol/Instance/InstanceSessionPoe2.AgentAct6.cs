using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    /// <summary>The areas the World panel travels to from here: the waypoints, and the Ziggurat Refuge once Doryani has opened it
    /// (<see cref="Poe2Endgame.Unlocked"/>): he gives the Beast's Book of Specialisation there.</summary>
    IReadOnlyList<string> AgentWaypoints() =>
        [.. _waypoints.Concat(EndgameOn && Poe2Endgame.Hub is { } hub && Poe2Endgame.Unlocked(_questFlags) ? [hub.Id] : Array.Empty<string>())
            .Distinct().Order(StringComparer.Ordinal)];
}
