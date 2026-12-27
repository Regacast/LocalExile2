using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The numbers a player's skill gem carries in its Actor skill record. The client takes a skill's stats from the record
/// only (<see cref="Poe2SkillRecordStats"/>): it derives neither the stat set's values nor the values the skill panel
/// shows ("table_only" lines of skill_stat_descriptions: spell_minimum_total_damage, active_skill_area_of_effect_radius,
/// skill_effect_duration ...), so a record with the mana cost and the cast time alone had an empty tooltip and an area
/// of no size. The numbers are the gem's with its supports; the passives' increases are not in them.
/// </summary>
/// <param name="Keys">Stats Id → the client's key (data/poe2/gem-stat-keys.json, scripts/re/poe2/gem_stat_keys.py).</param>
/// <param name="Variations">GrantedEffects Id → its SkillID, art variation and hit effect.</param>
public sealed record Poe2GemRecordStats(IReadOnlyDictionary<string, uint> Keys, IReadOnlyDictionary<string, int[]> Variations)
{
    /// <summary>Whether gem skills carry them (env <c>Game_POE2_GEM_SKILL_STATS</c>, on unless "0"). They need the data
    /// file: without it a record is as before.</summary>
    public static bool Enabled { get; } = Environment.GetEnvironmentVariable("Game_POE2_GEM_SKILL_STATS") != "0";

    /// <summary>The file's contents, or null without it, when off, or when it is another client build's (its keys would
    /// name other stats).</summary>
    public static Poe2GemRecordStats? Load(string path)
    {
        if (!Enabled || !File.Exists(path)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        return Parse(doc.RootElement, Protocol.Poe2Build.Profile);
    }

    internal static Poe2GemRecordStats? Parse(JsonElement root, string profile) =>
        root.GetProperty("build").GetString() is var build && (build == "1.0.0" ? "1.0" : build) != profile ? null
            : new(root.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetUInt32(), StringComparer.Ordinal),
                root.GetProperty("variations").EnumerateObject().ToDictionary(p => p.Name,
                    p => p.Value.EnumerateArray().Select(v => v.GetInt32()).ToArray(), StringComparer.Ordinal));

    /// <summary>The record's lists for a gem at a level with its supports: the main stat set's, then one for each of
    /// <paramref name="additional"/> more stat sets. Each is in key order, each key once.</summary>
    public (IReadOnlyList<(uint Key, int Value)> Main, IReadOnlyList<IReadOnlyList<(uint Key, int Value)>> More) Of(
        Poe2Gems.Gem gem, int level, SkillModifiers m, double castSeconds, bool cooldown, int additional)
    {
        var main = Own(gem, level, 0);
        foreach (var (name, value) in Values(gem, level, 0, m, castSeconds, cooldown)) main[name] = value;
        if (Variations.TryGetValue(gem.Effect.Id, out var v))
            foreach (var (name, value) in new[] { "skill_behaviour_variation", "skill_art_variation", "damage_hit_effect_index" }.Zip(v))
                if (value != 0) main.TryAdd(name, value);
        return (Keyed(main), [.. Enumerable.Range(1, additional).Select(i =>
        {
            var own = Own(gem, level, i);
            foreach (var (name, value) in Values(gem, level, i, m, castSeconds, cooldown)) own[name] = value;
            return Keyed(own);
        })]);
    }

    // A stat set's own stats at the level: its flags (1), its constants plus the level's.
    static Dictionary<string, int> Own(Poe2Gems.Gem gem, int level, int set)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        if (gem.Effect.Sets is { } sets && set < sets.Count)
        {
            foreach (string flag in sets[set].Flags) d[flag] = 1;
            foreach (var (name, value) in sets[set].Stats) d[name] = value;
        }
        if (LevelSet(gem, level, set) is { } own)
            foreach (var (name, value) in own.Stats) d[name] = d.GetValueOrDefault(name) + value;
        return d;
    }

    static Poe2Gems.LevelSet? LevelSet(Poe2Gems.Gem gem, int level, int set) => gem.At(level)?.Combat?.Sets?.FirstOrDefault(s => s.Set == set);

    // What the panel shows and the client does not work out.
    static IEnumerable<(string Name, int Value)> Values(Poe2Gems.Gem gem, int level, int set, SkillModifiers m, double castSeconds, bool cooldown)
    {
        var own = Own(gem, level, set);
        double area = Math.Max(0, 1 + own.GetValueOrDefault("active_skill_area_of_effect_radius_+%_final") / 100.0) * m.RadiusMultiplier;
        foreach (string which in new[] { "", "secondary_" })
            if (own.GetValueOrDefault($"active_skill_base_{which}area_of_effect_radius") is > 0 and var radius)
                yield return ($"active_skill_{which}area_of_effect_radius", Round(radius * area));
        if (m.RadiusMultiplier != 1)
        {
            yield return ("total_skill_area_of_effect_+%_including_final", Round((m.RadiusMultiplier * m.RadiusMultiplier - 1) * 100));
            yield return ("total_skill_area_of_effect_radius_+%_including_final", Round((area - 1) * 100));
        }
        if (own.GetValueOrDefault("base_skill_effect_duration") is > 0 and var ms)
            yield return (gem.Effect.Minion ? "minion_duration" : "skill_effect_duration", Round(ms * m.DurationMultiplier));

        bool spell = gem.Effect.Is("Spell") && !gem.Effect.Is("Attack");
        if (spell && castSeconds > 0)
        {
            yield return ("spell_cast_duration_ms", Round(castSeconds * 1000));
            yield return ("hundred_times_casts_per_second", Round(100 / castSeconds));
        }
        if (LevelSet(gem, level, set) is not { } l) yield break;
        // An attack's damage is the weapon's, in the hand's stats already.
        if (l.Damage.Count > 0 && !gem.Effect.Is("Attack"))
        {
            string kind = spell ? "spell" : "secondary";
            var low = m.Apply(DamagePoe2.From(t => l.Damage.GetValueOrDefault(Name(t)).Min));
            var high = m.Apply(DamagePoe2.From(t => l.Damage.GetValueOrDefault(Name(t)).Max));
            int min = 0, max = 0;
            foreach (var t in DamagePoe2.Types)
            {
                int a = Round(low[t]), b = Math.Max(a, Round(high[t]));
                if (b == 0) continue;
                (min, max) = (min + a, max + b);
                yield return ($"{kind}_minimum_{Name(t)}_damage", a);
                yield return ($"{kind}_maximum_{Name(t)}_damage", b);
            }
            if (max > 0)
            {
                yield return ($"{kind}_minimum_total_damage", min);
                yield return ($"{kind}_maximum_total_damage", max);
                yield return ("hundred_times_average_damage_per_skill_use", (min + max) * 50);
                // With a cooldown the casts a second are not the cast time's.
                if (spell && castSeconds > 0 && !cooldown) yield return ("hundred_times_damage_per_second", Round((min + max) * 50 / castSeconds));
            }
        }
        if (l.Dot.Count == 0) yield break;
        var dot = m.Apply(DamagePoe2.From(t => l.Dot.GetValueOrDefault(Name(t))), overTime: true);
        string where = own.ContainsKey("skill_dot_is_area_damage") ? "area_" : "";
        foreach (var t in DamagePoe2.Types)
            if (Round(dot[t]) is > 0 and var perMinute) yield return ($"intermediary_{Name(t)}_skill_dot_{where}damage_to_deal_per_minute", perMinute);
    }

    IReadOnlyList<(uint Key, int Value)> Keyed(Dictionary<string, int> stats) =>
        [.. stats.Where(s => s.Value != 0 && Keys.ContainsKey(s.Key)).Select(s => (Keys[s.Key], s.Value)).OrderBy(s => s.Item1)];

    static string Name(DamageType t) => t.ToString().ToLowerInvariant();

    static int Round(double v) => (int)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
}
