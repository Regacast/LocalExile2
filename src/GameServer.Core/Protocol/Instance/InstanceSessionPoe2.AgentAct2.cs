using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What an agent needs in Act 2: the Water Goddess, whom no ground comes near, and her Essence of Water, which only falls while
// the player is by her ("spot"); and the way out of Acts 1 and 2, an option that goes to the next act and may set no flag
// (Asala's to the jungle).
public sealed partial class InstanceSessionPoe2
{
    // The options that open another area's waypoint and go there (EnableWaypoint, AreaTransitionTo), until that waypoint is open.
    IEnumerable<int> AgentTravelOptions(int i) =>
        _objects[i].Talks.Values.Where(t => t.Category == "Quests" && t.Available(_questFlags) && Poe2QuestTriggers.AreaTransition(t.Script) is not null
            && Poe2QuestTriggers.EnabledWaypoints(t.Script).Any(a => _quests.WaypointBit(a) is not null && !_waypoints.Contains(a))).Select(t => t.Index).Order();

    // Where the Essence will fall, for one who burned her and went away. No object stands for it, so no click names its id.
    private void AgentSpots(double now, Action<uint, string, string, string, int, int, bool> add)
    {
        if (LaterActsQuests && !_essenceFell && _questFlags.Contains(Poe2LaterQuests.GoddessBurned) && !HadQuestItem(Poe2LaterQuests.Essence)
            && Array.Find(_objects, o => Poe2LaterQuests.Goddesses.Contains(o.TypePath, StringComparer.OrdinalIgnoreCase)) is { } goddess
            && AgentStand(now, Poe2LaterQuests.GoddessBurn, goddess.GridX, goddess.GridY) is var at)
            add(uint.MaxValue, "spot", "Essence of Water", Poe2LaterQuests.Essence, at.X, at.Y, true);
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
