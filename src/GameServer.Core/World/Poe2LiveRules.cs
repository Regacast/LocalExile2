namespace GameServer.Core.World;

/// <summary>
/// One switch for a server as close to the live game as this one can be: env <c>Game_POE2_LIVE_RULES=1</c>. It turns on
/// the rules the server already has behind their own switches (<see cref="Switches"/>; one that is set keeps its value)
/// and those of its own (<see cref="Enabled"/>, InstanceSessionPoe2.LiveRules.cs):
/// <list type="bullet">
/// <item>a player's minions take the allies' life and damage of DefaultMonsterStats, without the monsters' scale;</item>
/// <item>the passives' and the worn items' increases by damage type, on damage over time, on cast speed and on minions;</item>
/// <item>Contagion takes one enemy, grows with each spread and carries curses and other chaos damage over time;</item>
/// <item>the headless player takes an exit by a click, not by walking past it (InstanceSessionPoe2.ExitClick.cs).</item>
/// </list>
/// Several of the switches send messages no live client has been seen to take: with the game's client, try them one by one.
/// </summary>
public static class Poe2LiveRules
{
    public const string Variable = "Game_POE2_LIVE_RULES";

    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable(Variable) == "1";

    /// <summary>What the switch sets where nothing is set.</summary>
    public static readonly IReadOnlyDictionary<string, string> Switches = new Dictionary<string, string>
    {
        ["Game_POE2_COMBAT_RULES"] = "1",        // armour, evasion, block, resistances, critical hits, regeneration
        ["Game_POE2_PLAYER_AILMENTS"] = "1",     // typed monster hits, their ailments
        ["Game_POE2_MONSTER_DAMAGE"] = "100",    // the game's own damage, not half of it; the bosses' follows it
        ["Game_POE2_STUN"] = "1",                // monsters' hits stun the player
        ["Game_POE2_MONSTER_MODS"] = "1",
        ["Game_POE2_MONSTER_SKILLS"] = "1",
        ["Game_POE2_MONSTER_DEATH_ACTIONS"] = "1",
        ["Game_POE2_GROUND_EFFECTS"] = "1",
        ["Game_POE2_BOSSES"] = "1",
        ["Game_POE2_QUEST_OBJECTS"] = "1",
        ["Game_POE2_CHESTS"] = "1",
        ["Game_POE2_PASSIVE_RULES"] = "1",
        ["Game_POE2_PASSIVE_DAMAGE"] = "1",
        ["Game_POE2_ASCENDANCY"] = "1",
        ["Game_POE2_GEAR_GEM_LEVELS"] = "1",
        ["Game_POE2_CHARMS"] = "1",
        ["Game_POE2_PROGRESSION_RULES"] = "1",   // the instance keeps its monsters; the experience penalties
    };

    /// <summary>Sets <see cref="Switches"/>. Before anything reads them: they are read once.</summary>
    public static void Apply(Func<string, string?> get, Action<string, string> set)
    {
        if (get(Variable) != "1") return;
        foreach (var (name, value) in Switches)
            if (string.IsNullOrEmpty(get(name))) set(name, value);
    }
}
