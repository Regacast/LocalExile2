using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The headless run from area to area with its save, on made-up areas.</summary>
[Collection(nameof(LaterActsPoe2Tests))]   // both change the served areas
public class Poe2HeadlessRunTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("headless-run").FullName;
    string Save => Path.Combine(_folder, "run.save.json");

    public Poe2HeadlessRunTests()
    {
        Poe2Areas.ServeLaterActs([new("G2_town", 0x2000, 16, ["G2_1", "G2_2"], Town: true, Act: 2), new("G2_1", 0x2001, 16, ["G2_town"], Act: 2), new("G2_2", 0x2002, 17, ["G2_town"], Act: 2)]);
        Poe2Travel.Current = new("G2_town", [new(0, "G2_1"), new(1, "G2_2")]);
        Poe2Travel.Enabled = true;
    }

    public void Dispose()
    {
        Poe2Areas.ServeLaterActs([]);
        (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        Poe2Travel.Parked.Clear();
        Directory.Delete(_folder, true);
    }

    static readonly byte[] Floor = [.. Enumerable.Repeat((byte)1, 400 * 400)];
    static ServerLevelsPoe2.AreaData Level() => new("generated", Floor, 400, 400, [], new Dictionary<string, int>());

    // Plays until the check holds, then stops the run.
    static async Task<Poe2HeadlessRun> Play(Poe2HeadlessRun run, Func<string, uint, ServerLevelsPoe2.AreaData> load, Func<AgentSnapshot, Func<Poe2AgentCommand, string?>, bool> step)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Poe2AgentFeed.Source? feed = null;
        var play = Program.PlayPoe2Headless(run, new Random(1), (area, seed) => Task.FromResult(load(area, seed)), source => feed = source, stop.Token);
        bool done = false;
        while (!done && !play.IsCompleted)
        {
            await Task.Delay(20);
            if (feed?.State(100) is { Leaving: false } state) done = step(state, feed.Act!);
        }
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => play);
        Assert.True(done);
        return run;
    }

    [Fact]
    public async Task A_run_is_saved_at_every_area_change_and_goes_on_from_its_save()
    {
        var character = new Poe2HeadlessCharacter(CharacterClass.Witch, Gold: 70, QuestFlags: ["IronCountKilled"], Waypoints: ["G1_town"], Passives: [4739],
            Items: [new(1, 2, 3, 0x1234, 1, 10, 2, Mods: [new(7, [3, 4])])]);
        await Play(new(character, "G2_town", Save), (_, _) => Level(), (state, act) =>
        {
            if (state.Area.Id == "G2_2") return true;
            act(new(Travel: "G2_2"));
            return false;
        });

        var saved = Poe2HeadlessRun.Load(Save);
        Assert.Equal(("G2_2", null, 70u, CharacterClass.Witch), (saved.Area, saved.TestStart, saved.Character.Gold, saved.Character.Class));
        Assert.Superset(new HashSet<string> { "G1_town", "G2_town" }, new HashSet<string>(saved.Character.Waypoints!.Append("G2_town")));
        Assert.Contains("IronCountKilled", saved.Character.QuestFlags!);
        Assert.Equal([4739], saved.Character.Passives!);
        Assert.True(saved.SecondsByAct["2"] > 0);
        // Beside the save only the version before it.
        Assert.Equal(["run.save.json", "run.save.json.bak"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());

        await Play(saved, (_, _) => Level(), (state, _) => state.Area.Id == "G2_2" && state.Run!.SecondsByAct["2"] > 0);
    }

    [Fact]
    public async Task An_area_that_cannot_be_made_leads_back_and_is_closed()
    {
        await Play(new(new(CharacterClass.Witch), "G2_town"), (area, _) => area == "G2_2" ? throw new InvalidDataException("overlap") : Level(), (state, act) =>
        {
            Assert.NotEqual("G2_2", state.Area.Id);
            if (state.Closed.Contains("G2_2")) return !state.Travel.Any(t => t.Area == "G2_2");
            act(new(Travel: "G2_2"));
            return false;
        });
    }

    [Fact]
    public async Task A_save_in_an_area_that_cannot_be_made_goes_to_the_acts_town()
    {
        await Play(new(new(CharacterClass.Witch), "G2_2"), (area, _) => area == "G2_2" ? throw new InvalidDataException("overlap") : Level(),
            (state, _) => state.Area.Id == "G2_town");
    }

    [Fact]
    public void A_file_that_is_no_save_says_so_and_is_left_alone()
    {
        Assert.Throws<InvalidDataException>(() => Poe2HeadlessRun.Load(Save));
        foreach (string text in new[] { "{", "{}", """{"Version":99}""" })
        {
            File.WriteAllText(Save, text);
            Assert.Throws<InvalidDataException>(() => Poe2HeadlessRun.Load(Save));
            Assert.Equal(text, File.ReadAllText(Save));
        }
    }
}
