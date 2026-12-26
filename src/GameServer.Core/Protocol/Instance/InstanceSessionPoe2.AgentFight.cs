using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Where the player will be hurt, as a client's animations show it: a swing, a throw, a shot in flight, a boss's move, burning ground.</summary>
/// <param name="Shape">circle (round X, Y), line (from X, Y to ToX, ToY) or cone (from X, Y towards ToX, ToY).</param>
/// <param name="Radius">Cells: a circle's radius, half a line's width, how far a cone goes.</param>
/// <param name="In">The seconds until it strikes there; 0 for one that does so all the time. A line that flies strikes later the farther along it one stands.</param>
/// <param name="Speed">Cells a second for a line that flies, 0 for one that strikes everywhere at once.</param>
/// <param name="Angle">Half a cone's opening, in degrees.</param>
public sealed record AgentDanger(string Shape, double X, double Y, double ToX, double ToY, double Radius, double In, double Speed = 0, double Angle = 0)
{
    // Whose it is, for fair play: a move is known by who is seen to make it.
    internal (string Type, double X, double Y)? By { get; init; }
}

public sealed partial class InstanceSessionPoe2
{
    // Wider than the server's own test by the walk's rounding.
    const double DangerSlack = 0.5;

    // The regular monsters' skills under way (MonsterSkills.cs): what strikes, from when a client shows it and when it lands.
    // Move: it is the monster's own movement that shows it, not something on the ground.
    private readonly List<(AgentDanger Danger, double Shown, double At, int Monster, bool NeedsAlive, bool Move)> _kitDangers = [];

    private void ShowKitDanger(int i, AgentDanger danger, double now, double at, bool needsAlive, double? ground = null)
    {
        _kitDangers.RemoveAll(d => d.At <= now);
        _kitDangers.Add((danger, ground ?? now, at, i, needsAlive, ground is null));
    }

    // What a geometry skill covers, as the nearest of the shapes above; a ring counts whole.
    private static AgentDanger ShapeOf(Poe2GeometryAttack.Cast cast)
    {
        double size = Poe2ClientReach.Player.TargetingSize, x = cast.Centre.X, y = cast.Centre.Y;
        if (cast.Data.Shape == 3) return Flight(x, y, cast.Direction.X, cast.Direction.Y, cast.Length, cast.Width + size, 0, 0);
        double half = cast.Arc * 90 / Math.PI;
        return cast.Data.Shape == 1 || half >= 175 || cast.Direction is (0, 0) ? Circle(x, y, cast.Radius + size, 0)
            : new("cone", x, y, Math.Round(x + cast.Direction.X * 10, 1), Math.Round(y + cast.Direction.Y * 10, 1), Math.Round(cast.Radius + size + DangerSlack, 1), 0, Angle: Math.Round(half, 1));
    }

    private IReadOnlyList<AgentDanger> AgentDangers(double now)
    {
        var found = new List<AgentDanger>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAliveInWorld(i)) continue;
            var s = _monsterStates[i];
            if (_bosses.TryGetValue(i, out var boss)) { if (boss.Fighting) found.AddRange(BossDangers(i, boss, now).Select(d => d with { By = Who(i) })); continue; }
            if (s.Hit is not double at || s.SwingTarget is not null && !s.Throw) continue;
            double wait = Math.Max(0, at - now);
            if (!s.Throw) found.Add(Circle(s.SwingFrom.X, s.SwingFrom.Y, MonsterReach(i) + DodgeSlack, wait) with { By = Who(i) });
            else if (_monsters[i].Ranged is { Projectile: { } shot } thrown)
                found.Add(Flight(s.SwingFrom.X, s.SwingFrom.Y, s.AimAt.X - s.SwingFrom.X, s.AimAt.Y - s.SwingFrom.Y, thrown.Reach + ShotOvershootCells, shot.Width, wait, shot.CellsPerSecond) with { By = Who(i) });
        }
        foreach (var kit in _kitDangers)
            if (kit.Shown <= now && now < kit.At && (!kit.NeedsAlive || MonsterAliveInWorld(kit.Monster)))
                found.Add(kit.Danger with { In = Math.Round(kit.At - now, 2), By = kit.Move ? Who(kit.Monster) : null });
        foreach (var shot in _monsterShots)
        {
            var projectile = shot.Attack.Projectile!;
            double wait = Math.Max(0, shot.Release - now);
            if (shot.Flight is { } flight)
            {
                if (shot.NextCell >= flight.Cells.Count) continue;
                var (next, last) = (flight.Cells[shot.NextCell], flight.Cells[^1]);
                found.Add(new("line", next.X, next.Y, last.X, last.Y, projectile.Width + DangerSlack, wait, projectile.CellsPerSecond));
            }
            else found.Add(Flight(shot.X + shot.Ux * shot.Flown, shot.Y + shot.Uy * shot.Flown, shot.Ux, shot.Uy, shot.Length - shot.Flown, projectile.Width, wait, projectile.CellsPerSecond));
        }
        found.AddRange(_grounds.Where(g => g.Spec.Hostile).Select(g => Circle(g.Spec.Centre.X, g.Spec.Centre.Y, g.Spec.RadiusCells, 0)));
        return found;

        (string, double, double) Who(int i)
        {
            var cell = _monsterStates[i].Walk.KnownCell(now);
            return (_monsters[i].VarietyId, cell.X, cell.Y);
        }
    }

    private static AgentDanger Circle(double x, double y, double radius, double wait) => new("circle", Math.Round(x, 1), Math.Round(y, 1), Math.Round(x, 1), Math.Round(y, 1),
        Math.Round(radius + DangerSlack, 1), Math.Round(wait, 2));

    private static AgentDanger Flight(double x, double y, double dx, double dy, double length, double width, double wait, double speed)
    {
        double all = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
        return new("line", Math.Round(x, 1), Math.Round(y, 1), Math.Round(x + dx / all * length, 1), Math.Round(y + dy / all * length, 1), width + DangerSlack, Math.Round(wait, 2), speed);
    }

    // A boss's move in progress, where its next hit lands. The shapes are its script's; a geometry skill's own may differ a little.
    private IEnumerable<AgentDanger> BossDangers(int i, BossState boss, double now)
    {
        if (boss.Current is not { } cast || cast.HitTimes.Where(t => t > now).Select(t => (double?)t).Min() is not double at) yield break;
        var (move, from, to, wait) = (cast.Move, cast.From, cast.Body?.Landing ?? cast.At, at - now);
        switch (move.Shape)
        {
            case BossShape.Melee: yield return Circle(from.X, from.Y, MonsterReach(i) + DodgeSlack, wait); break;
            case BossShape.Circle: yield return Circle(to.X, to.Y, move.RadiusCells + AreaSlack, wait); break;
            case BossShape.Cone: yield return new("cone", from.X, from.Y, to.X, to.Y, move.RadiusCells + AreaSlack, Math.Round(wait, 2), Angle: move.AngleDegrees); break;
            case BossShape.Line: yield return Flight(from.X, from.Y, to.X - from.X, to.Y - from.Y, move.RadiusCells, move.WidthCells + AreaSlack, wait, 0); break;
            case BossShape.Projectile: yield return Flight(from.X, from.Y, to.X - from.X, to.Y - from.Y, move.RadiusCells, move.WidthCells, wait, Math.Max(1, move.SpeedCells)); break;
        }
    }

    // How far a monster strikes from: its throw's range, else its swing's.
    private double AgentReach(int i) => _monsters[i].Ranged?.Reach ?? (_monsters[i].Attack is null ? 0 : Math.Round(MonsterReach(i) + DodgeSlack, 1));

    /// <summary>The socketed skills whose minions take a command. The sceptre's is not on the client's bar.</summary>
    public IReadOnlyList<uint> AgentCommands
    {
        get { lock (_lock) return [.. _activePersistent.Where(a => a.Key != SceptreSlot && a.Value.Info.Kind == Poe2SkillKinds.Kind.PersistentMinion).Select(a => a.Value.SkillId)]; }
    }

    /// <summary>Whether an offering is up.</summary>
    public bool AgentOffered(double now) { lock (_lock) return _offerings.Any(o => o.Until > now); }

    /// <summary>The nearest skeleton an offering could take.</summary>
    public (int X, int Y)? AgentSkeleton(double now)
    {
        lock (_lock)
        {
            var at = Walk.Cell(now);
            return PickSkeleton(at, now) is { } skeleton ? MinionCell(skeleton, now) : null;
        }
    }
}
