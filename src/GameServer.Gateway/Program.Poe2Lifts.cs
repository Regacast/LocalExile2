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

    /// <summary>Serve every in-area teleport the rooms pair, each taken with a click as a lift is: for the headless player only
    /// (Game_POE2_HEADLESS), where no client has to draw it. Arenas and chambers stand on ground of their own, so without its
    /// teleport a boss of the campaign can be out of reach. One the room starts disabled is opened by a script of the game this
    /// server does not run; it is served too, and an agent is only sent through it where no other way leads (inferred, not
    /// seen live).</summary>
    internal static bool Poe2AllTeleports { get; set; }

    /// <summary>The area's lifts; none with Game_POE2_IN_AREA=0. One without a name to show is left out with a note.</summary>
    internal static IEnumerable<AreaTransitionObjectPoe2> Poe2Lifts(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, List<string> notes,
        IReadOnlyList<AreaTransitionObjectPoe2>? served = null)
    {
        if (!Poe2InAreaOn) yield break;
        foreach (var t in layout.Teleports.Where(t => Poe2AllTeleports || Poe2LiftTypes.Contains(t.Type) && !t.Disabled))
        {
            if (served?.Any(e => e.InAreaTarget is not null && (e.GridX, e.GridY) == (t.X, t.Y)) == true) continue;     // the manor's stairs
            if (!Poe2AllTeleports && t.LabelRow is null && t.Label != GameServer.Data.Terrain.Generation.Poe2Teleports.AreaName)
            {
                notes.Add($"lift at ({t.X}, {t.Y}) in {t.Room}: no ClientStrings row for \"{t.Label}\", not created");
                continue;
            }
            var exit = t.Exit is { } e ? new InAreaLiftExitPoe2(e.Type, e.X, e.Y, e.Rotation) : null;
            yield return new(t.X, t.Y, area.Hash, Rotation: t.Rotation, Model: t.Model, InAreaTarget: (t.ToX, t.ToY))
            {
                Lift = new(t.Type, t.LabelRow, t.Reach, t.InteractionSeconds, t.TeleportDelay, exit) { Disabled = t.Disabled },
            };
        }
    }
}
