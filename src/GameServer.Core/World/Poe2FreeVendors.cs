using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// People added to The Ziggurat Refuge for tests (env Game_POE2_FREE_VENDORS=1; not in the game). Three vendors: every unique item,
/// on two of them because a buy window has ids for <see cref="MaxTabs"/> stock tabs and the uniques need more, and every
/// currency item in full stacks. All of it for 0 gold and never sold out; the uniques are rolled again at each opening.
/// They are three endgame NPCs the hub does not place, with their own NPCShop rows (40 to 42) and a BuyItems option without
/// conditions, so the hub's own vendors stay as they are. And Balbala, whose own "Change Ascendancy" opens the client's
/// ascendancy window; it needs <see cref="TrialsDone"/>.
/// </summary>
public static class Poe2FreeVendors
{
    public const string UniqueArmour = "Metadata/NPC/Four_Endgame/WanderingCaster",
        UniqueWeapons = "Metadata/NPC/Four_Endgame/WanderingBlacksmith", Currency = "Metadata/NPC/Four_Endgame/WanderingJeweler";

    public static readonly IReadOnlyList<string> Types = [UniqueArmour, UniqueWeapons, Currency];

    /// <summary>Balbala as she trades in the Trial of the Sekhemas: the same options, without the states of Act 2's quest.</summary>
    public const string Ascendancies = "Metadata/NPC/Four_Act2/BalbalaReleasedMerchant";

    /// <summary>The flags of a character that has done all its trials: the eight ascendancy points, and the two the client
    /// asks for before it offers "Change Ascendancy".</summary>
    public static readonly IReadOnlyList<string> TrialsDone = ["AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4",
        Poe2PassiveTree.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag];

    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FREE_VENDORS") == "1";

    /// <summary>The stock tabs a window has inventory ids for, before the Buyback tab's.</summary>
    public const int MaxTabs = (int)(InstanceNpcsPoe2.BuybackTabId - InstanceNpcsPoe2.FirstShopTabId);

    /// <summary>The item level of the uniques sold.</summary>
    public const int UniqueItemLevel = 85;

    /// <summary>The objects of the hub with the vendors placed on free ground near its waypoint; one without room is left out.</summary>
    public static IReadOnlyList<Poe2Areas.PlacedObject> WithVendors(IReadOnlyList<Poe2Areas.PlacedObject> objects, Func<int, int, bool>? walkable)
    {
        if (objects.FirstOrDefault(o => o.Type.EndsWith("/Waypoint", StringComparison.Ordinal)) is not { } waypoint) return objects;
        var placed = objects.ToList();
        foreach (string type in Types.Append(Ascendancies))
            if (FreeSpot(waypoint, placed, walkable) is { } at)
                placed.Add(new(type, null, null, at.X, at.Y, MathF.Atan2(waypoint.Y - at.Y, waypoint.X - at.X)));
        return placed;
    }

    // The nearest cell from 12 cells out with 3 walkable cells on every side and nothing else within 9.
    static (int X, int Y)? FreeSpot(Poe2Areas.PlacedObject from, List<Poe2Areas.PlacedObject> taken, Func<int, int, bool>? walkable)
    {
        for (int r = 12; r <= 60; r++)
            for (int step = 0; step < 32; step++)
            {
                double angle = step * Math.PI / 16;
                int x = from.X + (int)Math.Round(r * Math.Cos(angle)), y = from.Y + (int)Math.Round(r * Math.Sin(angle));
                if (taken.Any(o => Math.Max(Math.Abs(o.X - x), Math.Abs(o.Y - y)) < 9)) continue;
                if (walkable is null || Enumerable.Range(-3, 7).All(dy => Enumerable.Range(-3, 7).All(dx => walkable(x + dx, y + dy)))) return (x, y);
            }
        return null;
    }

    /// <summary>What a vendor of these sells, null for any other NPC.</summary>
    public static IReadOnlyList<Poe2Shops.Tab>? Stock(string npcType, IReadOnlyDictionary<string, Poe2Items.ItemType> types,
        Poe2Uniques uniques, Poe2StashLayouts stash, Random random) => npcType switch
    {
        Currency => Pack(CurrencyLines(types, stash), types),
        UniqueArmour => Pack(UniqueLines(uniques, types, random, armour: true), types),
        UniqueWeapons => Pack(UniqueLines(uniques, types, random, armour: false), types),
        _ => null,
    };

    /// <summary>The currency items of PoE2: those with a gold price or a place in one of the stash's special tabs. The rest
    /// under Items/Currency are PoE1's (fossils, sextants, incubators), which this game keeps in its tables.</summary>
    static IEnumerable<(string Tab, Poe2Shops.Offer Offer)> CurrencyLines(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2StashLayouts stash)
    {
        var slotted = Enumerable.Range(0, 256).SelectMany(t => stash.Slots((byte)t)).Select(s => s.Item).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return types.Values.Where(t => t.Id.StartsWith("Metadata/Items/Currency/", StringComparison.Ordinal) && t.Id != Poe2Items.GoldCoin
                && !t.Components.Contains("Quest") && Item.CanSerialize(t.Components) && (t.Gold > 0 || slotted.Contains(t.Id)))
            .OrderBy(t => t.Row).Select(t => (CurrencyTab(t.Id), new Poe2Shops.Offer(t.Id, Math.Max(1, t.MaxStack), 0)));
    }

    static string CurrencyTab(string id)
    {
        string name = id[(id.LastIndexOf('/') + 1)..];
        return name.StartsWith("Omen", StringComparison.Ordinal) ? "Omens"
            : name.Contains("Essence", StringComparison.Ordinal) ? "Essences"
            : name.Contains("DistilledEmotion", StringComparison.Ordinal) || name.Contains("Quality", StringComparison.Ordinal) && name.Contains("Jewel", StringComparison.Ordinal) ? "Emotions"
            : "Currency";
    }

    static readonly string[] Armour = ["Body Armour", "Helmet", "Gloves", "Boots"];

    static IEnumerable<(string Tab, Poe2Shops.Offer Offer)> UniqueLines(Poe2Uniques uniques, IReadOnlyDictionary<string, Poe2Items.ItemType> types,
        Random random, bool armour)
    {
        foreach (var u in uniques.Droppable(100, types).OrderBy(u => Order(types[u.Base].ClassName)).ThenBy(u => types[u.Base].Height).ThenBy(u => u.Name, StringComparer.Ordinal))
            if (Armour.Contains(types[u.Base].ClassName) == armour && uniques.Create(u, types, random, UniqueItemLevel) is { } item)
                yield return (UniqueTab(types[u.Base].ClassName), new(u.Base, 1, 0, item));
    }

    static int Order(string? itemClass) => Array.IndexOf(["Body", "Helmets", "Gloves", "Boots", "Weapons", "Off-hand", "Jewellery", "Other"], UniqueTab(itemClass));

    static string UniqueTab(string? itemClass) => itemClass switch
    {
        "Body Armour" => "Body",
        "Helmet" => "Helmets",
        "Gloves" or "Boots" => itemClass,
        "Shield" or "TowerShield" or "CrestShield" or "Targe" or "Buckler" or "Focus" or "Quiver" => "Off-hand",
        "Ring" or "Amulet" or "Belt" => "Jewellery",
        null or "Jewel" or "UtilityFlask" or "LifeFlask" or "ManaFlask" => "Other",
        _ => "Weapons",
    };

    // The lines in tabs of the window's grid: a line goes in the first tab of its name with room, else in a new one ("Body 2").
    static IReadOnlyList<Poe2Shops.Tab> Pack(IEnumerable<(string Tab, Poe2Shops.Offer Offer)> lines, IReadOnlyDictionary<string, Poe2Items.ItemType> types)
    {
        var tabs = new List<(string Name, List<Poe2Shops.Offer> Offers, Poe2Inventory Grid)>();
        foreach (var (name, offer) in lines)
        {
            var type = types[offer.TypeId];
            int at = tabs.FindIndex(t => t.Name == name && t.Grid.FreeCell(type.Width, type.Height) is not null);
            if (at < 0)
            {
                at = tabs.Count;
                tabs.Add((name, [], new(0, InstanceNpcsPoe2.ShopTabSlot.Width, InstanceNpcsPoe2.ShopTabSlot.Height)));
            }
            var cell = tabs[at].Grid.FreeCell(type.Width, type.Height);
            if (cell is null) continue;     // larger than the window
            tabs[at].Grid.Restore(Poe2Shops.Create(type, offer), type.Width, type.Height, cell.Value.X, cell.Value.Y);
            tabs[at].Offers.Add(offer);
        }
        return [.. tabs.Select((t, i) => (t, Number: tabs.Take(i + 1).Count(o => o.Name == t.Name)))
            .Select(t => new Poe2Shops.Tab(t.Number == 1 ? t.t.Name : $"{t.t.Name} {t.Number}", t.t.Offers))];
    }
}
