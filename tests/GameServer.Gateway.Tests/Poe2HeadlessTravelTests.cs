using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The headless player's travel between areas and acts (AgentTravel), on made-up later acts.</summary>
[Collection(nameof(LaterActsPoe2Tests))]   // both change the served areas
public class Poe2HeadlessTravelTests : IDisposable
{
    const string Name = "TravelTester";
    static readonly Poe2Areas.Area Vastiri = new("G2_1", 0x2001, 16, ["G1_town", "G2_town"], Act: 2),
        Caravan = new("G2_town", 0x2000, 16, ["G2_1", "G2_2", "G2_11", "G2_13"], Town: true, Act: 2), Traitor = new("G2_2", 0x2002, 17, ["G2_town", "G2_3"], Act: 2),
        Deshar = new("G2_3", 0x2003, 18, ["G2_2"], Act: 2), Shut = new("G2_11", 0x2011, 30, ["G2_town"], Act: 2), Trial = new("G2_13", 0x2013, 22, ["G2_town"], Act: 2),
        Port = new("G4_town", 0xd423, 53, ["G4_1_1"], Town: true, Act: 4), Isle = new("G4_1_1", 0x47a7, 46, ["G4_town", "G4_1_2"], Act: 4),
        Warrens = new("G4_1_2", 0x654d, 47, ["G4_1_1"], Act: 4),
        Ziggurat = new("G3_town", 0x3000, 33, ["G3_3", "G3_14"], Town: true, Act: 3), Ruins = new("G3_3", 0x3003, 34, ["G3_town"], Act: 3),
        Utzaal = new("G3_14", 0x3014, 43, ["G3_town"], Act: 3);

    static readonly Poe2Quests Quests = new(["RisuRevealedTraitorsPassage", "TravelledToPlainsOfVastiri", "NEVER_SET"],
        [new("G1_town", 0x3f70, 1, true), new("G1_2", 0x9875, 1, false), new("G2_town", 0x2000, 2, true), new("G2_1", 0x2001, 2, false), new("G2_3", 0x2003, 2, false),
            new("G4_town", 0xd423, 4, true)],
        granted: new Dictionary<string, string[]> { ["G2_1"] = ["TravelledToPlainsOfVastiri"], ["G2_2"] = ["RisuRevealedTraitorsPassage"], ["G2_11"] = ["NEVER_SET"] });

    double now;

    public Poe2HeadlessTravelTests()
    {
        Poe2Areas.ServeLaterActs([Vastiri, Caravan, Traitor, Deshar, Shut, Trial, Port, Isle, Warrens, Ziggurat, Ruins, Utzaal]);
        Poe2Travel.Current = new("G2_town", [new(0, "G2_1"), new(1, "G2_2", null, ["G2_3"])]);
        Poe2Travel.Enabled = true;
    }

    public void Dispose()
    {
        Poe2Areas.ServeLaterActs([]);
        (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        Poe2TownPortals.Close(Name);
    }

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(string area, string[] waypoints, params ServerObjectPoe2[] objects)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), serverObjects: objects, quests: Quests,
            area: Poe2Areas.ById(area), waypoints: waypoints, random: new Random(1), levelStarts: [0, 1, 2])
        { LaterActsTravel = true, TownPortalOn = true, PortalCharacter = Name, PortalInstance = 3, TownPortalSpot = (205, 200, 0) };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        Run(player, 0.1);
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    static ServerObjectPoe2 Waypoint(int x) => new("Metadata/MiscellaneousObjects/Waypoint", x, 200, ["Positioned", "BaseEvents", "Animated", "InteractionAction"]);

    static string[] Ways(InstanceSessionPoe2 session, double now) => [.. session.AgentView(now, 0)!.Travel.Select(t => $"{t.By} {t.Area}")];

    [Fact]
    public void The_camp_leads_to_the_next_act_and_a_known_waypoint_from_its_waypoint_only()
    {
        var (session, player) = Start("G1_town", ["G1_2"], Waypoint(230));
        Assert.Contains("waypoint G1_2", Ways(session, now));
        var east = session.AgentView(now, 0)!.Travel.Single(t => t.Area == "G2_1");
        Assert.Equal(("town", session.AgentView(now, 0)!.Landmarks.Single(l => l.Kind == "waypoint").Id), (east.By, east.At));
        Assert.Equal(["TravelledToPlainsOfVastiri"], east.Missing);

        player.Act(new(Travel: "G2_1"));
        Run(player, 0.2);
        Assert.Null(session.LeavingTo);     // 30 cells from the waypoint

        (session, player) = Start("G1_town", ["G1_2"], Waypoint(210));
        player.Act(new(Travel: "G2_1"));
        Run(player, 0.2);
        Assert.Equal((Vastiri.Hash, false), (session.LeavingTo, session.LeavingAtWaypoint));
    }

    [Fact]
    public void The_caravan_goes_to_its_stops_and_the_world_panel_to_the_rest()
    {
        var (session, player) = Start("G2_town", ["G1_town", "G2_1", "G2_3"]);
        // G2_11 asks for a flag nothing sets: the game never opens it.
        Assert.Equal(["caravan G2_1", "caravan G2_2", "waypoint G1_town", "waypoint G2_3", "town G2_13"], Ways(session, now));
        player.Act(new(Travel: "G2_2"));
        Run(player, 0.2);
        Assert.Equal((Traitor.Hash, (int?)1), (session.LeavingTo, session.CaravanStopTaken));
    }

    [Fact]
    public void Utzaals_gate_stands_where_no_one_walks_so_the_world_panel_leads_there()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), serverObjects: [Waypoint(210)], quests: Quests,
            exits: [new AreaTransitionObjectPoe2(260, 200, Ruins.Hash), new AreaTransitionObjectPoe2(900, 900, Utzaal.Hash)],
            area: Ziggurat, waypoints: [], random: new Random(1), levelStarts: [0, 1, 2]) { LaterActsTravel = true };
        new Poe2HeadlessPlayer(session).Enter(now);

        var view = session.AgentView(now, 0)!;
        Assert.Equal(["G3_3"], view.Exits.Select(e => e.Destination));
        Assert.Contains("town G3_14", Ways(session, now));
        Assert.DoesNotContain("town G3_3", Ways(session, now));     // that one is walked to
    }

    [Fact]
    public void An_area_the_server_could_not_make_is_no_longer_a_way()
    {
        var (session, _) = Start("G2_town", []);
        session.AgentClosed = ["G2_2"];
        Assert.Equal(["caravan G2_1", "town G2_13"], Ways(session, now).Where(w => !w.StartsWith("waypoint")));
        Assert.Equal(["G2_2"], session.AgentView(now, 0)!.Closed);
    }

    [Fact]
    public void Kingsmarch_is_reached_from_anywhere_on_an_isle_and_an_isle_from_kingsmarch()
    {
        var (session, player) = Start("G4_1_1", ["G4_town", "G1_town"]);
        Assert.Equal(["isle G4_town", "portal G4_town"], Ways(session, now));
        player.Act(new(Travel: "G4_town", By: "isle"));
        Run(player, 0.2);
        Assert.Equal((Port.Hash, true), (session.LeavingTo, session.LeavingAtWaypoint));

        (session, player) = Start("G4_town", ["G4_town"]);
        player.Act(new(Travel: "G4_1_1"));
        Run(player, 0.2);
        Assert.Equal(Isle.Hash, session.LeavingTo);
    }

    [Fact]
    public void A_portal_to_town_is_cast_and_taken_and_leads_back()
    {
        var (session, player) = Start("G4_1_2", ["G4_town"]);
        Assert.Equal(["portal G4_town"], Ways(session, now));
        player.Act(new(Travel: "G4_town"));
        Run(player, 1);
        Assert.Null(session.LeavingTo);     // still casting
        Run(player, 5);
        Assert.Equal((Port.Hash, true), (session.LeavingTo, session.LeavingByPortal is not null));

        (session, player) = Start("G4_town", ["G4_town"]);
        Assert.Contains("back G4_1_2", Ways(session, now));
        Assert.Equal("portal", session.AgentView(now, 0)!.Landmarks.Single().Kind);
        player.Act(new(Travel: "G4_1_2"));
        Run(player, 4);
        Assert.Equal((Warrens.Hash, 3ul), (session.LeavingTo, session.LeavingByPortal!.Instance));
        Assert.NotNull(session.LeavingByPortal.ArriveAt);
    }

    static ServerLevelsPoe2.AreaData Level(string rows)
    {
        var lines = rows.Split('/');
        return new("generated", [.. lines.SelectMany(l => l.Select(c => (byte)(c == '.' ? 1 : 0)))], lines[0].Length, lines.Length, [], new Dictionary<string, int>());
    }

    static readonly string Open = string.Join("/", Enumerable.Repeat(new string('.', 200), 9)),
        Walled = string.Join("/", Enumerable.Repeat(new string('.', 100) + "#" + new string('.', 99), 9));

    static IReadOnlyList<AreaTransitionObjectPoe2> TwoExits(Poe2Areas.Area area, uint seed, ServerLevelsPoe2.AreaData layout) => [new(5, 4, 0x2000), new(195, 4, 0x2003)];

    [Fact]
    public async Task A_layout_that_does_not_generate_or_whose_exits_are_apart_gives_way_to_another()
    {
        var asked = new List<uint>();
        var layouts = new Poe2HeadlessLayouts(new Random(1), (area, seed) =>
        {
            asked.Add(seed);
            return asked.Count switch
            {
                1 => throw new InvalidDataException("overlap"),
                2 => Task.FromResult(Level(Walled)),
                3 => Task.FromResult(new ServerLevelsPoe2.AreaData("none", null, 0, 0, null, new Dictionary<string, int>())),
                _ => Task.FromResult(Level(Open)),
            };
        }, TwoExits);
        var made = await layouts.Get(Traitor.Hash);
        Assert.Equal((4, asked[3], 1ul), (asked.Count, made!.Seed, made.Instance));
        Assert.Same(made, await layouts.Get(Traitor.Hash));

        layouts.Fresh(Traitor.Hash);
        var anew = await layouts.Get(Traitor.Hash);
        Assert.Equal((5, 2ul), (asked.Count, anew!.Instance));
        Assert.NotEqual(made.Seed, anew.Seed);
    }

    [Fact]
    public async Task An_area_no_seed_works_for_is_closed_for_a_while_only()
    {
        var layouts = new Poe2HeadlessLayouts(new Random(1), (_, _) => throw new InvalidDataException("no"), TwoExits);
        Assert.Null(await layouts.Get(Traitor.Hash));
        layouts.Close(Traitor.Hash, 100);
        Assert.Equal([Traitor.Hash], layouts.Closed(101));
        Assert.Empty(layouts.Closed(100 + Poe2HeadlessLayouts.ClosedSeconds));
    }

    [Fact]
    public void Stairs_join_the_parts_of_an_area()
    {
        Assert.Equal(1, Poe2HeadlessLayouts.Unreached(Level(Walled), [new(5, 4, 0x2000), new(195, 4, 0x2003)]));
        Assert.Equal(0, Poe2HeadlessLayouts.Unreached(Level(Walled), [new(5, 4, 0x2000), new(195, 4, 0x2003), new(60, 4, 0x2002, InAreaTarget: (150, 4))]));
    }

    [Fact]
    public async Task Only_the_last_areas_are_held_and_an_older_one_comes_back_with_its_seed()
    {
        var asked = new List<(string Area, uint Seed)>();
        var layouts = new Poe2HeadlessLayouts(new Random(1), (area, seed) => { asked.Add((area, seed)); return Task.FromResult(Level(Open)); }, TwoExits);
        var first = await layouts.Get(Vastiri.Hash);
        foreach (var area in new[] { Caravan, Traitor, Deshar, Trial, Port, Isle }) await layouts.Get(area.Hash);
        var again = await layouts.Get(Vastiri.Hash);
        Assert.Equal((8, first!.Seed, first.Instance), (asked.Count, again!.Seed, again.Instance));
    }
}
