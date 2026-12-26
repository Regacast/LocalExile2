namespace GameServer.Core.World;

/// <summary>
/// The Act 3 quest places the server carries out by coming near them, as Act 1's memorial gate (Poe2QuestObjects.Trigger): none
/// of their object types is served (no blob of one was seen live), but the level's rooms place them. The object types and the
/// flags are the game's (the generated levels of build 27491293; QuestItems held and used flags, QuestStates,
/// QuestStaticRewards); that coming near is the click, and which flags the click sets where no table says it, is ours. Only with
/// Game_POE2_QUEST_OBJECTS=1, and only the later acts (Game_POE2_LATER_ACTS=1) have these areas.
/// </summary>
public static class Poe2Act3Quests
{
    const string T = "Metadata/Terrain/Gallows/Act3/", Q = "Metadata/Items/QuestItems/Gallows/Act3/";

    /// <summary>Where the Sacrificial Heart falls: one marker in Utzaal and one in Aggorat. Players know it as a chance drop of
    /// the Vaal Goliaths and Overseers of the past; what the marker waits for is in no file we read, so here it gives the heart
    /// to whoever comes to it, once.</summary>
    public const string HeartDropUtzaal = T + "3_14/Objects/SacrificialHeartDrop", HeartDropAggorat = T + "3_16/Objects/SacrificialHeartDrop";

    /// <summary>The altar of Aggorat's Sacrificial Dais. "Place Sacrificial Heart" and "Stab Sacrificial Heart" are two objects
    /// on one cell; both are done at once, with the heart and the dagger that lies beside it (<see cref="DaggerChest"/>).</summary>
    public const string HeartAltar = T + "3_16/Objects/SacrificialHeartDestroy";

    /// <summary>The dagger on the altar: a chest with an invisible model.</summary>
    public const string DaggerChest = "Metadata/Chests/AggoratQuestItemChest";

    /// <summary>The corpse in the Venom Crypts with the venom Servi asks for.</summary>
    public const string VenomChest = "Metadata/Chests/QuestChests/SnakePit/SnakeLadyPotionChest";

    /// <summary>The altar in the Jungle Ruins that takes the Large Soul Core and opens the Matlan Waterways.</summary>
    public const string WaterwaysAltar = T + "3_2_1/Objects/WaterwaysAltarTitle";

    /// <summary>The last lever of the Matlan Waterways, which drains the Drowned City.</summary>
    public const string FinalLever = T + "3_2_2/Objects/WaterLevelLever_FinalLever";

    /// <summary>The camp's door to the Temple of Kopec, which takes the Temple Door Idol.</summary>
    public const string TempleDoor = T + "3_town/Objects/LowerDoorTransition";

    public const string Heart = Q + "SacrificialHeart", Dagger = Q + "AggoratDagger", Venom = Q + "SnakeLadyPotion";

    public const int Radius = 20;

    // The flags of what is held go with the item when its used flag is set (InstanceSessionPoe2.SetQuestFlags).
    static readonly IReadOnlyDictionary<string, Func<int, int, Poe2QuestObjects.Trigger>> Places =
        new Dictionary<string, Func<int, int, Poe2QuestObjects.Trigger>>(StringComparer.OrdinalIgnoreCase)
        {
            [HeartDropUtzaal] = (x, y) => new(x, y, Radius, [], ["SacrificialHeartHeld", "SacrificialHeartPlaced", "SacrificialHeartDestroyed"], [], Heart),
            [HeartDropAggorat] = (x, y) => new(x, y, Radius, [], ["SacrificialHeartHeld", "SacrificialHeartPlaced", "SacrificialHeartDestroyed"], [], Heart),
            [HeartAltar] = (x, y) => new(x, y, Radius, ["SacrificialHeartHeld", "AggoratDaggerHeld"], ["SacrificialHeartDestroyed"],
                ["SacrificialHeartPlaced", "AggoratDaggerUsed", "SacrificialHeartUsed", "SacrificialHeartDestroyed"]),
            [WaterwaysAltar] = (x, y) => new(x, y, Radius, ["VaalCrystalHeld"], ["G3_2_2EntranceOpened"], ["G3_2_2EntranceOpened"]),
            [FinalLever] = (x, y) => new(x, y, Radius, [], ["WaterLevelLowered"], ["UsedWaterwaysLever", "WaterLevelLowered"]),
            [TempleDoor] = (x, y) => new(x, y, Radius, ["ZigguratDoorKeyHeld"], ["G3_12EntranceOpened"], ["G3_12EntranceOpened"]),
        };

    /// <summary>The triggers of the level's Act 3 quest places, each with its object's type.</summary>
    public static IEnumerable<Poe2QuestObjects.Trigger> Triggers(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Where(o => Places.ContainsKey(o.Type)).Select(o => Places[o.Type](o.X, o.Y) with { Type = o.Type });

    /// <summary>What a boss drops for good besides its quest's item (Poe2LaterQuests.BossQuestItems), by MonsterVarieties Id, as
    /// players know them: Ignagduk's Gemrot Skull (30 spirit in the game) and Blackjaw's Flame Core (10 % fire resistance).</summary>
    public static readonly IReadOnlyDictionary<string, string> AlsoDrops = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Monsters/IgnagdukBogWitch/IgnagdukBogWitch"] = GemrotSkull,
        ["Metadata/Monsters/IgnagdukBogWitch/IgnagdukBogWitchCampaignSTANDALONE"] = GemrotSkull,
        ["Metadata/Monsters/BlackJawSuperunique/BlackJaw"] = Q + "SoulCoreConsumable",
    };

    public const string GemrotSkull = "Metadata/Items/QuestItems/Gallows/Act2/SpiritDraught2";

    /// <summary>Whether an area is entered by its waypoint though the character came on foot. The gate of Utzaal stands in the
    /// camp of the past, which no walkable ground joins to the camp of the present, and the portal between them is not served:
    /// without this the character would stand there with no way on.</summary>
    public static bool ArrivesByWaypoint(string area, string? from) => area == "G3_town" && from == "G3_14";

    /// <summary>Whether an exit of an area is that gate: no one in the camp can walk to it, so the way there is the World panel.</summary>
    public static bool GateOfThePast(string? area, string? to) => area == "G3_town" && to == "G3_14";

    /// <summary>The camp's own waypoint, another model of the plain one, of a type the server has no components for.</summary>
    public const string CampWaypoint = T + "3_town/Objects/WaypointTimePresent";

    /// <summary>The objects with the Ziggurat Encampment's waypoint as the plain one, which every client knows and the World panel
    /// opens at: without it the camp had no waypoint to find or to come back to. The camp of the past keeps its own
    /// (WaypointTimePast) unserved, as no character comes there. Nor is Kingsmarch's WaypointBoat changed: the port has a plain
    /// waypoint, and that one stands on the ship's deck, where no walk leads.</summary>
    public static IReadOnlyList<Poe2Areas.PlacedObject> WithCampWaypoint(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Any(o => o.Type == CampWaypoint) ? [.. objects.Select(o => o.Type == CampWaypoint ? o with { Type = Poe2Areas.WaypointType, Model = null } : o)] : objects;
}
