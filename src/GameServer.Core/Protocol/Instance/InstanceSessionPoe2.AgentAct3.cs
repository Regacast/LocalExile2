using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Act 3's places in the agent's feed: those that work by coming near (Poe2Act3Quests), under the type of the level's object.
public sealed partial class InstanceSessionPoe2
{
    // As the memorial gate: "gate", ready with what it asks for, and no more once it is done or what it gives has been had.
    IEnumerable<AgentLandmark> AgentAct3Places(Func<double, double, double> from) =>
        QuestTriggers.Select((t, i) => (Trigger: t, Index: i)).Where(p => p.Trigger.Type is not null).Select(p => new AgentLandmark(uint.MaxValue - (uint)p.Index, "gate",
            p.Trigger.Type![(p.Trigger.Type!.LastIndexOf('/') + 1)..], p.Trigger.Type!, p.Trigger.X, p.Trigger.Y, from(p.Trigger.X, p.Trigger.Y), AgentTriggerReady(p.Index)));

    bool AgentTriggerReady(int i) =>
        QuestTriggers[i] is var t && !_firedTriggers.Contains(i) && t.Requires.All(_questFlags.Contains) && !t.Excludes.Any(_questFlags.Contains)
        && (t.Drop is null || !HadQuestItem(t.Drop));
}
