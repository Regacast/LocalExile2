using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>What Act 2 needs from the headless server: the Final Letter by the dead rhoa of the Path of Mourning with
/// Shambrin's book for it, and the Water Goddess, whom no ground comes near.</summary>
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

    // As Program.Poe2QuestObjects.cs has them: the triggers come from the area's placed objects.
    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(IReadOnlyList<Poe2Areas.PlacedObject> placed, string[] flags, IReadOnlyList<ServerObjectPoe2>? objects = null,
        Func<int, int, bool>? walkable = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), itemTypes: Types, questFlags: flags, quests: Quests,
            serverObjects: objects, walkable: walkable, levelStarts: [0, 1, 2]) { LaterActsTravel = true, QuestObjectsOn = true, RewardWindow = true, QuestTriggers = [.. Poe2QuestObjects.FinalLetterTriggers(placed)] };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    AgentLandmark? Place(InstanceSessionPoe2 session, string kind) => session.AgentView(now, 0)!.Landmarks.FirstOrDefault(l => l.Kind == kind);

    static readonly Poe2Areas.PlacedObject Rhoa = new(Poe2QuestObjects.DeadRhoa, null, null, 260, 200, 0);

    [Fact]
    public void The_final_letter_lies_by_the_dead_rhoa_and_Shambrin_gives_a_book_of_passive_points_for_it()
    {
        ServerObjectPoe2 shambrin = new("Metadata/NPC/Four_Act2/MarakethTrader", 200, 230, Components)
        {
            Talks = new NpcTalk[]
            {
                new(15, "Quests", Requires: ["SuicideNoteHeld"], Excludes: ["SuicideNoteDelivered"], Start: ["SuicideNoteDelivered"], Finish: "SuicideNoteDelivered"),
                new(16, "QuestReward", Requires: ["SuicideNoteDelivered"], Excludes: ["FinalLetterSkillBookUsed"], Start: ["SuicideNoteRewardSeen"], Offer: "FindTheSuicideNote"),
            }.ToDictionary(t => t.Index),
        };
        var (session, player) = Start([Rhoa], [], [shambrin]);
        var spot = Place(session, "spot")!;
        Assert.Equal((Poe2QuestObjects.FinalLetter, 260, 200, true), (spot.Type, spot.X, spot.Y, spot.Ready));
        Run(player, 1);
        Assert.Empty(session.GroundItems);      // not from afar

        player.Act(new(Move: [1, 0]));
        for (int k = 0; k < 40 && Place(session, "item") is null; k++) Run(player, 0.2);
        Assert.Null(Place(session, "spot"));
        player.Act(new(Move: [0, 0], Use: Place(session, "item")!.Id));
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
        var (session, player) = Start([Rhoa with { X = 205 }], [flag]);
        Run(player, 1);
        Assert.Null(Place(session, "spot"));
        Assert.Empty(session.GroundItems);
        Assert.Empty(Poe2QuestObjects.FinalLetterTriggers([Rhoa with { Type = "Metadata/NPC/Four_Act2/OtherGlyph" }]));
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
}
