using System.Text.Json;
using System.Text.Json.Serialization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Saves;
using GameServer.Core.World;

/// <summary>What the headless character takes from one area to the next, as Auth keeps it for a client's character.</summary>
internal sealed record Poe2HeadlessCharacter(CharacterClass Class, uint Experience = 0, uint Gold = 0, IReadOnlyList<SavedItem>? Items = null,
    IReadOnlyCollection<string>? QuestFlags = null, IReadOnlyCollection<string>? Waypoints = null, IReadOnlyCollection<int>? Passives = null,
    IReadOnlyCollection<int>? Gems = null, IReadOnlyList<int>? SkillSlots = null, byte WeaponSet = 0)
{
    // As the Gateway keeps it for a client's character: a stock outlives the visit to the camp.
    [JsonIgnore] public Poe2VendorStocks VendorStocks { get; } = new();
    /// <summary>The quest items it left on the ground, per area instance. Not in the save: a run that goes on from it has new instances,
    /// where what gave the item can give it again.</summary>
    [JsonIgnore] public Dictionary<string, IReadOnlyList<GroundQuestItem>> QuestItemsLeft { get; } = [];
    public int Level => Math.Max(1, Poe2Experience.LevelStarts.Count(start => start <= Experience));
}

/// <summary>A headless run: the character, where it is, its deaths and its time in each act. With a save file it is written at
/// every area change and every half minute, and a run can go on from it (Game_POE2_HEADLESS_SAVE, Game_POE2_HEADLESS_RESUME=1).
/// The file is this character's own: nothing of it goes to Auth or the client's saves.</summary>
internal sealed class Poe2HeadlessRun(Poe2HeadlessCharacter character, string area, string? save = null, string? testStart = null)
{
    internal const int Version = 1;
    public const double SaveSeconds = 30;

    // Gear is a list of whole items: the file stays readable, but not one line per number.
    static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() } };

    sealed record File(int Version, string? TestStart, string Area, int Deaths, Dictionary<string, double> SecondsByAct, Poe2HeadlessCharacter Character);

    public Poe2HeadlessCharacter Character { get; set; } = character;
    /// <summary>The area it is in or on its way to (WorldAreas Id).</summary>
    public string Area { get; set; } = area;
    /// <summary>What a test start gave the character; null for a campaign played from its beginning.</summary>
    public string? TestStart { get; } = testStart;
    public int Deaths { get; set; }
    public Dictionary<string, double> SecondsByAct { get; private init; } = [];

    public void Played(int act, double seconds)
    {
        string key = act.ToString(System.Globalization.CultureInfo.InvariantCulture);
        lock (SecondsByAct) SecondsByAct[key] = SecondsByAct.GetValueOrDefault(key) + seconds;
    }

    // The feed reads it on its own thread.
    public AgentRun View()
    {
        lock (SecondsByAct) return new(TestStart, Deaths, SecondsByAct.ToDictionary(s => s.Key, s => Math.Round(s.Value, 1)), save);
    }

    /// <summary>Writes the save, if the run has one. A write that fails is said and costs nothing: the last one stays.</summary>
    public void Save()
    {
        if (save is null) return;
        try { SaveFiles.Write(save, JsonSerializer.Serialize(new File(Version, TestStart, Area, Deaths, SecondsByAct, Character), Json)); }
        catch (Exception e) { Console.WriteLine($"[headless] not saved: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>The run a save holds. Throws <see cref="InvalidDataException"/> with what is wrong with the file.</summary>
    public static Poe2HeadlessRun Load(string path)
    {
        try
        {
            var file = SaveFiles.Load<File>(path, Json) ?? throw new InvalidDataException($"no save {path}");
            if (file.Version != Version) throw new InvalidDataException($"{path} is a save of version {file.Version}, this server reads {Version}");
            if (file.Character is null || file.Area is null) throw new InvalidDataException($"{path} is no save of a headless character");
            return new(file.Character, file.Area, path, file.TestStart) { Deaths = file.Deaths, SecondsByAct = file.SecondsByAct ?? [] };
        }
        catch (UnreadableSaveException e) { throw new InvalidDataException(e.Message, e); }
    }
}
