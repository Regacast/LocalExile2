using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>What Act 2 needs from the headless server: the Final Letter in the corpses of Deshar with Shambrin's
/// book for it, and the Water Goddess, whom no ground comes near.</summary>
public class Poe2HeadlessAct2Tests
{
    const string BookId = "Metadata/Items/QuestItems/Gallows/Act2/FinalLetterSkillBook";
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Poe2QuestObjects.FinalLetter, BookId, Poe2LaterQuests.Essence }
        .Select((id, k) => new Poe2Items.ItemType(id, k + 1, id.Split('/')[^1], 0x3001u + (uint)k, 1, 1, 1, 1, ["Base", "Quest"])).ToDictionary(t => t.Id);

    static readonly Poe2Quests Quests = new(
        ["SuicideNoteHeld", "SuicideNoteUnavailable", "SuicideNoteDelivered", "SuicideNoteRewardSeen", "FinalLetterSkillBookHeld", "FinalLetterSkillBookUsed",
            Poe2LaterQuests.GoddessPlea, Poe2LaterQuests.GoddessBurned, Poe2LaterQuests.EssenceDropped, "EssenceOfTheWaterGodHeld", "EssenceOfTheWaterGodUsed"], [],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward> { ["FinalLetterSkillBookUsed"] = new(2, 2) },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Poe2QuestObjects.FinalLetter] = new("SuicideNoteHeld", "SuicideNoteUnavailable"),
            [BookId] = new("FinalLetterSkillBookHeld", "FinalLetterSkillBookUsed", "skill_book"),
            [Poe2LaterQuests.Essence] = new("EssenceOfTheWaterGodHeld", "EssenceOfTheWaterGodUsed"),
        },
        offers: [new("FindTheSuicideNote", null, [(BookId, 1, 1)], Direct: true)]);

    static readonly string[] Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon"];

    double now;

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(int[] corpses, string[] flags, IReadOnlyList<ServerObjectPoe2>? objects = null,
        Func<int, int, bool>? walkable = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), itemTypes: Types, questFlags: flags, quests: Quests,
            serverObjects: objects, walkable: walkable, levelStarts: [0, 1, 2],
            chests: Poe2QuestObjects.WithQuestDrops([.. corpses.Select(x => new ChestObjectPoe2(Poe2QuestObjects.FallenDekhara, x, 200, ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"]))]))
            { LaterActsTravel = true, QuestObjectsOn = true, RewardWindow = true };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    AgentLandmark? Place(InstanceSessionPoe2 session, string kind) => session.AgentView(now, 0)!.Landmarks.FirstOrDefault(l => l.Kind == kind);

    [Fact]
    public void A_corpse_of_Deshar_holds_the_final_letter_and_Shambrin_gives_a_book_of_passive_points_for_it()
    {
        ServerObjectPoe2 shambrin = new("Metadata/NPC/Four_Act2/MarakethTrader", 200, 230, Components)
        {
            Talks = new NpcTalk[]
            {
                new(15, "Quests", Requires: ["SuicideNoteHeld"], Excludes: ["SuicideNoteDelivered"], Start: ["SuicideNoteDelivered"], Finish: "SuicideNoteDelivered"),
                new(16, "QuestReward", Requires: ["SuicideNoteDelivered"], Excludes: ["FinalLetterSkillBookUsed"], Start: ["SuicideNoteRewardSeen"], Offer: "FindTheSuicideNote"),
            }.ToDictionary(t => t.Index),
        };
        var (session, player) = Start([240, 280], [], [shambrin]);
        var corpse = Place(session, "chest")!;
        Assert.Equal((Poe2QuestObjects.FallenDekhara, 240, true), (corpse.Type, corpse.X, corpse.Ready));
        player.Act(new(Use: corpse.Id));
        Run(player, 5);
        Assert.False(Place(session, "chest")!.Ready);       // the other one has nothing more
        player.Act(new(Use: Place(session, "item")!.Id));
        Run(player, 4);
        Assert.Contains("SuicideNoteHeld", session.QuestFlags);

        player.Act(new(Use: Place(session, "npc")!.Id));
        Run(player, 20);
        Assert.Contains("SuicideNoteUnavailable", session.QuestFlags);
        player.Act(new(UseItem: Assert.Single(session.AgentView(now, 0)!.QuestItems).Id));
        Run(player, 0.1);
        Assert.Contains("FinalLetterSkillBookUsed", session.QuestFlags);
        Assert.Equal((2, 2), (session.QuestPassivePoints, session.WeaponSetPassivePoints));
    }

    [Theory]
    [InlineData("SuicideNoteHeld")]
    [InlineData("SuicideNoteUnavailable")]
    public void The_letter_is_found_once(string flag)
    {
        var (session, player) = Start([240], [flag]);
        var corpse = Place(session, "chest")!;
        Assert.False(corpse.Ready);
        player.Act(new(Use: corpse.Id));
        Run(player, 5);
        Assert.Empty(session.GroundItems);
    }

    // Her altar: nothing to stand on for 24 cells around it.
    static bool Shrine(int x, int y) => x is >= 100 and <= 320 && y is >= 150 and <= 250 && Math.Max(Math.Abs(x - 280), Math.Abs(y - 200)) > 24;

    [Fact]
    public void The_goddess_is_listed_where_one_can_stand_and_is_heard_and_burned_from_there()
    {
        ServerObjectPoe2 goddess = new(Poe2LaterQuests.Goddesses[1], 280, 200, [.. Components, "StateMachine"])
        {
            StateDefaults = [("burned", 0)],
            Talks = new NpcTalk[] { new(2, "Quests", Excludes: [Poe2LaterQuests.GoddessPlea], Start: [Poe2LaterQuests.GoddessPlea], Finish: Poe2LaterQuests.GoddessPlea) }.ToDictionary(t => t.Index),
        };
        var burn = Poe2ServerObjects.Of(new(Poe2LaterQuests.GoddessBurn, ["Positioned", "BaseEvents", "Transitionable", "Animated", "InteractionAction"]), 280, 200);
        var (session, player) = Start([], [], [goddess, burn], Shrine);
        var plea = Place(session, "npc")!;
        Assert.Equal((255, 200, true), (plea.X, plea.Y, plea.Ready));
        Assert.False(Place(session, "use")!.Ready);

        player.Act(new(Use: plea.Id));
        Run(player, 12);
        Assert.Contains(Poe2LaterQuests.GoddessPlea, session.QuestFlags);
        player.Act(new(Use: Place(session, "use") is { Ready: true } fire ? fire.Id : throw new InvalidOperationException("nothing to burn")));
        Run(player, 14);
        Assert.Contains(Poe2LaterQuests.GoddessBurned, session.QuestFlags);
        player.Act(new(Use: Place(session, "item")!.Id));
        Run(player, 4);
        Assert.Contains("EssenceOfTheWaterGodHeld", session.QuestFlags);
    }

    // The Essence falls only while someone is near, and may have waited since an earlier visit.
    [Fact]
    public void An_essence_that_never_fell_is_a_place_to_go_to()
    {
        ServerObjectPoe2 goddess = new(Poe2LaterQuests.Goddesses[1], 280, 200, [.. Components, "StateMachine"]) { StateDefaults = [("burned", 0)] };
        var (session, player) = Start([], [Poe2LaterQuests.GoddessPlea, Poe2LaterQuests.GoddessBurned], [goddess], Shrine);
        var spot = Place(session, "spot")!;
        Assert.Equal((Poe2LaterQuests.Essence, 255, 200, true), (spot.Type, spot.X, spot.Y, spot.Ready));
        player.Act(new(Move: [1, 0]));
        for (int k = 0; k < 40 && Place(session, "item") is null; k++) Run(player, 0.2);
        Assert.NotNull(Place(session, "item"));
        Assert.Null(Place(session, "spot"));
    }

    const string East = "triggerer.EnableWaypoint(G3_1); triggerer.AreaTransitionTo(G3_1, false, 0.1); triggerer.FinishNPCChat();";

    // Asala's option sets no flag: it only opens the waypoint and goes there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_way_to_the_next_act_is_an_option_that_sets_no_flag_and_comes_last(bool travels)
    {
        ServerObjectPoe2 asala = new("Metadata/NPC/Four_Act2/MarakethMatriarchCouncil", 203, 200, Components)
        {
            Talks = new NpcTalk[]
            {
                new(21, "Quests", Requires: ["HoodedOneA2Revealed"], Excludes: ["Visited-G3_1"], Script: East),
                new(22, "Quests", Excludes: ["Farewell"], Start: ["Farewell"], Finish: "Farewell"),
            }.ToDictionary(t => t.Index),
        };
        InstanceSessionPoe2 Camp(params string[] flags) => new(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), questFlags: flags,
            quests: new Poe2Quests(["Farewell", "HoodedOneA2Revealed"], [new("G2_town", 0x1111, 2, true), new("G3_1", 0x2222, 3, false)]), serverObjects: [asala]) { QuestTravel = travels };
        var early = Camp("Farewell");
        new Poe2HeadlessPlayer(early).Enter(now);
        Assert.False(Place(early, "npc")!.Ready);

        var session = Camp("HoodedOneA2Revealed");
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        player.Act(new(Use: Place(session, "npc")!.Id));
        for (int k = 0; k < 100 && session.AgentDialogue is null; k++) Run(player, 0.01);
        Assert.Equal([22, 21], session.AgentDialogue!.Options);
        Run(player, 20);
        Assert.Contains("Farewell", session.QuestFlags);
        Assert.Contains("G3_1", session.Waypoints);
        Assert.Equal(travels ? (ushort)0x2222 : null, session.LeavingTo);
        if (!travels) Assert.False(Place(session, "npc")!.Ready);
    }
}
