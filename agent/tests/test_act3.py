"""Act 3 played through by its flags: a stand-in that has done each step gets what the server gives for it."""
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act1, act2, act3, act4

from .test_quests import state, waypoint

# The first two acts done, as Act 2's last fight leaves the character.
ACT_2 = {"A2PerennialKingSlain", "PerennialKingFinalDefeated", "Visited-G3_1"} | {f for act in (act1, act2) for s in act.STEPS for f in s.done[0]}
# What the server sets when the step is done, and what goes with a quest item that is handed over or used up.
GIVES = {
    "silverfist": ({"QuadrillaBossSkillBookUsed"}, ()),
    "venom": ({"CrazySnakeLadyPotionAcquired"}, ()),
    "venom_back": ({"CrazySnakeLadyPotionDelivered"}, ("CrazySnakeLadyPotionAcquired",)),
    "venom_draught": ({"SnakeLadyPotionUsedMaster"}, ()),
    "venom_orb": ({"CrazySnakeLadyArtificersOrbRewardTaken"}, ()),
    "chimera": ({"ChimeralWetlandBossSeen", "ChimeralWetlandsBossDefeated"}, ()),
    "blackjaw": ({"SoulCoreConsumableUsed"}, ()),
    "zicoatl": ({"MachinariumBossSeen", "MachinariumBossDefeated", "VaalCrystalHeld"}, ()),
    "soul_core": ({"G3_2_2EntranceOpened"}, ("VaalCrystalHeld",)),
    "lever": ({"UsedWaterwaysLever", "WaterLevelLowered"}, ()),
    "bog_witch": ({"BogWitchSeen", "BogWitchKilled", "BogWitchBroomHeld", "SpiritDraught2Used"}, ()),
    "bog_witch_back": ({"BogWitchBroomGiven"}, ("BogWitchBroomHeld",)),
    "bog_witch_charm": ({"KillTheBogWitchRewardTaken"}, ()),
    "mektul": ({"TreasureVaultBossSeen", "TreasureVaultBossDefeated", "TreasureVaultHamerHeld"}, ()),
    "mektul_back": ({"TreasureVaultHamerDelivered"}, ("TreasureVaultHamerHeld",)),
    "mektul_reward": ({"RaidTheTreasureVaultRewardTaken", "RaidTheTreasureVaultArtificersOrbRewardTaken"}, ()),
    "queen": ({"QueenOfFilthSeen", "QueenOfFilthDefeated", "ZigguratDoorKeyHeld"}, ()),
    "temple_door": ({"G3_12EntranceOpened"}, ("ZigguratDoorKeyHeld",)),
    "ketzuli": ({"SunWorshipperBossSeen", "G3_12KilledBoss"}, ()),
    "heart": ({"SacrificialHeartHeld"}, ()),
    "viper": ({"ViperNapuatziSeen", "ViperNapuatziKilled"}, ()),
    "dagger": ({"AggoratDaggerHeld"}, ()),
    "sacrifice": ({"SacrificialHeartPlaced", "AggoratDaggerUsed", "SacrificialHeartUsed", "SacrificialHeartDestroyed"}, ("SacrificialHeartHeld", "AggoratDaggerHeld")),
    "doryani": ({"DoryaniSeen", "DoryaniDefeated"}, ()),
    "doryani_talk": ({"DoryaniPresentRuinedUtzaalSeen"}, ()),
    "alva_act_4": ({"AlvaA3GoToAct4Unlock", "Act4Unlocked"}, ()),
}
MAIN = ["zicoatl", "lever", "queen", "ketzuli", "viper", "doryani"]


def play(side=True, never=()):
    """Every step in the order they come, each with the ways that are open then. Returns the steps done and the flags at the end."""
    flags, done, here = set(ACT_2), [], "G3_1"
    while True:
        steps = [s for s in quests.open_steps(flags, side) if s in act3.STEPS and s.id not in never and here in quests.hops_to(s.area, flags)]
        if not steps:
            return done, flags
        step = next((s for s in steps if s.area == here), steps[0])
        here = step.area
        flags.add(f"Visited-{here}")
        gives, takes = GIVES[step.id]
        flags = (flags | gives) - set(takes)
        done.append(step.id)
        assert quests.finished(step, flags), step.id


class Act3(unittest.TestCase):
    def test_it_plays_from_the_end_of_act_2_to_the_way_to_act_4(self):
        done, flags = play()
        self.assertEqual([i for i in done if i in MAIN], MAIN)
        self.assertEqual(len(done), len(set(done)))
        # The heart is found in one of the two areas, not in both.
        self.assertEqual(set(done), {s.id for s in act3.STEPS} - {"heart_aggorat"})
        self.assertLessEqual({"QuadrillaBossSkillBookUsed", "SacrificialHeartDestroyed", "Act4Unlocked"}, flags)
        self.assertIn(act4, quests.opened(flags))

    def test_the_main_way_alone_is_enough(self):
        done, flags = play(side=False)
        self.assertEqual(done, MAIN)
        self.assertIn("DoryaniDefeated", flags)

    def test_a_heart_missed_in_utzaal_is_found_in_aggorat(self):
        GIVES["heart_aggorat"] = GIVES["heart"]
        done, flags = play(never=("heart",))
        self.assertLess(done.index("viper"), done.index("heart_aggorat"))
        self.assertIn("SacrificialHeartDestroyed", flags)

    def test_the_points_for_good(self):
        self.assertEqual([s.id for s in act3.STEPS if s.bonus == acts.POINTS], ["silverfist", "heart", "heart_aggorat", "dagger", "sacrifice"])

    def test_the_ways_open_with_the_story(self):
        way = lambda target, *flags: "G3_3" in quests.hops_to(target, {*ACT_2, *flags})
        self.assertTrue(way("G3_6_2"))
        self.assertFalse(way("G3_2_2"))
        self.assertTrue(way("G3_2_2", "MachinariumBossDefeated"))
        self.assertFalse(way("G3_11"))
        self.assertTrue(way("G3_11", "WaterLevelLowered"))
        self.assertFalse(way("G3_12"))
        self.assertTrue(way("G3_12", "QueenOfFilthDefeated"))
        self.assertFalse(way("G3_17", "G3_12KilledBoss"))
        self.assertTrue(way("G3_17", "G3_12KilledBoss", "ViperNapuatziKilled"))

    def test_the_camps_pins_lead_on_and_a_portal_out_of_the_temple(self):
        # What the server lists: the connections of the camp that have no exit on its ground, and no waypoint in the temple.
        pins = [{"area": a, "by": "town", "at": 9, "missing": []} for a in ("G3_8", "G3_12", "G3_14")]
        camp = lambda *flags: state(area="G3_town", exits=("G3_1", "G3_3"), waypoints=("G3_town",), landmarks=[waypoint(20)], town=True, flags=[*ACT_2, *flags]) | {"travel": pins}
        self.assertEqual(quests.way_to(camp(), "G3_6_2"), ("exit", "G3_3"))
        self.assertIsNone(quests.way_to(camp(), "G3_11"))
        self.assertEqual(quests.way_to(camp("WaterLevelLowered"), "G3_11"), ("town", "G3_8"))
        self.assertEqual(quests.way_to(camp("QueenOfFilthDefeated"), "G3_12"), ("town", "G3_12"))
        self.assertEqual(quests.way_to(camp("G3_12KilledBoss", "ViperNapuatziKilled"), "G3_17"), ("town", "G3_14"))
        top = state(area="G3_12", exits=(), waypoints=("G3_town",), flags=[*ACT_2, "QueenOfFilthDefeated", "G3_12KilledBoss"])
        self.assertEqual(quests.way_to(top | {"travel": [{"area": "G3_town", "by": "portal", "at": None, "missing": []}]}, "G3_14"), ("portal", "G3_town"))

    def test_a_test_start_has_the_steps_before_it_done(self):
        flags = set(quests.flags_before("G4_town"))
        self.assertEqual([s.id for s in act3.STEPS if not quests.finished(s, flags)], [])
        flags = set(quests.flags_before("G3_17", "doryani"))
        self.assertIn("ViperNapuatziKilled", flags)
        self.assertEqual([s.id for s in quests.open_steps(flags) if s in act3.STEPS], ["doryani"])

    def test_none_of_it_before_act_2_is_over(self):
        self.assertFalse([s for s in quests.open_steps({"IronCountKilled"}) if s in act3.STEPS])

    def test_the_route_climbs_and_has_a_name_for_every_area(self):
        self.assertEqual([level for _, level in act3.ROUTE], sorted(level for _, level in act3.ROUTE))
        self.assertLessEqual({a for a, _ in act3.ROUTE} | {s.area for s in act3.STEPS} | set(act3.NEXT_TO), set(act3.NAMES))


if __name__ == "__main__":
    unittest.main()
