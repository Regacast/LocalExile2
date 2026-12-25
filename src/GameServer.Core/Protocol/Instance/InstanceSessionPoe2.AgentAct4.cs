using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Omniphobia before it comes: where Freya's nightmare begins once the player is near.
    private void AgentAct4Places(Action<uint, string, string, string, int, int, bool> add)
    {
        if (Nightmare() is var (freya, boss))
            add(MonsterId(boss), "boss", _monsters[boss].Variety?.Name ?? "Omniphobia", Poe2Act4Quests.Omniphobia, freya.GridX, freya.GridY, true);
    }
}
