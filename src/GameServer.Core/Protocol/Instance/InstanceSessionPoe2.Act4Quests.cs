using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The Act 4 quest pieces a table alone cannot carry out (Poe2Act4Quests): Freya Hartlin's nightmare and the ancestors' portal.
public sealed partial class InstanceSessionPoe2
{
    private bool Act4WayClosed(ushort destination) => LaterActsQuests && Poe2Act4Quests.Closed(_area?.Id, destination, _questFlags);

    // Where the nightmare waits: Freya and the boss kept back for her, or null when there is none to survive (now).
    private (ServerObjectPoe2 Freya, int Boss)? Nightmare()
    {
        if (!LaterActsQuests || !Poe2Act4Quests.NightmareDue(_questFlags)) return null;
        var boss = DormantOf(Poe2Act4Quests.Omniphobia);
        var freya = Array.Find(_objects, o => string.Equals(o.TypePath, Poe2Act4Quests.Freya, StringComparison.OrdinalIgnoreCase));
        return boss.Count > 0 && freya is not null ? (freya, boss[0]) : null;
    }

    // Freya has been shown the spikes and the player is by her: the spikes are used and Omniphobia comes out of the mists. So it
    // does again on a later visit, until it is dead. Without its variety in the data nothing starts, and the spikes are kept.
    private IEnumerable<byte[]> NightmareTick(double now)
    {
        if (_playerLife <= 0 || Nightmare() is not var (freya, boss)) yield break;
        var at = Walk.Cell(now);
        if (Distance((freya.GridX, freya.GridY), at) > Poe2Act4Quests.NightmareRadius) yield break;
        // Beside her, where there is ground: she stands in the middle of the blocked mists.
        var cell = at;
        for (int r = 0; r <= 8 && cell == at; r++)
            foreach (var (dx, dy) in ((int, int)[])[(r, 0), (-r, 0), (0, r), (0, -r)])
                if (WalkableCell(freya.GridX + dx, freya.GridY + dy)) { cell = (freya.GridX + dx, freya.GridY + dy); break; }
        foreach (var m in SetQuestFlags([Poe2Act4Quests.NightmareStarted])) yield return m;
        foreach (var m in WakeDormant(boss, cell, now)) yield return m;
    }
}
