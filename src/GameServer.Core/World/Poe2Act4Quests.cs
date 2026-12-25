using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Act 4 quest triggers the server carries out, as <see cref="Poe2LaterQuests"/> does Act 2's and 3's and under the same
/// switch (Game_POE2_LATER_ACTS=1). The flag names, what each tracker step waits for, and which flags the NPCs' options, the
/// items and the areas set are read from the data (QuestStates, NPCTalk, QuestItems, WorldAreas); none of it was seen on a
/// live client. The real server sets the flags below from arena controllers and quest objects this server does not play, so
/// where each one is set here is inferred: at the first thing it does see that cannot come before it.
/// </summary>
public static class Poe2Act4Quests
{
    const string M = "Metadata/Monsters/", Q = "Metadata/Items/QuestItems/Gallows/Act4/", T = "Metadata/Terrain/Gallows/Act4/";

    // ---- The Search: the spear in three pieces -----------------------------------------------------------------------

    /// <summary>
    /// The four bosses that can hold a piece of the weapon, and what the tracker reads of each. Any three do ("Witness the
    /// Hooded One claim the third piece" asks for Act4WeaponPiecesObtained2 and any one boss). In the game the Hooded One steps
    /// out of a portal after the kill and takes the piece; here the kill gives it at once.
    /// </summary>
    /// <param name="Seen">The Hooded One's visit, which hides its tracker step: one per boss, so they count the pieces.</param>
    sealed record Piece(string Boss, string Killed, string Summoned, string Seen, string Elder);

    static readonly Piece[] Pieces =
    [
        new(M + "Goblins/GoblinGiantBoss/GoblinGiantBoss", "Act4GoblinGiantBossKilledJustNow", "Act4HoodedMentorSummonedVolcanicWarrens",
            "Act4VolcanicWarrensHoodedMentorSeenBefore", "KaruiElderKrutogBossKilled"),
        new(M + "Bird2/MutantBird2NOUltimatum", "G4_7-ScourgeSkiesTrophyKilledJustNow", "Act4HoodedMentorSummonedShrikeIsland",
            "Act4ShrikeIslandHoodedMentorSeenBefore", "KaruiElderBirdBossKilled"),
        new(M + "PrisonerBoss/PrisonerBoss", "Act4PrisonerKilledJustNow", "Act4HoodedMentorSummonedSolitaryConfinement",
            "Act4PrisonerHoodedMentorSeenBefore", "KaruiElderPrisonerBossKilled"),
        new(M + "SirenMonster/SirenBoss", "Act4SirenKilledJustNow", "Act4HoodedMentorSummonedSingingCaverns",
            "Act4SirenHoodedMentorSeenBefore", "KaruiElderSirenBossKilled"),
    ];

    /// <summary>The flag that counts the pieces: one to three.</summary>
    public static string PiecesObtained(int count) => $"Act4WeaponPiecesObtained{Math.Clamp(count, 1, 3)}";

    static IEnumerable<string> PieceFlags(Piece piece, IReadOnlySet<string> held)
    {
        int had = Pieces.Count(p => held.Contains(p.Seen));
        string[] flags = [piece.Killed, piece.Summoned, piece.Seen, piece.Elder, "SpearPieceBossKilledFirstTime"];
        return held.Contains(piece.Seen) ? flags : [.. flags, .. Enumerable.Range(1, Math.Min(had + 1, 3)).Select(PiecesObtained)];
    }

    // ---- The other bosses --------------------------------------------------------------------------------------------

    /// <summary>Tavakai's three stages (WorldAreas lists the three for the Heart of the Tribe, whose level has one place for
    /// them). That each comes when the one before dies is inferred: only the third has a kill flag of its own.</summary>
    public const string Tavakai = M + "KaruiChieftain/KaruiCaptainBoss";

    /// <summary>What stands up where a boss dies, by MonsterVarieties Id.</summary>
    public static readonly IReadOnlyDictionary<string, string> NextForms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [Tavakai] = Tavakai + "_2",
        [Tavakai + "_2"] = Tavakai + "_3",
    };

    // The trials of the Eye of Hinekora lie on the way to Yama: the three totems' fights are not played here, and no reward asks for them.
    static readonly string[] TrialsPassed = ["HinekoraEyeBarrierUnlocked", "EyeOfHinekoraKaomTrialSuccess", "EyeOfHinekoraMaataTrialSuccess", "EyeOfHinekoraRakiataTrialSuccess"];

    static readonly IReadOnlyDictionary<string, Poe2LaterQuests.BossFlags> Bosses = new Dictionary<string, Poe2LaterQuests.BossFlags>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "Pirates/CaptainRothBoss"] = new(["Act4CaptainHartlinSeen"], ["Act4CaptainHartlinKilledJustNow"]),
        [M + "GreatWhiteOne/GreatWhiteOne"] = new(["Act4GreatWhiteOneSeen"], ["Act4GreatWhiteOneDefeated"]),
        [M + "YamaBoss/YamaBoss"] = new([.. TrialsPassed, "HallsOfDeadYamaSeen", "HallsOfDeadYamaTransformSeen"], ["HallsOfDeadYamaDefeated"]),
        // The crowd and the ambush before Torvian in Arastas.
        [M + "TwilightOrderSoldiers/TwilightOrderGuardBoss"] = new(["TwilightOrderOnTheSpearSeen", "TwilightOrderCommotionHeard", "TwilightOrderDoorOpen",
            "ArastasAmbushStartedTemp", "AratasAmbushComplete", "ArastasGuardBossSeen"], ["ArastasGuardBossKilled"]),
        // After Benedictus the Hooded One puts the weapon together in the forge behind him.
        [M + "TwilightOrder/TwilightOrderExcavationOverlord/TwilightOrderOverlord"] = new(["ExcavationBossArenaEntered", "ExcavationFirstHeraldSeen"],
            ["ExcavationFirstHeraldDefeated", "ExcavationHoodedMentorSeen", "ExcavationHoodedMentorWeaponForged"]),
        [Tavakai] = new(["Act4BossSeen"], []),
        [Tavakai + "_2"] = new(["Act4BossSeen"], []),
        [Tavakai + "_3"] = new(["Act4BossSeen"], ["Act4BossDefeated", "Act4BossDefeatedJustNow", "Act4CompleteGoToInterlude"]),
        [Omniphobia] = new([], [NightmareOver]),
    };

    /// <summary>The flags a boss of this variety sets when its fight starts (none for any other monster).</summary>
    public static IReadOnlyList<string> SeenFlags(string? variety) => variety is not null && Bosses.TryGetValue(variety, out var b) ? b.Seen : [];

    /// <summary>The flags a boss of this variety sets when it dies, for a character with these flags: its fight's too, for one
    /// killed before it began.</summary>
    public static IReadOnlyList<string> KillFlags(string? variety, IReadOnlySet<string> held) =>
        Array.Find(Pieces, p => string.Equals(p.Boss, variety, StringComparison.OrdinalIgnoreCase)) is { } piece ? [.. PieceFlags(piece, held)]
        : variety is not null && Bosses.TryGetValue(variety, out var b) ? [.. b.Seen, .. b.Kill] : [];

    /// <summary>The quest item each boss drops: the tracker asks to pick it up right after the kill (the Verisium Ingots, the Shark
    /// Fin, the Silver Coin, whose item type is BlankTattoo4).</summary>
    public static readonly IReadOnlyDictionary<string, string> BossQuestItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "Pirates/CaptainRothBoss"] = Q + "Verisium",
        [M + "GreatWhiteOne/GreatWhiteOne"] = Q + "GreatWhiteOneDrop",
        [M + "YamaBoss/YamaBoss"] = Q + "BlankTattoo4",
    };

    // ---- Flags that bring others -------------------------------------------------------------------------------------

    /// <summary>
    /// The Silver Coin in the bag lets the character go on to the ancestors. Freya's option about the spikes is the only one she
    /// has with them, and nothing in the data sets that she was spoken to.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Implied = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["BlankTattoo4Held"] = ["HallsOfDeadContinueForward"],
        [SpikesShown] = [SpikesSpoken],
    };

    /// <summary>Quest items a dialogue takes although their used flag comes later: Navali the Silver Coin, whose used flag is that
    /// of the tattoo she makes of it.</summary>
    public static readonly IReadOnlyDictionary<string, string> HandedOver = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["BlankTattoo4Given"] = Q + "BlankTattoo4",
    };

    // ---- Dark Mists: the nightmare in Journey's End -------------------------------------------------------------------

    /// <summary>Freya Hartlin, a monster-shaped NPC. No level places her: she belongs to the encounter object of Journey's End
    /// (inferred from her options, all of the Dark Mists), so she stands there.</summary>
    public const string Freya = M + "DeliriumEncounter/LilyRothMum";
    public const string NightmarePlace = T + "4_2_2/Objects/DeliriumEncounter";

    /// <summary>Omniphobia, Fear Manifest, in the form made for Journey's End; no area lists it (WorldAreas).</summary>
    public const string Omniphobia = M + "LeagueAffliction/JourneyEndAfflictionDemonBoss";

    public const string SpikesShown = "ImposterWomanShoutAboutSpikesSeen", SpikesSpoken = "Act4FreyaSpokenToWithRuneSpikes",
        NightmareStarted = "Act4DeliriumEncounterStarted", NightmareOver = "Act4DeliriumEncounterComplete";

    /// <summary>How near (cells) the player must be to Freya for the nightmare to begin again after it was left. Ours.</summary>
    public const int NightmareRadius = 40;

    /// <summary>
    /// Whether the nightmare should run: Freya was shown the spikes, and it was not survived yet. In the game three spikes are
    /// set in the ground, delusions come in waves and Omniphobia at the end; here Omniphobia alone comes, as the waves are in no
    /// table the server has. Started is also the spikes' used flag, so they are gone from then on.
    /// </summary>
    public static bool NightmareDue(IReadOnlySet<string> held) =>
        (held.Contains(SpikesSpoken) || held.Contains(NightmareStarted)) && !held.Contains(NightmareOver);

    /// <summary>The NPCs an area needs that its level only has the encounter object of.</summary>
    public static IEnumerable<Poe2Areas.PlacedObject> PlacedNpcs(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Any(o => Is(o.Type, Freya)) ? [] : objects.Where(o => Is(o.Type, NightmarePlace)).Take(1).Select(o => o with { Type = Freya, Model = null });

    /// <summary>The monsters kept back in an area for a quest: Omniphobia.</summary>
    public static IReadOnlyList<string> KeptBack(string area) => area == "G4_2_2" ? [Omniphobia] : [];

    // ---- Ways without an exit object ---------------------------------------------------------------------------------

    /// <summary>
    /// The ways on foot whose object is not an AreaTransition: the ancestors' portal behind Yama, which leads to the Trial of the
    /// Ancestors once the Silver Coin is held, and the way into the Halls of the Dead where Navali's body lies, at the end of the
    /// Eye of Hinekora, for a level whose own exit there could not be named. Used only when no exit leads there.
    /// </summary>
    static readonly (string From, string To, string Object)[] Ways =
    [
        ("G4_4_1", "G4_4_2", T + "4_4_1/Objects/NavaliCorpse"),
        ("G4_4_2", "G4_4_3", T + "4_4_2/Objects/AncestorPortal"),
    ];

    public static IReadOnlyList<AreaTransitionObjectPoe2> WithWays(Poe2Areas.Area area, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        foreach (var way in Ways)
            if (way.From == area.Id && Poe2Areas.ById(way.To) is { } to && !exits.Any(e => e.DestinationHash16 == to.Hash)
                && objects.FirstOrDefault(o => Is(o.Type, way.Object)) is { } at)
                exits = [.. exits, new(at.X, at.Y, to.Hash, Rotation: at.Rotation, Model: at.Model)];
        return exits;
    }

    /// <summary>Whether the way to this area is still closed: the ancestors' portal opens with the Silver Coin
    /// (HallsOfDeadContinueForward, "Continue forward").</summary>
    public static bool Closed(string? from, ushort to, IReadOnlySet<string> held) =>
        from == "G4_4_2" && to == Poe2Areas.ById("G4_4_3")?.Hash && !held.Contains("HallsOfDeadContinueForward");

    /// <summary>The objects a level places at the mouth of the second areas, and the tracker's flag for having found each. How
    /// near counts is ours.</summary>
    static readonly IReadOnlyDictionary<string, string> Entrances = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [T + "4_1_1/Objects/VolcanicWarrensEntranceQuestFlag"] = "VolcanicWarrensEntranceSeen",
        [T + "4_2_1/Objects/JourneysEndEntranceProximityTrigger"] = "JourneysEndEntranceSeen",
        [T + "4_3_1/Objects/NgatotoIslandProximityTrigger"] = "Act4SingingCavernsEntranceSeen",
        [T + "4_5_1/Objects/IzarosPrisonProximityTrigger"] = "Act4SolitaryConfinementEntranceSeen",
        [T + "4_4_1/Objects/NavaliCorpse"] = "HallsOfTheDeadEntranceSeen",
        [T + "4_11_1b/Objects/HeartOfTheTribeEntranceQuestFlag"] = "HeartOfTheTribeEntranceSeen",
        [NightmarePlace] = "JourneysEndFreyaSeen",
    };

    public const int EntranceRadius = 40;

    public static IEnumerable<Poe2QuestObjects.Trigger> EntranceTriggers(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Where(o => Entrances.ContainsKey(o.Type)).Select(o => new Poe2QuestObjects.Trigger(o.X, o.Y, EntranceRadius, [], [], [Entrances[o.Type]]));

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
