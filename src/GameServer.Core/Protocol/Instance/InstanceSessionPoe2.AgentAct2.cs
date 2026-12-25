using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What an agent needs in Act 2: the places where a quest item turns up when the player comes near ("spot"), and where to
// stand for the Water Goddess, who is far from any ground.
public sealed partial class InstanceSessionPoe2
{
    // Listed under the item it gives, until the character has it. No object stands for it, so no click names its id.
    private void AgentSpots(Action<uint, string, string, string, int, int, bool> add)
    {
        for (int i = 0; i < QuestTriggers.Count; i++)
            if (QuestTriggers[i] is { Drop: { } drop } spot && !_firedTriggers.Contains(i) && !HadQuestItem(drop))
                add(uint.MaxValue - (uint)i, "spot", _itemTypes.GetValueOrDefault(drop)?.Name ?? drop[(drop.LastIndexOf('/') + 1)..], drop, spot.X, spot.Y,
                    spot.Requires.All(_questFlags.Contains) && !spot.Excludes.Any(_questFlags.Contains));
    }

    // The object's own cell, or for one that is clicked from afar (Poe2LaterQuests.Reach) the ground nearest to it, on the
    // player's floor if there is any.
    private (int X, int Y) AgentStand(double now, string type, int x, int y)
    {
        if (Poe2LaterQuests.Reach(type) is not { } reach || _walkable is not { } walkable || walkable(x, y)) return (x, y);
        var floors = _agentFloors ??= new(walkable);
        var at = Walk.Cell(now);
        int here = floors.At(at.X, at.Y);
        var ground = (from dx in Enumerable.Range(-reach, 2 * reach + 1)
                      from dy in Enumerable.Range(-reach, 2 * reach + 1)
                      let far = dx * dx + dy * dy
                      where far <= reach * reach && walkable(x + dx, y + dy)
                      orderby floors.At(x + dx, y + dy) != here, far
                      select (x + dx, y + dy)).ToList();
        return ground.Count > 0 ? ground[0] : (x, y);
    }
}
