using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>
/// The server's half of agent/tests/arena.py: fights of the real session against made-up packs, played by the agent as fast
/// as the machine can. AGENT_ARENA names the port; without it nothing runs. A line of JSON in, one out. The monsters' and the
/// gems' values are guesses of the right size (there is no game data here), so only two runs may be compared, not one with the game.
/// </summary>
public class Poe2HeadlessArena
{
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    sealed record Request(string Op, string? Pack = null, int Seed = 1, double Strength = 1, double Seconds = 0, int Radius = 100, Poe2AgentCommand? Command = null, bool Fair = true, bool Later = false);

    sealed record Kind(uint Life, int Damage, int AttackMs, int Reach, int Speed, int Aggro, bool Shoots = false, MonsterRarity Rarity = MonsterRarity.Normal);

    // Level 7 to 8, at the server's 50 % monster damage: against about 110 life.
    static readonly Dictionary<string, Kind> Kinds = new()
    {
        ["grunt"] = new(75, 11, 1300, 7, 22, 45), ["wolf"] = new(60, 10, 950, 7, 38, 60), ["ancient"] = new(190, 22, 1600, 8, 18, 45, Rarity: MonsterRarity.Magic),
        ["spitter"] = new(55, 11, 1500, 45, 20, 55, Shoots: true), ["leader"] = new(600, 22, 1400, 8, 24, 50, Rarity: MonsterRarity.Rare),
        ["boss"] = new(4000, 38, 1700, 12, 25, 60, Rarity: MonsterRarity.Unique),
    };

    // Packs along a hall: where each stands and who is in it.
    static readonly Dictionary<string, (int X, int Y, string[] Who)[]> Packs = new()
    {
        ["wolves"] = [(150, 100, Of("wolf", 7)), (250, 130, Of("wolf", 7)), (350, 90, Of("wolf", 9))],
        ["ancients"] = [(150, 100, Of("ancient", 4)), (215, 130, Of("ancient", 5)), (290, 85, [.. Of("ancient", 4), "leader"]), (360, 120, Of("ancient", 5))],
        ["mixed"] = [(150, 100, [.. Of("grunt", 7), .. Of("spitter", 2)]), (240, 125, [.. Of("grunt", 6), .. Of("spitter", 4)]), (340, 95, [.. Of("grunt", 9), .. Of("spitter", 3)])],
        ["swarm"] = [(170, 105, [.. Of("wolf", 9), .. Of("grunt", 8)]), (330, 100, [.. Of("wolf", 11), .. Of("grunt", 9), .. Of("spitter", 3)])],
        ["boss"] = [(200, 105, ["boss", .. Of("grunt", 4)])],
    };

    static string[] Of(string kind, int count) => [.. Enumerable.Repeat(kind, count)];

    static Poe2Monster Monster(string name, int x, int y, double strength, byte level = 8)
    {
        var k = Kinds[name];
        k = k with { Life = (uint)(k.Life * strength), Damage = (int)Math.Round(k.Damage * strength) };
        string id = "Metadata/Monsters/Arena/" + name;
        return new(id, (ushort)(1700 + Kinds.Keys.ToList().IndexOf(name)), level,
            new MonsterObjectPoe2(x, y, k.Life, MonsterObjectPoe2.BaseComponents) { Rarity = k.Rarity },
            new Poe2Monsters.Variety(id, 1736, MonsterObjectPoe2.BaseComponents, Name: name, MovementSpeed: k.Speed, MaxAgroRange: k.Aggro, MaximumAttackDistance: k.Reach),
            Attack: k.Shoots ? null : new(Math.Max(1, k.Damage * 4 / 5), k.Damage * 6 / 5, k.AttackMs, k.Reach, 21391, 26777),
            Ranged: k.Shoots ? new(k.Damage * 4 / 5, k.Damage * 6 / 5, k.AttackMs, k.Reach, 21391, 26777, Projectile: new("ArenaSpit", 45, 3)) : null);
    }

    static Poe2Monster? Minion(string id, byte level, uint life, int damage) => new(id, id == Poe2Monsters.UnearthMinion ? (ushort)1706 : (ushort)1653, level,
        new MonsterObjectPoe2(0, 0, life, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety(id, 1706, MonsterObjectPoe2.BaseComponents, Name: id[(id.LastIndexOf('/') + 1)..], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 34, MaxAgroRange: 40),
        null, new(damage - 1, damage + 1, 1000, 6, 21391, 26777));

    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";

    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand", 1,
        1, 3, 1, 0, ["Base", "Mods"], ItemClass: 8, ClassName: "Wand", Wieldable: 2, StartingClasses: [1],
        Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 6193, 7957, 5, 9]])),
        Sceptre = new("Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1", 2217, "Rattling Sceptre", 2, 2, 3, 1, 103, ["Base", "Mods"],
            ItemClass: 32, ClassName: "Sceptre", Stance: 13, Wieldable: 13, Spirit: 100, Grants: new(4289, "SummonSkeletalWarriorsPlayer", "Skeletal Warrior", 0, [[1, 1, 1, 0, 0]])),
        Life = new(Poe2Items.LesserLifeFlask, 41, "Lesser Life Flask", 3, 1, 2, 1, 0, ["Base", "Mods", "Charges", "Flask"], Flask: new(1, 50, 0, 30, 60, 10)),
        Mana = new(Poe2Items.LesserManaFlask, 42, "Lesser Mana Flask", 4, 1, 2, 1, 0, ["Base", "Mods", "Charges", "Flask"], Flask: new(2, 0, 50, 30, 60, 10));

    static Poe2Gems.Gem Gem(int row, string effect, string name, Poe2Gems.Combat combat, string[] types, int castMs = 0, Dictionary<string, int>? stats = null, bool minion = false) =>
        new("Metadata/Items/Gems/SkillGem" + name, row, name, (uint)row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, CastMs: castMs, Types: types, Sets: stats is null ? null : [new(effect, [], stats)], Minion: minion),
            [new Poe2Gems.Level(1, (uint)(7000 + row), [(uint)(8000 + row)], combat)]);

    static Poe2Gems.Combat Spell(int mana, Dictionary<string, (int, int)> hit, int chaosPerMinute = 0) => new(0, 0, [], Mana: mana,
        Sets: [new(0, new Dictionary<string, int>(), hit, chaosPerMinute == 0 ? new Dictionary<string, int>() : new Dictionary<string, int> { ["chaos"] = chaosPerMinute })]);

    static readonly Poe2Gems Table = new Poe2Gems([
        Gem(500, "ContagionPlayer", "Contagion", Spell(12, [], 250), ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 800,
            new() { ["base_skill_effect_duration"] = 5000, ["active_skill_base_area_of_effect_radius"] = 17 }),
        Gem(332, "UnearthPlayer", "Unearth", new(0, 0, [], Mana: 14, MinionLevel: 8, MinionLimit: 9, DurationMs: 15000), ["Spell", "Minion"], 950, minion: true),
        Gem(501, "EnfeeblePlayer", "Enfeeble", new Poe2Gems.Combat(0, 0, [], Mana: 52) { Stats = new Dictionary<string, int> { ["curse_delay_duration_ms"] = 1500,
            ["base_skill_effect_duration"] = 6000, ["active_skill_base_area_of_effect_radius"] = 15, ["base_skill_buff_damage_+%_final_to_apply"] = -20 } }, ["Spell"]),
        new("Metadata/Items/Gems/SkillGemEssenceDrain", 502, "Essence Drain", 502, 502, 502, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(502, "EssenceDrainPlayer", 502, "EssenceDrainPlayer", "EssenceDrainPlayer", CastMs: 800, Types: ["Spell", "Projectile", "ProjectilesFromUser", "Chaos", "DamageOverTime"],
                Sets: [new("EssenceDrainPlayer", ["base_is_projectile"], new Dictionary<string, int>()), new("EssenceDrainDotPlayer", [], new Dictionary<string, int> { ["base_skill_effect_duration"] = 4000 })]),
            [new Poe2Gems.Level(1, 7502, [8502], new(0, 0, [], Mana: 7, Sets: [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["chaos"] = (8, 16) }, new Dictionary<string, int>()),
                new(1, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(), new Dictionary<string, int> { ["chaos"] = 950 })]))]),
        Gem(503, "FlameWallPlayer", "Flame Wall", new(0, 0, [], Mana: 10, Sets: [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["fire"] = (5, 8) }, new Dictionary<string, int> { ["fire"] = 105 })]),
            ["Spell", "Area", "Fire"], 1000, new() { ["base_skill_effect_duration"] = 4500, ["wall_maximum_length"] = 50 }),
        Gem(504, "RagingSpiritsPlayer", "Raging Spirits", new(0, 0, [], MinionLevel: 8, MinionLimit: 10, DurationMs: 5000) { Spirit = 30 }, ["Persistent"], minion: true),
        new("Metadata/Items/Gem/SkillGemSkeletalWarrior", 4289, "Skeletal Warrior", 4289, 4289, 4289, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(4289, "SummonSkeletalWarriorsPlayer", 4289, null, null, Minion: true), [new Poe2Gems.Level(1, 1, [1], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
                { Spirit = 60, Stats = new Dictionary<string, int> { ["minion_base_resummon_time_ms"] = 12000, ["skill_desired_initial_amount"] = 2, ["first_X_minions_have_0_base_spirit_reservation"] = 2 } })])],
        []).WithTags(new Dictionary<int, IReadOnlyList<int>> { [503] = [Poe2SkillKinds.FireTag, Poe2SkillKinds.SpellTag] });

    // A hall 440 cells long with pillars in it.
    static bool Floor(int x, int y) => x is >= 20 and <= 440 && y is >= 40 and <= 180 && !(x % 70 is >= 0 and < 8 && y % 60 is >= 0 and < 10);

    static (InstanceSessionPoe2, Poe2HeadlessPlayer) Start(string pack, int seed, double strength, bool later = false)
    {
        var random = new Random(seed);
        var monsters = Packs[pack].SelectMany(p => p.Who.Select(who =>
        {
            int x, y;
            do (x, y) = (p.X + random.Next(-14, 15), p.Y + random.Next(-14, 15)); while (!Floor(x, y));
            return Monster(who, x, y, strength);
        })).ToArray();
        var witch = Poe2Classes.Of(CharacterClass.Witch);
        var basic = Poe2StartingSkills.For(witch, Wand);
        // The swarm meets her as most campaigns do at level 5: with Contagion alone.
        int[] gems = [Poe2Gems.Encode(500, 1, 0), .. pack == "swarm" && !later ? [] : new[] { Poe2Gems.Encode(332, 1, 1), Poe2Gems.Encode(501, 1, 2) },
            .. later ? new[] { Poe2Gems.Encode(502, 1, 3), Poe2Gems.Encode(503, 1, 4), Poe2Gems.Encode(504, 1, 5) } : []];
        var items = new[] { Wand, Sceptre, Life, Mana }.ToDictionary(i => i.Id);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(40, 110, 110, Mana: 100, ClassRow: witch.Index, Experience: 9000,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(Table, gems, InstanceGemsPoe2.HandOf(basic))]),
            walkable: Floor, monsters: monsters, random: random, gems: gems, gemTable: Table, itemTypes: items, startingFlasks: true, area: Poe2Areas.ById("G1_2"),
            levelStarts: [0, 525, 1760, 3781, 7184, 12186, 19324, 29377], minionAt: level => Minion(Poe2Monsters.UnearthMinion, level, 45, 6),
            items: [new(Poe2Equipment.Weapon1Row + 1, 0, 0, Wand.Hash, 1), new(Poe2Equipment.Offhand1Row + 1, 0, 0, Sceptre.Hash, 1)])
        { MinionOf = (id, level) => id == Warrior ? Minion(id, level, 40, 5) : id == Poe2SkillKinds.RagingSpirit ? Minion(id, level, 15, 6) : null };
        var player = new Poe2HeadlessPlayer(session);
        player.Enter(0);
        return (session, player);
    }

    [Fact]
    public void Serves_the_agents_fights()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("AGENT_ARENA"), out int port)) return;
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        client.NoDelay = true;
        using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
        using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { AutoFlush = true };
        var (session, player) = Start("wolves", 1, 1);
        double now = 0;
        while (reader.ReadLine() is { } line)
        {
            var ask = JsonSerializer.Deserialize<Request>(line, Json)!;
            object? answer = null;
            switch (ask.Op)
            {
                case "start":
                    ((session, player), now) = (Start(ask.Pack!, ask.Seed, ask.Strength, ask.Later), 0);
                    session.AgentSight = ask.Fair ? new() : null;
                    break;
                case "left":
                    var sight = session.AgentSight;
                    (session.AgentSight, answer) = (null, null);
                    answer = session.AgentView(now, 1000)!.Monsters.Count;
                    session.AgentSight = sight;
                    break;
                case "state": answer = session.AgentView(now, ask.Radius); break;
                case "map": answer = session.AgentMapView(now, ask.Radius); break;
                case "act": answer = player.Act(ask.Command!); break;
                case "step": for (double end = now + ask.Seconds - Frame / 2; now < end;) player.Frame(now += Frame); break;
            }
            writer.Write(JsonSerializer.Serialize(answer, Json) + "\n");
        }
    }
}
