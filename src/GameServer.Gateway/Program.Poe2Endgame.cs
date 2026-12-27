using System.Runtime.CompilerServices;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

// The PoE2 endgame (PORTING-POE2.md, wave 105): env Game_POE2_ENDGAME=1 serves The Ziggurat Refuge and the endgame maps
// (Poe2EndgameData from the game's WorldAreas, EndgameMaps, EndgameMapLocations, EndgameMapBiomes and MapTiers), each
// character's Atlas (Poe2Atlas, saved with "set_atlas"), the waystone runs and the map objectives (Poe2Endgame,
// InstanceSessionPoe2.Endgame.cs). Off by default: none of it has been seen live. Game_POE2_ENDGAME_OPEN=1 opens the hub to
// any character (a test aid; otherwise the campaign's flags open it).
partial class Program
{
    internal static readonly bool Poe2EndgameOn = Environment.GetEnvironmentVariable("Game_POE2_ENDGAME") == "1";

    // Optional map tables supplement whichever campaign tables were enabled. Keep campaign rows on shared IDs.
    internal static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2EndgameVarieties(
        IReadOnlyDictionary<string, Poe2Monsters.Variety> campaign, string path = Poe2Monsters.EndgamePath, bool? on = null)
    {
        if (!(on ?? Poe2EndgameOn) || ReadMapTable(path, Poe2Monsters.Load) is not { Count: > 0 } maps) return campaign;
        var merged = Poe2Monsters.WithLater(campaign, maps);
        Console.WriteLine($"[gateway] Game_POE2_ENDGAME: {merged.Count - campaign.Count} additional monster varieties");
        return merged;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> Poe2EndgamePacks(
        IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> campaign, string path = Poe2MonsterPacks.EndgamePath,
        bool? on = null)
    {
        if (!(on ?? Poe2EndgameOn) || ReadMapTable(path, Poe2MonsterPacks.Load) is not { Count: > 0 } maps) return campaign;
        var merged = Poe2MonsterPacks.WithLater(campaign, maps);
        Console.WriteLine($"[gateway] Game_POE2_ENDGAME: packs for {merged.Count - campaign.Count} additional areas");
        return merged;
    }

    // An unreadable supplement must not fault the shared Lazy<T> for every campaign session.
    static IReadOnlyDictionary<string, T>? ReadMapTable<T>(string path, Func<string, IReadOnlyDictionary<string, T>> load)
    {
        try { return load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                   or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException
                                   or IndexOutOfRangeException)
        {
            Console.WriteLine($"[gateway] Game_POE2_ENDGAME: ignoring {Path.GetFileName(path)} ({e.GetType().Name})");
            return null;
        }
    }

    // A test aid, not a game rule: env Game_POE2_ENDGAME_LEVEL (1-100, with the endgame on) makes an entering character that
    // is below that level one that has done the campaign: the level, the flags that open the hub, and the campaign's passive
    // points and spirit. It is saved, so it happens once per character; nothing is taken back without it. With the hub's
    // added people (Game_POE2_FREE_VENDORS=1) a character of any level also gets what Balbala's ascendancy window needs.
    static readonly int Poe2EndgameLevel =
        int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_ENDGAME_LEVEL"), out int level) && level is >= 1 and <= 100 ? level : 0;

    static async Task<Poe2Ticket> RaiseToEndgame(string remote, uint id, Poe2Ticket ticket)
    {
        if (!Poe2Endgame.Enabled || ticket.CharacterId is null) return ticket;
        string[] trials = Poe2FreeVendors.Enabled ? [.. Poe2FreeVendors.TrialsDone.Except(ticket.QuestFlags)] : [];
        if (trials.Length > 0)
        {
            string[] all = [.. ticket.QuestFlags, .. trials];
            if (await InstanceControl.CallAsync(new ControlRequest { Op = "set_quest_flags", Ticket = id, Flags = [.. all] }) is { Ok: false } no)
                Console.WriteLine($"[gateway] {remote} {ticket.Character} without the trials' flags: {no.Error ?? "no answer"}");
            else
            {
                Console.WriteLine($"[gateway] {remote} {ticket.Character} given the trials' ascendancy points: {string.Join(", ", trials)}");
                ticket = ticket with { QuestFlags = all };
            }
        }
        if (ticket.Level >= Poe2EndgameLevel) return ticket;
        uint experience = Math.Max(ticket.Experience, Poe2Experience.ExperienceFor(Poe2EndgameLevel));
        if (Poe2EndgameLevel > 1 && experience == 0)
        {
            Console.WriteLine($"[gateway] {remote} Game_POE2_ENDGAME_LEVEL: no experience table, {ticket.Character} stays at level {ticket.Level}");
            return ticket;
        }
        string[] flags = [.. ticket.QuestFlags.Concat(CampaignDone(Poe2QuestTables.Value)).Distinct(StringComparer.Ordinal)];
        // The level last: without it the next entry tries again.
        foreach (var request in new ControlRequest[]
                 {
                     new() { Op = "set_quest_flags", Ticket = id, Flags = [.. flags] },
                     new() { Op = "set_progress", Ticket = id, Experience = experience, Gold = ticket.Gold },
                     new() { Op = "set_level", Ticket = id, Level = Poe2EndgameLevel },
                 })
            if (await InstanceControl.CallAsync(request) is { Ok: false } refused)
            {
                Console.WriteLine($"[gateway] {remote} {ticket.Character} not raised to endgame: {request.Op} {refused.Error ?? "no answer"}");
                return ticket;
            }
        Console.WriteLine($"[gateway] {remote} {ticket.Character} raised from level {ticket.Level} to {Poe2EndgameLevel}, the campaign's rewards given");
        return ticket with { Level = Poe2EndgameLevel, Experience = experience, QuestFlags = flags };
    }

    /// <summary>The flags of a finished campaign that matter in the endgame: the hub's, the twelve books and their like (two
    /// passive points each, 24 as in the game) and the three spirit rewards. Not the endgame's own logbook runes, and not the
    /// rewards the player chooses one of.</summary>
    internal static IEnumerable<string> CampaignDone(Poe2Quests quests) =>
        Poe2Endgame.UnlockFlags.Concat(quests.PassiveRewards.Where(r => !r.Key.StartsWith("Logbook", StringComparison.Ordinal)
            && (r.Value.Points >= 2 || r.Value.Stats?.Any(s => s.Id == "base_spirit") == true)).Select(r => r.Key));

    static IReadOnlyList<Poe2Areas.PlacedObject> WithFreeVendors(ushort area, IReadOnlyList<Poe2Areas.PlacedObject> objects, Func<int, int, bool>? walkable) =>
        Poe2FreeVendors.Enabled && Poe2Endgame.IsHub(area) ? Poe2FreeVendors.WithVendors(objects, walkable) : objects;

    static void StartPoe2Endgame()
    {
        if (!Poe2EndgameOn) return;
        try { Console.WriteLine($"[gateway] {UsePoe2Endgame(ServerLevelsPoe2.ReadGameFile)}"); }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception)
        {
            Console.WriteLine($"[gateway] Game_POE2_ENDGAME: the game's tables could not be read ({e.GetType().Name}: {e.Message.Split('\n')[0]}); no endgame");
        }
    }

    /// <summary>Serves the endgame read through <paramref name="read"/>; the line logged.</summary>
    internal static string UsePoe2Endgame(Func<string, byte[]?> read)
    {
        if (Poe2EndgameData.Load(read) is not { } endgame) return "Game_POE2_ENDGAME: no WorldAreas or EndgameMaps in the game files; no endgame";
        Poe2Areas.ServeEndgame(endgame.Areas);
        (Poe2Endgame.Rules, Poe2Endgame.Tiers, Poe2Endgame.Enabled) = (endgame.Rules, endgame.Tiers, true);
        Poe2Endgame.OpenToAll = Environment.GetEnvironmentVariable("Game_POE2_ENDGAME_OPEN") == "1";
        var layout = Poe2Endgame.LayoutOf(1);
        return $"Game_POE2_ENDGAME: hub {endgame.Rules.Hub}, {endgame.Areas.Count} endgame areas served, {endgame.Rules.Maps.Count} maps on " +
               $"{endgame.Rules.Biomes.Count} biomes ({string.Join(", ", endgame.Rules.Biomes)}); an Atlas has {layout?.Nodes.Count} nodes" +
               (Poe2Endgame.OpenToAll ? "; the hub is open to every character (Game_POE2_ENDGAME_OPEN)" : "");
    }

    /// <summary>The character's Atlas is loaded (its save, else a new one), and in the area of its open map the map's
    /// waystone run, the instance noted for the other portals; null elsewhere or with the endgame off.</summary>
    internal static Poe2Waystones.MapRun? Poe2EndgameRun(string remote, string character, SavedAtlasPoe2? saved, ushort hash, uint seed, ulong instance)
    {
        if (!Poe2Endgame.Enabled) return null;
        var state = Poe2Endgame.StateOf(character, saved);
        if (Poe2Endgame.Entered(character, hash, seed, instance) is not { } map) return null;
        Console.WriteLine($"[gateway] {remote} endgame: {character} in node {map.Node} {map.Area} (instance {instance}), {map.Run.Describe()}; " +
                          $"{map.PortalsLeft} portals left, Atlas seed {state?.Seed}");
        return map.Run;
    }

    // Keep the accepted layout and roll together on the open map. Neither eviction from the level cache nor a second
    // random pack roll can turn a paid run into a map with no targets.
    internal sealed record PreparedMap(ServerLevelsPoe2.AreaData Layout, (int X, int Y) Entry, IReadOnlyList<Poe2Monster> Roll)
        : Poe2MapEncounter(Layout.Cells!, Layout.Width, Layout.Height, Entry, Roll);

    internal static PreparedMap? PreparedFor(string character, ushort hash, uint seed, ulong instance) =>
        Poe2Endgame.RunIn(character, hash) is { Encounter: PreparedMap prepared } map &&
            map.Seed == seed && (map.Instance == 0 || map.Instance == instance) ? prepared : null;

    static Poe2MapEncounter? PreparePoe2Map(string remote, Poe2Endgame.OpenMap map)
    {
        if (Poe2TourState.Value is not null) return null; // no monsters during a capture tour
        try
        {
            var layout = LoadPoe2Layout(map.Area, map.Seed).GetAwaiter().GetResult();
            if (layout.Source == "none" || layout.Cells is null || layout.Objects is null ||
                layout.Width <= 0 || layout.Height <= 0 || (long)layout.Width * layout.Height != layout.Cells.Length) return null;
            var (exits, objects) = Poe2Layout(remote, map.Hash, map.Seed, layout);
            var walkable = layout.Walkable!;
            var arrival = Poe2Areas.Arrival(Poe2Endgame.Hub!.Hash, exits, objects, walkable)
                ?? Poe2Travel.FallbackArrival(objects, exits, walkable);
            if (arrival is not { } spawn || !walkable(spawn.X, spawn.Y)) return null;
            var monsters = Poe2AreaMonsters(remote, map.Hash, map.Seed, objects, layout,
                [spawn, .. exits.Select(e => (e.GridX, e.GridY))], $"new-map|{map.Seed}", map.Run);
            return new PreparedMap(layout, spawn, monsters);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception or ArgumentException or OverflowException
                                   or IndexOutOfRangeException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"[gateway] {remote} could not prepare {map.Area} seed {map.Seed}: {e.GetType().Name}");
            return null;
        }
    }

    // A second portal can be taken while Auth is still assigning the first instance. Serialize the assignments
    // for this run only, and use the current instance rather than the one recorded when the portal was taken.
    static readonly ConditionalWeakTable<Poe2Waystones.MapRun, SemaphoreSlim> MapTransfers = new();

    internal static async Task<ControlResponse> TransferPoe2Map(string character, uint ticket, Poe2Endgame.OpenMap portal,
        Func<ControlRequest, Task<ControlResponse>> send)
    {
        var gate = MapTransfers.GetValue(portal.Run, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            if (Poe2Endgame.OpenOf(character) is not { } active || !ReferenceEquals(active.Run, portal.Run))
                return new() { Error = "map has been replaced" };
            var destination = await send(new()
            {
                Op = "transfer", Ticket = ticket, Area = active.Hash, Instance = active.Instance,
                New = active.Instance == 0, Seed = active.Instance == 0 ? active.Seed : 0
            });
            if (!destination.Ok) return destination;
            if (destination.Area != active.Hash || destination.Seed != active.Seed
                || Poe2Endgame.Entered(character, active.Hash, active.Seed, destination.Instance) is not { } current
                || !ReferenceEquals(current.Run, active.Run))
            {
                // Auth has already joined this instance. No client will receive its ticket to leave on disconnect.
                // Use the discarded destination's ticket so Auth can protect a newer visit to the same instance.
                if (destination.Ticket != 0 && !(await send(new() { Op = "leave", Ticket = destination.Ticket })).Ok)
                    Console.WriteLine("[gateway] could not release a superseded map assignment");
                return new() { Error = "map instance no longer matches this portal" };
            }
            return destination;
        }
        finally { gate.Release(); }
    }

    /// <summary>An endgame map the server could not generate sends the player back to the hub at once (wave 91 left 11 of
    /// the 154 maps failing); null elsewhere.</summary>
    internal static ushort? Poe2EndgameRescue(string remote, ushort hash, ServerLevelsPoe2.AreaData layout)
    {
        if (!Poe2Endgame.Enabled || layout.Source != "none" || Poe2Endgame.Hub is not { } hub || hub.Hash == hash
            || !Poe2Areas.EndgameAreas.Any(a => a.Hash == hash)) return null;
        Console.WriteLine($"[gateway] {remote} {Poe2AreaId(hash)} was not generated: back to {hub.Id}");
        return hub.Hash;
    }
}
