using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Currencies on a unique: its mods are its own, in no table of rolled ones.</summary>
public partial class CraftingPoe2Tests
{
    const uint Word = 0x01020304;

    static readonly Poe2Uniques.Unique OwnWand = new("Own Wand", Word, Wand.Id, null, null, 1, null, null, null, false,
    [   // the first range is written from high to low
        new("UniqueOwn1", 9001, [new("own_stat", 50, 30), new("own_flag", 1, 1)]),
        new("UniqueOwnImplicit1", 9002, [new("own_implicit", 100, 200)], Implicit: true),
    ]);
    static readonly Poe2Uniques OwnUniques = new([OwnWand]);

    static Item NewOwn() => OwnUniques.Create(OwnWand, Types, new Random(1), 80)!;
    static Poe2Crafting.Context OwnCtx(int seed, params string[] omens) => Ctx(seed, omens) with { UniqueMods = OwnWand.Mods };

    [Fact]
    public void A_divine_orb_rerolls_a_uniques_own_mods_in_its_ranges()
    {
        var start = NewOwn();
        var seen = new HashSet<int>();
        for (int seed = 0; seed < 200; seed++)
        {
            var item = Poe2Crafting.Apply(Poe2Crafting.DivineOrb, start, Wand, OwnCtx(seed))!.Item;
            var mod = Assert.Single(Explicits(item));
            Assert.Equal((9001, 1), (mod.Hash, mod.Values[1]));
            Assert.Equal(start.Mods.First(m => m.Section == ModSection.Implicit), item.Mods.First(m => m.Section == ModSection.Implicit));
            Assert.Equal((ItemRarity.Unique, Word), (item.Rarity, Assert.Single(item.NameWords)));
            seen.Add(mod.Values[0]);
        }
        Assert.Equal(Enumerable.Range(30, 21), seen.Order());
        Assert.InRange(Assert.Single(Poe2Crafting.Apply(Poe2Crafting.BlessedOrb, start, Wand, OwnCtx(3))!.Item.Mods, m => m.Section == ModSection.Implicit).Values[0], 100, 200);
    }

    [Fact]
    public void A_vaal_orb_on_a_unique_always_corrupts_it()
    {
        // With and without the unique's mods known: the reroll outcome used to stop the request.
        for (int seed = 0; seed < 60; seed++)
        {
            Assert.True(Poe2Crafting.Apply(Poe2Crafting.VaalOrb, NewOwn(), Wand, OwnCtx(seed))!.Item.Corrupted);
            Assert.True(Poe2Crafting.Apply(Poe2Crafting.VaalOrb, NewOwn(), Wand, Ctx(seed))!.Item.Corrupted);
        }
    }

    [Fact]
    public void In_the_session_a_divine_orb_changes_a_unique_and_is_spent()
    {
        var before = Poe2Uniques.Current;
        Poe2Uniques.Current = OwnUniques;
        try
        {
            var divine = Orb("CurrencyModValues", 0x70000009);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58),
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wand.Id] = Wand, [divine.Id] = divine }, mods: Table, random: new Random(1),
                items: [new SavedItem(Main, 0, 0, divine.Hash, 2), new SavedItem(Main, 2, 0, Wand.Hash, 1, Rarity: 3, Mods: [new SavedMod(9001, [40, 1])], Name: [Word])])
            { CraftingData = Data };
            session.Handle(AreaGenerated, 0);

            var reply = session.Handle(UseOn(Main, IdOf(session, divine), Main, IdOf(session, Wand)), 0);

            Assert.Equal(["00DE", "00DE"], Ids(reply));
            Assert.Equal(1, session.MainInventory.Single(e => e.Item.TypeHash == divine.Hash).Item.StackSize);
            var mod = Assert.Single(Explicits(session.MainInventory.Single(e => e.Item.TypeHash == Wand.Hash).Item));
            Assert.InRange(mod.Values[0], 30, 50);
            Assert.NotEqual(40, mod.Values[0]);
        }
        finally { Poe2Uniques.Current = before; }
    }
}
