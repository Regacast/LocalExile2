using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

// The lifts of a generated level reach the area's exits, and no other in-area teleport does.
[Collection("Private campaign")]
public class InAreaLiftPoe2Tests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("poe2lift").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    const string Down = "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown",
        Up = "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionUp";

    static Poe2Teleport Teleport(string type, string? label, int? row, bool disabled = false, Poe2PlacedObject? exit = null) =>
        new(type, "m.ao", "r/a.arm", 1, 1, 0.5f, 5, disabled, label, row, 3, 2, "r/b.arm", exit)
        { Reach = 5, InteractionSeconds = 4, TeleportDelay = 1.5f };

    ServerLevelsPoe2 Levels(params Poe2Teleport[] teleports) => new(ServerLevelsPoe2.Mode.Fallback, _folder,
        (area, seed) => new(area, seed, 4, 4, new byte[16], [], [], new Dictionary<string, Poe2Entrance>(), 7, 0, []) { Teleports = teleports }, _ => { });

    [Fact]
    public async Task The_manors_lift_is_an_exit_the_player_rides()
    {
        var manor = Poe2Areas.ById("G1_15")!;
        var layout = await Levels(Teleport(Down, "Arena", 111, exit: new(Down + "End", null, "r/b.arm", 3, 3, 1)),
            Teleport(Up, Poe2Teleports.AreaName, null)).Load(manor.Id, 1);

        var (exits, _) = Program.Poe2Layout("local-test", manor.Hash, 1, layout);

        Assert.Equal(2, exits.Count);
        Assert.All(exits, e => Assert.Equal((1, 1, manor.Hash, (3, 2)), (e.GridX, e.GridY, e.DestinationHash16, e.InAreaTarget!.Value)));
        var lift = exits[0].Lift!;
        Assert.Equal((Down, 111, 5, 5.5), (lift.TypePath, lift.LabelRow, lift.Reach, lift.RideSeconds));
        Assert.Equal((Down + "End", 3, 3, 1f), (lift.Exit!.TypePath, lift.Exit.GridX, lift.Exit.GridY, lift.Exit.Rotation));
        Assert.Null(exits[1].Lift!.LabelRow);                                         // shows the area's name
        Assert.Null(exits[1].Lift!.Exit);
    }

    [Fact]
    public async Task Other_teleports_disabled_ones_and_unknown_names_are_not_served()
    {
        var manor = Poe2Areas.ById("G1_15")!;
        var layout = await Levels(Teleport("Metadata/MiscellaneousObjects/AreaTransition_Animate", null, null),
            Teleport(Down, "Arena", 111, disabled: true), Teleport(Up, "NoSuchString", null)).Load(manor.Id, 1);
        var notes = new List<string>();

        Assert.Empty(Program.Poe2Lifts(manor, layout, notes));
        Assert.Equal(["lift at (1, 1) in r/a.arm: no ClientStrings row for \"NoSuchString\", not created"], notes);
    }

    // Without a client to draw them, every pair counts: an arena on ground of its own is out of reach without its teleport.
    [Fact]
    public async Task Without_a_client_every_paired_teleport_is_served_but_the_stairs_once()
    {
        var area = Poe2Areas.ById("G1_11")!;
        var layout = await Levels(Teleport("Metadata/MiscellaneousObjects/AreaTransition_Animate", null, null),
            Teleport("Metadata/MiscellaneousObjects/AreaTransition", null, null, disabled: true) with { X = 2 }).Load(area.Id, 1);
        bool before = Program.Poe2AllTeleports;
        try
        {
            Program.Poe2AllTeleports = true;
            var ways = Program.Poe2Lifts(area, layout, []).ToArray();
            Assert.Equal([(1, false), (2, true)], ways.Select(w => (w.GridX, w.Lift!.Disabled)));
            Assert.Equal(2, Assert.Single(Program.Poe2Lifts(area, layout, [], [new(1, 1, area.Hash, InAreaTarget: (3, 2))])).GridX);
        }
        finally { Program.Poe2AllTeleports = before; }
    }
}
