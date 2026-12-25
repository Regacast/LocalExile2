using GameServer.Core.Protocol.Instance;

partial class Program
{
    /// <summary>Fair play for the agent's feed, on unless Game_POE2_AGENT_FAIR=0: the server keeps to itself what a player would not
    /// know. Game_POE2_AGENT_VIEW: how many cells far a player sees.</summary>
    internal static AgentSight? Poe2AgentSight() => Environment.GetEnvironmentVariable("Game_POE2_AGENT_FAIR") == "0" ? null
        : new(int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_AGENT_VIEW"), out int view) && view > 0 ? view : AgentSight.DefaultView);
}
