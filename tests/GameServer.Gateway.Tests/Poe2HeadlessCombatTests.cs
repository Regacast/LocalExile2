using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>What the headless Witch does to get stronger and to stay alive: support and spirit gems, orbs, worn gem levels, the
/// feed's dangers, the sprint. The gems' and items' values are made up.</summary>
public class Poe2HeadlessCombatTests
{
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    double now;
    readonly List<byte> summoned = [];

    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned", Reaver = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonReaverPlayerSummoned";

    static readonly Poe2Supports Data = new(
    [
        new(700, "Quick Casting", "SupportQuickPlayer", 1, 1, ["Spell"], [], [], false, false, [new(1, 120, new Dictionary<string, int> { ["base_cast_speed_+%"] = 25 })]),
        new(701, "Feeding Frenzy", "SupportFrenzyPlayer", 1, 1, ["CreatesMinion"], [], [], false, false, [new(1, 100, new Dictionary<string, int> { ["feeding_frenzy_minion_damage_+%_final"] = 30 })]),
        new(702, "Quicker Casting", "SupportQuickerPlayer", 3, 3, ["Spell"], [], [], false, false, [new(1, 120, new Dictionary<string, int> { ["base_cast_speed_+%"] = 50 })]),
        new(703, "Idle Thought", "SupportIdlePlayer", 1, 1, ["Spell"], [], [], false, false, [new(1, 100, new Dictionary<string, int> { ["something_the_server_does_not_know"] = 5 })]),
    ],
    [
        new(500, "ContagionPlayer", ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], [], false),
        new(600, "SummonSkeletalReaversPlayer", ["Minion", "CreatesMinion", "Persistent", "CreatesSkeletonMinion"], ["Attack"], false),
    ]);

    static Poe2Gems.Gem Gem(int row, string name, string effect, string kind, Func<int, Poe2Gems.Combat> at, string[] types, int castMs = 0, bool minion = false) =>
        new("Metadata/Items/Gems/SkillGem" + effect, row, name, (uint)row, row, row, 3, kind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, CastMs: castMs, Types: types, Minion: minion, Sets: castMs == 0 ? null : [new(effect, [], new Dictionary<string, int>
                { ["base_skill_effect_duration"] = 5000, ["active_skill_base_area_of_effect_radius"] = 17 })]),
            [.. Enumerable.Range(1, 9).Select(l => new Poe2Gems.Level(l, (uint)(row * 10 + l), [(uint)(row * 10 + l)], at(l)))]);

    static Poe2Gems.Combat Dot(int level) => new(0, 0, [], Mana: 5, Sets: [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(), new Dictionary<string, int> { ["chaos"] = 600 * level })]);
    static Poe2Gems.Combat Skeletons(int level) => new(0, 0, [], MinionLevel: level) { Spirit = 40, Stats = new Dictionary<string, int> { ["skill_desired_initial_amount"] = 1, ["minion_base_resummon_time_ms"] = 12000 } };

    static readonly Poe2Gems.Uncut UncutSupport = new("Metadata/Items/Gems/SupportGemUncut1", 4920, "Uncut Support Gem (Level 1)", 0x9001, 1, Poe2Gems.SupportKind),
        UncutSpirit = new("Metadata/Items/Gems/SpiritGemUncut4", 4921, "Uncut Spirit Gem (Level 4)", 0x9002, 4, Poe2Gems.SpiritKind),
        UncutBetter = new("Metadata/Items/Gems/SpiritGemUncut6", 4922, "Uncut Spirit Gem (Level 6)", 0x9003, 6, Poe2Gems.SpiritKind),
        UncutSkill = new("Metadata/Items/Gems/SkillGemUncut5", 4923, "Uncut Skill Gem (Level 5)", 0x9004, 5, Poe2Gems.SkillKind);

    static readonly Poe2Gems Table = Poe2Gems.WithSupports(new(
    [
        Gem(500, "Contagion", "ContagionPlayer", Poe2Gems.SkillKind, Dot, ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000),
        Gem(600, "Skeletal Reaver", "SummonSkeletalReaversPlayer", Poe2Gems.SpiritKind, Skeletons, ["Minion", "CreatesMinion"], minion: true),
        Gem(601, "Skeletal Warrior", "SummonSkeletalWarriorsPlayer", Poe2Gems.SkillKind, l => Skeletons(l) with { Spirit = 0 }, ["Minion", "CreatesMinion"], minion: true),
        .. Data.Supports.Select(s => new Poe2Gems.Gem("Metadata/Items/Gems/SupportGem" + s.Row, s.Row, s.Name, (uint)s.Row, s.Row, s.Row, 1, Poe2Gems.SupportKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(s.Row, s.Effect, (uint)s.Row, null, null), [new Poe2Gems.Level(1, (uint)s.Row, [(uint)s.Row], new Poe2Gems.Combat(0, 0, []))], GemType: 1)),
    ], [UncutSupport, UncutSpirit, UncutBetter, UncutSkill]), Data);

    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand", 1, 1, 3, 1, 0, ["Base", "Mods"], ItemClass: 8, ClassName: "Wand",
            Wieldable: 2, StartingClasses: [1], Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 6193, 7957, 5, 9], [5, 6194, 7958, 15, 19]])),
        Sceptre = new("Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1", 2217, "Rattling Sceptre", 2, 2, 3, 1, 103, ["Base", "Mods"], ItemClass: 32, ClassName: "Sceptre", Stance: 13,
            Wieldable: 13, Spirit: 100, Grants: new(601, "SummonSkeletalWarriorsPlayer", "Skeletal Warrior", 0, [[1, 1, 1, 0, 0]])),
        Hat = new("Metadata/Items/Armours/Helmets/FourHelmetInt1", 2300, "Twig Circlet", 5, 2, 2, 1, 0, ["Base", "Mods"], ItemClass: 26, ClassName: "Helmet"),
        Transmutation = new("Metadata/Items/Currency/CurrencyUpgradeToMagic", 13, "Orb of Transmutation", 6, 1, 1, 1, 0, ["Base", "Stack", "Usable"], 40);
    static readonly Dictionary<string, Poe2Items.ItemType> Items = new[] { Wand, Sceptre, Hat, Transmutation }
        .Concat(Table.UncutGems.Select(u => new Poe2Items.ItemType(u.Id, u.Row, u.Name, u.Hash, 1, 1, u.Tier, 0, ["Base", "Usable", "Stack"], 1)))
        .Concat(Table.Gems.Select(g => new Poe2Items.ItemType(g.Id, g.Row, g.Name, g.Hash, 1, 1, 1, 0, ["Base", "Mods", "SkillGem"]))).ToDictionary(t => t.Id);

    static readonly Poe2ModTable Mods = new([new("IncreasedLife1", 1, "Hale", Poe2ModTable.Prefix, 1, 0, ["IncreasedLife"], [new("base_maximum_life", 10, 19)], [("default", 1)]),
        new("MinionGems1", 2, "of Bones", Poe2ModTable.Suffix, 1, 0, ["MinionGems"], [new("minion_skill_gem_level_+", 2, 2)], [])]);

    static Poe2Monster Monster(string id, int x, uint life = 1000, int damage = 1, bool throws = false) => new(id, 1736, 2, new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety(id, 1736, MonsterObjectPoe2.BaseComponents, Name: "Risen Guard", MovementSpeed: 20, MaxAgroRange: 60, MaximumAttackDistance: 6),
        Attack: throws ? null : new(damage, damage, 1000, 7, 21391, 26777), Ranged: throws ? new(damage, damage, 1000, 45, 21391, 26777, Projectile: new("Spit", 45, 3)) : null);

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(int[] gems, SavedItem[] items, Poe2Monster[]? monsters = null, bool levels = false)
    {
        var witch = Poe2Classes.Of(CharacterClass.Witch);
        var basic = Poe2StartingSkills.For(witch, Wand);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 300, Mana: 60, ClassRow: witch.Index, Skills: [.. basic, .. InstanceGemsPoe2.Skills(Table, gems, InstanceGemsPoe2.HandOf(basic))]),
            walkable: (x, y) => x is >= 20 and <= 600 && y is >= 100 and <= 300, monsters: monsters ?? [], random: new Random(1), gems: gems, gemTable: Table, itemTypes: Items, mods: Mods,
            items: [new(Poe2Equipment.Weapon1Row + 1, 0, 0, Wand.Hash, 1, 9), .. items])
        {
            MinionOf = (id, level) =>
            {
                summoned.Add(level);
                return id is Warrior or Reaver ? Monster(id, 0, 50) with { Level = level } : null;
            },
        };
        session.GearGemLevels = levels;
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        return (session, player);
    }

    static SavedItem Bag(uint hash, byte x) => new(1, x, 0, hash, 1);
    static SavedItem Offhand(byte level = 9, params SavedMod[] mods) => new(Poe2Equipment.Offhand1Row + 1, 0, 0, Sceptre.Hash, 1, level, (byte)(mods.Length > 0 ? ItemRarity.Magic : ItemRarity.Normal), Mods: mods);

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += Frame);
    }

    [Fact]
    public void An_uncut_support_gem_becomes_a_support_that_works_in_a_skill()
    {
        var (session, player) = Start([Poe2Gems.Encode(500, 1, 0)], [Bag(UncutSupport.Hash, 0)]);
        var uncut = Assert.Single(session.AgentView(now, 0)!.Uncut);
        // Level 1 cuts neither the dearer support nor is one worth it that does nothing here; Feeding Frenzy has no minions.
        var fit = Assert.Single(uncut.Fits!);
        Assert.Equal((Poe2Gems.SupportKind, "Contagion", "Quick Casting", 1.25, 1.2, 1.0), (uncut.Kind, fit.Gem, fit.Name, fit.Speed, fit.Cost, fit.Damage));

        player.Act(new(Cut: uncut.Id, Gem: "Quick Casting"));
        Run(player, 0.2);
        var view = session.AgentView(now, 0)!;
        var support = Assert.Single(view.Supports);
        Assert.Empty(view.Uncut);
        Assert.Equal(("Contagion", 2), (Assert.Single(support.Fits).Gem, Assert.Single(view.Gems).Sockets));

        player.Act(new(Socket: support.Id, Gem: "Contagion"));
        Run(player, 0.2);
        view = session.AgentView(now, 0)!;
        Assert.Equal(["Quick Casting"], Assert.Single(view.Gems).Supports);
        Assert.Equal((1, 6), (view.Gems[0].Sockets, view.Gems[0].Mana));
        Assert.Empty(view.Supports);
        Assert.Null(session.Held);
    }

    [Fact]
    public void A_support_no_gem_can_take_stays_in_the_bag()
    {
        var (session, player) = Start([Poe2Gems.Encode(500, 1, 0)], [Bag(701, 0)]);
        var support = Assert.Single(session.AgentView(now, 0)!.Supports);
        Assert.Empty(support.Fits);
        player.Act(new(Socket: support.Id, Gem: "Contagion"));
        Run(player, 0.2);
        Assert.Single(session.AgentView(now, 0)!.Supports);
        Assert.Null(session.Held);
    }

    [Fact]
    public void An_uncut_spirit_gem_keeps_more_minions_out_and_a_better_one_raises_it()
    {
        var (session, player) = Start([], [Offhand(), Bag(UncutSpirit.Hash, 0), Bag(UncutBetter.Hash, 1)]);
        Run(player, 1);
        var view = session.AgentView(now, 0)!;
        Assert.Equal((100, 100), (view.Player.Spirit.Current, view.Player.Spirit.Maximum));
        Assert.Equal(new AgentSpiritGem("Skeletal Reaver", 40, true), Assert.Single(view.Uncut[0].Spirits!));

        player.Act(new(Cut: view.Uncut[0].Id, Gem: "Skeletal Reaver"));
        Run(player, 1.5);
        view = session.AgentView(now, 0)!;
        var gem = Assert.Single(view.Gems);
        Assert.Equal(("spirit", 4, 40, true), (gem.Kind, gem.Level, gem.Spirit, gem.Active));
        Assert.Equal((60, 2), (view.Player.Spirit.Current, view.Minions.Count));

        Assert.Equal(["Skeletal Reaver"], Assert.Single(view.Uncut).Raises);
        player.Act(new(Cut: view.Uncut[0].Id, Gem: "Skeletal Reaver"));
        Run(player, 1.5);
        Assert.Equal(6, Assert.Single(session.AgentView(now, 0)!.Gems).Level);
    }

    [Fact]
    public void An_orb_makes_what_she_wears_better()
    {
        var (session, player) = Start([], [new(Poe2Equipment.HelmRow + 1, 0, 0, Hat.Hash, 1, 9), Bag(Transmutation.Hash, 0)]);
        var view = session.AgentView(now, 0)!;
        var orb = Assert.Single(view.Orbs);
        Assert.Equal(("CurrencyUpgradeToMagic", 1), (orb.Kind, orb.Stack));
        player.Act(new(Orb: orb.Id, On: "helmet"));
        Run(player, 0.2);
        view = session.AgentView(now, 0)!;
        var hat = view.Gear.Single(g => g.Slot == "helmet");
        Assert.Equal("Magic", hat.Rarity);
        Assert.InRange(hat.Stats["base_maximum_life"], 10, 19);
        Assert.Empty(view.Orbs);
    }

    [Fact]
    public void Worn_gem_levels_and_the_weapons_own_skill_count_with_their_switch()
    {
        // Item level 9: the best uncut skill gem that drops there has level 5.
        var (session, player) = Start([Poe2Gems.Encode(600, 1, 0)], [Offhand(9, new SavedMod(2, [2]))]);
        double Bolt() => session.AgentView(now, 0)!.Gear.Single(g => g.Slot == "weapon").Stats["spell_hit"];
        Run(player, 1);
        Assert.Equal(7, Bolt());
        Assert.Equal(1, Assert.Single(summoned.Distinct()));

        // The minions' levels go to the client on the way in, so the switch is on from there.
        summoned.Clear();
        (session, player) = Start([Poe2Gems.Encode(600, 1, 0)], [Offhand(9, new SavedMod(2, [2]))], levels: true);
        Run(player, 1);
        Assert.Equal(17, Bolt());
        Assert.Contains((byte)5, summoned);          // the sceptre's own warriors; and the socketed gem's, 1 + 2
        Assert.Contains((byte)3, summoned);
        Assert.Equal(5, session.AgentView(now, 0)!.Gear.Single(g => g.Slot == "offhand").Stats["granted_minion_level"]);
    }

    [Fact]
    public void A_swing_is_a_danger_until_it_lands_and_only_where_it_lands()
    {
        var (session, player) = Start([], [], [Monster("Metadata/Monsters/Zombies/Live", 210, damage: 20)]);
        AgentDanger? swing = null;
        for (int i = 0; i < 100 && swing is null; i++)
        {
            Run(player, Frame);
            swing = session.AgentView(now, 100)!.Dangers.FirstOrDefault();
        }
        Assert.Equal("circle", swing!.Shape);
        Assert.InRange(swing.In, 0.1, 1);
        Assert.True(session.AgentView(now, 100)!.Monsters[0].OnYou);
        int life = session.PlayerLife;
        player.Act(new(Move: [-1, 0]));
        Run(player, swing.In + 2 * Frame);
        Assert.True(Math.Abs(session.Walk.Cell(now).X - swing.X) > swing.Radius);
        Assert.Equal(life, session.PlayerLife);

        // One that stays is hit when it said.
        var (other, still) = Start([], [], [Monster("Metadata/Monsters/Zombies/Live", 210, damage: 20)]);
        swing = null;
        for (int i = 0; i < 100 && swing is null; i++)
        {
            Run(still, Frame);
            swing = other.AgentView(now, 100)!.Dangers.FirstOrDefault();
        }
        life = other.PlayerLife;
        Run(still, swing!.In - 3 * Frame);
        Assert.Equal(life, other.PlayerLife);
        Run(still, 6 * Frame);
        Assert.True(other.PlayerLife < life);
    }

    [Fact]
    public void A_shot_is_a_line_that_a_step_aside_gets_out_of()
    {
        var (session, player) = Start([], [], [Monster("Metadata/Monsters/Zombies/Live", 235, damage: 20, throws: true)]);
        AgentDanger? shot = null;
        for (int i = 0; i < 200 && shot is null; i++)
        {
            Run(player, Frame);
            shot = session.AgentView(now, 100)!.Dangers.FirstOrDefault();
        }
        Assert.Equal(("line", 45.0), (shot!.Shape, shot.Speed));
        Assert.True(shot.ToX < 200 && Math.Abs(shot.Y - 200) < 1, $"{shot}");
        int life = session.PlayerLife;
        player.Act(new(Move: [0, 1]));
        Run(player, shot.In + 0.6);
        Assert.Equal(life, session.PlayerLife);
    }

    [Fact]
    public void A_held_sprint_is_half_as_fast_again_and_ends_with_a_cast()
    {
        var (session, player) = Start([], [], [Monster("Metadata/Monsters/Zombies/Live", 560)]);
        player.Act(new(Move: [1, 0], Sprint: true));
        Run(player, 1);
        Assert.True(session.Sprinting);
        int from = session.Walk.Cell(now).X;
        Run(player, 2);
        Assert.InRange(session.Walk.Cell(now).X - from, 105, 116);      // 55.5 cells a second

        player.Act(new(Sprint: false));
        Run(player, 0.1);
        Assert.False(session.Sprinting);
        from = session.Walk.Cell(now).X;
        Run(player, 1);
        Assert.InRange(session.Walk.Cell(now).X - from, 35, 39);
    }
}
