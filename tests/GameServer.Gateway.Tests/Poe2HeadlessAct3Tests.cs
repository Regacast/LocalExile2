using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

/// <summary>Act 3's quest places for the headless player (Poe2Act3Quests): the ones it has only to come near, the chests of a
/// quest, the camp's waypoint, and the lifts the server has seen on no client.</summary>
[Collection(nameof(LaterActsPoe2Tests))]   // changes the served areas
public class Poe2HeadlessAct3Tests : IDisposable
{
    const string Q = "Metadata/Items/QuestItems/Gallows/Act3/", Hammer = Q + "VaalForgermasterHammer", Oswald = "Metadata/NPC/Four_Act3/OswaldZigguratEncampment";
    static readonly string[] Items = [Poe2Act3Quests.Heart, Poe2Act3Quests.Dagger, Poe2Act3Quests.Venom, Q + "VaalSoulGem", Q + "ZigguratDoorKey", Hammer];
    static readonly Dictionary<string, Poe2Items.ItemType> Types = Items.Select((id, i) =>
        new Poe2Items.ItemType(id, 0x5000 + i, id[(id.LastIndexOf('/') + 1)..], (uint)(0x5000 + i), 1, 1, 1, 1, ["Base", "Quest"])).ToDictionary(t => t.Id);

    static readonly Poe2Quests Quests = new(
        ["SacrificialHeartHeld", "SacrificialHeartPlaced", "SacrificialHeartUsed", "SacrificialHeartDestroyed", "AggoratDaggerHeld", "AggoratDaggerUsed",
            "AggoratPastSacrificeTableSeen", "VaalCrystalHeld", "G3_2_2EntranceOpened", "ZigguratDoorKeyHeld", "G3_12EntranceOpened", "UsedWaterwaysLever",
            "WaterLevelLowered", "CrazySnakeLadyPotionAcquired", "CrazySnakeLadyPotionDelivered", "TreasureVaultHamerHeld", "TreasureVaultHamerDelivered"], [],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward> { ["SacrificialHeartDestroyed"] = new(2, 2) },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Poe2Act3Quests.Heart] = new("SacrificialHeartHeld", "SacrificialHeartPlaced"),
            [Poe2Act3Quests.Dagger] = new("AggoratDaggerHeld", "AggoratDaggerUsed"),
            [Poe2Act3Quests.Venom] = new("CrazySnakeLadyPotionAcquired", "CrazySnakeLadyPotionRewardSeen"),
            [Q + "VaalSoulGem"] = new("VaalCrystalHeld", "G3_2_2EntranceOpened"),
            [Q + "ZigguratDoorKey"] = new("ZigguratDoorKeyHeld", "G3_12EntranceOpened"),
            [Hammer] = new("TreasureVaultHamerHeld", null),
        });

    static readonly Poe2Areas.Area Town = new("G3_town", 0xf1ed, 44, ["G3_1", "G3_3"], Town: true, Act: 3), Utzaal = new("G3_14", 0x7a14, 43, ["G3_town", "G3_16"], Act: 3),
        Aggorat = new("G3_16", 0x7a16, 44, ["G3_14", "G3_17"], Act: 3);
    static readonly string[] ChestComponents = ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"];

    readonly List<Poe2Areas.Area> _served = [.. Poe2Areas.LaterActs];
    public Poe2HeadlessAct3Tests() => Poe2Areas.ServeLaterActs([Town, Utzaal, Aggorat]);
    public void Dispose() => Poe2Areas.ServeLaterActs(_served);

    double now;

    // A session of an area with what its level places, the player at (200, 200).
    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(Poe2Areas.Area area, string[] flags, (string Type, int X)[] places, string? chest = null, int chestX = 0,
        ServerObjectPoe2[]? objects = null)
    {
        var chests = chest is null ? [] : new[] { Poe2QuestObjects.ChestOf(new(chest, ChestComponents, "a.ao", ""), chestX, 200, 0, flags.ToHashSet(), new Random(1)) };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), itemTypes: Types, chests: chests, questFlags: flags, quests: Quests,
            area: area, random: new Random(1), serverObjects: objects)
        {
            QuestObjectsOn = true, RewardWindow = true, LaterActsTravel = true,
            QuestTriggers = [.. Poe2Act3Quests.Triggers([.. places.Select(p => new Poe2Areas.PlacedObject(p.Type, null, null, p.X, 200, 0))])],
        };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    void GoTo(InstanceSessionPoe2 session, Poe2HeadlessPlayer player, int x)
    {
        session.Walk.Place(x, 200, now);
        Run(player, 0.2);
    }

    void PickUp(InstanceSessionPoe2 session, Poe2HeadlessPlayer player)
    {
        var item = Assert.Single(session.AgentView(now, 200)!.Items);
        Assert.True(item.Quest);
        player.Act(new(PickUp: item.Id));
        Run(player, 3);
    }

    AgentLandmark Place(InstanceSessionPoe2 session, string type) => Assert.Single(session.AgentView(now, 0)!.Landmarks, l => l.Type == type);

    [Fact]
    public void The_heart_is_found_in_utzaal_and_sacrificed_in_aggorat()
    {
        var (utzaal, first) = Start(Utzaal, [], [(Poe2Act3Quests.HeartDropUtzaal, 260)]);
        Assert.Equal(("gate", "SacrificialHeartDrop", true, 60.0), (Place(utzaal, Poe2Act3Quests.HeartDropUtzaal) is var l) ? (l.Kind, l.Name, l.Ready, l.Distance) : default);
        Run(first, 0.2);
        Assert.Empty(utzaal.AgentView(now, 200)!.Items);
        GoTo(utzaal, first, 255);
        PickUp(utzaal, first);
        Assert.Contains("SacrificialHeartHeld", utzaal.QuestFlags);
        Assert.False(Place(utzaal, Poe2Act3Quests.HeartDropUtzaal).Ready);

        // In Aggorat the other marker gives no second one, and the altar waits for the dagger that lies on it.
        var (session, player) = Start(Aggorat, [.. utzaal.QuestFlags], [(Poe2Act3Quests.HeartDropAggorat, 260), (Poe2Act3Quests.HeartAltar, 400)], Poe2Act3Quests.DaggerChest, 405);
        Assert.False(Place(session, Poe2Act3Quests.HeartDropAggorat).Ready);
        GoTo(session, player, 260);
        Assert.Empty(session.AgentView(now, 200)!.Items);
        Assert.False(Place(session, Poe2Act3Quests.HeartAltar).Ready);
        GoTo(session, player, 395);
        Assert.DoesNotContain("SacrificialHeartDestroyed", session.QuestFlags);
        var dagger = Place(session, Poe2Act3Quests.DaggerChest);
        Assert.Equal(("chest", true), (dagger.Kind, dagger.Ready));
        player.Act(new(Use: dagger.Id));
        Run(player, 3);
        Assert.Equal(0, session.QuestPassivePoints);
        PickUp(session, player);
        Run(player, 0.2);
        Assert.Superset(new HashSet<string> { "SacrificialHeartPlaced", "AggoratDaggerUsed", "SacrificialHeartDestroyed" }, new HashSet<string>(session.QuestFlags));
        Assert.Equal((2, 2), (session.QuestPassivePoints, session.WeaponSetPassivePoints));
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Types[Poe2Act3Quests.Dagger].Hash);
        Assert.False(Place(session, Poe2Act3Quests.HeartAltar).Ready);
    }

    [Theory]
    [InlineData(Poe2Act3Quests.WaterwaysAltar, "VaalCrystalHeld", "G3_2_2EntranceOpened")]
    [InlineData(Poe2Act3Quests.TempleDoor, "ZigguratDoorKeyHeld", "G3_12EntranceOpened")]
    [InlineData(Poe2Act3Quests.FinalLever, null, "WaterLevelLowered")]
    public void A_door_takes_its_key_and_the_last_lever_drains_the_city(string type, string? needs, string sets)
    {
        if (needs is not null)
        {
            var (without, waiting) = Start(Town, [], [(type, 260)]);
            Assert.False(Place(without, type).Ready);
            GoTo(without, waiting, 255);
            Assert.DoesNotContain(sets, without.QuestFlags);
        }
        var (session, player) = Start(Town, needs is null ? [] : [needs], [(type, 260)]);
        Assert.True(Place(session, type).Ready);
        GoTo(session, player, 255);
        Assert.Contains(sets, session.QuestFlags);
        Assert.False(Place(session, type).Ready);
    }

    [Fact]
    public void The_venom_lies_in_the_corpse_once()
    {
        var (session, player) = Start(Aggorat, [], [], Poe2Act3Quests.VenomChest, 206);
        player.Act(new(Use: Place(session, Poe2Act3Quests.VenomChest).Id));
        Run(player, 3);
        var venom = Assert.Single(session.AgentView(now, 200)!.Items, i => i.Quest);
        player.Act(new(PickUp: venom.Id));
        Run(player, 3);
        Assert.Contains("CrazySnakeLadyPotionAcquired", session.QuestFlags);
        var (again, _) = Start(Aggorat, ["CrazySnakeLadyPotionDelivered"], [], Poe2Act3Quests.VenomChest, 206);
        Assert.Empty(again.AgentView(now, 0)!.Landmarks);
    }

    [Fact]
    public void Oswald_takes_the_hammer_from_a_click()
    {
        var oswald = new ServerObjectPoe2(Oswald, 206, 200, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"])
        {
            Talks = new Dictionary<int, NpcTalk> { [11] = new(11, "Quests", Requires: ["TreasureVaultHamerHeld"], Excludes: ["TreasureVaultHamerDelivered"],
                Start: ["TreasureVaultHamerDelivered"], Finish: "TreasureVaultHamerDelivered") },
        };
        var (session, player) = Start(Town, ["TreasureVaultHamerHeld"], [], objects: [oswald]);
        player.Act(new(Use: Place(session, Oswald).Id));
        Run(player, 4);
        Assert.Contains("TreasureVaultHamerDelivered", session.QuestFlags);
        Assert.DoesNotContain("TreasureVaultHamerHeld", session.QuestFlags);
    }

    [Fact]
    public void The_camp_has_its_waypoint_and_one_who_comes_back_from_the_past_stands_by_it()
    {
        const string room = "3_town/Rooms/town_01.arm", past = "3_town/Rooms/past_town_01.arm";
        var layout = ServerLevelsPoe2.From(new Poe2Level("G3_town", 1, 2500, 1200, Enumerable.Repeat((byte)1, 2500 * 1200).ToArray(),
        [
            new("Metadata/Terrain/Gallows/Act3/3_town/Objects/WaypointTimePast", "p.ao", past, 2357, 938, 0),
            new(Poe2Act3Quests.CampWaypoint, "w.ao", room, 705, 692, 0),
            new("Metadata/MiscellaneousObjects/AreaTransition_Animate", "g.ao", past, 2357, 263, 0),
        ], [], new Dictionary<string, Poe2Entrance> { [past] = new(1) }, 0, 0, []));
        var gate = Town with { Connections = ["G3_14"] };
        Poe2Areas.ServeLaterActs([gate, Utzaal]);
        var (exits, objects) = Program.Poe2Layout("test", gate.Hash, 1, layout);
        Assert.Equal((705, 692), Assert.Single(objects, o => o.Type == Poe2Areas.WaypointType) is var w ? (w.X, w.Y) : default);
        Assert.Equal(Utzaal.Hash, Assert.Single(exits).DestinationHash16);

        const uint ticket = 0xc0ffee33;
        Poe2Areas.CameFrom[ticket] = new(Utzaal.Hash);
        var at = Program.Poe2Spawn("test", ticket, gate.Hash, exits, objects, layout.Walkable);
        Assert.InRange(Math.Max(Math.Abs(at.X - 705), Math.Abs(at.Y - 692)), 1, 30);
    }

    [Fact]
    public void Without_a_client_a_lift_no_client_was_seen_with_can_be_ridden()
    {
        static Poe2Teleport Lift(string type, int x, bool disabled = false) => new(type, "m.ao", "r/a.arm", x, 1, 0, 1, disabled, null, null, 3, 2, "r/b.arm", null) { Reach = 5 };
        const string vault = "Metadata/Terrain/Gallows/Act3/3_9/Objects/BossLiftTransitionDown";
        var layout = ServerLevelsPoe2.From(new Poe2Level("G3_14", 1, 4, 4, new byte[16], [], [], new Dictionary<string, Poe2Entrance>(), 0, 0, [])
            { Teleports = [Lift(vault, 1), Lift(vault, 2, disabled: true), Lift("Metadata/MiscellaneousObjects/AreaTransition_Animate", 3)] });
        var way = Assert.Single(Program.Poe2OtherLifts(Utzaal, layout, [new(3, 1, Utzaal.Hash)]));
        Assert.Equal((1, 1, (3, 2), vault), (way.GridX, way.GridY, way.InAreaTarget!.Value, way.Lift!.TypePath));
    }
}
