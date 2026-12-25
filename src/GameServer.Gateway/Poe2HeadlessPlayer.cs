using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

/// <summary>What an agent asks of the headless player. Move, Attack and Aim are held until the next command that names
/// them; the others happen once. Directions and aims are grid cells from the player.</summary>
internal sealed record Poe2AgentCommand(int[]? Move = null, bool? Attack = null, double[]? Aim = null, int? Flask = null,
    int[]? Dodge = null, uint? PickUp = null, bool Respawn = false)
{
    const int Farthest = 1000;

    /// <summary>What is wrong with the command, or null.</summary>
    public string? Problem() =>
        Move is { } m && !Near(m) ? "move: two whole numbers, a direction"
        : Dodge is { } d && !Near(d) ? "dodge: two whole numbers, a direction"
        : Aim is { } a && (a.Length != 2 || a.Any(v => !(Math.Abs(v) <= Farthest))) ? "aim: two numbers, cells from the player"
        : Flask is not (null or 1 or 2) ? "flask: 1 or 2"
        : null;

    static bool Near(int[] cells) => cells.Length == 2 && cells.All(v => Math.Abs((long)v) <= Farthest);
}

/// <summary>
/// A player without a client (Game_POE2_HEADLESS=1): it plays a session with the messages the client sends for the same
/// keys, so every rule (reach, attack time, walls, flask charges, the exits) stays the session's.
/// </summary>
internal sealed class Poe2HeadlessPlayer(InstanceSessionPoe2 session, double attackSeconds)
{
    // A held button's cursor is over a monster this near the aim.
    const double AimReach = 6;
    const double RetryWalk = 0.25, RetrySlam = 0.2;
    // A slam is worth its longer swing against this many monsters within its reach, or one rare or unique one.
    const int SlamAt = 2;
    const double SlamReach = 12;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A000000000000000000"), Loaded = [0x02, 0x21, 0],
        ReleaseButton = [0x01, 0xac, 0], ReleaseDodge = [0x02, 0xe6, 0, 0], Resurrect = [0, (byte)InstanceCombatPoe2.ResurrectId, 0, 0],
        Leaving = [0x03, 0x55];

    readonly Lock _input = new();
    readonly Queue<Poe2AgentCommand> _once = new();
    (int X, int Y) _direction, _sent;
    (double X, double Y) _aim;
    bool _attacking;
    double _nextAttack, _walkAt;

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
            if (command.Flask is not null || command.Dodge is not null || command.PickUp is not null || command.Respawn)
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
            if (free) Walk(direction, now);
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
        if (command.PickUp is { } item && session.AgentView(now, 60)?.Items.FirstOrDefault(i => i.Id == item) is { } there)
        {
            session.Handle(Use(0x20000000u | InstanceSessionPoe2.InteractionActionId, there.Id, there.X, there.Y), now);
            session.Handle(ReleaseButton, now);
        }
    }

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
        session.Handle(target is null
            ? Use(Poe2StartingSkills.PunchId, null, (int)Math.Round(aim.X), (int)Math.Round(aim.Y))
            : Use(Poe2StartingSkills.PunchId, target.Id, (int)target.X, (int)target.Y), now);
        session.Handle(ReleaseButton, now);
        _nextAttack = now + attackSeconds;
    }

    // A target object goes with its cell; without one the cell is relative to the player.
    static byte[] Use(uint skill, uint? target, int x, int y)
    {
        var w = new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(skill).U16(0x0400).U8(0xff).U8(target is null ? (byte)0 : (byte)8);
        if (target is { } id) w.U32(id);
        return w.U32((uint)x).U32((uint)y).ToArray();
    }
}
