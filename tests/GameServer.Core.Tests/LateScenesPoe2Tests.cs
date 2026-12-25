using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The tables of Act 5 and the interludes (Poe2LateScenes): that nothing in them waits for a flag nobody sets.</summary>
public class LateScenesPoe2Tests
{
    static readonly string[] Areas = [.. Poe2Act5Quests.Scenes.Concat(Poe2InterludeQuests.Scenes).Select(s => s.Area).Distinct()];

    [Fact]
    public void Every_flag_a_scene_waits_for_is_set_by_a_boss_an_item_or_another_scene()
    {
        var set = Poe2LateScenes.WithImplied([.. Areas.SelectMany(Poe2LateScenes.In).SelectMany(s => s.Sets),
            .. Poe2Act5Quests.Bosses.Values.Concat(Poe2InterludeQuests.Bosses.Values).SelectMany(b => b.Kill)], new HashSet<string>()).ToHashSet();
        string[] elsewhere = ["ReadEstatesBedroomBook"];        // the book in the Fallen Estates, an NPC's option
        Assert.Empty(Areas.SelectMany(Poe2LateScenes.In).SelectMany(s => s.Requires).Where(f => !set.Contains(f)).Except(elsewhere));
        // What the areas on the main way ask for besides the bosses' own flags.
        Assert.Superset(new HashSet<string> { "InnocenceEstatesDialogueSeen", "ElwynianDoorSequenceSeen", "Act5SeaGateOpened", "Act6OrianasDreamGrowthDestroyed", "DoryaniGoToZigguratEndgameSeen" }, set);
    }

    [Fact]
    public void The_dreamers_are_counted_in_any_order()
    {
        var held = new HashSet<string>();
        string[] Free(string who)
        {
            string[] counts = [.. Poe2LateScenes.WithImplied([who], held).Where(f => f.StartsWith("A6NightmareNPCsRescued") && !held.Contains(f))];
            held.UnionWith([who, .. counts]);
            return counts;
        }
        Assert.Equal(["A6NightmareNPCsRescued1"], Free("TavakaiNightmareRescued"));
        Assert.Empty(Free("TavakaiNightmareRescued"));
        Assert.Equal(["A6NightmareNPCsRescued2"], Free("AsalasNightmareRescued"));
        Assert.Equal(["A6NightmareNPCsRescued3", "A6NightmareNPCsRescued"], Free("DoryaniRedRealmRescued"));
    }

    [Fact]
    public void A_scene_stands_at_its_npc_else_at_the_first_of_its_places_the_level_has()
    {
        var known = new Dictionary<string, (int X, int Y)> { ["exit:G5_11"] = (10, 20) };
        Poe2Areas.PlacedObject cedrus = new("Metadata/NPC/Four_Act5/CedrusEstates", null, null, 30, 40, 0);
        (int, int)? At(string flag, params Poe2Areas.PlacedObject[] objects) => Poe2LateScenes.Place("G5_10", objects, known).First(p => p.Scene.Sets[^1] == flag).At;
        Assert.Equal((10, 20), At("CedrusEstatesTalkSeen"));
        Assert.Equal((30, 40), At("CedrusEstatesTalkSeen", cedrus));
        Assert.Equal((10, 20), At("ElwynianDoorSequenceSeen", cedrus));     // the door is where the exit is
        Assert.Null(At("DenOfPleasureEntranceSeen"));
        Assert.Empty(Poe2LateScenes.Place("G4_town", [], known));
    }

    [Fact]
    public void Other_monsters_set_nothing()
    {
        Assert.Empty(Poe2LateScenes.KillFlags("Metadata/Monsters/Other"));
        Assert.Empty(Poe2LateScenes.SeenFlags(null));
        Assert.Null(Poe2LateScenes.BossQuestItem("Metadata/Monsters/Other"));
        Assert.EndsWith("/OrianaSkillBook", Poe2LateScenes.BossQuestItem("Metadata/Monsters/TwilightCountessOrder/CountessDreamBoss"));
    }
}
