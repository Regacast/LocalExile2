using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the agent feed reads of a session (InstanceSessionPoe2.AgentView.cs).</summary>
public class AgentViewPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] PunchFirst = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly Poe2Items.ItemType Gold = new("Metadata/Items/Currency/GoldCoin", 1, "Gold", 0x1234, 1, 1, 1, 1, ["Base", "Stack"], 50000);

    static Poe2Monster Zombie(int x, uint life) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, MonsterObjectPoe2.BaseComponents,
            Name: "Risen Guard", MovementSpeed: 20, MaxAgroRange: 60, MaximumAttackDistance: 6),
        Attack: new Poe2Monsters.Attack(1, 2, 1000, 7, 21391, 26777));

    static InstanceSessionPoe2 Session(int seed = 1, bool enter = true, params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(200, 200, 58, EnergyShield: 7, Mana: 30, Name: "Tinker", Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed), gold: 5, walkable: (x, y) => x is >= 150 and <= 260 && y is >= 195 and <= 205,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Gold.Id] = Gold }, area: Poe2Areas.ById("G1_2"));
        if (enter) session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void Nothing_is_shown_before_the_player_is_in_the_world()
    {
        var session = Session(enter: false);

        Assert.Null(session.AgentView(0, 100));
        Assert.Null(session.AgentMapView(0, 5));
    }

    [Fact]
    public void The_view_has_the_player_the_area_and_the_near_monsters_by_distance()
    {
        var view = Session(1, true, Zombie(240, 20), Zombie(210, 12), Zombie(400, 20)).AgentView(0, 100)!;

        Assert.Equal(("Tinker", 1, 5u, true, 200, 200), (view.Player.Name, view.Player.Level, view.Player.Gold, view.Player.Alive, view.Player.X, view.Player.Y));
        Assert.Equal((new AgentPool(58, 58), new AgentPool(30, 30), new AgentPool(7, 7)), (view.Player.Life, view.Player.Mana, view.Player.EnergyShield));
        Assert.Equal(new AgentArea("G1_2", 1, 2, false), view.Area);
        Assert.Equal([(0x1002u, "Risen Guard", 12.0, 10.0), (0x1001u, "Risen Guard", 20.0, 40.0)],
            view.Monsters.Select(m => (m.Id, m.Name, m.Life, m.Distance)));
    }

    [Fact]
    public void A_killed_monster_leaves_the_view_and_its_gold_enters_it()
    {
        for (int seed = 0; seed < 60; seed++)
        {
            var session = Session(seed, true, Zombie(203, 1));
            session.Handle(PunchFirst, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            session.Tick(1);
            var view = session.AgentView(1, 100)!;
            Assert.Empty(view.Monsters);
            if (view.Items.Count == 0) continue;
            var (id, pile) = Assert.Single(session.GroundItems);
            Assert.Equal((id, "Gold", (int)pile.Item.StackSize, pile.GridX, pile.GridY),
                view.Items.Select(i => (i.Id, i.Name, i.Stack, i.X, i.Y)).Single());
            return;
        }
        Assert.Fail("no seed dropped gold");
    }

    [Fact]
    public void The_map_is_centred_on_the_player_with_the_walls_marked()
    {
        var map = Session().AgentMapView(0, 7)!;

        Assert.Equal((193, 193, 200, 200, 15), (map.Left, map.Top, map.PlayerX, map.PlayerY, map.Rows.Count));
        Assert.All(map.Rows, (row, i) => Assert.Equal(new string(map.Top + i is >= 195 and <= 205 ? '.' : '#', 15), row));
    }

    [Fact]
    public void Reading_the_view_changes_nothing_the_client_is_sent()
    {
        static List<string> Play(bool read)
        {
            var session = Session(3, true, Zombie(230, 40), Zombie(236, 40));
            var sent = new List<string>();
            void Keep(IEnumerable<byte[]> messages, double now) => sent.AddRange(messages.Select(m => $"{now:0.000} {Convert.ToHexString(m)}"));
            for (int frame = 1; frame <= 400; frame++)
            {
                double now = frame * 0.033;
                // Walk a little, stand, and walk back while the two chase and swing.
                if (frame == 20) Keep(session.Handle(Convert.FromHexString("00630080B400000000"), now), now);
                if (frame == 40) Keep(session.Handle(Convert.FromHexString("0063000000000000"), now), now);
                if (read) for (int k = 0; k < 3; k++) { session.AgentView(now - 0.02 + k * 0.01, 200); session.AgentMapView(now, 30); }
                Keep(session.Tick(now), now);
            }
            return sent;
        }

        var plain = Play(read: false);
        Assert.True(plain.Count > 20, $"only {plain.Count} messages: the monsters did nothing");
        Assert.Equal(plain, Play(read: true));
    }
}
