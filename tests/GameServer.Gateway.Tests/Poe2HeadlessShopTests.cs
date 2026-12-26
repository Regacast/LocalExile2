using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The headless player at a vendor: the window opens through the dialogue, and a buy pays the session's price.</summary>
public class Poe2HeadlessShopTests
{
    static Poe2Items.ItemType Caster(string id, string name, uint hash, int maximum) => new("Metadata/Items/Weapons/OneHandWeapons/Wands/" + id, (int)hash, name, hash,
        1, 3, 1, 0, ["Base", "Mods"], ItemClass: 8, ClassName: "Wand", Wieldable: 2, StartingClasses: [1], Gold: 60,
        Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 6193, 7957, 5, maximum]]));
    static readonly Poe2Items.ItemType Old = Caster("FourWand1", "Withered Wand", 1, 9), New = Caster("FourWand2", "Bone Wand", 2, 29),
        Gold = new(Poe2Items.GoldCoin, 1943, "Gold", 9, 1, 1, 1, 1, ["Base", "Stack"], MaxStack: 100000);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Old, New, Gold }.ToDictionary(t => t.Id);

    static readonly string[] Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    double now;

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player, uint Una) Start(uint gold, params NpcTalk[] more) => Start(gold, "Una", Types, more);

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player, uint Vendor) Start(uint gold, string vendor, Dictionary<string, Poe2Items.ItemType> types, params NpcTalk[] more)
    {
        var witch = Poe2Classes.Of(CharacterClass.Witch);
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/" + vendor, 215, 200, Components, SharedStates: [1])
        {
            StateDefaults = [("visible", 1)],
            Talks = more.Append(new(21, "BuyItems")).ToDictionary(t => t.Index),
        };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 60, ClassRow: witch.Index, Skills: [.. Poe2StartingSkills.For(witch, Old)]),
            itemTypes: types, serverObjects: [una], quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: gold, random: new Random(1),
            items: [new(Poe2Equipment.Weapon1Row + 1, 0, 0, Old.Hash, 1)]);
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player, Assert.Single(session.AgentView(now, 0)!.Landmarks).Id);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    AgentOffer Offer(InstanceSessionPoe2 session) => session.AgentView(now, 0)!.Shop!.First(o => o.Name == "Bone Wand");

    [Fact]
    public void It_buys_a_wand_and_leaves()
    {
        var (session, player, una) = Start(100);
        Assert.Equal("Magic", session.AgentView(now, 0)!.Landmarks[0].Shop);
        Assert.Null(session.AgentView(now, 0)!.Shop);
        player.Act(new(Shop: una));
        Run(player, 3);
        var wand = Offer(session);
        Assert.Equal(60, wand.Gold);
        Assert.NotNull(wand.Gear);
        Assert.True(wand.Gear is { Usable: true, Identified: true, Slot: null });
        Assert.Equal(17, wand.Gear.Stats["spell_hit"]);

        player.Act(new(Buy: wand.Id));
        Run(player, 0.1);
        var view = session.AgentView(now, 0)!;
        Assert.Equal(40u, view.Player.Gold);
        Assert.DoesNotContain(view.Shop!, o => o.Id == wand.Id);
        Assert.Equal("Bone Wand", Assert.Single(view.Gear, g => g.Slot is null).Name);

        player.Act(new(Leave: true));
        Run(player, 1);
        view = session.AgentView(now, 0)!;
        Assert.True(view is { Shop: null, Talking: false });
    }

    [Fact]
    public void A_random_wand_is_a_wand_once_it_is_bought()
    {
        var gamble = Old with { Id = "Metadata/Items/Weapons/OneHandWeapons/Wands/FourWandGamble", Name = "Random Wand", Hash = 3, ClassName = "HiddenItem", Unsellable = true, Gold = 300, Grants = null };
        var (session, player, finn) = Start(1000, "Finn", new[] { Old, New, Gold, gamble }.ToDictionary(t => t.Id));
        Assert.Equal("Gamble", session.AgentView(now, 0)!.Landmarks[0].Shop);
        player.Act(new(Shop: finn));
        Run(player, 3);
        var offer = Assert.Single(session.AgentView(now, 0)!.Shop!);
        Assert.Equal(("Random Wand", 300, null), (offer.Name, offer.Gold, offer.Gear));
        player.Act(new(Buy: offer.Id));
        Run(player, 0.1);
        Assert.Equal(700u, session.Gold);
        Assert.Equal("Wand", Assert.Single(session.AgentView(now, 0)!.Gear, g => g.Slot is null).Class);
        Assert.Empty(session.AgentView(now, 0)!.Shop!);
    }

    [Fact]
    public void It_sells_from_the_bag_and_only_with_the_window_open()
    {
        var (session, player, una) = Start(60);
        player.Act(new(Shop: una));
        Run(player, 3);
        player.Act(new(Buy: Offer(session).Id));
        Run(player, 0.1);
        var view = session.AgentView(now, 0)!;
        var bought = Assert.Single(view.Gear, g => g.Slot is null);
        Assert.Equal((0u, 6, 57), (view.Player.Gold, bought.Sells, view.BagFree));      // 11 % of its 60 gold, and 1 by 3 cells
        Assert.Equal(session.MainInventory.Single().Item.ItemLevel, bought.ItemLevel);

        player.Act(new(Leave: true));
        Run(player, 1);
        player.Act(new(Sell: bought.Id));
        Run(player, 0.1);
        Assert.Equal(0u, session.Gold);

        player.Act(new(Shop: una));
        Run(player, 3);
        player.Act(new(Sell: session.MainInventory.Single().Id));
        Run(player, 0.1);
        view = session.AgentView(now, 0)!;
        Assert.Equal((6u, 60), (view.Player.Gold, view.BagFree));
        Assert.Equal("weapon", Assert.Single(view.Gear).Slot);
    }

    [Fact]
    public void What_it_cannot_pay_stays_and_a_window_left_alone_closes()
    {
        var (session, player, una) = Start(59);
        player.Act(new(Shop: una));
        Run(player, 3);
        player.Act(new(Buy: Offer(session).Id));
        Run(player, 0.1);
        Assert.Equal(59u, session.Gold);
        Assert.Empty(session.MainInventory);
        Assert.NotNull(session.AgentView(now, 0)!.Shop);
        Run(player, 12);
        Assert.True(session.AgentView(now, 0) is { Shop: null, Talking: false });
    }

    [Fact]
    public void A_quests_click_opens_no_window_and_a_shops_hears_the_quest_first()
    {
        NpcTalk quest = new(1, "Quests", Start: ["Asked"], Finish: "Asked");
        var (session, player, una) = Start(100, quest);
        player.Act(new(Use: una));
        for (int i = 0; i < 20; i++)
        {
            Run(player, 0.2);
            Assert.Null(session.AgentView(now, 0)!.Shop);
        }
        Assert.Contains("Asked", session.QuestFlags);

        (session, player, una) = Start(100, quest);
        player.Act(new(Shop: una));
        Run(player, 4);
        Assert.Contains("Asked", session.QuestFlags);
        Assert.NotNull(session.AgentView(now, 0)!.Shop);
    }
}
