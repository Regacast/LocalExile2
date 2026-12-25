using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The in-area lifts a generated level's rooms write out (Poe2Teleports), served as exits the player rides.
partial class Program
{
    /// <summary>The object types served as lifts. The rule that pairs them (Poe2Teleports) holds for every in-area
    /// teleport; only these were checked on the client. The manor's stairs stay with Poe2InAreaExits. The client hides the
    /// way up from a lone player in the arena (PORTING-POE2.md wave 86, "The manor's lift").</summary>
    internal static readonly IReadOnlySet<string> Poe2LiftTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown",
        "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionUp",
    };

    /// <summary>Without a client (Game_POE2_HEADLESS=1) every in-area teleport of the level can be ridden, whatever its type: there is
    /// no client that could stop at a component it does not know. Mektul's arena in the Molten Vault is reached by one.</summary>
    static readonly bool Poe2AnyLift = Environment.GetEnvironmentVariable("Game_POE2_HEADLESS") == "1";

    /// <summary>The level's in-area teleports that are none of <see cref="Poe2LiftTypes"/> nor one of the <paramref name="exits"/>
    /// already.</summary>
    internal static IEnumerable<AreaTransitionObjectPoe2> Poe2OtherLifts(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits) =>
        layout.Teleports.Where(t => !t.Disabled && !Poe2LiftTypes.Contains(t.Type) && !exits.Any(e => e.GridX == t.X && e.GridY == t.Y))
            .Select(t => new AreaTransitionObjectPoe2(t.X, t.Y, area.Hash, Rotation: t.Rotation, Model: t.Model, InAreaTarget: (t.ToX, t.ToY))
                { Lift = new(t.Type, t.LabelRow, t.Reach, t.InteractionSeconds, t.TeleportDelay, null) });

    /// <summary>The area's lifts; none with Game_POE2_IN_AREA=0. One without a name to show is left out with a note.</summary>
    internal static IEnumerable<AreaTransitionObjectPoe2> Poe2Lifts(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, List<string> notes)
    {
        if (!Poe2InAreaOn) yield break;
        foreach (var t in layout.Teleports.Where(t => Poe2LiftTypes.Contains(t.Type) && !t.Disabled))
        {
            if (t.LabelRow is null && t.Label != GameServer.Data.Terrain.Generation.Poe2Teleports.AreaName)
            {
                notes.Add($"lift at ({t.X}, {t.Y}) in {t.Room}: no ClientStrings row for \"{t.Label}\", not created");
                continue;
            }
            var exit = t.Exit is { } e ? new InAreaLiftExitPoe2(e.Type, e.X, e.Y, e.Rotation) : null;
            yield return new(t.X, t.Y, area.Hash, Rotation: t.Rotation, Model: t.Model, InAreaTarget: (t.ToX, t.ToY))
            {
                Lift = new(t.Type, t.LabelRow, t.Reach, t.InteractionSeconds, t.TeleportDelay, exit),
            };
        }
    }
}
