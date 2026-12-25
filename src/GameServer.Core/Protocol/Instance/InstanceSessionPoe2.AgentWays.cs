using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>A quest item left on the ground, for the next visit of the same instance.</summary>
public sealed record GroundQuestItem(string TypeId, int X, int Y);

// What an agent needs to get about inside one area: the stairs and the lift between floors that no walkable ground joins
// (Ogham Manor), and the quest items that lie there.
public sealed partial class InstanceSessionPoe2
{
    private AgentFloors? _agentFloors;

    // The stairs and lifts ("way") and the quest items on the ground ("item"), as landmarks.
    private void AgentPlaces(Action<uint, string, string, string, int, int, bool> add)
    {
        for (int i = 0; i < _exits.Count; i++)
            if (_exits[i] is { InAreaTarget: not null } way)
            {
                var (x, y) = WayCell(way);
                add(ExitId(i), "way", way.Lift is null ? "Stairs" : "Lift", "way", x, y, true);
            }
        foreach (var (id, ground) in _groundItems)
            if (_itemTypesByHash.GetValueOrDefault(ground.Item.TypeHash) is { } type && _quests.QuestItemOf(type.Id) is not null)
                add(id, "item", type.Name, type.Id, ground.GridX, ground.GridY, true);
    }

    // A stair is walked onto, a lift is clicked.
    private (int X, int Y) WayCell(AreaTransitionObjectPoe2 way) => way.Lift is null ? ExitTrigger(way) : (way.GridX, way.GridY);

    /// <summary>The stair or lift to take first to get from here to a place on another floor. Null when the place is on this
    /// floor, when no way leads there, and in an area without such ways.</summary>
    private uint? AgentVia(double now, int x, int y)
    {
        if (_walkable is not { } walkable || !_exits.Any(e => e.InAreaTarget is not null)) return null;
        var floors = _agentFloors ??= new(walkable);
        var at = Walk.Cell(now);
        int here = floors.At(at.X, at.Y), there = floors.At(x, y);
        if (here == there || here == 0 || there == 0) return null;
        return FirstWay(floors, here, there, disabled: false) ?? FirstWay(floors, here, there, disabled: true);
    }

    private uint? FirstWay(AgentFloors floors, int here, int there, bool disabled)
    {
        var seen = new HashSet<int> { here };
        var queue = new Queue<(int Floor, uint? First)>([(here, null)]);
        while (queue.TryDequeue(out var step))
        {
            if (step.Floor == there) return step.First;
            for (int i = 0; i < _exits.Count; i++)
                if (_exits[i] is { InAreaTarget: { } target } way && (disabled || way.Lift is not { Disabled: true }) && WayCell(way) is var foot && floors.At(foot.X, foot.Y) == step.Floor)
                {
                    var landing = LandingCell(target);
                    int to = floors.At(landing.X, landing.Y);
                    if (to != 0 && seen.Add(to)) queue.Enqueue((to, step.First ?? ExitId(i)));
                }
        }
        return null;
    }

    /// <summary>The quest items on the ground. A boss is not placed again in an instance it was killed in, and a quest's chest
    /// stays open: what the character leaves behind there would otherwise be gone for good.</summary>
    public IReadOnlyList<GroundQuestItem> QuestItemsLeft
    {
        get
        {
            lock (_lock)
                return [.. _groundItems.Values.Select(g => (Ground: g, Type: _itemTypesByHash.GetValueOrDefault(g.Item.TypeHash)))
                    .Where(g => g.Type is not null && _quests.QuestItemOf(g.Type.Id) is not null)
                    .Select(g => new GroundQuestItem(g.Type!.Id, g.Ground.GridX, g.Ground.GridY))];
        }
    }

    /// <summary>The quest items of an earlier visit, on the ground again before the player enters. In a new instance, which has none,
    /// a boss and a chest can give theirs again, but an obelisk of the Red Vale stays used: its rune, not yet picked up, lies by it.</summary>
    public IReadOnlyList<GroundQuestItem> LeftQuestItems
    {
        init
        {
            foreach (var item in value)
                if (!HadQuestItem(item.TypeId) && _itemTypes.TryGetValue(item.TypeId, out var type))
                    _groundItems[_nextItemId++] = new WorldItemObjectPoe2(item.X, item.Y, Poe2Items.Create(type, 1));
            var used = _objects.Where(o => string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase) && o.TransitionState == 2);
            foreach (var (obelisk, rune) in used.Zip(Poe2QuestObjects.Runes))
                if (!HadQuestItem(rune) && _itemTypes.TryGetValue(rune, out var type))
                    _groundItems[_nextItemId++] = new WorldItemObjectPoe2(obelisk.GridX, obelisk.GridY, Poe2Items.Create(type, 1));
        }
    }

    // The parts of the area's ground that are joined on foot, numbered from 1 as they are asked for.
    private sealed class AgentFloors(Func<int, int, bool> walkable)
    {
        const int Bits = 6, Size = 1 << Bits, Reach = MaxExitTriggerShift;
        readonly Dictionary<(int X, int Y), byte[]> _blocks = [];
        byte _floors;

        /// <summary>The floor of a cell, or of the walkable cell nearest to one in a wall; 0 far from any.</summary>
        public int At(int x, int y)
        {
            for (int r = 0; r <= Reach; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx += Math.Abs(dy) == r || r == 0 ? 1 : 2 * r)
                        if (walkable(x + dx, y + dy)) return Of(x + dx, y + dy);
            return 0;
        }

        ref byte Cell(int x, int y)
        {
            var key = (x >> Bits, y >> Bits);
            if (!_blocks.TryGetValue(key, out var block)) _blocks[key] = block = new byte[Size * Size];
            return ref block[((y & (Size - 1)) << Bits) | (x & (Size - 1))];
        }

        int Of(int x, int y)
        {
            int known = Cell(x, y);
            if (known != 0 || _floors == byte.MaxValue) return known;
            byte floor = ++_floors;
            var open = new Stack<(int X, int Y)>([(x, y)]);
            Cell(x, y) = floor;
            while (open.TryPop(out var at))
                foreach (var (nx, ny) in ((int, int)[])[(at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1)])
                    if (walkable(nx, ny) && Cell(nx, ny) == 0)
                    {
                        Cell(nx, ny) = floor;
                        open.Push((nx, ny));
                    }
            return floor;
        }
    }
}
