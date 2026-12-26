using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The live game's rules that have no switch of their own (<see cref="Poe2LiveRules"/>, env Game_POE2_LIVE_RULES=1): what
/// the passives and the worn items raise beyond a hit's skill types, and how Contagion spreads.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether these rules apply (env Game_POE2_LIVE_RULES=1).</summary>
    public bool LiveRules { get; set; } = Poe2LiveRules.Enabled;

    // The passives', quest rewards' and worn items' stats; summed again after a change of any of them.
    private int LiveStat(string id) => LiveRules ? S(_combatStats ?? CombatStatsLocked(_combatStatsAt), id) : 0;

    private double LiveMore(params string[] ids) => Math.Max(0, 1 + ids.Sum(LiveStat) / 100.0);

    /// <summary>The increase (percent) of damage of one type beyond the skill's types: fire, cold and lightning are
    /// elemental too.</summary>
    public static int TypeIncrease(IReadOnlyDictionary<string, int> stats, Poe2DamageType type)
    {
        int Stat(string id) => stats.GetValueOrDefault(id);
        return type switch
        {
            Poe2DamageType.Fire => Stat("fire_damage_+%") + Stat("elemental_damage_+%"),
            Poe2DamageType.Cold => Stat("cold_damage_+%") + Stat("elemental_damage_+%"),
            Poe2DamageType.Lightning => Stat("lightning_damage_+%") + Stat("elemental_damage_+%"),
            Poe2DamageType.Chaos => Stat("chaos_damage_+%"),
            _ => Stat("physical_damage_+%"),
        };
    }

    // The parts of the spell hit on its way (SpellHit → HitMonster → PassiveDamage), for their types' increases.
    private IReadOnlyList<(Poe2DamageType Type, int Amount)>? _spellHitParts;

    // The mean of the hit's types' increases, by their share of it.
    private int SpellTypeIncrease()
    {
        if (!LiveRules || _spellHitParts is not { } parts || parts.Sum(p => p.Amount) is not (> 0 and var whole)) return 0;
        var stats = _combatStats ?? CombatStatsLocked(_combatStatsAt);
        return (int)Math.Round(parts.Sum(p => (double)p.Amount * TypeIncrease(stats, p.Type)) / whole, MidpointRounding.AwayFromZero);
    }

    /// <summary>What the player's increases make of a skill's damage over time: general damage, its type's, damage over
    /// time, an area skill's area damage, and spell damage only where the skill says so
    /// (spell_damage_modifiers_apply_to_skill_dot: Contagion does, Essence Drain does not).</summary>
    private double DotMore(SpellCast c, SpellPayload part, Poe2DamageType type)
    {
        if (!LiveRules || !_passiveDamage) return 1;
        const string bySpell = "spell_damage_modifiers_apply_to_skill_dot";
        int increase = LiveStat("damage_+%") + TypeIncrease(_combatStats ?? CombatStatsLocked(_combatStatsAt), type) + LiveStat("damage_over_time_+%");
        if (c.Cast.Is("Area")) increase += LiveStat("area_damage_+%");
        if (part.Has(bySpell) || c.Def.First.Has(bySpell)) increase += LiveStat("spell_damage_+%");
        return Math.Max(0, 1 + increase / 100.0);
    }

    // ---- Contagion ---------------------------------------------------------------------------------------------------

    // The curses on a monster as it died: they are taken off a dead monster before the damage over time's next tick.
    private readonly Dictionary<int, List<Debuff>> _cursesAtDeath = [];

    private void NoteCurseAtDeath(int monster, Debuff debuff)
    {
        if (!LiveRules || debuff.Kind != Poe2SkillKinds.Kind.Curse) return;
        if (!_cursesAtDeath.TryGetValue(monster, out var list)) _cursesAtDeath[monster] = list = [];
        list.Add(debuff);
    }

    /// <summary>How much stronger Contagion is after so many spreads: contagion_spread_magnitude_+%_final (100) each, at
    /// most contagion_maximum_spread_magnitude_+%_final (300).</summary>
    public static double ContagionMagnitude(SpellPayload part, int spreads) => 1 + Math.Min(
        spreads * part.Stat("contagion_spread_magnitude_+%_final"), part.Stat("contagion_maximum_spread_magnitude_+%_final", int.MaxValue)) / 100.0;

    // The one enemy a cast takes: the one aimed at, else the nearest to the aim in reach.
    private IEnumerable<byte[]> ContagionOnOne(SpellCast c, SpellPayload part, (int X, int Y) centre, double radius, double now)
    {
        int? monster = c.Target is int t && MonsterAlive(t) ? t : SpellNearest(centre, radius, [], now);
        if (monster is not int m) return [];
        Provoke(m);
        return SpellInfect(c, part, m, now);
    }

    // A monster died with Contagion: it goes on to all round it, stronger, with the curses (for the time they had left)
    // and the other chaos damage over time that were on it (for their whole time again).
    private IEnumerable<byte[]> ContagionSpreads(SpellDot contagion, IReadOnlyList<SpellDot> others, double now)
    {
        var c = contagion.Spreads!;
        double radius = SpellRadius(c.Def.First.Radius, c);
        int dead = contagion.Monster;
        var at = MonsterCell(dead, now);
        var curses = DebuffsOn(dead, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Curse)
            .Concat(_cursesAtDeath.GetValueOrDefault(dead) ?? []).Where(d => now < d.Until).DistinctBy(d => d.EffectId).ToList();
        _cursesAtDeath.Remove(dead);
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (i == dead || !MonsterAlive(i) || Distance(MonsterCell(i, now), at) > radius) continue;
            Provoke(i);
            sent.AddRange(SpellInfect(c, c.Def.Main!, i, now, contagion.Spread + 1));
            foreach (var d in others.Where(d => d.Type == Poe2DamageType.Chaos && d.Spreads is null && d.Length > 0))
                sent.AddRange(SpellAddDot(i, d.Key, d.PerSecond, now + d.Length, now, type: d.Type));
            foreach (var curse in curses)
                sent.AddRange(ApplyCurse(new(now, MonsterCell(i, now), 0, 100, curse), now, only: i));
        }
        return sent;
    }

    // ---- Minions -----------------------------------------------------------------------------------------------------

    /// <summary>The increases of a minion's life, attack speed, walk speed, resummon speed and duration.</summary>
    private double MinionLifeIncrease => LiveMore("minion_maximum_life_+%");
    private double MinionAttackSpeedIncrease => LiveMore("minion_attack_speed_+%", "minion_attack_and_cast_speed_+%");
    private double MinionWalkIncrease => LiveMore("minion_movement_speed_+%");
    private double MinionResummonIncrease => Math.Max(0.01, LiveMore("minion_resummon_speed_+%"));
    private double MinionDurationIncrease => LiveMore("base_minion_duration_+%");

    /// <summary>The highest resistance a minion's increases reach before its maximum stats (percent, as the player's).</summary>
    public const int MinionResistanceCap = 75;

    // What a minion's resistances leave of a monster's hit, by the hit's types.
    private int MinionMitigated(int monster, Poe2Monsters.Attack attack, int damage)
    {
        if (!LiveRules || damage <= 0) return damage;
        double left = 0;
        foreach (var (type, amount) in HitTypes.HitOf(_monsters[monster].VarietyId, attack.Projectile is not null).Split(damage))
        {
            string? own = type switch { Poe2DamageType.Fire => "fire", Poe2DamageType.Cold => "cold", Poe2DamageType.Lightning => "lightning", _ => null };
            int percent = own is not null
                ? Math.Min(MinionResistanceCap + LiveStat("minion_maximum_all_elemental_resistances_%") + LiveStat($"minion_base_maximum_{own}_damage_resistance_%"),
                    LiveStat("minion_elemental_resistance_%") + LiveStat($"minion_{own}_damage_resistance_%"))
                : type == Poe2DamageType.Chaos ? Math.Min(MinionResistanceCap, LiveStat("minion_chaos_resistance_%"))
                : Math.Min(90, LiveStat("minion_additional_physical_damage_reduction_%"));
            left += amount * (1 - percent / 100.0);
        }
        return (int)Math.Round(left, MidpointRounding.AwayFromZero);
    }
}
