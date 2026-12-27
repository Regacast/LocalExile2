using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>A gem's own numbers in its Actor skill record (<see cref="Poe2GemRecordStats"/>), for the client's tooltip and area marker.</summary>
public class GemRecordStatsPoe2Tests
{
    static readonly string[] Names = ["is_area_damage", "active_skill_base_area_of_effect_radius", "active_skill_area_of_effect_radius",
        "base_skill_effect_duration", "skill_effect_duration", "minion_duration", "bone_cone_angle", "spell_cast_duration_ms", "hundred_times_casts_per_second",
        "spell_minimum_physical_damage", "spell_maximum_physical_damage", "spell_minimum_total_damage", "spell_maximum_total_damage",
        "hundred_times_average_damage_per_skill_use", "hundred_times_damage_per_second", "skill_dot_is_area_damage",
        "intermediary_chaos_skill_dot_damage_to_deal_per_minute", "skill_behaviour_variation", "skill_art_variation", "second_set_stat"];

    // Descending, so the sorting shows; far above the hand's and the costs' keys.
    static readonly Poe2GemRecordStats Record = new(Names.Select((n, i) => (n, Key: 60000u - (uint)i)).ToDictionary(x => x.n, x => x.Key),
        new Dictionary<string, int[]> { ["UnearthPlayer"] = [7, 0, 3] });

    static Poe2Gems.Gem Unearth(uint[]? rows = null) => new("Metadata/Items/Gem/SkillGemUnearth", 3951, "Unearth", 2721096530, 389, 390, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
        new Poe2Gems.Effect(332, "UnearthPlayer", 928848927, "unearth", "Unearth", Minion: true, CastMs: 950, Types: ["Spell", "Physical", "Area", "Minion"],
            Sets: [new Poe2Gems.StatSet("UnearthPlayer", ["is_area_damage"], new Dictionary<string, int>
                { ["active_skill_base_area_of_effect_radius"] = 60, ["bone_cone_angle"] = 40, ["base_skill_effect_duration"] = 15000, ["not_in_the_file"] = 1 }),
                new Poe2Gems.StatSet("Second", [], new Dictionary<string, int> { ["second_set_stat"] = 4 })]),
        [new Poe2Gems.Level(1, 11952, rows ?? [15118], new Poe2Gems.Combat(0, 0, [], Mana: 7,
            Sets: [new Poe2Gems.LevelSet(0, new Dictionary<string, int> { ["active_skill_base_area_of_effect_radius"] = 5 },
                new Dictionary<string, (int, int)> { ["physical"] = (4, 6) }, new Dictionary<string, int> { ["chaos"] = 600 })]))])
        { RecordStats = Record };

    static int Value(GrantedSkillPoe2 skill, string name) => skill.RecordStats!.Single(s => s.Key == Record.Keys[name]).Value;

    [Fact]
    public void The_record_carries_what_the_tooltip_shows()
    {
        var skill = InstanceGemsPoe2.Skill(Unearth(), 1, 0)!;
        Assert.Equal(65, Value(skill, "active_skill_base_area_of_effect_radius"));   // the constant plus the level's
        Assert.Equal(65, Value(skill, "active_skill_area_of_effect_radius"));
        Assert.Equal(15000, Value(skill, "minion_duration"));
        Assert.Equal((4, 6), (Value(skill, "spell_minimum_physical_damage"), Value(skill, "spell_maximum_physical_damage")));
        Assert.Equal((4, 6), (Value(skill, "spell_minimum_total_damage"), Value(skill, "spell_maximum_total_damage")));
        Assert.Equal(500, Value(skill, "hundred_times_average_damage_per_skill_use"));
        Assert.Equal(950, Value(skill, "spell_cast_duration_ms"));
        Assert.Equal(105, Value(skill, "hundred_times_casts_per_second"));
        Assert.Equal(600, Value(skill, "intermediary_chaos_skill_dot_damage_to_deal_per_minute"));
        Assert.Equal(1, Value(skill, "is_area_damage"));
        Assert.Equal(7, Value(skill, "skill_behaviour_variation"));
        Assert.DoesNotContain(skill.RecordStats!, s => s.Key == Record.Keys["skill_art_variation"]);   // 0 is not sent
        Assert.Equal(skill.RecordStats!.Count, skill.RecordStats.Select(s => s.Key).Distinct().Count());
        Assert.DoesNotContain(skill.Stats!, s => s.Key == Record.Keys["is_area_damage"]);               // the owner's Stats component stays as it is
    }

    [Fact]
    public void Each_further_stat_set_has_its_own_list()
    {
        var skill = InstanceGemsPoe2.Skill(Unearth([15118, 15119, 15120]), 1, 0)!;
        Assert.Equal(2, skill.AdditionalStats!.Count);
        Assert.Contains((Record.Keys["second_set_stat"], 4), skill.AdditionalStats[0]);
        Assert.DoesNotContain(skill.RecordStats!, s => s.Key == Record.Keys["second_set_stat"]);
        Assert.DoesNotContain(skill.AdditionalStats[1], s => s.Key == Record.Keys["second_set_stat"]);
    }

    [Fact]
    public void The_list_goes_out_in_key_order()
    {
        var skill = new GrantedSkillPoe2(0x112, 1, 2, [(9, 1), (3, 2)], SkillStats: [(5, 3)]);
        var sorted = new GrantedSkillPoe2(0x112, 1, 2, [(3, 2), (5, 3), (9, 1)]);
        var a = new BlobWriter(); ActorSkillsPoe2.WriteRecord(a, skill);
        var b = new BlobWriter(); ActorSkillsPoe2.WriteRecord(b, sorted);
        Assert.Equal(b.ToArray(), a.ToArray());
    }

    [Fact]
    public void Without_the_data_the_record_is_as_before() =>
        Assert.Null(InstanceGemsPoe2.Skill(Unearth() with { RecordStats = null }, 1, 0)!.SkillStats);

    [Fact]
    public void Another_builds_file_is_not_used()
    {
        using var doc = JsonDocument.Parse("""{"build":"1.0.1","keys":{"a":5},"variations":{"X":[1,2,3]}}""");
        Assert.Null(Poe2GemRecordStats.Parse(doc.RootElement, "1.0"));
        var read = Poe2GemRecordStats.Parse(doc.RootElement, "1.0.1")!;
        Assert.Equal(5u, read.Keys["a"]);
        Assert.Equal([1, 2, 3], read.Variations["X"]);
    }
}
