using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The headless player's quests: clicks on NPCs and quest objects, dialogues, rewards, books and waypoints.</summary>
public class Poe2HeadlessQuestTests
{
    const string BookId = "Metadata/Items/QuestItems/Gallows/Act1/UnaSkillBook";
    static Poe2Items.ItemType Type(string id, uint hash) => new(id, (int)hash, id[(id.LastIndexOf('/') + 1)..], hash, 1, 1, 1, 1, ["Base", "Quest"]);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Type(BookId, 0x3001), Type(Poe2QuestObjects.Runes[0], 0x5001),
        new Poe2Items.ItemType("Metadata/Items/Flasks/FourCharm8", 0x4000, "Ruby Charm", 0x4000, 1, 1, 1, 1, ["Base"]) }.ToDictionary(t => t.Id);

    static readonly Poe2Quests Quests = new(
        ["Asked", "Heard", "Told", "CharmSeen", "CharmTaken", "UnaLuteQuestDeliveredLute", "UnaLuteQuestRewardTaken", "UnasLuteRewardSeen", "UnaSkillBookHeld",
            "UnaSkillBookUsed", "TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesForged", .. Poe2QuestObjects.ObeliskFlags],
        [new("G1_town", 0x3f70, 1, true), new("G1_2", 0x9875, 1, false)],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward> { ["UnaSkillBookUsed"] = new(2, 2) },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [BookId] = new("UnaSkillBookHeld", "UnaSkillBookUsed", "skill_book"),
            [Poe2QuestObjects.Runes[0]] = new("TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesForged"),
        },
        offers: [new("UnaLute", null, [(BookId, 1, 1)], Direct: true), new("Charm", "CharmTaken", [("Metadata/Items/Flasks/FourCharm8", 1, 1)], Row: 5)]);

    static readonly string[] Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    static ServerObjectPoe2 Npc(string name, int x, int visible, params NpcTalk[] talks) => new("Metadata/NPC/Four_Act1/" + name, x, 200, Components, SharedStates: [visible])
    {
        StateDefaults = [("visible", 1)],
        Talks = talks.ToDictionary(t => t.Index),
    };

    static readonly Poe2ServerObjects.ObjectType Obelisk = new(Poe2QuestObjects.Obelisk,
        ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon", "ControlZone"],
        "Metadata/Terrain/Doodads/Woods/RedVale/ArmorspikeCollapse1.ao",
        [.. new[] { "quest_drop", "activate", "unclickable", "helper_state" }.Select(s => new[] { System.Text.Json.JsonSerializer.SerializeToElement(s), System.Text.Json.JsonSerializer.SerializeToElement(0) })]);

    double now;

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(string[] flags, ServerObjectPoe2[] objects, string[]? waypoints = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Mana: 30, ClassRow: 6), itemTypes: Types, serverObjects: objects,
            questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_town"), waypoints: waypoints, random: new Random(1),
            levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]) { QuestObjectsOn = true, RewardWindow = true };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    // Finn is out of the camp while the Hooded One lies hurt there, and comes back with the seed found.
    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "TreeOfSoulsMentorReleased" }, false)]
    [InlineData(new[] { "TreeOfSoulsMentorReleased", "UnaFindTheSeedSeen" }, true)]
    public void Finn_is_in_the_camp_again_once_he_has_returned(string[] flags, bool there)
    {
        var finn = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Finn", 230, 200, Components, SharedStates: [1, 0])
        {
            StateDefaults = [("visible", 1), ("return", 0)],
            StateRules = [("visible", 0, "TreeOfSoulsMentorReleased"), ("return", 1, "UnaFindTheSeedSeen")],
            Talks = new NpcTalk[] { new(0, "Quests", Start: ["Asked"], Finish: "Asked") }.ToDictionary(t => t.Index),
        };
        var (session, _) = Start(flags, [finn.ForFlags(new HashSet<string>(flags))]);
        Assert.Equal(there, session.AgentView(now, 0)!.Landmarks.Any(l => l.Name == "Finn"));
    }

    [Fact]
    public void A_dialogue_is_followed_through_every_option_that_moves_a_quest_on()
    {
        var (session, player) = Start([], [Npc("Renly", 230, 1,
            new(0, "Gossip", Finish: "Told"),
            new(1, "Quests", Start: ["Asked"], Finish: "Asked"),
            new(2, "Quests", Requires: ["Asked"], Start: ["Heard"], Finish: "Heard"),
            new(3, "QuestReward", Requires: ["Heard"], Excludes: ["CharmTaken"], Start: ["CharmSeen"], Offer: "Charm"))]);
        var renly = Assert.Single(session.AgentView(now, 0)!.Landmarks);
        Assert.Equal(("npc", "Renly", true, 30.0), (renly.Kind, renly.Name, renly.Ready, renly.Distance));

        Assert.Null(player.Act(new(Use: renly.Id)));
        Run(player, 8);
        Assert.Superset(new HashSet<string> { "Asked", "Heard", "CharmTaken" }, new HashSet<string>(session.QuestFlags));
        Assert.DoesNotContain("Told", session.QuestFlags);
        Assert.Equal(Types["Metadata/Items/Flasks/FourCharm8"].Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        var view = session.AgentView(now, 0)!;
        Assert.False(view.Talking);
        Assert.False(Assert.Single(view.Landmarks).Ready);
    }

    [Fact]
    public void A_book_of_a_quest_gives_its_points_once_it_is_used()
    {
        var (session, player) = Start(["UnaLuteQuestDeliveredLute"], [Npc("Una", 203, 1,
            new NpcTalk(17, "QuestReward", Requires: ["UnaLuteQuestDeliveredLute"], Excludes: ["UnaLuteQuestRewardTaken"], Start: ["UnasLuteRewardSeen"], Offer: "UnaLute"))]);
        player.Act(new(Use: session.AgentView(now, 0)!.Landmarks[0].Id));
        Run(player, 3);
        var book = Assert.Single(session.AgentView(now, 0)!.QuestItems);
        Assert.Equal(0, session.QuestPassivePoints);

        player.Act(new(UseItem: book.Id));
        Run(player, 0.1);
        Assert.Contains("UnaSkillBookUsed", session.QuestFlags);
        Assert.Equal((2, 2), (session.QuestPassivePoints, session.WeaponSetPassivePoints));
        Assert.Empty(session.AgentView(now, 0)!.QuestItems);
    }

    [Fact]
    public void An_npc_the_story_hides_is_no_landmark()
    {
        var (session, _) = Start([], [Npc("Una", 203, 0, new NpcTalk(1, "Quests", Start: ["Asked"]))]);
        Assert.Empty(session.AgentView(now, 0)!.Landmarks);
    }

    [Fact]
    public void An_obelisk_drops_its_rune_which_the_feed_marks_as_a_quests()
    {
        var (session, player) = Start([], [Poe2ServerObjects.Of(Obelisk, 215, 200)]);
        var obelisk = Assert.Single(session.AgentView(now, 0)!.Landmarks);
        Assert.Equal(("use", true), (obelisk.Kind, obelisk.Ready));
        player.Act(new(Use: obelisk.Id));
        Run(player, 2);
        var view = session.AgentView(now, 100)!;
        Assert.False(Assert.Single(view.Landmarks, l => l.Kind == "use").Ready);
        Assert.Single(view.Landmarks, l => l is { Kind: "item", Ready: true });
        var rune = Assert.Single(view.Items);
        Assert.True(rune.Quest);

        player.Act(new(PickUp: rune.Id));
        Run(player, 2);
        Assert.Contains("TreeOfSoulsRedValeRunesPickedUp1", session.AgentView(now, 100)!.QuestFlags);
    }

    [Theory]
    [InlineData(210, "G1_2", true)]
    [InlineData(260, "G1_2", false)]     // too far from the waypoint
    [InlineData(210, "G1_4", false)]     // not been there
    public void It_travels_from_a_waypoint_to_one_it_knows(int x, string to, bool goes)
    {
        var (session, player) = Start([], [new("Metadata/MiscellaneousObjects/Waypoint", x, 200, ["Positioned", "Animated", "InteractionAction", "MinimapIcon", "StateMachine"])], ["G1_2"]);
        Assert.Null(player.Act(new(Travel: to)));
        Run(player, 0.1);
        Assert.Equal(goes ? Poe2Areas.ById("G1_2")!.Hash : null, session.LeavingTo);
        Assert.Equal(goes, session.LeavingAtWaypoint);
        Assert.NotNull(player.Act(new(Travel: "nowhere")));
    }
}
