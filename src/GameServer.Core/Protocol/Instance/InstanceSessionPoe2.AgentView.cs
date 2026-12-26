using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What a local agent may read of the session (the Gateway's Poe2AgentFeed, Game_POE2_AGENT_FEED_PORT). Positions are grid
// cells, distances are from the player. Only what is within the asked radius is listed, except the area's exits and landmarks.
public sealed record AgentPool(int Current, int Maximum);
public sealed record AgentFlask(int Slot, string Name, int Charges, int MaximumCharges, int ChargesPerUse);
public sealed record AgentSkill(int BarSlot, uint SkillId, string? Name);
/// <param name="Spirit">What is still free of the pool, and the pool.</param>
/// <param name="Busy">The seconds until its action in progress ends.</param>
/// <param name="Resists">Whether the server counts resistances, armour and evasion (Game_POE2_COMBAT_RULES).</param>
public sealed record AgentPlayer(string Name, int Level, uint Experience, uint Gold, bool Alive, int X, int Y, bool Walking,
    AgentPool Life, AgentPool Mana, AgentPool EnergyShield, IReadOnlyList<AgentFlask> Flasks, IReadOnlyList<AgentSkill> Skills,
    AgentPool Spirit, double Busy, bool Resists);
public sealed record AgentArea(string? Id, int Act, int Level, bool Town);
/// <param name="OnYou">It goes for the player, not for a minion.</param>
/// <param name="Reach">The cells it strikes from. In fair play a guess until one of its kind was seen to strike.</param>
/// <param name="Speed">Cells a second. In fair play a guess until one of its kind was seen to come.</param>
public sealed record AgentMonster(uint Id, string Name, string Type, string Rarity, int Level, double Life, double MaximumLife,
    double X, double Y, double Distance, bool Aggro, bool OnYou, double Reach, double Speed, bool Cursed);
/// <param name="Fits">Whether the bag has room for it.</param>
public sealed record AgentItem(uint Id, string? Name, string? Class, string Rarity, int Stack, int X, int Y, double Distance,
    AgentGear? Gear, bool Quest = false, bool Fits = true);
public sealed record AgentExit(uint Id, string? Destination, int X, int Y, double Distance, uint? Via = null);
public sealed record AgentObject(uint Id, string Type, int X, int Y, double Distance);
public sealed record AgentQuest(string Id, string Name, string Objective);
public sealed partial record AgentSnapshot(double Time, bool Leaving, AgentArea Area, AgentPlayer Player, IReadOnlyList<AgentMonster> Monsters,
    IReadOnlyList<AgentItem> Items, IReadOnlyList<AgentExit> Exits, IReadOnlyList<AgentObject> Objects, IReadOnlyList<AgentObject> Chests,
    IReadOnlyList<AgentQuest> Quests, IReadOnlyList<AgentGear> Gear, AgentPassives? Passives, IReadOnlyList<AgentGem> Gems,
    IReadOnlyList<AgentUncut> Uncut, IReadOnlyList<AgentMinion> Minions, int Raisable, int Scrolls,
    IReadOnlyList<AgentLandmark> Landmarks, IReadOnlyList<string> QuestFlags, IReadOnlyList<AgentQuestItem> QuestItems, IReadOnlyList<string> Waypoints,
    bool Talking, IReadOnlyList<AgentOffer>? Shop, int BagFree)
{
    public IReadOnlyList<AgentTravel> Travel { get; init; } = [];
    public IReadOnlyCollection<string> Closed { get; init; } = [];
    public IReadOnlyCollection<string> NoWayTo { get; init; } = [];
    public AgentRun? Run { get; init; }
    /// <summary>Only what a player would know is told (<see cref="AgentSight"/>).</summary>
    public bool Fair { get; init; }
    /// <summary>An exit is taken by a click on it (use) from close by, and not by walking into it.</summary>
    public bool ExitsByClick { get; init; }
}

/// <param name="Left">The grid cell of the first character of the first row (with <paramref name="Top"/>); a row is one y.</param>
/// <param name="Rows">'.' a cell the player can walk on, '#' one it cannot.</param>
public sealed record AgentMap(int Left, int Top, int PlayerX, int PlayerY, IReadOnlyList<string> Rows);

public sealed partial class InstanceSessionPoe2
{
    /// <summary>When the player's action in progress ends: the client starts no other before.</summary>
    public double AttackFreeAt { get { lock (_lock) return _attackFreeAt; } }

    /// <summary>The first socketed skill that hits an area at the ground (Rolling Slam) and can be used and paid for now, or null.</summary>
    public uint? AgentSlam(double now)
    {
        lock (_lock)
            return _gems.Keys.Order().Select(slot => (uint?)(InstanceGemsPoe2.FirstGemSkillId + slot))
                .FirstOrDefault(id => GemOf(id!.Value) is { } g && g.Gem.Effect.Is("Attack") && GemCombat(id.Value) is { Hits.Count: > 0 } combat
                    && combat.Mana <= _playerMana && !GemUnusable(id.Value, now));
    }

    /// <summary>The session as an agent reads it at <paramref name="now"/> (the clock <see cref="Handle"/> takes), or null
    /// before the player is in the world. It sends nothing and changes no game state.</summary>
    public AgentSnapshot? AgentView(double now, double radius)
    {
        lock (_lock)
        {
            if (!InWorld) return null;
            var at = Walk.Cell(now);
            double From(double x, double y) => Math.Round(Math.Sqrt((x - at.X) * (x - at.X) + (y - at.Y) * (y - at.Y)), 1);

            // KnownCell: Position could make a chase's next path search here instead of on the monster's own tick.
            var monsters = Enumerable.Range(0, _monsters.Count).Where(MonsterAliveInWorld).Select(i =>
            {
                var (m, cell) = (_monsters[i], _monsterStates[i].Walk.KnownCell(now));
                return new AgentMonster(MonsterId(i), m.Variety?.Name ?? m.VarietyId[(m.VarietyId.LastIndexOf('/') + 1)..], m.VarietyId,
                    m.Object.Rarity.ToString(), m.Level, _monsterLife[i], BossMaxLifeOf(i), cell.X, cell.Y, From(cell.X, cell.Y),
                    _monsterStates[i].Aggro, _monsterStates[i].Aggro && _monsterStates[i].Target is null, AgentReach(i), m.Variety?.MovementSpeed ?? 0, MonsterDebuffs(i, now).Count > 0);
            }).Where(m => m.Distance <= radius).OrderBy(m => m.Distance).ToArray();

            var sheet = CurrentSheet();
            var items = _groundItems.Select(g =>
            {
                var type = _itemTypesByHash.GetValueOrDefault(g.Value.Item.TypeHash);
                return new AgentItem(g.Key, type?.Name, type?.ClassName, g.Value.Item.Rarity.ToString(), g.Value.Item.StackSize,
                    g.Value.GridX, g.Value.GridY, From(g.Value.GridX, g.Value.GridY), GearOf(g.Key, g.Value.Item, sheet),
                    type is not null && _quests.QuestItemOf(type.Id) is not null, type is not null && _mainInventory.FreeCell(type.Width, type.Height) is not null);
            }).Where(i => i.Distance <= radius).OrderBy(i => i.Distance).ToArray();

            var flasks = _flasks.Items.OrderBy(f => f.X).Select(f =>
            {
                var type = _itemTypesByHash.GetValueOrDefault(f.Item.TypeHash);
                return new AgentFlask(f.X + 1, type?.Name ?? "", f.Item.Charges, type?.Flask?.MaxCharges ?? 0, type?.Flask?.PerCharge ?? 0);
            }).ToArray();

            var skills = _slots.OrderBy(s => s.Key).Select(s => new AgentSkill(s.Key, s.Value,
                s.Value >= InstanceGemsPoe2.FirstGemSkillId && s.Value - InstanceGemsPoe2.FirstGemSkillId is var slot
                    && slot < InstanceGemsPoe2.SkillSlotCount && _gems.TryGetValue((byte)slot, out var gem) ? gem.Gem.Name : null)).ToArray();

            var player = new AgentPlayer(_player.Name, _level, _experience, _gold, _playerLife > 0, at.X, at.Y, Walk.Walking,
                new(_playerLife, _maximumLife), new(_playerMana, _maximumMana), new(_playerEnergyShield, _maximumEnergyShield), flasks, skills,
                new(Math.Max(0, SpiritMaximumUnlocked() - SpiritReserved), SpiritMaximumUnlocked()), Math.Round(Math.Max(0, _attackFreeAt - now), 2), CombatRules);

            AgentSnapshot all = new(now, LeavingTo is not null, new(_area?.Id, _area?.Act ?? 0, _area?.Level ?? 0, _area?.Town ?? false), player, monsters, items,
                // Where the exit is taken: a gate set into a cliff is taken from the walkable cell nearest to it.
                [.. _exits.Select((e, i) => (Exit: e, Index: i, At: (_exitTriggers ??= [.. _exits.Select(ExitTrigger)])[i])).Where(e => e.Exit.InAreaTarget is null
                        && !Poe2Act3Quests.GateOfThePast(_area?.Id, Poe2Areas.ByHash(e.Exit.DestinationHash16)?.Id))
                    .Select(e => new AgentExit(ExitId(e.Index), Poe2Areas.ByHash(e.Exit.DestinationHash16)?.Id, e.At.X, e.At.Y, From(e.At.X, e.At.Y), AgentVia(now, e.At.X, e.At.Y)))
                    .OrderBy(e => e.Distance)],
                [.. _objects.Select((o, i) => new AgentObject(ServerObjectId(i), o.TypePath, o.GridX, o.GridY, From(o.GridX, o.GridY)))
                    .Where(o => o.Distance <= radius).OrderBy(o => o.Distance)],
                [.. _chests.Select((c, i) => (c.Opened, Chest: new AgentObject(ChestId(i), c.TypePath, c.GridX, c.GridY, From(c.GridX, c.GridY))))
                    .Where(c => !c.Opened && c.Chest.Distance <= radius).Select(c => c.Chest).OrderBy(c => c.Distance)],
                [.. _quests.Definitions.OrderBy(q => q.Value.Act).ThenBy(q => q.Value.Row)
                    .Select(q => (q.Key, q.Value.Name, Stage: _quests.CurrentStage(q.Key, _questFlags)))
                    .Where(q => !string.IsNullOrWhiteSpace(q.Stage?.Text)).Select(q => new AgentQuest(q.Key, q.Name, q.Stage!.Text))],
                AgentGearView(), AgentPassivesView(), AgentGemsView(), AgentUncutView(), AgentMinionsView(now), AgentRaisable(now),
                _mainInventory.Items.Where(e => e.Item.TypeHash == AgentScroll?.Hash).Sum(e => e.Item.StackSize),
                AgentLandmarks(now, From), [.. _questFlags.Order(StringComparer.Ordinal)], AgentQuestItems(), AgentWaypoints(), _talkingTo != 0, AgentShopView(), AgentBagFree)
                { Travel = AgentTravels(now), Closed = AgentClosed, NoWayTo = AgentNoWayTo, Run = AgentRunOf?.Invoke(), Supports = AgentCutsView().Loose, Orbs = AgentOrbsView(), Dangers = AgentDangers(now), ExitsByClick = ExitsByClick };
            return AgentSight is { } sight ? Fair(all, sight) : all;
        }
    }

    /// <summary>The walkable cells round the player, or null before it is in the world or without the area's walk map.</summary>
    public AgentMap? AgentMapView(double now, int radius)
    {
        lock (_lock)
        {
            if (!InWorld || _playerWalkable is not { } walkable) return null;
            radius = Math.Min(radius, AgentSight?.View ?? radius);
            var (x, y) = Walk.Cell(now);
            int size = 2 * radius + 1;
            return new(x - radius, y - radius, x, y, [.. Enumerable.Range(y - radius, size).Select(row =>
                string.Create(size, (walkable, row, left: x - radius), static (line, a) =>
                {
                    for (int i = 0; i < line.Length; i++) line[i] = a.walkable(a.left + i, a.row) ? '.' : '#';
                }))]);
        }
    }
}
