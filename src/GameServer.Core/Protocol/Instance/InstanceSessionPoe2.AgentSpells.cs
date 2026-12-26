using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <param name="Usable">Whether the character meets what it needs at its level.</param>
/// <param name="Kind">skill or spirit.</param>
/// <param name="Spirit">What it reserves while it is on (<paramref name="Active"/>).</param>
/// <param name="Sockets">Its free support sockets.</param>
public sealed record AgentGem(string Name, int Level, int Mana, bool Usable, string Kind, int Spirit, bool Active, IReadOnlyList<string> Supports, int Sockets);

/// <param name="RequiredLevel">The character level most gems cut from it need.</param>
/// <param name="Kind">skill, spirit or support.</param>
/// <param name="Spirits">The persistent skills it can become.</param>
/// <param name="Fits">What an uncut support gem can become and for which gem.</param>
/// <param name="Raises">The socketed gems it can raise that the character could still use then.</param>
public sealed record AgentUncut(uint Id, int Level, int RequiredLevel, string Kind, IReadOnlyList<AgentSpiritGem>? Spirits = null, IReadOnlyList<AgentSupport>? Fits = null, IReadOnlyList<string>? Raises = null);

public sealed record AgentMinion(uint Id, string Name, int X, int Y, int Life, int MaximumLife);

/// <summary>What a caster without a client needs to know of its spells, corpses and minions (Poe2HeadlessPlayer).</summary>
public sealed partial class InstanceSessionPoe2
{
    // The spell the weapon in hand grants (the Withered Wand's Chaos Bolt).
    private GrantedSkillPoe2? AgentWand => Poe2StartingSkills.Granted(MainHand, _gemTable) is { Spell.MaximumDamage: > 0 } granted ? granted : null;

    /// <summary>The spell the weapon in hand casts by itself, or null.</summary>
    public uint? AgentWandSpell { get { lock (_lock) return AgentWand?.Id; } }

    /// <summary>The socketed skill with this GrantedEffects Id, when it can be used and paid for now.</summary>
    public uint? AgentSpell(string effect, double now)
    {
        lock (_lock)
            return _gems.Where(g => g.Value.Gem.Effect.Id == effect).Select(g => (uint?)(InstanceGemsPoe2.FirstGemSkillId + g.Key))
                .FirstOrDefault(id => (GemCombat(id!.Value)?.Mana ?? 0) <= _playerMana && !GemUnusable(id.Value, now));
    }

    /// <summary>The first of these curses that can be used now and that a monster of this level takes: a gem's level says up to which.</summary>
    public uint? AgentCurse(IEnumerable<string> effects, int level, double now)
    {
        lock (_lock)
            return effects.Select(e => AgentSpell(e, now)).FirstOrDefault(c => c is { } id && (GemCombat(id)?.Stat("skill_curses_cannot_apply_to_targets_above_level", 100) ?? 100) >= level);
    }

    /// <summary>Whether a skill's damage over time is on a monster.</summary>
    public bool AgentAfflicted(uint monster, uint skill, double now)
    {
        lock (_lock)
            return _spellDots.Any(d => d.Until > now && MonsterId(d.Monster) == monster && d.Key.StartsWith($"{skill}:", StringComparison.Ordinal));
    }

    /// <summary>How many Raging Spirits fly now, or null while the skill is not on.</summary>
    public int? AgentRagingSpirits
    {
        get
        {
            lock (_lock)
                return _activePersistent.Values.FirstOrDefault(a => a.Info.Kind == Poe2SkillKinds.Kind.RagingSpirits) is { } on ? _minions.Count(m => m.SkillId == on.SkillId) : null;
        }
    }

    /// <summary>The nearest corpse Unearth can raise, or null.</summary>
    public (int X, int Y)? AgentCorpse(double now)
    {
        lock (_lock)
        {
            var at = Walk.Cell(now);
            return AgentCorpses(now).OrderBy(c => Distance(at, c)).Select(c => ((int, int)?)c).FirstOrDefault();
        }
    }

    // The corpses in Unearth's range, whichever way it is aimed.
    private IEnumerable<(int X, int Y)> AgentCorpses(double now)
    {
        var at = Walk.Cell(now);
        return Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] <= 0 && !_usedCorpses.Contains(i)).Select(i => MonsterCell(i, now))
            .Concat(_minionCorpses.Select(c => c.Cell)).Where(c => Distance(at, c) <= UnearthRange);
    }

    /// <summary>How many minions Unearth would add now: the corpses in range, up to its limit; 0 when it cannot be cast.</summary>
    public int AgentRaisable(double now)
    {
        lock (_lock)
        {
            if (AgentSpell("UnearthPlayer", now) is not { } skill || _raises.Count > 0) return 0;
            int limit = GemCombat(skill) is { MinionLimit: > 0 and var most } ? most : MinionLimit;
            return Math.Max(0, Math.Min(limit - _minions.Count(m => m.SkillId == skill), AgentCorpses(now).Count()));
        }
    }

    /// <summary>The socketed gem of this name: its level and its item's id in the skill slots.</summary>
    public (uint Inventory, uint Item, int Level)? AgentSocketed(string name)
    {
        lock (_lock)
            return _gems.Where(g => g.Value.Gem.Name == name).Select(g => (Slot: g.Key, g.Value.Level))
                .Select(g => _skillSlots.Items.FirstOrDefault(e => e.X == g.Slot) is { } e ? ((uint, uint, int)?)(_skillSlots.InventoryId, e.Id, g.Level) : null)
                .FirstOrDefault();
    }

    /// <summary>The key a client cuts this gem by, or null for no such gem or one the character's level is too low for.</summary>
    public uint? AgentCutKey(string name, int gemLevel, string kind = Poe2Gems.SkillKind) =>
        _gemTable.Gems.Where(g => g.Kind == kind && g.Name == name && _itemTypesByHash.ContainsKey(g.Hash)).MaxBy(g => g.SkillGemsRow) is { } gem
            && (gem.RequiredLevel(kind == Poe2Gems.SupportKind ? 1 : gemLevel) ?? 1) <= Level ? gem.Hash : null;

    private IReadOnlyList<AgentGem> AgentGemsView() =>
        [.. _gems.OrderBy(g => g.Key).Select(g => AgentGemOf(g.Key, g.Value.Gem, g.Value.Level))];

    private IReadOnlyList<AgentMinion> AgentMinionsView(double now) =>
        [.. _minions.Select(m => (m, At: MinionCell(m, now))).Select(m => new AgentMinion(m.m.Id, m.m.Monster.Variety?.Name ?? "Minion", m.At.X, m.At.Y, m.m.Life, m.m.MaximumLife))];
}
