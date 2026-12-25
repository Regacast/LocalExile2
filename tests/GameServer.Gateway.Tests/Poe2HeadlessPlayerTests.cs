using System.Net;
using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The player without a client (Game_POE2_HEADLESS=1): agent commands played as the client's own messages.</summary>
public class Poe2HeadlessPlayerTests
{
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    double now;

    static Poe2Monster Zombie(int x, uint life, int damage = 1) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, MonsterObjectPoe2.BaseComponents,
            Name: "Risen Guard", MovementSpeed: 20, MaxAgroRange: 60, MaximumAttackDistance: 6),
        Attack: new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777));

    (InstanceSessionPoe2 Session, Poe2HeadlessPlayer Player) Start(IReadOnlyList<AreaTransitionObjectPoe2>? exits = null, params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 30, Skills: Poe2StartingSkills.For(Warrior)),
            walkable: (x, y) => x is >= 100 and <= 300 && y is >= 150 and <= 250, monsters: monsters, exits: exits, random: new Random(1));
        var player = new Poe2HeadlessPlayer(session, Poe2StartingSkills.UnarmedAttackMs / 1000.0);
        player.Enter(now);
        Assert.True(session.InWorld);
        return (session, player);
    }

    void Run(Poe2HeadlessPlayer player, double seconds)
    {
        for (double end = now + seconds; now < end;) player.Frame(now += Frame);
    }

    [Fact]
    public void It_walks_while_a_direction_is_held_and_stops_at_a_zero_one()
    {
        var (session, player) = Start();
        Assert.Null(player.Act(new(Move: [1, 0])));
        Run(player, 1);
        var at = session.Walk.Cell(now);
        Assert.InRange(at.X, 230, 240);
        Assert.Equal(200, at.Y);

        player.Act(new(Move: [0, 0]));
        Run(player, Frame);
        at = session.Walk.Cell(now);
        Run(player, 1);
        Assert.Equal(at, session.Walk.Cell(now));
    }

    [Fact]
    public void A_held_attack_kills_the_monster_under_the_aim_at_the_weapons_own_rate()
    {
        var (session, player) = Start(null, Zombie(205, 1000));
        player.Act(new(Attack: true, Aim: [5, 0]));
        Run(player, 6);
        // 606 ms a punch and at most 8 damage: never faster than the client could.
        Assert.InRange(session.MonsterLife(0), 1000 - 10 * 8, 999);

        player.Act(new(Attack: false));
        Run(player, 1);
        int life = session.MonsterLife(0);
        Run(player, 2);
        Assert.Equal(life, session.MonsterLife(0));
    }

    // Rolling Slam level 1 as gems.json has it, with its mana.
    static readonly Poe2Gems Slam = new([new("Metadata/Items/Gems/SkillGemRollingSlam", 589, "Rolling Slam", 984173153, 440, 204, 1,
        Poe2Gems.SkillKind, 1, 100, 0, 0, new Poe2Gems.Effect(175, "RollingSlamPlayer", 840600159, "rolling_slam", "Rolling Slam"),
        [new Poe2Gems.Level(1, 6113, [7797, 7837, 7877], new Poe2Gems.Combat(1000, 20, [new(-2500, 14), new(5000, 18)], Mana: 8))])], []);

    [Theory]
    [InlineData(2, 48u, true)]
    [InlineData(1, 48u, false)]
    [InlineData(2, 5u, false)]
    public void It_slams_a_group_when_it_has_the_mana(int zombies, uint mana, bool slams)
    {
        var basic = Poe2StartingSkills.For(Warrior);
        int[] gems = [Poe2Gems.Encode(589, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: mana, ClassRow: Warrior.Index,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(Slam, gems, InstanceGemsPoe2.HandOf(basic))]),
            monsters: [.. new[] { Zombie(205, 1000), Zombie(196, 1000) }.Take(zombies)], random: new Random(1), gems: gems, gemTable: Slam);
        var player = new Poe2HeadlessPlayer(session, Poe2StartingSkills.UnarmedAttackMs / 1000.0);
        player.Enter(now);
        player.Act(new(Attack: true, Aim: [5, 0]));
        Run(player, 1.7);
        Assert.InRange(session.MonsterLife(0), 900, 999);
        Assert.Equal(slams, zombies > 1 && session.MonsterLife(1) < 1000);
    }

    [Fact]
    public void A_dodge_rolls_the_way_it_is_told()
    {
        var (session, player) = Start();
        player.Act(new(Dodge: [0, 1]));
        Run(player, 1.5);
        var at = session.Walk.Cell(now);
        Assert.Equal(200, at.X);
        Assert.InRange(at.Y, 210, 249);
    }

    [Fact]
    public void A_dead_player_does_nothing_until_it_respawns()
    {
        var (session, player) = Start(null, Zombie(204, 1000, damage: 500));
        Run(player, 15);
        Assert.True(session.PlayerLife <= 0);
        player.Act(new(Move: [1, 0]));
        var at = session.Walk.Cell(now);
        Run(player, 1);
        Assert.Equal(at, session.Walk.Cell(now));

        player.Act(new(Respawn: true));
        Run(player, Frame);
        Assert.True(session.PlayerLife > 0);
    }

    [Fact]
    public void Walking_into_an_exit_leaves_the_area()
    {
        ushort camp = Poe2Areas.ById("G1_town")!.Hash;
        var (session, player) = Start([new AreaTransitionObjectPoe2(240, 200, camp)]);
        player.Act(new(Move: [1, 0]));
        Run(player, 2);
        Assert.Equal(camp, session.LeavingTo);
        Assert.True(session.LeaveAcknowledged);
    }

    [Fact]
    public void Bad_commands_are_refused()
    {
        var (_, player) = Start();
        Assert.NotNull(player.Act(new(Move: [1])));
        Assert.NotNull(player.Act(new(Move: [int.MinValue, 0])));
        Assert.NotNull(player.Act(new(Aim: [double.NaN, 0])));
        Assert.NotNull(player.Act(new(Flask: 3)));
        for (int i = 0; i < 16; i++) Assert.Null(player.Act(new(Flask: 1)));
        Assert.NotNull(player.Act(new(Flask: 1)));
    }
}
