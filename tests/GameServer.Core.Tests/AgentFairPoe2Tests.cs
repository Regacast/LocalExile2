using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Fair play: what the feed keeps to itself (InstanceSessionPoe2.AgentFair.cs).</summary>
public class AgentFairPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly ushort Grelwood = Poe2Areas.ById("G1_4")!.Hash;

    static Poe2Monster Zombie(int x, int y) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
        new MonsterObjectPoe2(x, y, 20, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, MonsterObjectPoe2.BaseComponents, Name: "Risen Guard", MaxAgroRange: 1));

    // A wall runs along y = 220, with the ground open on both sides of it.
    static InstanceSessionPoe2 Session(AgentSight? sight, int x = 200, IReadOnlyCollection<string>? flags = null, string area = "G1_2", params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(x, 200, 58, Mana: 30, Name: "Tinker", Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            exits: [new AreaTransitionObjectPoe2(400, 200, Grelwood)], monsters: monsters, random: new Random(1),
            walkable: (cx, cy) => cx is >= 100 and <= 500 && cy is >= 150 and <= 260 and not (>= 219 and <= 221), questFlags: flags, area: Poe2Areas.ById(area)) { AgentSight = sight };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void Monsters_behind_a_wall_or_off_the_screen_are_not_told()
    {
        Poe2Monster[] monsters = [Zombie(230, 200), Zombie(200, 240), Zombie(290, 200)];

        Assert.Equal([30.0], Session(new(), monsters: monsters).AgentView(0, 120)!.Monsters.Select(m => m.Distance));
        Assert.Equal([30.0, 40.0, 90.0], Session(null, monsters: monsters).AgentView(0, 120)!.Monsters.Select(m => m.Distance));
    }

    [Fact]
    public void An_exit_is_told_once_it_was_near_and_known_at_the_next_visit()
    {
        var sight = new AgentSight();

        Assert.Empty(Session(sight).AgentView(0, 120)!.Exits);
        Assert.Single(Session(sight, x: 350).AgentView(0, 120)!.Exits);
        Assert.Single(Session(sight).AgentView(0, 120)!.Exits);
        Assert.Empty(Session(new()).AgentView(0, 120)!.Exits);
    }

    [Fact]
    public void A_camp_is_known_from_the_start() => Assert.Single(Session(new(), area: "G1_town").AgentView(0, 120)!.Exits);

    [Fact]
    public void The_ground_is_told_as_far_as_the_screen()
    {
        Assert.Equal(141, Session(new()).AgentMapView(0, 150)!.Rows.Count);
        Assert.Equal(301, Session(null).AgentMapView(0, 150)!.Rows.Count);
    }

    [Fact]
    public void Of_the_quest_flags_only_a_players_own_are_told()
    {
        string[] flags = ["Visited-G1_2", "GrimTangleRootsUnblocked", "SomethingTheServerCounts"];
        var view = Session(new(), flags: flags).AgentView(0, 120)!;

        Assert.True(view.Fair);
        Assert.Equal(["GrimTangleRootsUnblocked", "Visited-G1_2"], view.QuestFlags);
        Assert.Contains("SomethingTheServerCounts", Session(null, flags: flags).AgentView(0, 120)!.QuestFlags);
    }

    // One that throws at the player, or hits it, as soon as it can.
    static Poe2Monster Fighter(int x, int y, bool throws) => new("Metadata/Monsters/Test/" + (throws ? "Thrower" : "Hitter"), 1736, 2, new MonsterObjectPoe2(x, y, 20, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety("Metadata/Monsters/Test/" + (throws ? "Thrower" : "Hitter"), 1736, MonsterObjectPoe2.BaseComponents, Name: "Fighter", MovementSpeed: 40, MaxAgroRange: 100, MaximumAttackDistance: 11),
        Attack: throws ? null : new(1, 1, 1500, 11, 21391, 26777), Ranged: throws ? new(1, 1, 3000, 60, 21391, 26777, Projectile: new("Spit", 45, 3)) : null);

    static IEnumerable<AgentSnapshot> Watched(InstanceSessionPoe2 session, double seconds)
    {
        for (double now = 0; now < seconds; now += InstanceSessionPoe2.FrameMs / 1000.0)
        {
            session.Tick(now);
            yield return session.AgentView(now, 120)!;
        }
    }

    [Fact]
    public void A_blow_is_told_once_it_is_seen_coming_and_a_kinds_reach_and_speed_from_then_on()
    {
        var sight = new AgentSight();
        var fighting = Session(sight, monsters: Fighter(240, 200, throws: false));
        var first = Assert.Single(fighting.AgentView(0, 120)!.Monsters);
        Assert.Equal((AgentKinds.Speed, AgentKinds.Reach), (first.Speed, first.Reach));

        var coming = Watched(fighting, 4).ToList();
        var struck = coming.FindIndex(v => v.Dangers.Count > 0);
        Assert.True(struck > 0);
        Assert.Equal((40, AgentKinds.Reach), (coming[struck - 1].Monsters[0].Speed, coming[struck - 1].Monsters[0].Reach));
        double reach = coming[struck].Monsters[0].Reach;
        Assert.True(reach > 11);

        // The next one of its kind is known, in another area too.
        var known = Session(new() { Kinds = sight.Kinds }, monsters: Fighter(240, 200, throws: false)).AgentView(0, 120)!;
        Assert.Equal((40, reach), (known.Monsters[0].Speed, known.Monsters[0].Reach));
    }

    [Fact]
    public void A_throw_from_off_the_screen_is_told_when_the_shot_is_on_it()
    {
        static bool Seen(AgentDanger d) => d.X <= 240;
        var all = Watched(Session(null, monsters: Fighter(250, 200, throws: true)), 4).SelectMany(v => v.Dangers).ToList();
        var fair = Watched(Session(new(40), monsters: Fighter(250, 200, throws: true)), 4).ToList();
        Assert.Contains(all, d => !Seen(d));
        Assert.All(fair, v => Assert.Empty(v.Monsters));
        Assert.Equal(all.Count(Seen), fair.Sum(v => v.Dangers.Count));
        Assert.True(all.Any(Seen) && fair.SelectMany(v => v.Dangers).All(Seen));
    }

    /// <summary>The planner waits for these: without them a player who has done the deed would be sent to do it again.</summary>
    [Theory]
    [InlineData("Act4BossDefeated")]
    [InlineData("NobleTerracesBossDefeated")]
    [InlineData("ElwynianDoorSequenceSeen")]
    [InlineData("AsalasNightmareBossKilled")]
    [InlineData("DoryaniNightmareBossKilled")]
    [InlineData("TavakaiNightmareBossKilled")]
    [InlineData("Act6OrianaBossDefeated")]
    public void The_deeds_of_act_5_and_the_interludes_are_a_players_own(string flag) =>
        Assert.Contains(flag, Session(new(), flags: [flag]).AgentView(0, 120)!.QuestFlags);
}
