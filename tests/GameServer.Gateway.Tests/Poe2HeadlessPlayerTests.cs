using System.Net;
using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The player without a client (Game_POE2_HEADLESS=1): agent commands played as the client's own messages.</summary>
public class Poe2HeadlessPlayerTests
{
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    double now;

    static Poe2Monster Zombie(int x, uint life, int damage = 1) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, MonsterObjectPoe2.BaseComponents,
            Name: "Risen Guard", MovementSpeed: 20, MaxAgroRange: 60, MaximumAttackDistance: 6),
        Attack: new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777));

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(IReadOnlyList<AreaTransitionObjectPoe2>? exits = null, params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 30, Skills: Poe2StartingSkills.For(Warrior)),
            walkable: (x, y) => x is >= 100 and <= 300 && y is >= 150 and <= 250, monsters: monsters, exits: exits, random: new Random(1));
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        Assert.True(session.InWorld);
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += Frame);
    }

    [Fact]
    public void It_walks_while_a_direction_is_held_and_stops_at_a_zero_one()
    {
        var (session, player) = Start();
        Assert.Null(player.Act(new(Move: [1, 0])));
        Run(player, 1);
        var at = session.Walk.Cell(now);
        Assert.InRange(at.X, 230, 240);
        Assert.Equal(200, at.Y);

        player.Act(new(Move: [0, 0]));
        Run(player, Frame);
        at = session.Walk.Cell(now);
        Run(player, 1);
        Assert.Equal(at, session.Walk.Cell(now));
    }

    [Fact]
    public void A_held_attack_kills_the_monster_under_the_aim_at_the_weapons_own_rate()
    {
        var (session, player) = Start(null, Zombie(205, 1000));
        player.Act(new(Attack: true, Aim: [5, 0]));
        Run(player, 6);
        // 606 ms a punch and at most 8 damage: never faster than the client could.
        Assert.InRange(session.MonsterLife(0), 1000 - 10 * 8, 999);

        player.Act(new(Attack: false));
        Run(player, 1);
        int life = session.MonsterLife(0);
        Run(player, 2);
        Assert.Equal(life, session.MonsterLife(0));
    }

    // Rolling Slam level 1 as gems.json has it, with its mana.
    static readonly Poe2Gems Slam = new([new("Metadata/Items/Gems/SkillGemRollingSlam", 589, "Rolling Slam", 984173153, 440, 204, 1,
        Poe2Gems.SkillKind, 1, 100, 0, 0, new Poe2Gems.Effect(175, "RollingSlamPlayer", 840600159, "rolling_slam", "Rolling Slam", Types: ["Attack"]),
        [new Poe2Gems.Level(1, 6113, [7797, 7837, 7877], new Poe2Gems.Combat(1000, 20, [new(-2500, 14), new(5000, 18)], Mana: 8))])], []);

    [Theory]
    [InlineData(2, 48u, true)]
    [InlineData(1, 48u, false)]
    [InlineData(2, 5u, false)]
    public void It_slams_a_group_when_it_has_the_mana(int zombies, uint mana, bool slams)
    {
        var basic = Poe2StartingSkills.For(Warrior);
        int[] gems = [Poe2Gems.Encode(589, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: mana, ClassRow: Warrior.Index,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(Slam, gems, InstanceGemsPoe2.HandOf(basic))]),
            monsters: [.. new[] { Zombie(205, 1000), Zombie(196, 1000) }.Take(zombies)], random: new Random(1), gems: gems, gemTable: Slam);
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        player.Act(new(Attack: true, Aim: [5, 0]));
        Run(player, 1.7);
        Assert.InRange(session.MonsterLife(0), 900, 999);
        Assert.Equal(slams, zombies > 1 && session.MonsterLife(1) < 1000);
    }

    // The Witch: a wand with Chaos Bolt (5-9 damage, 750 ms), Contagion and Unearth as gems.json has them.
    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand", 1,
        1, 3, 1, 0, ["Base", "Mods"], ItemClass: 8, ClassName: "Wand", Wieldable: 2, StartingClasses: [1],
        Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 6193, 7957, 5, 9]]));
    static readonly Poe2Items.ItemType Hat = new("Metadata/Items/Armours/Helmets/FourHelmetInt1", 2300, "Twig Circlet", 2,
        2, 2, 1, 0, ["Base", "Mods"], ItemClass: 26, ClassName: "Helmet");
    static readonly Poe2Items.ItemType Scroll = new("Metadata/Items/Currency/CurrencyIdentification", 60, "Scroll of Wisdom", 5, 1, 1, 1, 0, ["Base", "Stack", "Usable"], 40);
    static readonly Poe2Gems.Uncut Uncut = new("Metadata/Items/Gems/SkillGemUncut1", 4902, "Uncut Skill Gem (Level 1)", 3, 1, Poe2Gems.SkillKind),
        UncutTwo = new("Metadata/Items/Gems/SkillGemUncut2", 4903, "Uncut Skill Gem (Level 2)", 4, 2, Poe2Gems.SkillKind);
    static readonly Dictionary<string, Poe2Items.ItemType> WitchItems = new[] { Wand, Hat, Scroll,
        new(Uncut.Id, Uncut.Row, Uncut.Name, Uncut.Hash, 1, 1, 1, 0, ["Base", "Usable", "Stack"], 1),
        new(UncutTwo.Id, UncutTwo.Row, UncutTwo.Name, UncutTwo.Hash, 1, 1, 1, 0, ["Base", "Usable", "Stack"], 1),
        new Poe2Items.ItemType("Metadata/Items/Gems/SkillGemContagion", 500, "Contagion", 910679542, 1, 1, 1, 0, ["Base", "Mods", "SkillGem"]),
        new Poe2Items.ItemType("Metadata/Items/Gems/SkillGemCataclysm", 502, "Cataclysm", 51, 1, 1, 1, 0, ["Base", "Mods", "SkillGem"]) }.ToDictionary(t => t.Id);

    static Poe2Gems.Gem SpellGem(int row, string name, uint hash, int castMs, Dictionary<string, int> stats, int chaosPerMinute, int needs = 1)
    {
        string effect = name + "Player";
        Poe2Gems.Level At(int level) => new(level, (uint)(7000 + level), [(uint)(8000 + level)], new Poe2Gems.Combat(0, 0, [], Mana: 5,
            Sets: [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(), new Dictionary<string, int> { ["chaos"] = chaosPerMinute })]));
        return new("Metadata/Items/Gems/SkillGem" + name, row, name, hash, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, CastMs: castMs, Types: ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"],
                Sets: [new(effect, [], stats)]), [At(1), At(2)]) { RequiredLevels = [(1, needs)] };
    }

    static readonly Poe2Gems WitchGems = new([SpellGem(500, "Contagion", 910679542, 1000,
        new() { ["base_skill_effect_duration"] = 5000, ["active_skill_base_area_of_effect_radius"] = 17 }, 1170),
        SpellGem(501, "Spark", 50, 700, [], 0), SpellGem(502, "Cataclysm", 51, 1000, [], 0, needs: 60)], [Uncut, UncutTwo]);

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) StartWitch(int[] gems, SavedItem[] bag, Poe2PassiveTree? tree = null, Poe2Passives? nodes = null,
        params Poe2Monster[] monsters)
    {
        var witch = Poe2Classes.Of(CharacterClass.Witch);
        var basic = Poe2StartingSkills.For(witch, Wand);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 60, ClassRow: witch.Index,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(WitchGems, gems, InstanceGemsPoe2.HandOf(basic))]),
            monsters: monsters, random: new Random(1), gems: gems, gemTable: WitchGems, itemTypes: WitchItems,
            items: [new(Poe2Equipment.Weapon1Row + 1, 0, 0, Wand.Hash, 1), .. bag], passiveNodes: nodes, questPassivePoints: 2,
            mods: new Poe2ModTable([new("IncreasedLife1", 1, "Hale", Poe2ModTable.Prefix, 1, 0, ["IncreasedLife"], [new("base_maximum_life", 10, 19)], [("default", 1)])]));
        session.SetUpPassiveRules(tree, rules: true, damage: true);
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    [Fact]
    public void A_wand_casts_its_bolt_from_afar_at_its_own_rate()
    {
        var (session, player) = StartWitch([], [], monsters: Zombie(235, 1000));
        player.Act(new(Attack: true, Aim: [35, 0]));
        Run(player, 6);
        // At most eight casts of 5-9 in six seconds, and it has not walked up to it.
        Assert.InRange(session.MonsterLife(0), 1000 - 8 * 9, 1000 - 4 * 5);
        Assert.Equal((200, 200), session.Walk.Cell(now));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void Contagion_goes_on_a_pack_once_and_the_bolt_follows(int zombies, bool spread)
    {
        var (session, player) = StartWitch([Poe2Gems.Encode(500, 1, 0)], [], monsters: [.. new[] { Zombie(235, 1000), Zombie(238, 1000) }.Take(zombies)]);
        uint contagion = session.AgentSpell("ContagionPlayer", now)!.Value;
        player.Act(new(Attack: true, Aim: [35, 0]));
        Run(player, 2);
        Assert.Equal(spread, session.AgentAfflicted(session.MonsterId(0), contagion, now));
        int mana = session.PlayerMana;
        Run(player, 1.5);
        Assert.True(session.PlayerMana >= mana, "it cast Contagion again on a monster that has it");
    }

    [Fact]
    public void An_uncut_gem_becomes_a_skill_and_the_next_one_raises_it()
    {
        var (session, player) = StartWitch([], [new(1, 0, 0, Uncut.Hash, 1), new(1, 1, 0, UncutTwo.Hash, 1)]);
        var view = session.AgentView(now, 0)!;
        Assert.Equal([(1, 1), (2, 1)], view.Uncut.Select(u => (u.Level, u.RequiredLevel)));

        player.Act(new(Cut: view.Uncut[0].Id, Gem: "Cataclysm"));      // for level 60
        Run(player, 0.2);
        Assert.Empty(session.AgentView(now, 0)!.Gems);

        player.Act(new(Cut: view.Uncut[0].Id, Gem: "Contagion"));
        Run(player, 0.2);
        var made = Assert.Single(session.AgentView(now, 0)!.Gems);
        Assert.Equal(("Contagion", 1, true), (made.Name, made.Level, made.Usable));

        player.Act(new(Cut: session.AgentView(now, 0)!.Uncut.Single().Id, Gem: "Contagion"));
        Run(player, 0.2);
        view = session.AgentView(now, 0)!;
        Assert.Equal(2, Assert.Single(view.Gems).Level);
        Assert.Empty(view.Uncut);
    }

    [Fact]
    public void A_scroll_shows_what_gear_is_and_the_unwanted_goes_on_the_ground()
    {
        var (session, player) = StartWitch([], [new(1, 0, 0, Hat.Hash, 1, Rarity: (byte)ItemRarity.Magic, Unidentified: true), new(1, 3, 0, Scroll.Hash, 2)]);
        var view = session.AgentView(now, 0)!;
        var hat = Assert.Single(view.Gear, g => g.Slot is null);
        Assert.Equal((false, true, 2), (hat.Identified, hat.Usable, view.Scrolls));
        player.Act(new(Equip: hat.Id, Slot: "helmet"));                 // not before it is identified
        Run(player, 0.2);

        player.Act(new(Identify: hat.Id));
        Run(player, 0.2);
        view = session.AgentView(now, 0)!;
        hat = Assert.Single(view.Gear, g => g.Slot is null);
        Assert.Equal((true, 1), (hat.Identified, view.Scrolls));

        player.Act(new(Drop: hat.Id));
        Run(player, 0.2);
        view = session.AgentView(now, 60)!;
        Assert.DoesNotContain(view.Gear, g => g.Slot is null);
        Assert.Equal("Twig Circlet", Assert.Single(view.Items).Name);
        Assert.Null(session.Held);
    }

    [Fact]
    public void Gear_from_the_bag_is_put_on()
    {
        var (session, player) = StartWitch([], [new(1, 0, 0, Hat.Hash, 1)]);
        var hat = Assert.Single(session.AgentView(now, 0)!.Gear, g => g.Slot is null);
        Assert.True(hat.Usable);
        Assert.Equal("helmet", Assert.Single(hat.Places).Slot);

        player.Act(new(Equip: hat.Id, Slot: "helmet"));
        Run(player, 0.2);
        Assert.Equal(["helmet", "weapon"], session.AgentView(now, 0)!.Gear.Select(g => g.Slot).Order());
        Assert.Null(session.Held);
    }

    // agent/tests/server_sample.json is this answer: AGENT_SAMPLE names the file to write it to again.
    [Fact]
    public void The_agents_sample_has_the_feeds_own_fields()
    {
        var (session, _) = StartWitch([Poe2Gems.Encode(500, 1, 0)], [new(1, 0, 0, Hat.Hash, 1), new(1, 3, 0, UncutTwo.Hash, 1)], monsters: Zombie(235, 20));
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower };
        string now = System.Text.Json.JsonSerializer.Serialize(session.AgentView(0, 100), json);
        Assert.Contains("\"spell_hit\":7", now);
        if (Environment.GetEnvironmentVariable("AGENT_SAMPLE") is { Length: > 0 } file) File.WriteAllText(file, now);
    }

    [Fact]
    public void Points_go_into_the_passives_it_names()
    {
        const ushort root = 1, near = 2, far = 3;
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>
        {
            [root] = new(root, [near]), [near] = new(near, [root, far]), [far] = new(far, [near]),
        }, new Dictionary<ushort, IReadOnlyList<int>> { [root] = [Poe2Classes.Of(CharacterClass.Witch).Index] });
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [near] = new(near, "near", "Spell Damage", [("spell_damage_+%", 80, 10)]), [far] = new(far, "far", "Raw Power", [("spell_damage_+%", 80, 20)]),
        });
        var (session, player) = StartWitch([], [], tree, nodes);
        var passives = session.AgentView(now, 0)!.Passives!;
        Assert.Equal(2, passives.Points);
        Assert.Equal([(near, 1, null), (far, 2, near)], passives.Nodes.Select(n => (n.Id, n.Steps, n.Before)));

        player.Act(new(Passive: [near, 0]));
        Run(player, 0.2);
        passives = session.AgentView(now, 0)!.Passives!;
        Assert.Equal((1, far), (passives.Points, Assert.Single(passives.Nodes).Id));
        player.Act(new(Passive: [far, 0]));
        Run(player, 0.2);
        Assert.Null(session.AgentView(now, 0)!.Passives);
    }

    [Fact]
    public void A_dodge_rolls_the_way_it_is_told()
    {
        var (session, player) = Start();
        player.Act(new(Dodge: [0, 1]));
        Run(player, 1.5);
        var at = session.Walk.Cell(now);
        Assert.Equal(200, at.X);
        Assert.InRange(at.Y, 210, 249);
    }

    [Fact]
    public void A_dead_player_does_nothing_until_it_respawns()
    {
        var (session, player) = Start(null, Zombie(204, 1000, damage: 500));
        Run(player, 15);
        Assert.True(session.PlayerLife <= 0);
        player.Act(new(Move: [1, 0]));
        var at = session.Walk.Cell(now);
        Run(player, 1);
        Assert.Equal(at, session.Walk.Cell(now));

        player.Act(new(Respawn: true));
        Run(player, Frame);
        Assert.True(session.PlayerLife > 0);
    }

    [Fact]
    public void Walking_into_an_exit_leaves_the_area()
    {
        ushort camp = Poe2Areas.ById("G1_town")!.Hash;
        var (session, player) = Start([new AreaTransitionObjectPoe2(240, 200, camp)]);
        player.Act(new(Move: [1, 0]));
        Run(player, 2);
        Assert.Equal(camp, session.LeavingTo);
        Assert.True(session.LeaveAcknowledged);
    }

    [Fact]
    public void With_exits_by_click_walking_past_one_does_not_take_it()
    {
        ushort camp = Poe2Areas.ById("G1_town")!.Hash;
        var (session, player) = Start([new AreaTransitionObjectPoe2(240, 200, camp)]);
        session.ExitsByClick = true;
        uint door = session.AgentView(now, 100)!.Exits.Single().Id;
        Assert.True(session.AgentView(now, 100)!.ExitsByClick);
        player.Act(new(Use: door));             // too far off: nothing comes of it
        Run(player, 2);
        player.Act(new(Move: [1, 0]));
        Run(player, 2);
        Assert.True(session.Walk.Cell(now).X > 250);
        Assert.Null(session.LeavingTo);

        player.Act(new(Move: [-1, 0]));
        while (session.Walk.Cell(now).X > 242) Run(player, Frame);
        player.Act(new(Move: []));
        player.Act(new(Use: door));
        Run(player, 1);
        Assert.Equal(camp, session.LeavingTo);
        Assert.True(session.LeaveAcknowledged);
    }

    [Fact]
    public void With_exits_by_click_stairs_are_clicked_too_and_take_nobody_who_walks_past()
    {
        ushort here = Poe2Areas.ById("G1_15")!.Hash;
        var (session, player) = Start([new AreaTransitionObjectPoe2(240, 200, here, InAreaTarget: (240, 260)), new AreaTransitionObjectPoe2(240, 260, here, InAreaTarget: (240, 200))]);
        session.ExitsByClick = true;
        player.Act(new(Move: [1, 0]));
        Run(player, 2);
        Assert.True(session.Walk.Cell(now).X > 250);
        Assert.Empty(session.InAreaTaken);

        player.Act(new(Move: []));
        uint stairs = session.AgentView(now, 200)!.Landmarks.Where(l => l.Kind == "way").MinBy(l => Math.Abs(l.Y - 200))!.Id;
        while (session.Walk.Cell(now).X > 255) { player.Act(new(Move: [-1, 0])); Run(player, Frame); }
        player.Act(new(Move: []));
        player.Act(new(Use: stairs));
        Run(player, 3);
        Assert.Single(session.InAreaTaken);         // up, and not down again by the same click
        Assert.True(session.Walk.Cell(now).Y > 240);
    }

    [Fact]
    public void Bad_commands_are_refused()
    {
        var (_, player) = Start();
        Assert.NotNull(player.Act(new(Move: [1])));
        Assert.NotNull(player.Act(new(Move: [int.MinValue, 0])));
        Assert.NotNull(player.Act(new(Aim: [double.NaN, 0])));
        Assert.NotNull(player.Act(new(Flask: 3)));
        Assert.NotNull(player.Act(new(Equip: 1, Slot: "pocket")));
        Assert.NotNull(player.Act(new(Cut: 1)));
        Assert.NotNull(player.Act(new(Passive: [1])));
        for (int i = 0; i < 16; i++) Assert.Null(player.Act(new(Flask: 1)));
        Assert.NotNull(player.Act(new(Flask: 1)));
    }
}
