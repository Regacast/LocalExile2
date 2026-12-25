using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

/// <summary>What an agent asks of the headless player. Move, Attack and Aim are held until the next command that names
/// them; the others happen once. Directions and aims are grid cells from the player.</summary>
internal sealed record Poe2AgentCommand(int[]? Move = null, bool? Attack = null, double[]? Aim = null, int? Flask = null,
    int[]? Dodge = null, uint? PickUp = null, bool Respawn = false, uint? Equip = null, string? Slot = null, ushort[]? Passive = null,
    uint? Cut = null, string? Gem = null, uint? Identify = null, uint? Drop = null,
    uint? Use = null, uint? UseItem = null, string? Travel = null, uint? Shop = null, uint? Buy = null, uint? Sell = null, bool Leave = false,
    string? By = null, string? Fresh = null, bool Save = false)
{
    const int Farthest = 1000;

    /// <summary>What is wrong with the command, or null.</summary>
    public string? Problem() =>
        Move is { } m && !Near(m) ? "move: two whole numbers, a direction"
        : Dodge is { } d && !Near(d) ? "dodge: two whole numbers, a direction"
        : Aim is { } a && (a.Length != 2 || a.Any(v => !(Math.Abs(v) <= Farthest))) ? "aim: two numbers, cells from the player"
        : Flask is not (null or 1 or 2) ? "flask: 1 or 2"
        : Equip is not null && !InstanceSessionPoe2.AgentSlots.ContainsKey(Slot ?? "") ? "equip: an item of the bag, with its slot"
        : Cut is not null && string.IsNullOrEmpty(Gem) ? "cut: an uncut gem of the bag, with the gem's name"
        : Travel is { } to && Poe2Areas.ById(to) is null ? "travel: an area's id"
        : Fresh is { } anew && Poe2Areas.ById(anew) is null ? "fresh: an area's id"
        : Passive is { } p && p.Length != 2 ? "passive: a node and its choice or 0"
        : null;

    static bool Near(int[] cells) => cells.Length == 2 && cells.All(v => Math.Abs((long)v) <= Farthest);
}

/// <summary>
/// A player without a client (Game_POE2_HEADLESS=1): it plays a session with the messages the client sends for the same
/// keys, so every rule (reach, attack time, walls, flask charges, the exits) stays the session's.
/// </summary>
internal sealed partial class Poe2HeadlessPlayer(InstanceSessionPoe2 session)
{
    // A held button's cursor is over a monster this near the aim.
    const double AimReach = 6;
    const double RetryWalk = 0.25, RetrySlam = 0.2;
    // A slam is worth its longer swing against this many monsters within its reach, or one rare or unique one.
    const int SlamAt = 2;
    const double SlamReach = 12;

    // Unearth is worth its cast for this many corpses in a fight; its cast time, which the session leaves to the client.
    const int RaiseAt = 2;
    const double UnearthSeconds = 0.95, PackSize = 15, RetryCast = 0.1;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A000000000000000000"), Loaded = [0x02, 0x21, 0],
        ReleaseButton = [0x01, 0xac, 0], ReleaseDodge = [0x02, 0xe6, 0, 0], DropHeld = [0, (byte)Poe2ClientMessages.DropHeldId, 0], Resurrect = [0, (byte)InstanceCombatPoe2.ResurrectId, 0, 0],
        Leaving = [0x03, 0x55];

    readonly Lock _input = new();
    readonly Queue<Poe2AgentCommand> _once = new();
    (int X, int Y) _direction, _sent;
    (double X, double Y) _aim;
    bool _attacking;
    double _nextAttack, _walkAt, _nextTalk;
    // A dialogue is read at a line a third of a second; each option is chosen once in it.
    const double ReadLine = 0.35;
    readonly HashSet<(uint Npc, int Option)> _said = [];
    // The vendor window opens for a "shop" click only, and closes by itself when nothing is bought for a while.
    const double LookAtShop = 10;
    bool _shopping;
    double _shopUntil;

    /// <summary>Asked for a new layout of an area: the client's Ctrl click on its pin or exit, a new instance.</summary>
    public Action<string>? OnFresh { get; init; }
    /// <summary>Asked to write the character's save now.</summary>
    public Action? OnSave { get; init; }

    public void Enter(double now)
    {
        session.Handle(AreaGenerated, now);
        session.Handle(Loaded, now);
    }

    /// <summary>Takes a command, from any thread; the next frame carries it out.</summary>
    public string? Act(Poe2AgentCommand command)
    {
        if (command.Problem() is { } problem) return problem;
        lock (_input)
        {
            if (command.Move is [int x, int y]) _direction = (x, y);
            if (command.Attack is { } attack) _attacking = attack;
            if (command.Aim is [double ax, double ay]) _aim = (ax, ay);
            if (command.Flask is not null || command.Dodge is not null || command.PickUp is not null || command.Respawn
                || command.Equip is not null || command.Passive is not null || command.Cut is not null || command.Identify is not null || command.Drop is not null
                || command.Use is not null || command.UseItem is not null || command.Travel is not null
                || command.Shop is not null || command.Buy is not null || command.Sell is not null || command.Leave
                || command.Fresh is not null || command.Save)
            {
                if (_once.Count >= 16) return "too many actions waiting";
                _once.Enqueue(command);
            }
        }
        return null;
    }

    /// <summary>One 33 ms frame: the input since the last one, then the session's own work.</summary>
    public void Frame(double now)
    {
        (int X, int Y) direction;
        (double X, double Y) aim;
        bool attacking;
        Poe2AgentCommand[] once;
        lock (_input)
        {
            (direction, aim, attacking, once) = (_direction, _aim, _attacking, [.. _once]);
            _once.Clear();
        }
        if (session.PlayerLife <= 0)
        {
            if (once.Any(c => c.Respawn)) session.Handle(Resurrect, now);
            _sent = default;
        }
        else if (session.LeavingTo is null)
        {
            // The client's character finishes its swing before it walks on.
            bool free = now >= session.AttackFreeAt;
            Talk(now);
            if (free) Walk(direction, now);
            TakePortal(now);
            foreach (var command in once) Once(command, now);
            if (attacking && free && now >= _nextAttack) Attack(aim, now);
        }
        session.Tick(now);
        if (session.LeavingTo is not null && !session.LeaveAcknowledged) session.Handle(Leaving, now);
    }

    void Walk((int X, int Y) direction, double now)
    {
        // An action the server ends the walk for (a pickup, a stun) needs the direction again, as a held key gives it.
        bool stopped = direction != default && !session.Walk.Walking && now >= _walkAt;
        if (direction == _sent && !stopped) return;
        double length = Math.Max(1, Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y));
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        InstanceProtocol.CompactInt(w, (int)Math.Round(direction.X * 180 / length));
        InstanceProtocol.CompactInt(w, (int)Math.Round(direction.Y * 180 / length));
        InstanceProtocol.CompactInt(w, 0);
        InstanceProtocol.CompactInt(w, 0);
        session.Handle(w.U8(0).ToArray(), now);
        (_sent, _walkAt) = (direction, now + RetryWalk);
    }

    void Once(Poe2AgentCommand command, double now)
    {
        if (command.Flask is { } slot)
            session.Handle(new LoginWriter().U16(InstanceFlasksPoe2.UseFlaskSlotId).U8(0).U32((uint)slot - 1).ToArray(), now);
        if (command.Dodge is [int dx, int dy] && (dx, dy) != (0, 0))
        {
            double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
            session.Handle(Use(Poe2StartingSkills.DodgeRollId, null, (int)Math.Round(dx * 16 / length), (int)Math.Round(dy * 16 / length)), now);
            session.Handle(ReleaseDodge, now);
        }
        if (command.Passive is [ushort node, ushort choice])
            session.Handle(new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(0).U16(choice).U8(0).ToArray(), now);
        if (command.Equip is { } gear) Equip(gear, command.Slot!, now);
        if (command.Identify is { } unknown && session.AgentScrollItem is { } scroll)
            session.Handle(new LoginWriter().U16(InstanceItemsPoe2.UseOnId).U8(0).U32(session.AgentBag).U32(scroll).U32(session.AgentBag).U32(unknown).ToArray(), now);
        if (command.Drop is { } unwanted && session.Held is null && session.AgentView(now, 0) is { Area.Town: false } here && here.Gear.Any(g => g.Slot is null && g.Id == unwanted))
        {
            session.Handle(Lift(session.AgentBag, unwanted), now);
            session.Handle(DropHeld, now);
        }
        if (command.Use is { } place) Click(place, now);
        if (command.Shop is { } vendor) Click(vendor, now, shop: true);
        if (session.AgentDialogue is { Buying: true })
        {
            if (command.Buy is { } offer && session.AgentView(now, 0)?.Shop?.Any(o => o.Id == offer) == true)
            {
                session.Handle(new LoginWriter().U16(InstanceNpcsPoe2.CtrlBuyId).U8(0).U32(offer).U8(0).ToArray(), now);
                _shopUntil = now + LookAtShop;
            }
            // The same click on a thing in the bag sells it.
            if (command.Sell is { } junk && !session.ShopItems.Contains(junk) && session.MainInventory.Any(e => e.Id == junk))
            {
                session.Handle(new LoginWriter().U16(InstanceNpcsPoe2.CtrlBuyId).U8(0).U32(junk).U8(0).ToArray(), now);
                _shopUntil = now + LookAtShop;
            }
            if (command.Leave) _shopUntil = now;
        }
        if (command.UseItem is { } questItem)
            session.Handle(new LoginWriter().U16(InstanceFlasksPoe2.UseFlaskId).U8(0).U32(session.AgentBag).U32(questItem).ToArray(), now);
        if (command.Travel is { } to) Travel(to, command.By, now);
        if (command.Fresh is { } anew) OnFresh?.Invoke(anew);
        if (command.Save) OnSave?.Invoke();
        if (command.Cut is { } uncut) Cut(uncut, command.Gem!, now);
        if (command.PickUp is { } item && session.AgentView(now, 60)?.Items.FirstOrDefault(i => i.Id == item) is { } there)
        {
            session.Handle(Use(0x20000000u | InstanceSessionPoe2.InteractionActionId, there.Id, there.X, there.Y), now);
            session.Handle(ReleaseButton, now);
        }
    }

    // A click on an NPC, a quest's object or chest, or a waypoint: the character walks up to it and uses it.
    void Click(uint id, double now, bool shop = false)
    {
        if (session.AgentView(now, 0)?.Landmarks.FirstOrDefault(l => l.Id == id && l.Kind is not ("boss" or "gate")) is not { } place) return;
        _said.Clear();
        _shopping = shop;
        session.Handle(Use(0x20000000u | InstanceSessionPoe2.InteractionActionId, id, place.X, place.Y), now);
        session.Handle(ReleaseButton, now);
    }

    // An open dialogue is followed to its end: every option that moves a quest on, its talk, the first of the rewards.
    void Talk(double now)
    {
        if (now < _nextTalk || session.AgentDialogue is not { } talk) return;
        if (talk.Buying && now < _shopUntil) return;
        _nextTalk = now + ReadLine;
        byte[] close = [0, (byte)InstanceNpcsPoe2.CloseTalkId, 0];
        if (talk.Playing) session.Handle(close, now);
        else if (talk.Rewards is [var reward, ..] && _said.Add((reward, -1)))
            session.Handle(new LoginWriter().U16(InstanceNpcsPoe2.CtrlBuyId).U8(0).U32(reward).U8(0).ToArray(), now);
        else if (talk.Options.Where(o => !_said.Contains((talk.Npc, o))).Select(o => (int?)o).FirstOrDefault() is { } option)
        {
            _said.Add((talk.Npc, option));
            session.Handle([0, (byte)InstanceNpcsPoe2.ChooseTalkId, 0, (byte)option], now);
        }
        else if (_shopping && !talk.Buying && talk.Buy is { } buy)
        {
            (_shopping, _shopUntil) = (false, now + LookAtShop);
            session.Handle([0, (byte)InstanceNpcsPoe2.ChooseTalkId, 0, (byte)buy], now);
        }
        else session.Handle(close, now);
    }

    // Engraves an uncut gem: a socketed gem of that name goes up to its level, any other becomes a new skill.
    void Cut(uint uncut, string name, double now)
    {
        if (session.AgentView(now, 0)?.Uncut.FirstOrDefault(u => u.Id == uncut) is not { } gem || session.AgentCutKey(name, gem.Level) is not { } key) return;
        var w = new LoginWriter();
        if (session.AgentSocketed(name) is { } socketed)
        {
            if (gem.Level > socketed.Level)
                session.Handle(w.U16(InstanceGemsPoe2.CutGemIntoSlotId).U8(0).U32(session.AgentBag).U32(uncut).U32(socketed.Inventory).U32(socketed.Item).U8(0xff).ToArray(), now);
        }
        else session.Handle(w.U16(InstanceGemsPoe2.CutGemId).U8(0).U32(key).U32(session.AgentBag).U32(uncut).ToArray(), now);
    }

    // A click on the item, one on its slot, and one on the ground with what comes off. The client drops nothing in a town.
    void Equip(uint item, string slot, double now)
    {
        if (session.AgentView(now, 0) is not { Area.Town: false } view || session.Held is not null
            || view.Gear.FirstOrDefault(g => g.Slot is null && g.Id == item) is not { Identified: true, Usable: true } gear
            || gear.Places.FirstOrDefault(p => p.Slot == slot) is not { } place) return;
        foreach (string other in place.TakesOff.Where(s => s != slot))
            if (session.AgentSlot(other) is { Item: { } inTheWay } hand)
            {
                session.Handle(Lift(hand.Inventory, inTheWay), now);
                session.Handle(DropHeld, now);
            }
        if (session.AgentSlot(slot) is not { } at) return;
        session.Handle(Lift(session.AgentBag, item), now);
        session.Handle(new LoginWriter().U16(InstanceItemsPoe2.GridPlaceId).U8(0).U32(at.Inventory).U32(at.X).U32(0).U8(0).U16(0).ToArray(), now);
        if (session.Held is not null) session.Handle(DropHeld, now);
    }

    static byte[] Lift(uint inventory, uint item) =>
        new LoginWriter().U16(InstanceItemsPoe2.GridPickUpId).U8(0).U32(inventory).U32(item).U8(0).U16(0).ToArray();

    void Attack((double X, double Y) aim, double now)
    {
        var at = session.Walk.Cell(now);
        var (x, y) = (at.X + aim.X, at.Y + aim.Y);
        double From(AgentMonster m) => Math.Sqrt((m.X - x) * (m.X - x) + (m.Y - y) * (m.Y - y));
        var monsters = session.AgentView(now, 100)?.Monsters ?? [];
        var target = monsters.Where(m => From(m) <= AimReach).MinBy(From);
        if (target is not null && (target.Rarity is "Rare" or "Unique" || monsters.Count(m => m.Distance <= SlamReach) >= SlamAt)
            && session.AgentSlam(now) is { } slam)
        {
            session.Handle(Use(slam, null, (int)target.X - at.X, (int)target.Y - at.Y), now);
            session.Handle(ReleaseButton, now);
            _nextAttack = now + RetrySlam;
            return;
        }
        if (session.AgentWandSpell is { } bolt)
        {
            Cast(bolt, target, monsters, at, now);
            return;
        }
        session.Handle(target is null
            ? Use(Poe2StartingSkills.PunchId, null, (int)Math.Round(aim.X), (int)Math.Round(aim.Y))
            : Use(Poe2StartingSkills.PunchId, target.Id, (int)target.X, (int)target.Y), now);
        session.Handle(ReleaseButton, now);
        _nextAttack = now + session.AgentAttackSeconds;
    }

    // A minion Witch's turn (agent/README.md, "The Witch"): Bone Constructs from the corpses, Contagion on a pack, Essence
    // Drain on what has it, Ice Nova when something is close, and the wand's own bolt the rest of the time.
    void Cast(uint bolt, AgentMonster? target, IReadOnlyList<AgentMonster> monsters, (int X, int Y) at, double now)
    {
        if (session.AgentRaisable(now) is var raisable && raisable >= (target is null ? 1 : RaiseAt)
            && session.AgentSpell("UnearthPlayer", now) is { } unearth && session.AgentCorpse(now) is { } corpse)
        {
            session.Handle(Use(unearth, null, corpse.X - at.X, corpse.Y - at.Y), now);
            session.Handle(ReleaseButton, now);
            _nextAttack = now + UnearthSeconds;
            return;
        }
        if (target is null) return;
        uint skill = bolt;
        uint? contagion = session.AgentSpell("ContagionPlayer", now);
        bool worth = target.Rarity is "Rare" or "Unique" || monsters.Count(m => Math.Abs(m.X - target.X) + Math.Abs(m.Y - target.Y) <= PackSize) >= SlamAt;
        if (session.AgentSpell("IceNovaPlayer", now) is { } nova && monsters.Count(m => m.Distance <= SlamReach) >= SlamAt) skill = nova;
        else if (contagion is { } spread && worth && !session.AgentAfflicted(target.Id, spread, now)) skill = spread;
        else if (session.AgentSpell("EssenceDrainPlayer", now) is { } drain && worth && !session.AgentAfflicted(target.Id, drain, now)) skill = drain;
        session.Handle(Use(skill, target.Id, (int)target.X, (int)target.Y), now);
        session.Handle(ReleaseButton, now);
        _nextAttack = now + RetryCast;
    }

    // A target object goes with its cell; without one the cell is relative to the player.
    static byte[] Use(uint skill, uint? target, int x, int y)
    {
        var w = new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(skill).U16(0x0400).U8(0xff).U8(target is null ? (byte)0 : (byte)8);
        if (target is { } id) w.U32(id);
        return w.U32((uint)x).U32((uint)y).ToArray();
    }
}
