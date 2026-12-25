using System.Text.RegularExpressions;

namespace GameServer.Core.World;

/// <summary>
/// The story of Act 5 and of the interludes after it (<see cref="Poe2Act5Quests"/>, <see cref="Poe2InterludeQuests"/>), only with
/// Game_POE2_LATER_ACTS=1. The game sets most of these quests' flags from things this server does not serve: a summoned
/// companion, a lever, a cocoon, a ceremony one walks in on. A <see cref="Scene"/> stands for one of them: with its flags held, the
/// player who comes near its place sets the next ones. What each stage waits for is from the data (quests.json, build
/// 27643583); that walking up to the place is enough is ours, and so is every place named below that is not an NPC's.
/// </summary>
public static class Poe2LateScenes
{
    /// <param name="At">Where it is, the first that the level has: "exit:G5_5", "entrance:G6_5" (where one arrives from there),
    /// "boss", "npc:/Name" (a type's end) or "object:regex". The <paramref name="Npc"/>'s own place comes before them. A level
    /// with none of them plays the scene wherever the player is.</param>
    /// <param name="Npc">The end of the NPC type whose talk sets the flags. While he is there and offers it, only his talk does.</param>
    public sealed record Scene(string Area, string[] At, string[] Requires, string[] Sets, int Radius = 40, string? Npc = null);

    /// <summary>A scene with its cell, or null for one that has no place.</summary>
    public sealed record Placed(Scene Scene, (int X, int Y)? At);

    public static IEnumerable<Scene> In(string area) => Poe2Act5Quests.Scenes.Concat(Poe2InterludeQuests.Scenes).Where(s => s.Area == area);

    static Poe2LaterQuests.BossFlags? Boss(string? variety) =>
        variety is null ? null : Poe2Act5Quests.Bosses.GetValueOrDefault(variety) ?? Poe2InterludeQuests.Bosses.GetValueOrDefault(variety);

    /// <summary>The flags the start of a boss's fight sets, and those its death sets: its fight's too, for one killed before it began.</summary>
    public static IReadOnlyList<string> SeenFlags(string? variety) => Boss(variety)?.Seen ?? [];
    public static IReadOnlyList<string> KillFlags(string? variety) => Boss(variety) is { } boss ? [.. boss.Seen, .. boss.Kill] : [];

    /// <summary>The quest item a boss drops, or null.</summary>
    public static string? BossQuestItem(string variety) =>
        Poe2Act5Quests.BossQuestItems.GetValueOrDefault(variety) ?? Poe2InterludeQuests.BossQuestItems.GetValueOrDefault(variety);

    /// <summary>The flags with those they bring with them, and the rescued dreamers' count.</summary>
    public static IReadOnlyList<string> WithImplied(IEnumerable<string> flags, IReadOnlySet<string> held)
    {
        var all = new List<string>();
        void Take(string flag)
        {
            if (all.Contains(flag)) return;
            all.Add(flag);
            foreach (string more in Poe2Act5Quests.Implied.GetValueOrDefault(flag) ?? Poe2InterludeQuests.Implied.GetValueOrDefault(flag) ?? []) Take(more);
        }
        foreach (string flag in flags) Take(flag);
        if (all.Any(Poe2InterludeQuests.Rescued.Contains))
            foreach (string count in Poe2InterludeQuests.RescuedCount(Poe2InterludeQuests.Rescued.Count(f => held.Contains(f) || all.Contains(f)))) Take(count);
        return all;
    }

    /// <summary>The area's scenes at their places. <paramref name="known"/> names the cells of "exit:", "entrance:" and "boss".</summary>
    public static IReadOnlyList<Placed> Place(string area, IReadOnlyList<Poe2Areas.PlacedObject> objects, IReadOnlyDictionary<string, (int X, int Y)> known)
    {
        (int, int)? Cell(string place)
        {
            if (known.TryGetValue(place, out var at)) return at;
            string what = place[(place.IndexOf(':') + 1)..];
            var found = place.StartsWith("npc:", StringComparison.Ordinal) ? objects.FirstOrDefault(o => o.Type.EndsWith(what, StringComparison.OrdinalIgnoreCase))
                : place.StartsWith("object:", StringComparison.Ordinal) ? objects.FirstOrDefault(o => Regex.IsMatch(o.Type, what, RegexOptions.IgnoreCase)) : null;
            return found is null ? null : (found.X, found.Y);
        }
        return [.. In(area).Select(s => new Placed(s, (s.Npc is null ? s.At : ["npc:" + s.Npc, .. s.At]).Select(Cell).FirstOrDefault(c => c is not null)))];
    }
}
