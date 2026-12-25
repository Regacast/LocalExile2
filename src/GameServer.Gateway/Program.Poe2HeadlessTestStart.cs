using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// A developer's test start: a new character put into a later area with what one of that level could have, to try the area
// without playing for hours. It is given things nobody earned, so its run is never a campaign: the save, the feed and the log
// say so for as long as it lasts.
//   Game_POE2_HEADLESS_TEST_START=G3_town:33         the area and the character's level
//   Game_POE2_HEADLESS_TEST_FLAGS=IronCountKilled,.. the quests that are done, by their flags
public static partial class Program
{
    internal static Poe2HeadlessRun HeadlessTestStart(string start, string? flags, CharacterClass kind, string? save)
    {
        if (start.Split(':') is not [var id, var number] || !int.TryParse(number, out int level) || level is < 1 or > 100)
            throw new InvalidDataException($"Game_POE2_HEADLESS_TEST_START: an area and a level, as G3_town:33, not {start}");
        if (Poe2Areas.ById(id) is not { } area) throw new InvalidDataException($"Game_POE2_HEADLESS_TEST_START: no area {id}" + (Poe2LaterActsOn ? "" : " (the later acts are off)"));
        if (level > Poe2Experience.LevelStarts.Count) throw new InvalidDataException($"Game_POE2_HEADLESS_TEST_START: data/tables/ExperienceLevels.json has no level {level}");
        var quests = Poe2QuestTables.Value;
        var towns = Poe2Areas.Act1.Concat(Poe2Areas.LaterActs).Where(a => a.Town && a.Act <= area.Act).ToList();
        var done = new HashSet<string>(["MillerDefeated", "MillerRewardTaken", "TreeOfSoulsQuestReceived"], StringComparer.Ordinal);
        done.UnionWith((flags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        // What the game asks of a character in these areas.
        foreach (var been in towns.Append(area)) done.UnionWith(Poe2LaterQuests.Granted(quests, been));
        if (quests.FlagRows(done).Any() && done.Where(f => quests.FlagRow(f) is null).ToList() is { Count: > 0 } unknown)
        {
            Console.WriteLine($"[headless] TEST START: no such quest flags, left out: {string.Join(", ", unknown)}");
            done.ExceptWith(unknown);
        }
        var character = new Poe2HeadlessCharacter(kind, Experience: Poe2Experience.LevelStarts[level - 1], Items: [.. HeadlessTestItems(kind, level, Poe2ItemTypes.Value, Poe2ModTable.Value, Poe2GemTable.Value)], QuestFlags: done,
            Waypoints: [.. towns.Append(area).Where(a => quests.WaypointBit(a.Hash) is not null).Select(a => a.Id).Distinct()]);
        string what = $"level {level} {kind} in {id} with {done.Count} quest flags, magic gear and uncut gems it did not earn";
        for (int i = 0; i < 3; i++) Console.WriteLine($"[headless] *** TEST START, NOT A CAMPAIGN RUN: {what} ***");
        return new(character, id, save, what);
    }

    /// <summary>Plain things for a level: in each slot the best base it can wear, magic, two flasks, and uncut gems in the bag for the
    /// agent to cut. The same level always gets the same.</summary>
    internal static IEnumerable<SavedItem> HeadlessTestItems(CharacterClass kind, int level, IReadOnlyDictionary<string, Poe2Items.ItemType> types,
        GameServer.Core.World.Poe2ModTable mods, Poe2Gems gems)
    {
        var (random, row) = (new Random(level), Poe2Classes.Of(kind));
        var starting = Poe2Items.StartingWeapon(types, row.Index);
        // Its passives, which it takes only once it plays, give attributes too: about what the bases of its level ask for (ours).
        int highest = Math.Max(row.Strength, Math.Max(row.Dexterity, row.Intelligence));
        int Has(int own) => own == highest ? own + level * 3 / 2 : own;
        bool Wearable(Poe2Items.ItemType t) => t.DropLevel <= level
            && (t.Requirements is not { } r || r.Strength <= Has(row.Strength) && r.Dexterity <= Has(row.Dexterity) && r.Intelligence <= Has(row.Intelligence));
        // A weapon like the one the class starts with; a caster's must have a spell that hits.
        bool Weapon(Poe2Items.ItemType t) => t.ClassName == starting?.ClassName
            && (t.Weapon is not null || Poe2StartingSkills.Granted(t)?.Spell is { MaximumDamage: > 0 });
        static bool Minions(Poe2Items.ItemType t) => Poe2Equipment.IsSceptre(t) && t.Grants is { } g && Poe2SkillKinds.Of(g.Id) is { Kind: Poe2SkillKinds.Kind.PersistentMinion };

        SavedItem Magic(Poe2Items.ItemType type, uint inventory, byte x)
        {
            var item = (type.Flask is null ? Poe2Items.Create(type, 1, random) : Poe2Items.CreateFlask(type)) with { ItemLevel = (byte)Math.Clamp(level, 1, 100), RequiredLevel = type.DropLevel };
            item = Poe2Currency.RollDropRarity(item, type, mods, random, 0, ItemRarity.Magic, ItemRarity.Magic);
            List<SavedMod> Mods(ModSection section) => [.. item.Mods.Where(m => m.Section == section).Select(m => new SavedMod(m.Hash, [.. m.Values]))];
            return new(inventory, x, 0, type.Hash, 1, item.ItemLevel, (byte)item.Rarity, item.RequiredLevel, Mods(ModSection.Explicit), Mods(ModSection.Implicit));
        }

        var bases = Poe2Drops.GearBases(types, level).Where(Wearable).ToList();
        foreach (byte slot in new[] { Poe2Equipment.Weapon1Row, Poe2Equipment.Offhand1Row, Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow, Poe2Equipment.GlovesRow,
                     Poe2Equipment.BootsRow, Poe2Equipment.BeltRow, Poe2Equipment.AmuletRow, Poe2Equipment.Ring1Row, Poe2Equipment.Ring2Row })
        {
            var fitting = bases.Where(t => Poe2Equipment.Fits(t, slot));
            if (slot == Poe2Equipment.Weapon1Row) fitting = fitting.Where(Weapon);
            if (slot == Poe2Equipment.Offhand1Row) fitting = kind == CharacterClass.Witch ? fitting.Where(Minions) : [];
            if (fitting.OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).FirstOrDefault() is { } best) yield return Magic(best, slot + 1u, 0);
        }
        for (byte i = 0; i < 2; i++)
            if (Poe2Drops.Flasks(types, level, charm: false).Where(t => t.Flask?.Type == i + 1).MaxBy(t => t.DropLevel) is { } flask)
                yield return Magic(flask, InstanceFlasksPoe2.FlaskInventoryId, i);
        byte cell = 0;
        var tables = new Poe2DropTables(types, gems);
        foreach (var (gem, count) in new[] { (Poe2Gems.SkillKind, 4), (Poe2Gems.SupportKind, 4), (Poe2Gems.SpiritKind, 1) })
            if (Poe2Drops.UncutFor(tables, gem, level) is { } uncut)
                for (int i = 0; i < count; i++) yield return new(InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow), cell++, 0, uncut.Hash, 1);
    }
}
