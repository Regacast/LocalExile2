using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Gem levels from what is worn (Game_POE2_GEAR_GEM_LEVELS=1, off by default):
/// <list type="bullet">
/// <item>"+N to Level of all Minion Skills" and "... of all Spell Skills" (minion_skill_gem_level_+, spell_skill_gem_level_+,
/// and the spells of one damage type) raise the socketed gems with that type, as sword_skill_gem_level_+ does already.</item>
/// <item>A weapon's own skill (a wand's Chaos Bolt, a sceptre's Skeletal Warriors) has a level that goes with the weapon's
/// item level, where the server always took the first one. The rule is inferred, not read from the game: the skill has the
/// level of the best Uncut Skill Gem that drops at that item level. It agrees with what a levelling guide shows (a level 3
/// sceptre at a vendor at character level 7 to 8, a level 7 one at 23 to 24).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private readonly record struct GearLevels(int Minion, int Spell, int Chaos, int Fire, int Cold, int Lightning, int Physical, int Weapon, int Sceptre);

    private bool _gearGemLevels = Environment.GetEnvironmentVariable("Game_POE2_GEAR_GEM_LEVELS") == "1";

    /// <summary>Whether worn items give gem levels.</summary>
    public bool GearGemLevels
    {
        get => _gearGemLevels;
        set { lock (_lock) { _gearGemLevels = value; FitGearLevels(); } }
    }

    // The gems and the item types are known now: every skill record again, with its level.
    private void FitGearLevels()
    {
        _handsWorn = EquippedHands();
        _player = _player with { Skills = HandSkills() };
        WeaponModsChanged();
        _nextPersistentCheck = 0;
    }

    private GearLevels WornLevels()
    {
        if (!_gearGemLevels) return default;
        var stats = ActiveRows.Select(row => Equipment[row].Items.FirstOrDefault()?.Item).OfType<Item>()
            .SelectMany(item => _itemTypesByHash.GetValueOrDefault(item.TypeHash) is { } type
                ? Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) : [])
            .Where(s => s.Id.EndsWith("skill_gem_level_+", StringComparison.Ordinal)).ToLookup(s => s.Id, s => s.Value);
        int Of(string type) => stats[type + "skill_gem_level_+"].Sum();
        return new(Of("minion_"), Of("spell_"), Of("chaos_spell_"), Of("fire_spell_"), Of("cold_spell_"), Of("lightning_spell_"), Of("physical_spell_"),
            MainHandInventory.Items.FirstOrDefault() is { } main ? GrantedLevel(main.Item) : 0, SceptreItem() is { } sceptre ? GrantedLevel(sceptre.Item) : 0);
    }

    // The levels the worn items add to a socketed gem.
    private int GearLevelsOf(Poe2Gems.Gem gem)
    {
        if (!_gearGemLevels || gem.Kind == Poe2Gems.SupportKind) return 0;
        var l = _handsWorn.Levels;
        int more = gem.Effect.Minion || Is("Minion") ? l.Minion : 0;
        if (Is("Spell")) more += l.Spell + (Is("Chaos") ? l.Chaos : 0) + (Is("Fire") ? l.Fire : 0) + (Is("Cold") ? l.Cold : 0)
            + (Is("Lightning") ? l.Lightning : 0) + (Is("Physical") ? l.Physical : 0);
        return more;
        bool Is(string type) => gem.Effect.Is(type) || gem.Is(type);
    }

    // Gear put on in the area can give a gem this many levels more than it had on the way in.
    private const int LevelsPutOnLater = 3;

    // The client learns a minion's levels on the way into an area (SkillMinionTypes): the best of those until the next one.
    private int KnownLevel(Poe2Gems.Gem gem, int level, int atLeast)
    {
        if (!_gearGemLevels || _skillTypes.Count == 0 || SummonedVariety(gem) is not { } variety) return level;
        while (level > atLeast && !(gem.At(level)?.Combat is { } combat && _skillTypes.ContainsKey((variety, MinionLevelOf(combat))))) level--;
        return level;
    }

    /// <summary>The level of the skill an item of this level grants by itself.</summary>
    internal int GrantedLevel(Item item) => !_gearGemLevels ? 1 : Math.Max(1, _gemTable.UncutGems
        .Where(u => u.Kind == Poe2Gems.SkillKind && _itemTypesByHash.GetValueOrDefault(u.Hash)?.DropLevel <= item.ItemLevel).Select(u => u.Tier).DefaultIfEmpty(1).Max());

    // An item's type with its own skill at the item's level first: what reads the skill takes the first one.
    private Poe2Items.ItemType AtItsLevel(Poe2Items.ItemType type, Item item) =>
        _gearGemLevels && type.Grants is { Levels.Length: > 1 } grants && GrantedLevel(item) is > 1 and var level
            ? type with { Grants = grants with { Levels = [grants.Levels.Last(l => l[0] <= Math.Max(level, grants.Levels[0][0]))] } } : type;
}
