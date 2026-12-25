using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>A support gem that fits a socketed gem, and what the server makes of it there: factors of the skill's damage, speed,
/// radius and cost, or of its minions' damage, life and damage taken (1: no change).</summary>
public sealed record AgentSupport(string Gem, string Name, double Damage, double Speed, double Area, double Cost, double Life, double Taken);

/// <summary>A support gem in the bag and where it fits.</summary>
public sealed record AgentLoose(uint Id, string Name, IReadOnlyList<AgentSupport> Fits);

/// <summary>A persistent skill an uncut gem can become, the Spirit it takes and whether it keeps minions out.</summary>
public sealed record AgentSpiritGem(string Name, int Spirit, bool Minions);

/// <summary>A currency orb in the bag, by its type's last part (CurrencyUpgradeToMagic).</summary>
public sealed record AgentOrb(uint Id, string Kind, string Name, int Stack);

public sealed partial record AgentSnapshot
{
    /// <summary>The support gems in the bag.</summary>
    public IReadOnlyList<AgentLoose> Supports { get; init; } = [];
    public IReadOnlyList<AgentOrb> Orbs { get; init; } = [];
    public IReadOnlyList<AgentDanger> Dangers { get; init; } = [];
}

public sealed partial class InstanceSessionPoe2
{
    /// <summary>The most supports listed for one gem, the ones that change most first.</summary>
    public const int AgentSupportChoices = 8;

    static readonly string[] OrbKinds = ["CurrencyUpgradeToMagic", "CurrencyAddModToMagic", "CurrencyUpgradeMagicToRare", "CurrencyAddModToRare", "CurrencyUpgradeToRare"];

    private (string Key, IReadOnlyList<AgentUncut> Uncut, IReadOnlyList<AgentLoose> Loose) _agentCuts = ("", [], []);

    // What the uncut and the support gems in the bag are good for. It takes a cast for each support and gem, so it is kept until something changes.
    private (IReadOnlyList<AgentUncut> Uncut, IReadOnlyList<AgentLoose> Loose) AgentCutsView()
    {
        var uncut = _mainInventory.Items.Select(e => (e.Id, Uncut: _gemTable.UncutByHash(e.Item.TypeHash))).Where(u => u.Uncut is not null).ToList();
        var loose = _mainInventory.Items.Select(e => (e.Id, Gem: _gemTable.FindHash(e.Item.TypeHash), e.Item)).Where(e => e.Gem?.Kind == Poe2Gems.SupportKind).ToList();
        if (uncut.Count == 0 && loose.Count == 0) return ([], []);
        string key = $"{_level}|{CurrentSheet().ForGems}|{SpiritMaximumUnlocked()}|{string.Join(',', uncut.Select(u => u.Id).Concat(loose.Select(l => l.Id)))}|{string.Join(',', EncodedGems())}|{_handsWorn.Levels}";
        if (_agentCuts.Key != key)
            _agentCuts = (key,
                [.. uncut.Select(u => (u.Id, u.Uncut!.Kind, Level: Math.Max(1, u.Uncut.Tier))).Select(u => new AgentUncut(u.Id, u.Level, u.Kind == Poe2Gems.SupportKind ? 1 : CutNeeds(u.Kind, u.Level), u.Kind,
                    u.Kind == Poe2Gems.SupportKind ? null : SpiritGems(u.Kind, u.Level), u.Kind == Poe2Gems.SupportKind ? SupportsFor(Cuttable(u.Level)) : null,
                    [.. _gems.Where(g => g.Value.Gem.Kind == u.Kind && g.Value.Level < u.Level && HasFor(g.Value.Gem, u.Level) && StaysOn(g.Key, g.Value.Gem, u.Level)).Select(g => g.Value.Gem.Name)]))],
                [.. loose.Select(l => new AgentLoose(l.Id, l.Gem!.Name, SupportsFor([(l.Gem!, l.Gem!.SupportLevel(l.Item.GemExperience))])))]);
        return (_agentCuts.Uncut, _agentCuts.Loose);
    }

    private IReadOnlyList<AgentUncut> AgentUncutView() => AgentCutsView().Uncut;

    private int CutNeeds(string kind, int level) => _gemTable.Gems.Where(g => g.Kind == kind).Select(g => g.RequiredLevel(level)).OfType<int>().GroupBy(l => l).MaxBy(g => g.Count())?.Key ?? 1;

    private IEnumerable<(Poe2Gems.Gem Gem, int Level)> Cuttable(int tier) => _gemTable.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && _itemTypesByHash.ContainsKey(g.Hash)
        && g.SupportData is { CraftingLevel: > 0 } data && data.CraftingLevel <= tier).Select(g => (g, 1));

    private bool HasFor(Poe2Gems.Gem gem, int level)
    {
        var (strength, dexterity, intelligence) = CurrentSheet().ForGems;
        return Poe2GemRequirements.Of(gem, level) is not { } needs || needs.Level <= _level && needs.Strength <= strength && needs.Dexterity <= dexterity && needs.Intelligence <= intelligence;
    }

    // A persistent skill whose higher level takes more Spirit than there is would go off.
    private bool StaysOn(byte slot, Poe2Gems.Gem gem, int level) => _activePersistent.GetValueOrDefault(slot) is not { } on || gem.At(level)?.Combat is not { } combat
        || Reservation(on.Info, combat) <= SpiritMaximumUnlocked() - SpiritReserved + on.Reservation;

    // Only the persistent skills the server plays, with the attributes for them.
    private IReadOnlyList<AgentSpiritGem> SpiritGems(string kind, int level)
    {
        return [.. _gemTable.Gems.Where(g => g.Kind == kind && _itemTypesByHash.ContainsKey(g.Hash) && g.At(level)?.Combat is not null
                && Poe2SkillKinds.Of(g.Effect.Id) is { } info && IsPersistent(info) && (info.Variety is null || SkillMinionType(info.Variety, g.At(level)!.Combat!) is not null)
                && HasFor(g, level))
            .GroupBy(g => g.Name).Select(g => g.MaxBy(x => x.SkillGemsRow)!)
            .Select(g => new AgentSpiritGem(g.Name, Reservation(Poe2SkillKinds.Of(g.Effect.Id)!, g.At(level)!.Combat!), Poe2SkillKinds.Of(g.Effect.Id)!.Kind == Poe2SkillKinds.Kind.PersistentMinion))];
    }

    // What each of these supports does in each socketed gem with a free socket. The same casting code says it as for a real use.
    private IReadOnlyList<AgentSupport> SupportsFor(IEnumerable<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        var able = supports.Where(s => !(s.Gem.RequiredLevel(s.Level) > _level)).ToList();
        var found = new List<AgentSupport>();
        foreach (var (slot, (gem, _)) in _gems.OrderBy(g => g.Key).ToList())
        {
            var have = SupportsOf(slot);
            if (have.Count >= InstanceGemsPoe2.SupportSocketCount) continue;
            var before = WithSupports(slot, have);
            found.AddRange(able.Where(s => have.All(h => h.Gem.Row != s.Gem.Row) && SupportsPoe2.Compatible(gem, [.. have, s]).Count == have.Count + 1)
                .GroupBy(s => s.Gem.Name).Select(s => s.First())
                .Select(s => (s.Gem.Name, After: WithSupports(slot, [.. have, s]))).Select(s => new AgentSupport(gem.Name, s.Name, Ratio(s.After.Damage, before.Damage),
                    Ratio(before.Seconds, s.After.Seconds), Ratio(s.After.Area, before.Area), Ratio(s.After.Cost, before.Cost), Ratio(s.After.Life, before.Life), Ratio(s.After.Taken, before.Taken)))
                .Where(s => s.Damage > 1 || s.Speed > 1 || s.Area > 1 || s.Life > 1 || s.Taken < 1)
                .OrderByDescending(s => s.Damage * s.Speed * s.Area * Math.Sqrt(s.Life / s.Taken)).Take(AgentSupportChoices));
        }
        return found;

        static double Ratio(double a, double b) => b == 0 ? 1 : Math.Round(a / b, 3);
    }

    // The socketed skill as it would be cast with these supports; the session's own are put back.
    private (double Damage, double Seconds, double Area, double Cost, double Life, double Taken) WithSupports(byte slot, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        uint skillId = InstanceGemsPoe2.FirstGemSkillId + slot;
        var m = SupportsPoe2.Modifiers(_gems[slot].Gem, supports);
        bool had = _supports.TryGetValue(slot, out var own);
        try
        {
            _supports[slot] = new(supports.Select((s, i) => (s, i)).ToDictionary(s => s.i, s => s.s));
            var cast = _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } skill && BehaviourOf(skillId) is { } found
                ? CastOf(skill, found.Key, 0, null, (0, 0), 0, false, found.Behaviour) : null;
            return ((cast?.DamageMore ?? 1) * m.MinionDamageMore, cast?.Seconds ?? 1, cast?.AreaMore ?? 1, m.CostMultiplier, m.MinionLifeMore, m.MinionDamageTakenMore);
        }
        finally
        {
            if (had) _supports[slot] = own!; else _supports.Remove(slot);
        }
    }

    private IReadOnlyList<AgentOrb> AgentOrbsView() => [.. _mainInventory.Items.Select(e => (e.Id, Type: _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash), e.Item.StackSize))
        .Select(e => (e, Kind: OrbKinds.FirstOrDefault(k => e.Type?.Id == "Metadata/Items/Currency/" + k))).Where(o => o.Kind is not null)
        .Select(o => new AgentOrb(o.e.Id, o.Kind!, o.e.Type!.Name, o.e.StackSize))];

    private AgentGem AgentGemOf(byte slot, Poe2Gems.Gem gem, int level)
    {
        uint id = InstanceGemsPoe2.FirstGemSkillId + slot;
        var have = SupportsOf(slot);
        return new(gem.Name, level, GemCombat(id)?.Mana ?? 0, !GemUnusable(id, 0), gem.Kind, _activePersistent.GetValueOrDefault(slot)?.Reservation ?? 0,
            _activePersistent.ContainsKey(slot), [.. have.Select(s => s.Gem.Name)], InstanceGemsPoe2.SupportSocketCount - have.Count);
    }

    /// <summary>The click that puts a support gem of the bag into a socketed gem: the gem's item and the socket, or null where it does not fit.</summary>
    public (uint Inventory, uint Item, int Socket)? AgentSocketFor(uint support, string gem)
    {
        lock (_lock)
        {
            if (_mainInventory.Find(support) is not { } entry || _gemTable.FindHash(entry.Item.TypeHash) is not { Kind: Poe2Gems.SupportKind } row) return null;
            foreach (var (slot, have) in _gems.Where(g => g.Value.Gem.Name == gem).Select(g => (g.Key, SupportsOf(g.Key))))
            {
                int free = Enumerable.Range(0, InstanceGemsPoe2.SupportSocketCount).FirstOrDefault(s => !(_supports.GetValueOrDefault(slot)?.ContainsKey(s) ?? false), -1);
                if (free >= 0 && have.All(h => h.Gem.Row != row.Row) && SupportsPoe2.Compatible(_gems[slot].Gem, [.. have, (row, row.SupportLevel(entry.Item.GemExperience))]).Count == have.Count + 1
                    && _skillSlots.Items.FirstOrDefault(e => e.X == slot) is { } item) return (_skillSlots.InventoryId, item.Id, free);
            }
            return null;
        }
    }
}
