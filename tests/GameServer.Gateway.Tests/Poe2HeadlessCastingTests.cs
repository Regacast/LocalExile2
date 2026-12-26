using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The order the headless Witch casts in, on a pack and on a boss. The gems' values are made up.</summary>
public class Poe2HeadlessCastingTests
{
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    const int Contagion = 500, Drain = 501, Enfeeble = 502, Despair = 503, Wall = 504, Spirits = 505, Unearth = 506;
    double now;

    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand", 1, 1, 3, 1, 0, ["Base", "Mods"], ItemClass: 8, ClassName: "Wand",
        Wieldable: 2, StartingClasses: [1], Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 6193, 7957, 5, 9]]));

    static Poe2Gems.Gem Gem(int row, string name, string effect, Poe2Gems.Combat combat, string[] types, int castMs, Dictionary<string, int>? stats = null, string kind = Poe2Gems.SkillKind, bool minion = false) =>
        new("Metadata/Items/Gems/SkillGem" + effect, row, name, (uint)row, row, row, 3, kind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, CastMs: castMs, Types: types, Minion: minion, Sets: stats is null ? null : [new(effect, [], stats)]),
            [new Poe2Gems.Level(1, (uint)row, [(uint)row], combat)]);

    static Poe2Gems.Combat Spell(int mana, Dictionary<string, (int, int)> hit, Dictionary<string, int> dot) => new(0, 0, [], Mana: mana, Sets: [new(0, new Dictionary<string, int>(), hit, dot)]);
    static Poe2Gems.Combat Curse => new(0, 0, [], Mana: 5) { Stats = new Dictionary<string, int> { ["curse_delay_duration_ms"] = 500, ["base_skill_effect_duration"] = 60000, ["active_skill_base_area_of_effect_radius"] = 15, ["skill_curses_cannot_apply_to_targets_above_level"] = 5 } };

    static readonly Poe2Gems Table = new Poe2Gems(
    [
        Gem(Contagion, "Contagion", "ContagionPlayer", Spell(5, [], new() { ["chaos"] = 60 }), ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 500,
            new() { ["base_skill_effect_duration"] = 60000, ["active_skill_base_area_of_effect_radius"] = 17 }),
        new("Metadata/Items/Gems/SkillGemDrain", Drain, "Essence Drain", Drain, Drain, Drain, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(Drain, "EssenceDrainPlayer", Drain, "EssenceDrainPlayer", "EssenceDrainPlayer", CastMs: 500, Types: ["Spell", "Projectile", "ProjectilesFromUser", "Chaos", "DamageOverTime"],
                Sets: [new("EssenceDrainPlayer", ["base_is_projectile"], new Dictionary<string, int>()), new("EssenceDrainDotPlayer", [], new Dictionary<string, int> { ["base_skill_effect_duration"] = 60000 })]),
            [new Poe2Gems.Level(1, Drain, [Drain], new(0, 0, [], Mana: 5, Sets: [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["chaos"] = (1, 2) }, new Dictionary<string, int>()),
                new(1, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(), new Dictionary<string, int> { ["chaos"] = 60 })]))]),
        Gem(Enfeeble, "Enfeeble", "EnfeeblePlayer", Curse, ["Spell"], 500),
        Gem(Despair, "Despair", "DespairPlayer", Curse, ["Spell"], 500),
        Gem(Wall, "Flame Wall", "FlameWallPlayer", Spell(10, [], new() { ["fire"] = 60 }), ["Spell", "Area", "Fire"], 1000,
            new() { ["base_skill_effect_duration"] = 4500, ["wall_maximum_length"] = 50 }),
        Gem(Spirits, "Raging Spirits", "RagingSpiritsPlayer", new(0, 0, [], MinionLevel: 1, MinionLimit: 10, DurationMs: 5000) { Spirit = 30 }, ["Persistent"], 0, kind: Poe2Gems.SpiritKind, minion: true),
        Gem(Unearth, "Unearth", "UnearthPlayer", new(0, 0, [], Mana: 60, MinionLevel: 1, MinionLimit: 8, DurationMs: 15000), ["Spell", "Minion"], 950, minion: true),
    ], []).WithTags(new Dictionary<int, IReadOnlyList<int>> { [Wall] = [Poe2SkillKinds.FireTag, Poe2SkillKinds.SpellTag] });

    static Poe2Monster Monster(int x, MonsterRarity rarity = MonsterRarity.Normal, string id = "Metadata/Monsters/Zombies/Live") => new(id, 1736, 2,
        new MonsterObjectPoe2(x, 200, 5000, MonsterObjectPoe2.BaseComponents) { Rarity = rarity },
        new Poe2Monsters.Variety(id, 1736, MonsterObjectPoe2.BaseComponents, Name: "Risen Guard", MovementSpeed: 1, MaxAgroRange: 1, MaximumAttackDistance: 6), Attack: new(1, 1, 1000, 7, 21391, 26777));

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(int[] gems, Poe2Monster[] monsters)
    {
        var witch = Poe2Classes.Of(CharacterClass.Witch);
        var basic = Poe2StartingSkills.For(witch, Wand);
        int[] socketed = [.. gems.Select((g, slot) => Poe2Gems.Encode(g, 1, slot))];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 300, Mana: 60, ClassRow: witch.Index, Skills: [.. basic, .. InstanceGemsPoe2.Skills(Table, socketed, InstanceGemsPoe2.HandOf(basic))]),
            walkable: (x, y) => x is >= 20 and <= 600 && y is >= 100 and <= 300, monsters: monsters, random: new Random(1), gems: socketed, gemTable: Table,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wand.Id] = Wand }, items: [new(Poe2Equipment.Weapon1Row + 1, 0, 0, Wand.Hash, 1)])
        {
            BonusSpirit = 30,
            MinionOf = (id, level) => Monster(0, id: id) with { Level = level },
        };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(now);
        player.Act(new(Attack: true, Aim: [35, 0]));
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += Frame);
    }

    static Poe2Monster[] Pack(int count, MonsterRarity first = MonsterRarity.Normal) => [.. Enumerable.Range(0, count).Select(i => Monster(235 + i, i == 0 ? first : MonsterRarity.Normal))];

    [Fact]
    public void A_pack_is_cursed_first_then_gets_contagion_then_essence_drain()
    {
        var (session, player) = Start([Contagion, Drain, Enfeeble], Pack(5));
        uint contagion = session.AgentSpell("ContagionPlayer", now)!.Value, drain = session.AgentSpell("EssenceDrainPlayer", now)!.Value;
        bool On(uint skill) => Enumerable.Range(0, 5).Any(i => session.AgentAfflicted(session.MonsterId(i), skill, now));
        int mana = session.PlayerMana;
        while (!On(contagion) && now < 10) Run(player, Frame);
        Assert.True(session.PlayerMana <= mana - 8, "the curse's mana went before Contagion's");
        Assert.False(On(drain));
        Run(player, 3);
        Assert.True(On(drain));
        Assert.Contains(session.AgentView(now, 100)!.Monsters, m => m.Cursed);
    }

    [Fact]
    public void One_alone_gets_no_contagion_and_a_rare_one_essence_drain()
    {
        var (session, player) = Start([Contagion, Drain], Pack(1, MonsterRarity.Rare));
        uint contagion = session.AgentSpell("ContagionPlayer", now)!.Value, drain = session.AgentSpell("EssenceDrainPlayer", now)!.Value;
        Run(player, 5);
        Assert.False(session.AgentAfflicted(session.MonsterId(0), contagion, now));
        Assert.True(session.AgentAfflicted(session.MonsterId(0), drain, now));
    }

    [Theory]
    [InlineData(MonsterRarity.Unique, "EnfeeblePlayer")]
    [InlineData(MonsterRarity.Rare, "DespairPlayer")]
    public void A_boss_is_made_weaker_and_a_rare_one_dies_sooner(MonsterRarity rarity, string curse)
    {
        var (session, player) = Start([Enfeeble, Despair], Pack(1, rarity));
        Run(player, 3);
        Assert.Equal([curse], session.MonsterDebuffs(0, now));
    }

    [Fact]
    public void A_curse_is_not_wasted_on_a_level_its_gem_does_not_reach()
    {
        var (session, player) = Start([Enfeeble], [Monster(235, MonsterRarity.Unique) with { Level = 6 }]);
        int mana = session.PlayerMana;
        Run(player, 3);
        Assert.Empty(session.MonsterDebuffs(0, now));
        Assert.Equal(mana, session.PlayerMana);
    }

    [Fact]
    public void Essence_drain_goes_from_one_of_the_pack_to_the_next()
    {
        var (session, player) = Start([Drain], [.. Pack(4).Select((m, i) => m with { Object = m.Object with { GridY = 193 + 6 * i }, Variety = m.Variety! with { MaxAgroRange = 60 } })]);
        uint drain = session.AgentSpell("EssenceDrainPlayer", now)!.Value;
        Run(player, 5);
        Assert.InRange(Enumerable.Range(0, 4).Count(i => session.AgentAfflicted(session.MonsterId(i), drain, now)), 3, 4);

        // In a row the first one takes every shot, so the ones behind it are not tried.
        now = 0;
        (session, player) = Start([Drain], [.. Pack(4).Select(m => m with { Variety = m.Variety! with { MaxAgroRange = 60, MovementSpeed = 1 } })]);
        Run(player, 1);
        int mana = session.PlayerMana;
        Run(player, 3);
        Assert.True(session.PlayerMana >= mana, "it shot Essence Drain at one that has it");
    }

    [Fact]
    public void Flame_walls_bring_raging_spirits_while_the_mana_for_the_rest_stays()
    {
        var (session, player) = Start([Wall, Spirits], Pack(1, MonsterRarity.Unique));
        Run(player, 1);
        Assert.InRange(session.AgentRagingSpirits!.Value, 2, 4);
        Run(player, 6);
        Assert.InRange(session.AgentRagingSpirits!.Value, 6, 10);

        // Without the skill that brings them, or when Unearth needs the mana, the bolt it is.
        now = 0;
        (session, player) = Start([Wall], Pack(1, MonsterRarity.Unique));
        int mana = session.PlayerMana;
        Run(player, 3);
        Assert.Null(session.AgentRagingSpirits);
        Assert.Equal(mana, session.PlayerMana);
        now = 0;
        (session, player) = Start([Wall, Spirits, Unearth], Pack(1, MonsterRarity.Unique));
        Run(player, 3);
        Assert.Equal(0, session.AgentRagingSpirits);
    }
}
