using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>A place of the area a quest or a route needs, wherever it is, as the exits are listed: <paramref name="Kind"/>
/// "boss" (alive), "npc", "use" (an object to click), "chest" (a quest's), "gate", "way" (stairs or a lift within the area), "item" (a quest's, on the ground),
/// "spot" (a quest's item falls there while the player is near), "waypoint" or "portal".</summary>
/// <param name="Ready">Whether there is something to do there now, with the character's quest flags.</param>
/// <param name="Shop">What an NPC sells now, a name of <see cref="Poe2Shops.Vendor"/>; null for one that sells nothing.</param>
public sealed record AgentLandmark(uint Id, string Kind, string Name, string Type, int X, int Y, double Distance, bool Ready, string? Shop = null)
{
    /// <summary>The "way" to take first when the place is on another floor.</summary>
    public uint? Via { get; init; }
}
/// <summary>A line of the open vendor window and its price. <paramref name="Gear"/> is null for what is not worn, and for a
/// gamble ("Random Wand"), which is only known once it is bought.</summary>
public sealed record AgentOffer(uint Id, string Name, int Gold, AgentGear? Gear);
/// <summary>A quest item of the bag that a right-click uses (a book of passive points).</summary>
public sealed record AgentQuestItem(uint Id, string Name);
/// <summary>The open dialogue: whether an option's talk plays, the options that move a quest on, and an open reward
/// window's items; <paramref name="Buy"/> is the option that opens the vendor window, <paramref name="Buying"/> whether it is open.</summary>
public sealed record AgentTalk(uint Npc, bool Playing, IReadOnlyList<int> Options, IReadOnlyList<uint> Rewards, int? Buy, bool Buying);

public sealed partial class InstanceSessionPoe2
{
    /// <summary>The dialogue as its window shows it, or null without one.</summary>
    public AgentTalk? AgentDialogue
    {
        get
        {
            lock (_lock)
                return _talkingTo != 0 && ServerObjectIndex(_talkingTo) is int i
                    ? new(_talkingTo, _inNpcTalk, AgentTalkOptions(i), [.. _rewardChoices.Keys.Order()],
                        AgentBuyOption(_objects[i]), _shopOpen) : null;
        }
    }

    // The options a player follows a quest with: those that set a flag it has not, and rewards not taken yet;
    // last, what takes it to an area it has not been to.
    IReadOnlyList<int> AgentTalkOptions(int i) =>
        [.. _objects[i].Talks.Values.Where(t => t.Available(_questFlags) && (t.Category == "QuestReward" ? _quests.Offer(t.Offer) is not null
                : (t.Category == "Quests" || t.ScriptFlags.Count + t.DelayedFlags.Count > 0)
                    && t.StartFlags.Concat(t.FinishFlags).Concat(t.DelayedFlags.Select(f => f.Flag)).Any(f => !_questFlags.Contains(f))))
            .Select(t => t.Index).Order().Union(AgentTravelOptions(i))];

    int? AgentBuyOption(ServerObjectPoe2 o) =>
        o.Talks.Values.Where(t => t.Category == "BuyItems" && t.Available(_questFlags)).Select(t => (int?)t.Index).Min();

    // The open vendor window's stock, null without one.
    IReadOnlyList<AgentOffer>? AgentShopView()
    {
        if (!_shopOpen) return null;
        var sheet = CurrentSheet();
        return [.. _shop.Values.Where(l => l.Sold is null).OrderBy(l => l.ItemId)
            .Select(l => new AgentOffer(l.ItemId, l.Type.Name, l.Offer.Gold, GearOf(l.ItemId, l.Priced, sheet)))];
    }

    // Whether the client shows the NPC and lets it be clicked: Una and the Hooded One stand in the camp several times over,
    // one for each part of the story. Finn leaves while the Hooded One is hurt (visible 0) and comes back (return 1).
    bool AgentShown(ServerObjectPoe2 o) =>
        o.Present(_questFlags) && (o.State("visible") is not 0 || o.State("return") is 1) && o.State("hide") is not 1 && o.State("released") is null or 3
        && Poe2QuestObjects.Summons.Values.All(s => !string.Equals(s.Npc, o.TypePath, StringComparison.OrdinalIgnoreCase) || o.State(s.State) is not 0);

    bool AgentUseReady(ServerObjectPoe2 o) =>
        !o.Present(_questFlags) ? false
        : string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase)
            ? o.TransitionState != 2 && Poe2QuestObjects.ObelisksDone(_questFlags) < Poe2QuestObjects.ObeliskFlags.Length
        : Poe2QuestObjects.Summons.ContainsKey(o.TypePath) ? Poe2QuestObjects.CanSummon(o, _questFlags)
        : Poe2QuestObjects.Uses.GetValueOrDefault(o.TypePath) is { } use && use.Requires.All(_questFlags.Contains) && !use.Excludes.Any(_questFlags.Contains);

    IReadOnlyList<AgentLandmark> AgentLandmarks(double now, Func<double, double, double> from)
    {
        static string Last(string path) => path[(path.LastIndexOf('/') + 1)..];
        var found = new List<AgentLandmark>();
        void Add(uint id, string kind, string name, string type, int x, int y, bool ready, string? shop = null) =>
            found.Add(new(id, kind, name, type, x, y, from(x, y), ready, shop) { Via = AgentVia(now, x, y) });
        AgentPlaces((id, kind, name, type, x, y, ready) => Add(id, kind, name, type, x, y, ready));
        AgentSpots(now, (id, kind, name, type, x, y, ready) => Add(id, kind, name, type, x, y, ready));

        foreach (var (i, b) in _bosses)
            if (!b.Dead && !b.Away && MonsterAliveInWorld(i))
            {
                var cell = _monsterStates[i].Walk.KnownCell(now);
                Add(MonsterId(i), "boss", _monsters[i].Variety?.Name ?? Last(_monsters[i].VarietyId), _monsters[i].VarietyId, (int)cell.X, (int)cell.Y, true);
            }
        for (int i = 0; i < _objects.Length; i++)
        {
            var o = _objects[i];
            var (x, y) = AgentStand(now, o.TypePath, o.GridX, o.GridY);
            if (o.IsNpc) { if (AgentShown(o)) Add(ServerObjectId(i), "npc", Last(o.TypePath), o.TypePath, x, y, AgentTalkOptions(i).Count > 0,
                AgentBuyOption(o) is null ? null : Poe2Shops.VendorOf(o.TypePath).ToString()); }
            else if (o.IsWaypoint) Add(ServerObjectId(i), "waypoint", "Waypoint", o.TypePath, o.GridX, o.GridY, true);
            else if (QuestObjectsOn && Poe2QuestObjects.IsUseObject(o.TypePath)) Add(ServerObjectId(i), "use", Last(o.TypePath), o.TypePath, x, y, AgentUseReady(o));
            else if (string.Equals(o.TypePath, Poe2QuestObjects.GateBlocker, StringComparison.OrdinalIgnoreCase))
                Add(ServerObjectId(i), "gate", Last(o.TypePath), o.TypePath, o.GridX, o.GridY,
                    _questFlags.Contains("GraveyardKey1Held") && _questFlags.Contains("GraveyardKey2Held"));
        }
        AgentAct4Places((id, kind, name, type, x, y, ready) => Add(id, kind, name, type, x, y, ready));
        for (int i = 0; i < _chests.Length; i++)
            if (_chests[i] is { Opened: false, QuestDrop: { } drop } c)
                Add(ChestId(i), "chest", Last(c.TypePath), c.TypePath, c.GridX, c.GridY, !HadQuestItem(drop));
        foreach (var p in AgentScenes()) Add(p.Id, p.Kind, p.Name, p.Type, p.X, p.Y, true);
        found.AddRange(AgentAct3Places(from));
        if (AgentPortal(from) is { } portal) found.Add(portal);
        return [.. found.OrderBy(l => l.Distance)];
    }

    // The quest items a use consumes, but for those already used once.
    IReadOnlyList<AgentQuestItem> AgentQuestItems() =>
        [.. _mainInventory.Items.Select(e => (e.Id, Type: _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash)))
            .Where(e => e.Type is not null && _quests.QuestItemOf(e.Type.Id) is { Used: { } used, Script.Length: > 0 } && !_questFlags.Contains(used))
            .Select(e => new AgentQuestItem(e.Id, e.Type!.Name))];
}
