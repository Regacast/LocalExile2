namespace GameServer.Core.Protocol.Instance;

/// <summary>The feed's places of Act 5 and the interludes.</summary>
public sealed partial class InstanceSessionPoe2
{
    const uint SceneId = 0x7e00_0000;

    /// <summary>A scene whose turn has come: an "npc" named as the one it stands in for, else a "gate" (a place to walk to) named after what it
    /// sets.</summary>
    IEnumerable<(uint Id, string Kind, string Name, string Type, int X, int Y)> AgentScenes()
    {
        for (int i = 0; LaterActsQuests && i < Scenes.Count; i++)
            if (Scenes[i] is { At: { } at, Scene: { } s } && SceneDue(s) is { Length: > 0 } sets)
                yield return (SceneId + (uint)i, s.Npc is null ? "gate" : "npc", s.Npc?.Split('/')[^1] ?? sets[^1], "Scenes" + (s.Npc ?? "/" + s.Sets[^1]), at.X, at.Y);
    }

    /// <summary>The ways within the area that put the character elsewhere in it.</summary>
    IEnumerable<(uint Id, string Kind, string Name, string Type, int X, int Y)> AgentStairs()
    {
        _exitTriggers ??= [.. _exits.Select(ExitTrigger)];
        for (int i = 0; i < _exits.Count; i++)
            if (_exits[i] is { InAreaTarget: not null, Lift: null })
                yield return (ExitId(i), "stairs", "Stairs", "Stairs", _exitTriggers[i].X, _exitTriggers[i].Y);
    }
}
