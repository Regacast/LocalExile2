using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class FreeVendorsPoe2Tests
{
    static Poe2Items.ItemType Type(string id, int row, string[] components, string? cls = null, int? gold = null, int stack = 1, byte width = 1, byte height = 1) =>
        new("Metadata/Items/" + id, row, id, (uint)(100 + row), width, height, 1, 1, components, stack, ClassName: cls, Gold: gold);

    static readonly string[] Stack = ["Base", "Usable", "Stack"], Gear = ["Base", "Mods"];

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[]
    {
        Type("Currency/CurrencyRerollRare", 1, Stack, gold: 100, stack: 20), Type("Currency/OmenOnChance", 2, Stack, gold: 100, stack: 10),
        Type("Currency/CurrencyBreachShard", 3, Stack, stack: 100), Type("Currency/CurrencyDelveCraftingFire", 4, Stack, stack: 10),
        Type("Currency/GoldCoin", 5, ["Base", "Stack"], gold: 1, stack: 1000),
        Type("Armours/BodyArmours/Body", 6, Gear, "Body Armour", 50, width: 2, height: 3), Type("Rings/Ring", 7, Gear, "Ring", 50),
    }.ToDictionary(t => t.Id);

    static readonly Poe2StashLayouts Stash = new([], [], new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>>
        { [22] = [new(0, "s", "Metadata/Items/Currency/CurrencyBreachShard", 1, 1)] });

    static Poe2Uniques.Unique Unique(string name, uint word, string type, bool legacy = false) =>
        new(name, word, "Metadata/Items/" + type, null, null, 1, null, null, null, legacy, []);

    [Fact]
    public void The_currency_vendor_gives_full_stacks_of_what_this_game_uses_for_nothing()
    {
        var tabs = Poe2FreeVendors.Stock(Poe2FreeVendors.Currency, Types, Poe2Uniques.Empty, Stash, new Random(1))!;

        Assert.Equal(["Currency", "Omens"], tabs.Select(t => t.Name));
        // Not the fossil (no price, no place in the stash) and not gold itself.
        Assert.Equal([("CurrencyRerollRare", 20), ("CurrencyBreachShard", 100)], tabs[0].Offers.Select(o => (o.TypeId.Split('/')[^1], o.Stack)));
        Assert.All(tabs.SelectMany(t => t.Offers), o => Assert.True(o.Gold == 0 && o.Restock));
    }

    [Fact]
    public void The_two_unique_vendors_have_every_unique_once_between_them()
    {
        // 18 body armours fill a tab of 12 by 11.
        var uniques = new Poe2Uniques([.. Enumerable.Range(1, 19).Select(i => Unique($"Body {i:00}", (uint)i, "Armours/BodyArmours/Body")),
            Unique("Band", 50, "Rings/Ring"), Unique("Gone", 51, "Rings/Ring", legacy: true)]);
        var armour = Poe2FreeVendors.Stock(Poe2FreeVendors.UniqueArmour, Types, uniques, Stash, new Random(1))!;
        var rest = Poe2FreeVendors.Stock(Poe2FreeVendors.UniqueWeapons, Types, uniques, Stash, new Random(1))!;

        Assert.Equal([("Body", 18), ("Body 2", 1)], armour.Select(t => (t.Name, t.Offers.Count)));
        Assert.Equal("Jewellery", Assert.Single(rest).Name);
        Assert.Equal([.. Enumerable.Range(1, 19).Select(i => (uint)i), 50u],
            armour.Concat(rest).SelectMany(t => t.Offers).Select(o => Assert.Single(o.Item!.NameWords)).Order());
        Assert.All(armour.Concat(rest).SelectMany(t => t.Offers), o =>
            Assert.True(o is { Gold: 0, Restock: true, Item: { Rarity: ItemRarity.Unique, Identified: true } }));
        Assert.Null(Poe2FreeVendors.Stock("Metadata/NPC/Four_Endgame/Oswald", Types, uniques, Stash, new Random(1)));
    }

    [Fact]
    public void They_stand_apart_on_open_ground_near_the_waypoint()
    {
        Poe2Areas.PlacedObject waypoint = new("Metadata/MiscellaneousObjects/Waypoint", null, null, 100, 100, 0);
        static bool Walkable(int x, int y) => x < 110;
        var added = Poe2FreeVendors.WithVendors([waypoint], Walkable).Skip(1).ToList();

        Assert.Equal([.. Poe2FreeVendors.Types, Poe2FreeVendors.Ascendancies], added.Select(o => o.Type));
        Assert.All(added, o => Assert.True(o.X + 3 < 110));
        Assert.All(added, a => Assert.All(added.Where(b => b != a), b => Assert.True(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) >= 9)));
        Assert.Single(Poe2FreeVendors.WithVendors([waypoint], (_, _) => false));
    }
}
