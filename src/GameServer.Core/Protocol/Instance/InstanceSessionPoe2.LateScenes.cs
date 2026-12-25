using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The scenes of Act 5 and the interludes (<see cref="Poe2LateScenes"/>), only with Game_POE2_LATER_ACTS=1.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The area's scenes at their places, as the Gateway found them in the level.</summary>
    public IReadOnlyList<Poe2LateScenes.Placed> Scenes { get; init; } = [];

    // What the scene still has to set, once its turn has come. Empty while an NPC who is there says it himself.
    string[] SceneDue(Poe2LateScenes.Scene s)
    {
        string[] missing = s.Requires.All(_questFlags.Contains) ? [.. s.Sets.Where(f => !_questFlags.Contains(f))] : [];
        return missing.Length > 0 && s.Npc is not null && _objects.Any(o => o.IsNpc && AgentShown(o) && o.Talks.Values.Any(t => t.Available(_questFlags)
            && t.StartFlags.Concat(t.FinishFlags).Concat(t.DelayedFlags.Select(f => f.Flag)).Any(missing.Contains))) ? [] : missing;
    }

    private IEnumerable<byte[]> SceneTick(double now)
    {
        if (!LaterActsQuests || Scenes.Count == 0 || _playerLife <= 0) yield break;
        var (x, y) = Walk.Cell(now);
        foreach (var (scene, at) in Scenes)
            if ((at is not { } place || Math.Max(Math.Abs(place.X - x), Math.Abs(place.Y - y)) <= scene.Radius) && SceneDue(scene) is { Length: > 0 } sets)
                foreach (var m in SetQuestFlags(sets)) yield return m;
    }
}
