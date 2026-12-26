using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <param name="Slot">Where it may be worn: a name of <see cref="InstanceSessionPoe2.AgentSlots"/>.</param>
/// <param name="TakesOff">The slots it empties there: its own when taken, and the other hand's that it cannot be held with.</param>
public sealed record AgentPlace(string Slot, IReadOnlyList<string> TakesOff);

/// <param name="Slot">The slot it is worn in, null in the bag or on the ground.</param>
/// <param name="Usable">Whether the character meets its level and attribute requirements and, for a weapon, can use the
/// socketed attack with it. The client refuses anything else; the server does not check.</param>
/// <param name="Stats">What it gives, nothing before it is identified: hit and attack_seconds (a weapon), armour, evasion, energy_shield, block, flask_life,
/// flask_mana, spell_hit and spell_seconds (its own spell), spirit, grants_minions with their granted_minion_level, and its mods by Stats Id.</param>
/// <param name="Sells">The gold a vendor pays for it, 0 when none takes it.</param>
/// <param name="ItemLevel">The item level its tooltip shows: Level is what the base and its mods ask of the character.</param>
public sealed record AgentGear(uint Id, string? Slot, string Name, string? Class, string Rarity, int Level, bool Identified, bool Usable,
    IReadOnlyDictionary<string, double> Stats, IReadOnlyList<AgentPlace> Places, int Sells, int ItemLevel = 0);

public sealed record AgentChoice(ushort Id, string Name, IReadOnlyDictionary<string, double> Stats);

/// <param name="Steps">The points it takes to get there, itself included.</param>
/// <param name="Before">The node to take before it, null when it can be taken now.</param>
public sealed record AgentPassive(ushort Id, string Name, bool Notable, int Steps, ushort? Before,
    IReadOnlyDictionary<string, double> Stats, IReadOnlyList<AgentChoice> Choices);

/// <param name="Nodes">The passives within reach, only while there are points to spend.</param>
public sealed record AgentPassives(int Points, IReadOnlyList<AgentPassive> Nodes);

public sealed partial class InstanceSessionPoe2
{
    /// <summary>The most points away a passive is still listed at.</summary>
    public const int AgentPassiveSteps = 8;

    /// <summary>The slots an agent can fill, with the inventory row and cell of each. Weapon set II is left alone.</summary>
    public static readonly IReadOnlyDictionary<string, (byte Row, byte X)> AgentSlots = new Dictionary<string, (byte, byte)>
    {
        ["weapon"] = (Poe2Equipment.Weapon1Row, 0), ["offhand"] = (Poe2Equipment.Offhand1Row, 0), ["body"] = (Poe2Equipment.BodyArmourRow, 0),
        ["helmet"] = (Poe2Equipment.HelmRow, 0), ["gloves"] = (Poe2Equipment.GlovesRow, 0), ["boots"] = (Poe2Equipment.BootsRow, 0),
        ["belt"] = (Poe2Equipment.BeltRow, 0), ["amulet"] = (Poe2Equipment.AmuletRow, 0), ["ring1"] = (Poe2Equipment.Ring1Row, 0),
        ["ring2"] = (Poe2Equipment.Ring2Row, 0), ["life_flask"] = (FlaskSlot, 0), ["mana_flask"] = (FlaskSlot, 1),
    };

    const byte FlaskSlot = 0xff;    // not an equipment row

    /// <summary>The bag's inventory id.</summary>
    public uint AgentBag => _mainInventory.InventoryId;

    int AgentBagFree => _mainInventory.Width * _mainInventory.Height - _mainInventory.Items.Sum(e => e.Width * e.Height);

    Poe2Items.ItemType? AgentScroll => _itemTypes.GetValueOrDefault(Poe2Currency.ScrollOfWisdom);

    /// <summary>The bag's Scroll of Wisdom to use next, or null.</summary>
    public uint? AgentScrollItem { get { lock (_lock) return _mainInventory.Items.FirstOrDefault(e => e.Item.TypeHash == AgentScroll?.Hash)?.Id; } }

    /// <summary>A slot's inventory id and cell, and the id of the item in it.</summary>
    public (uint Inventory, byte X, uint? Item)? AgentSlot(string name)
    {
        lock (_lock)
            return AgentSlots.TryGetValue(name, out var at) ? (SlotInventory(at.Row).InventoryId, at.X, SlotItem(at)?.Id) : null;
    }

    /// <summary>The seconds between two of the player's basic attacks with the weapon in hand, or two casts of its own spell.</summary>
    public double AgentAttackSeconds { get { lock (_lock) return (AgentWand?.Spell?.AttackMs ?? MainHand?.Weapon?.AttackMs ?? Poe2StartingSkills.UnarmedAttackMs) / 1000.0; } }

    Poe2Inventory SlotInventory(byte row) => row == FlaskSlot ? _flasks : Equipment[row];

    Poe2Inventory.Entry? SlotItem((byte Row, byte X) at) => SlotInventory(at.Row).Items.FirstOrDefault(e => e.X == at.X);

    // What is worn and carried that can be worn.
    IReadOnlyList<AgentGear> AgentGearView()
    {
        var sheet = CurrentSheet();
        var worn = AgentSlots.Select(s => (s.Key, Entry: SlotItem(s.Value))).Where(s => s.Entry is not null)
            .Select(s => GearOf(s.Entry!.Id, s.Entry.Item, sheet, s.Key));
        return [.. worn.Concat(_mainInventory.Items.Select(e => GearOf(e.Id, e.Item, sheet))).OfType<AgentGear>()];
    }

    // An item as gear, null for one that is not worn.
    AgentGear? GearOf(uint id, Item item, Poe2CharacterStats.Sheet sheet, string? slot = null)
    {
        if (_itemTypesByHash.GetValueOrDefault(item.TypeHash) is not { } type) return null;
        var places = AgentSlots.Where(s => s.Value.Row == FlaskSlot ? type.Flask?.Type == s.Value.X + 1 : Poe2Equipment.Fits(type, s.Value.Row))
            .Select(s => new AgentPlace(s.Key, TakenOff(type, s.Key, s.Value))).ToArray();
        if (places.Length == 0) return null;
        // A sceptre beside a wand is worn in the off hand only: in the main hand it would take the wand's spell away.
        bool suits = places.All(p => p.Slot != "weapon") || SuitsAttack(type);
        if (!suits && places.Length > 1) (places, suits) = ([.. places.Where(p => p.Slot != "weapon")], true);
        var uniques = Poe2Uniques.Current;
        bool usable = Poe2ItemProperties.MeetsRequirements(item, type, _level, sheet.Strength, sheet.Dexterity, sheet.Intelligence, _modTable, uniques)
            && suits;
        return new(id, slot, type.Name, type.ClassName, item.Rarity.ToString(), item.RequiredLevel ?? type.DropLevel, item.Identified, usable,
            item.Identified ? GearStats(item, type, uniques) : new Dictionary<string, double>(), places,
            item.HasUnresolvedSocket ? 0 : SellPrice(item, type), item.ItemLevel);
    }

    IReadOnlyList<string> TakenOff(Poe2Items.ItemType type, string slot, (byte Row, byte X) at)
    {
        var off = new List<string>();
        if (SlotItem(at) is not null) off.Add(slot);
        if (at.Row == Poe2Equipment.Weapon1Row && !Poe2Equipment.Together(type, WornType(Poe2Equipment.Offhand1Row))) off.Add("offhand");
        if (at.Row == Poe2Equipment.Offhand1Row && !Poe2Equipment.Together(WornType(Poe2Equipment.Weapon1Row), type)) off.Add("weapon");
        return off;
    }

    // The socketed attacks need their weapon; without one, a weapon of the kind now in hand.
    bool SuitsAttack(Poe2Items.ItemType type)
    {
        var attacks = _gems.Values.Select(g => g.Gem).Where(g => g.Effect.Is("Attack")).ToList();
        return attacks.Count > 0 ? attacks.All(g => AttacksPoe2.WeaponAllows(g, type.Wieldable ?? 0))
            : WornType(Poe2Equipment.Weapon1Row) is not { } now || now.ClassName == type.ClassName;
    }

    Dictionary<string, double> GearStats(Item item, Poe2Items.ItemType type, Poe2Uniques? uniques)
    {
        var stats = new Dictionary<string, double>();
        void Add(string id, double value) { if (value != 0) stats[id] = stats.GetValueOrDefault(id) + value; }
        foreach (var (id, value) in Poe2ItemProperties.Stats(item, type, _modTable, uniques, _itemTypesByHash)) Add(id, value);
        if (Poe2ItemProperties.Weapon(item, type, _modTable, uniques, _itemTypesByHash) is { } weapon)
        {
            Add("hit", (weapon.TotalMinimum + weapon.TotalMaximum) / 2.0);
            Add("attack_seconds", weapon.AttackMs / 1000.0);
        }
        if (Poe2StartingSkills.Granted(AtItsLevel(type, item))?.Spell is { MaximumDamage: > 0 } spell)
        {
            Add("spell_hit", (spell.MinimumDamage + spell.MaximumDamage) / 2.0);
            Add("spell_seconds", spell.AttackMs / 1000.0);
        }
        Add("spirit", Poe2ItemProperties.Spirit(item, type, _modTable, uniques, _itemTypesByHash));
        if (type.Grants is { } grants && Poe2SkillKinds.Of(grants.Id) is { Kind: Poe2SkillKinds.Kind.PersistentMinion }) 
        {
            Add("grants_minions", 1);
            Add("granted_minion_level", GrantedLevel(item));
        }
        var (armour, evasion, shield) = Poe2ItemProperties.Defences(item, type, _modTable, uniques, _itemTypesByHash);
        Add("armour", armour);
        Add("evasion", evasion);
        Add("energy_shield", shield);
        Add("block", Poe2ItemProperties.Block(item, type, _modTable, uniques, _itemTypesByHash));
        if (Poe2ItemProperties.Flask(item, type, _modTable, uniques) is { } flask)
        {
            Add("flask_life", flask.Life);
            Add("flask_mana", flask.Mana);
        }
        return stats;
    }

    // The nodes a few points away, nearest first; null without points. Keystones change how the character plays, and
    // ascendancies and options have rules of their own: they are left out.
    AgentPassives? AgentPassivesView()
    {
        var allocated = Allocations();
        if (_passiveTree.Count == 0 || PointsLeft(allocated).Passive is not (> 0 and var points)) return null;
        var from = new Dictionary<ushort, (int Steps, ushort? Before)>();
        var queue = new Queue<ushort>();
        foreach (ushort start in _passiveTree.ClassRoots(_player.ClassRow).Concat(allocated.Where(a => a.Value == 0).Select(a => a.Key)))
            if (from.TryAdd(start, (0, null))) queue.Enqueue(start);
        var nodes = new List<AgentPassive>();
        while (queue.TryDequeue(out ushort at))
        {
            int steps = from[at].Steps + 1;
            if (steps > AgentPassiveSteps) break;
            foreach (ushort next in _passiveTree.Find(at)?.Adjacent ?? [])
            {
                if (_passiveTree.Find(next) is not { Ascendancy: null, Option: false, MultipleChoice: false } || _passiveNodes.Find(_passiveTree.OfClass(_player.ClassRow, next)) is not { Keystone: false } skill
                    || !from.TryAdd(next, (steps, steps == 1 ? null : at))) continue;
                queue.Enqueue(next);
                nodes.Add(new(next, skill.Name, skill.Notable, steps, from[next].Before, StatsOf(skill),
                    [.. (skill.Choices ?? []).Select(_passiveNodes.Find).OfType<Poe2Passives.Node>().Select(c => new AgentChoice(c.GraphId, c.Name, StatsOf(c)))]));
            }
        }
        return new(points, nodes);

        static Dictionary<string, double> StatsOf(Poe2Passives.Node node) =>
            node.Stats.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => (double)g.Sum(s => s.Value));
    }
}
