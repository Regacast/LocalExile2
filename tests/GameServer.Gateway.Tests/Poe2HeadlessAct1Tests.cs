using GameServer.Data.Terrain.Generation;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>What Act 1 needs from the headless server besides the talks and clicks of <see cref="Poe2HeadlessQuestTests"/>:
/// Ogham Manor's stairs and lift, the quest items left behind, and the bosses whose type a client's blob cannot hold.</summary>
[Collection("Private campaign")]   // one test changes what every monster of the process may be made of
public class Poe2HeadlessAct1Tests
{
    double now;

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    // Three floors, each 100 cells square with a wall of nothing between: the way in, the middle, and the arena.
    static bool Floors(int x, int y) => y is >= 100 and <= 200 && (x is >= 100 and <= 200 || x is >= 300 and <= 400 || x is >= 500 and <= 600);

    [Fact]
    public void The_manors_floors_are_told_apart_and_its_stairs_and_lift_are_taken_with_a_click()
    {
        var manor = Poe2Areas.ById("G1_15")!;
        AreaTransitionObjectPoe2 Stair(int x, int to) => new(x, 150, manor.Hash, InAreaTarget: (to, 150));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(110, 150, 100), area: manor, walkable: Floors,
            exits: [new(100, 110, Poe2Areas.ById("G1_14")!.Hash), Stair(190, 310), Stair(310, 190),
                new(390, 150, manor.Hash, InAreaTarget: (520, 150)) { Lift = new("Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown", 1, 5, 4, 1.5) }],
            serverObjects: [new("Metadata/MiscellaneousObjects/Waypoint", 580, 150, ["Positioned", "Animated", "InteractionAction", "MinimapIcon", "StateMachine"])]);
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);

        AgentLandmark Place(string kind, string name) => session.AgentView(now, 0)!.Landmarks.Single(l => l.Kind == kind && l.Name == name && l.X != 310);
        var (stair, lift, arena) = (Place("way", "Stairs"), Place("way", "Lift"), Place("waypoint", "Waypoint"));
        Assert.Equal((stair.Id, stair.Id, null), (arena.Via, lift.Via, stair.Via));
        Assert.Null(Assert.Single(session.AgentView(now, 0)!.Exits).Via);

        player.Act(new(Use: stair.Id));
        Run(player, 6);
        Assert.InRange(session.Walk.Cell(now).X, 300, 400);
        Assert.Equal((lift.Id, null), (Place("waypoint", "Waypoint").Via, Place("way", "Lift").Via));
        Assert.NotNull(Assert.Single(session.AgentView(now, 0)!.Exits).Via);

        player.Act(new(Use: lift.Id));
        Run(player, 12);
        Assert.InRange(session.Walk.Cell(now).X, 500, 600);
        Assert.Null(Place("waypoint", "Waypoint").Via);
    }

    // The arena's two transitions: the graph describes neither, one names its connection itself, the other leads back to the gate.
    [Fact]
    public void The_way_to_the_Hunting_Grounds_is_the_one_the_arena_names_itself()
    {
        const string Exit = "Metadata/MiscellaneousObjects/AreaTransition_Animate", Arena = "1_7/Rooms/Unique/arena.arm", Gate = "1_7/Rooms/Unique/arena_gate.arm";
        static (PlacedTileObject, string) Line(string type, string room, int x, int y, string? transition) => (new(type, "a.ao", x, y, 0, 0, Transition: transition), room);
        var named = Poe2Exits.Lines([Line(Exit, Gate, 10, 10, "entrance1"), Line(Exit, Arena, 200, 90, "teleport2"), Line(Exit, Arena, 200, 20, "entrance3"),
            Line(Exit, Arena, 5, 5, "entrance4disabled"), Line("Metadata/MiscellaneousObjects/Waypoint", Arena, 6, 6, "entrance2"), Line(Exit, Arena, 7, 7, null)]);
        Assert.Equal([new(Gate, 1, 10, 10), new(Arena, 3, 200, 20)], named);

        var cemetery = Poe2Areas.ById("G1_7")!;
        Poe2Areas.PlacedObject[] objects = [new(Exit, "a.ao", Gate, 10, 10, 0), new(Exit, "a.ao", Arena, 200, 90, 0), new(Exit, "a.ao", Arena, 200, 20, 0)];
        IReadOnlyList<AreaTransitionObjectPoe2> Exits(bool lines) => Poe2Areas.Exits(cemetery, objects, [], new Dictionary<string, int> { [Gate] = 1 },
            entranceLines: lines ? [.. named.Select(n => (n.Room, n.Index, n.X, n.Y))] : null);
        Assert.Equal(["G1_6"], Exits(false).Select(e => Poe2Areas.ByHash(e.DestinationHash16)!.Id));
        Assert.Equal([("G1_6", 10, 10), ("G1_11", 200, 20)], Exits(true).Select(e => (Poe2Areas.ByHash(e.DestinationHash16)!.Id, e.GridX, e.GridY)));
        Assert.Equal(["G1_8", "G1_11", "G1_9"], Poe2HeadlessWays.NoWayTo(cemetery, Exits(false)).Select(a => a.Id));
        Assert.Equal(["G1_8", "G1_9"], Poe2HeadlessWays.NoWayTo(cemetery, Exits(true)).Select(a => a.Id));
    }

    [Fact]
    public void Fair_play_is_told_which_way_out_the_level_lacks_and_no_place()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(110, 150, 100), walkable: Floors, area: Poe2Areas.ById("G1_7")) { AgentNoWayTo = ["G1_11"], AgentSight = new() };
        new Poe2HeadlessPlayer(session).Enter(now);
        var view = session.AgentView(now, 0)!;
        Assert.True(view.Fair);
        Assert.Equal(["G1_11"], view.NoWayTo);
        Assert.Empty(view.Exits);
    }

    [Fact]
    public void An_area_without_inner_ways_needs_none()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(110, 150, 100), walkable: Floors, area: Poe2Areas.ById("G1_7"),
            serverObjects: [new("Metadata/MiscellaneousObjects/Waypoint", 580, 150, ["Positioned", "Animated", "InteractionAction", "MinimapIcon", "StateMachine"])]);
        new Poe2HeadlessPlayer(session).Enter(now);
        Assert.Null(Assert.Single(session.AgentView(now, 0)!.Landmarks).Via);
    }

    const string KeyId = "Metadata/Items/QuestItems/Gallows/Act1/GraveyardKey1";
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { new Poe2Items.ItemType(KeyId, 1, "Key", 0x3001, 1, 1, 1, 1, ["Base", "Quest"]) }.ToDictionary(t => t.Id);
    static readonly Poe2Quests Quests = new(["GraveyardKey1Held", "GraveyardKeysUsed"], [], questItems: new Dictionary<string, Poe2Quests.QuestItem>
        { [KeyId] = new("GraveyardKey1Held", "GraveyardKeysUsed") });

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Visit(IReadOnlyList<GroundQuestItem> left, params string[] flags)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), itemTypes: Types, quests: Quests, questFlags: flags,
            area: Poe2Areas.ById("G1_9")) { LeftQuestItems = left };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    // The boss that dropped it is not placed again in the same instance: without this Act 1 stops for good.
    [Fact]
    public void A_quest_item_left_behind_lies_there_on_the_next_visit()
    {
        var (session, player) = Visit([new(KeyId, 260, 200)]);
        var key = Assert.Single(session.AgentView(now, 0)!.Landmarks);
        Assert.Equal(("item", "Key", KeyId, 260, true), (key.Kind, key.Name, key.Type, key.X, key.Ready));
        Assert.Equal([new(KeyId, 260, 200)], session.QuestItemsLeft);

        player.Act(new(Use: key.Id));
        Run(player, 4);
        Assert.Contains("GraveyardKey1Held", session.QuestFlags);
        Assert.Empty(session.QuestItemsLeft);
        Assert.Empty(Visit([new(KeyId, 260, 200)], "GraveyardKey1Held").Session.QuestItemsLeft);
    }

    // A run that goes on from its save, or an area with another layout, has a new instance: the obelisks stay used by their flags.
    [Theory]
    [InlineData(new[] { 1 })]
    [InlineData(new int[0], "TreeOfSoulsRedValeRunesPickedUp2")]
    [InlineData(new int[0], "TreeOfSoulsRedValeRunesForged")]
    public void A_rune_not_picked_up_lies_by_its_used_obelisk_in_a_new_instance(int[] lies, params string[] flags)
    {
        var types = Poe2QuestObjects.Runes.Select((id, k) => new Poe2Items.ItemType(id, k, "Rune", 0x5001u + (uint)k, 1, 1, 1, 1, ["Base", "Quest"])).ToDictionary(t => t.Id);
        string[] held = ["TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesPickedUp3"];
        var quests = new Poe2Quests([.. held, "TreeOfSoulsRedValeRunesForged", .. Poe2QuestObjects.ObeliskFlags], [], questItems:
            Poe2QuestObjects.Runes.Select((id, k) => (id, Item: new Poe2Quests.QuestItem(held[k], "TreeOfSoulsRedValeRunesForged"))).ToDictionary(r => r.id, r => r.Item));
        ServerObjectPoe2 Obelisk(int x) => new(Poe2QuestObjects.Obelisk, x, 200, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable"])
            { StateDefaults = [("quest_drop", 0), ("activate", 0), ("unclickable", 0)] };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), itemTypes: types, quests: quests, area: Poe2Areas.ById("G1_5"),
            questFlags: ["TreeOfSoulsRedValeRunesPickedUp1", Poe2QuestObjects.ObeliskFlags[0], Poe2QuestObjects.ObeliskFlags[1], .. flags],
            serverObjects: [Obelisk(300), Obelisk(400), Obelisk(500)]) { QuestObjectsOn = true, LeftQuestItems = [] };
        Assert.Equal(lies.Select(k => new GroundQuestItem(Poe2QuestObjects.Runes[k], 300 + 100 * k, 200)), session.QuestItemsLeft);
    }

    [Theory]
    [InlineData("Metadata/Monsters/CrowBell/CrowBellBoss_", "SectorEvents")]
    [InlineData("Metadata/Monsters/MastodonBoss/MastodonBoss", "Brackets")]
    [InlineData("Metadata/Monsters/PerennialKingHumanBoss", "NPC")]
    public void Bosses_a_clients_blob_cannot_hold_are_placed_when_no_client_reads_it(string id, string component)
    {
        string[] components = [.. MonsterObjectPoe2.BaseComponents, "StateMachine", component];
        var varieties = new Dictionary<string, Poe2Monsters.Variety> { [id] = new(id, 7, components) };
        IReadOnlyList<Poe2Monster> Placed() => Poe2Monsters.InArea([new(id, null, null, 5, 6, 0)], varieties, 10, [], []);
        bool before = MonsterObjectPoe2.WithoutClient;
        try
        {
            MonsterObjectPoe2.WithoutClient = false;
            Assert.Empty(Placed());
            MonsterObjectPoe2.WithoutClient = true;
            Assert.NotEmpty(Assert.Single(Placed()).Object.Blob());
        }
        finally { MonsterObjectPoe2.WithoutClient = before; }
    }
}
