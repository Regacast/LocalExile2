using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Unearth as a socketed gem: its cast time and cost, its own damage and its raise.</summary>
public class UnearthPoe2Tests
{
    const uint Skill = InstanceGemsPoe2.FirstGemSkillId;
    const double CastSeconds = 0.95;

    static Poe2Monster Monster(string id, ushort row, int x, uint life)
    {
        var variety = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 0);
        return new Poe2Monster(variety.Id, row, 2, new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents,
            Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]), variety, null, new Poe2Monsters.Attack(5, 5, 1000, 6, 21391, 26777));
    }

    static InstanceSessionPoe2 Session(int mana, params (int X, uint Life)[] monsters)
    {
        var gem = new Poe2Gems.Gem("Metadata/Items/Gem/SkillGemUnearth", 3951, "Unearth", 2721096530, 389, 390, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(332, "UnearthPlayer", 928848927, "unearth", "Unearth", Minion: true, CastMs: 950, Types: ["Spell", "Physical", "Area", "Minion"],
                Sets: [new Poe2Gems.StatSet("UnearthPlayer", ["is_area_damage"], new Dictionary<string, int>
                    { ["active_skill_base_area_of_effect_radius"] = 60, ["bone_cone_angle"] = 40, ["base_skill_effect_duration"] = 15000 })]),
            [new Poe2Gems.Level(1, 11952, [15118], new Poe2Gems.Combat(0, 0, [], Mana: 7, MinionLevel: 2, MinionLimit: 8, DurationMs: 15000,
                Sets: [new Poe2Gems.LevelSet(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["physical"] = (5, 5) }, new Dictionary<string, int>())]))]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(3951, 1, 0)];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: (uint)mana, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [.. monsters.Select(m => Monster(m.Life == 0 ? "Metadata/Monsters/Zombies/Corpse" : "Metadata/Monsters/Zombies/Live", 1735, m.X, m.Life))],
            gems: gems, gemTable: table, minionAt: _ => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 40), random: new Random(1));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static readonly byte[] East = Convert.FromHexString("01A500" + Skill.ToString("X8") + "0400FF00" + "0000000A" + "00000000");
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    // The player's own actions (0x1c8), not the monsters'.
    static int Casts(IEnumerable<byte[]> sent) => sent.Count(m => (ushort)(m[0] << 8 | m[1]) == InstanceSkillsPoe2.ActionStartedId
        && (uint)(m[2] << 24 | m[3] << 16 | m[4] << 8 | m[5]) == 0x1000);

    [Fact]
    public void It_damages_what_is_in_front_without_a_corpse()
    {
        var session = Session(100, (220, 1000), (180, 1000), (270, 1000));
        session.Handle(East, 0);
        session.Handle(LetGo, 0.05);
        session.Tick(CastSeconds);

        Assert.True(session.MonsterLife(0) < 1000, "20 cells in front");
        Assert.Equal(1000, session.MonsterLife(1));     // behind
        Assert.Equal(1000, session.MonsterLife(2));     // past the end of the cone
        Assert.Empty(session.MinionIds);
    }

    [Fact]
    public void It_raises_the_corpse_and_hits_the_living_with_one_cast()
    {
        var session = Session(100, (210, 0), (220, 1000));
        session.Handle(East, 0);
        session.Handle(LetGo, 0.05);
        session.Tick(CastSeconds);

        Assert.Single(session.MinionIds);
        Assert.True(session.MonsterLife(1) < 1000);
    }

    // The client repeats the use about every 0.2 s: each restarted the cast and cost its mana.
    [Fact]
    public void Repeated_uses_wait_for_the_cast_and_cost_its_mana_once()
    {
        var session = Session(100, (220, 1000));
        int casts = 0;
        for (int k = 0; k < 4; k++)
        {
            casts += Casts(session.Tick(k * 0.2)) + Casts(session.Handle(East, k * 0.2));
            session.Handle(LetGo, k * 0.2 + 0.05);
        }

        Assert.Equal(1, casts);
        Assert.InRange(session.PlayerMana, 93, 96);     // one cast's 7, less what comes back meanwhile
        session.Tick(CastSeconds - 0.01);
        Assert.True(session.MonsterLife(0) < 1000, "the first cast was not cut short");
    }

    [Fact]
    public void A_held_button_casts_again_and_again()
    {
        var session = Session(100, (220, 1000));
        int casts = Casts(session.Handle(East, 0));
        for (int step = 1; step <= 300; step++) casts += Casts(session.Tick(step / 100.0));

        Assert.Equal(4, casts);                         // at 0, 0.95, 1.9 and 2.85
    }

    [Fact]
    public void Without_the_mana_nothing_is_cast()
    {
        var session = Session(5, (220, 1000));
        Assert.Equal(0, Casts(session.Handle(East, 0)));
        session.Tick(CastSeconds);
        Assert.Equal(1000, session.MonsterLife(0));
    }
}
