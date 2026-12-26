using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SpellsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The live game's rules behind Game_POE2_LIVE_RULES (Poe2LiveRules): the switch itself, a player's minions at
/// the allies' numbers, the passives' increases by type, on damage over time, cast speed and minions, Contagion's spread
/// and the classes' own nodes.</summary>
public class LiveRulesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint SpellId = InstanceGemsPoe2.FirstGemSkillId;
    const string BySpell = "spell_damage_modifiers_apply_to_skill_dot";

    static Dictionary<string, int> S(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    // Contagion as the game has it: 60 chaos a second for 5 s, twice as much after each spread, four times at most.
    static Poe2Gems.Gem Contagion(int perSecond = 60) => SpellGem("ContagionPlayer", ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000,
        [new("ContagionPlayer", [BySpell], S(("base_skill_effect_duration", 5000), ("active_skill_base_area_of_effect_radius", 17),
            ("contagion_spread_magnitude_+%_final", 100), ("contagion_maximum_spread_magnitude_+%_final", 300)),
            S(("base_chaos_damage_to_deal_per_minute", perSecond * 60)))]);

    static InstanceSessionPoe2 World(Poe2Gems.Gem gem, (int X, int Y, int Life)[] monsters, bool live = true, params (string Id, int Value)[] passives) =>
        World([gem], monsters, live, passives);

    static InstanceSessionPoe2 World(Poe2Gems.Gem[] socketed, (int X, int Y, int Life)[] monsters, bool live, (string Id, int Value)[] passives)
    {
        var table = new Poe2Gems(socketed, []);
        int[] gems = [.. socketed.Select((g, slot) => Poe2Gems.Encode(g.Row, 1, slot))];
        const ushort node = 40000;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 200,
                Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(m.X, m.Y, (uint)m.Life, MonsterObjectPoe2.BaseComponents),
                new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3)))],
            random: new Random(1), gems: gems, gemTable: table, passives: passives.Length == 0 ? null : [Poe2Passives.Encode(node, 0)],
            passiveNodes: new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
                { [node] = new(node, "n", "n", [.. passives.Select(p => (p.Id, 0u, p.Value))]) }))
        { LiveRules = live, MinionOf = MinionOf };
        session.SetUpPassiveRules(null, rules: false, damage: true);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static void CastAt(InstanceSessionPoe2 s, int dx, int dy, double now = 0, int slot = 0) =>
        s.Handle(Convert.FromHexString("01A500" + (SpellId + (uint)slot).ToString("X8") + "0400FF00" + dx.ToString("X8") + dy.ToString("X8")), now);

    static Poe2Monster? MinionOf(string variety, byte level) => new(variety, 1653, level, new MonsterObjectPoe2(0, 0, 100, MonsterObjectPoe2.BaseComponents));

    static Poe2Gems.Gem Other(int row, string effect, Poe2Gems.Combat combat, bool minion = false) =>
        new($"Metadata/Items/Gem/{effect}", row, effect, (uint)row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, Minion: minion), [new Poe2Gems.Level(1, 1, [1], combat)]);

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t <= to; t += 0.033) s.Tick(t); }

    [Fact]
    public void The_switch_sets_what_is_not_set_and_leaves_the_rest()
    {
        var env = new Dictionary<string, string?> { [Poe2LiveRules.Variable] = "1", ["Game_POE2_MONSTER_DAMAGE"] = "50" };
        Poe2LiveRules.Apply(env.GetValueOrDefault, (k, v) => env[k] = v);
        Assert.Equal("50", env["Game_POE2_MONSTER_DAMAGE"]);
        Assert.Equal("1", env["Game_POE2_COMBAT_RULES"]);

        var off = new Dictionary<string, string?> { [Poe2LiveRules.Variable] = "0" };
        Poe2LiveRules.Apply(off.GetValueOrDefault, (k, v) => off[k] = v);
        Assert.Single(off);
    }

    [Fact]
    public void Contagion_takes_one_enemy()
    {
        var s = World(Contagion(1), [(240, 200, 1000), (243, 200, 1000)]);
        CastAt(s, 40, 0);
        Run(s, 0.033, 1.5);
        Assert.True(s.MonsterSpellDot(0) > 0);
        Assert.Equal(0, s.MonsterSpellDot(1));
    }

    [Fact]
    public void Contagion_is_stronger_after_each_spread()
    {
        var s = World(Contagion(), [(240, 200, 10), (243, 200, 100000)]);
        CastAt(s, 40, 0);
        Run(s, 0.033, 2.5);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(120, s.MonsterSpellDot(1), 3);
    }

    [Fact]
    public void Contagion_takes_a_curse_and_essence_drain_along()
    {
        var drain = SpellGem("EssenceDrainPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Chaos", "DamageOverTime"], 800,
            [new("EssenceDrainPlayer", ["base_is_projectile"], [], S(("spell_minimum_base_chaos_damage", 1), ("spell_maximum_base_chaos_damage", 1))),
             new("EssenceDrainDotPlayer", [], S(("base_skill_effect_duration", 4000)), S(("base_chaos_damage_to_deal_per_minute", 600)))])
            with { Row = 901, Id = "Metadata/Items/Gems/Drain", Hash = 0x22345678 };
        var chains = Other(502, "TemporalChainsPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 5)
        {
            Stats = S(("curse_delay_duration_ms", 100), ("base_skill_effect_duration", 20000), ("active_skill_base_area_of_effect_radius", 5),
                ("base_skill_debuff_action_speed_+%_final_to_inflict", -40)),
        });
        var s = World([Contagion(20), drain, chains], [(240, 200, 60), (250, 200, 100000)], true, []);

        CastAt(s, 40, 0, 0, slot: 2);
        Run(s, 0.033, 1);
        Assert.Equal((0.6, 1.0), (Math.Round(s.MonsterActionSpeed(0, 1), 3), s.MonsterActionSpeed(1, 1)));
        CastAt(s, 40, 0, 1.1);
        Run(s, 1.133, 2.3);
        CastAt(s, 40, 0, 2.4, slot: 1);
        Run(s, 2.433, 6);

        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(50, s.MonsterSpellDot(1), 3);                  // Contagion's 20 twice, and Essence Drain's 10
        Assert.Equal(0.6, s.MonsterActionSpeed(1, 6), 3);
    }

    [Fact]
    public void Increased_minion_life_counts()
    {
        var warriors = Other(4289, "SummonSkeletalWarriorsPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
        {
            Stats = S(("minion_base_resummon_time_ms", 12000), ("skill_desired_initial_amount", 2), ("first_X_minions_have_0_base_spirit_reservation", 2)),
        }, minion: true);
        int? Life(bool live)
        {
            var s = World([warriors], [(400, 200, 1000)], live, [("minion_maximum_life_+%", 30)]);
            Run(s, 0.033, 1);
            return s.MinionLife(s.MinionIds[0]);
        }
        Assert.Equal((130, 100), (Life(true), Life(false)));
    }

    [Fact]
    public void Contagions_magnitude_stops_at_its_maximum()
    {
        var part = World(Contagion(), []).SpellOf(SpellId)!.First;
        Assert.Equal([1, 2, 3, 4, 4], Enumerable.Range(0, 5).Select(n => InstanceSessionPoe2.ContagionMagnitude(part, n)));
    }

    [Fact]
    public void Chaos_spell_and_over_time_increases_raise_contagion()
    {
        (string, int)[] nodes = [("chaos_damage_+%", 20), ("spell_damage_+%", 30), ("damage_over_time_+%", 10), ("fire_damage_+%", 500)];
        var s = World(Contagion(), [(240, 200, 100000)], true, nodes);
        CastAt(s, 40, 0);
        Run(s, 0.033, 1.5);
        Assert.Equal(96, s.MonsterSpellDot(0), 3);

        var before = World(Contagion(), [(240, 200, 100000)], false, nodes);
        CastAt(before, 40, 0);
        Run(before, 0.033, 1.5);
        Assert.Equal(60, before.MonsterSpellDot(0), 3);
    }

    [Fact]
    public void Fire_cold_and_lightning_are_elemental_too()
    {
        var stats = S(("elemental_damage_+%", 10), ("cold_damage_+%", 5), ("chaos_damage_+%", 7));
        Assert.Equal(15, InstanceSessionPoe2.TypeIncrease(stats, Poe2DamageType.Cold));
        Assert.Equal(10, InstanceSessionPoe2.TypeIncrease(stats, Poe2DamageType.Fire));
        Assert.Equal(7, InstanceSessionPoe2.TypeIncrease(stats, Poe2DamageType.Chaos));
        Assert.Equal(0, InstanceSessionPoe2.TypeIncrease(stats, Poe2DamageType.Physical));
    }

    [Fact]
    public void A_players_minions_have_the_allies_life_and_damage()
    {
        var v = new Poe2Monsters.Variety("Metadata/Monsters/RaisedSkeletons/Warrior", 1653, MonsterObjectPoe2.BaseComponents, DamageMultiplier: 100, LifeMultiplier: 100,
            AttackSpeed: 1000, MaximumAttackDistance: 7, AttackLevels: [[1, 21391, 26777]]);
        var levels = new[] { new Poe2Monsters.LevelStats(1, 15, 100, 18, 0, 0, 0, AllyLife: 51, AllyDamage: 300) };
        var varieties = new Dictionary<string, Poe2Monsters.Variety> { [v.Id] = v };
        Poe2Monster Made(bool ally, Poe2Monsters.LevelStats[] at) => Poe2Monsters.InArea([new(v.Id, null, null, 0, 0, 0)], varieties, 1, at, [], ally).Single();
        double Mean(Poe2Monster m) => (m.Attack!.MinimumDamage + m.Attack.MaximumDamage) / 2.0;

        Assert.Equal((51u, 300.0), (Made(true, levels).Object.Life, Mean(Made(true, levels))));
        Assert.Equal((15u, 50.0), (Made(false, levels).Object.Life, Mean(Made(false, levels))));
        // A default-monster-stats.json from before them: as the monsters.
        Assert.Equal(15u, Made(true, [levels[0] with { AllyLife = 0, AllyDamage = 0 }]).Object.Life);
    }

    [Fact]
    public void A_class_has_its_own_nodes()
    {
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>(), new Dictionary<ushort, IReadOnlyList<int>>())
        { ClassOverrides = new Dictionary<int, IReadOnlyDictionary<ushort, ushort>> { [2] = new Dictionary<ushort, ushort> { [100] = 200 } } };
        Assert.Equal((200, 100, 101), (tree.OfClass(2, 100), tree.OfClass(3, 100), tree.OfClass(2, 101)));
    }
}
