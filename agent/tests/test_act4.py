"""Act 4 played through by its flags: every step in its turn, from the end of Act 3 to Tavakai's death, with every passive point."""
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act4

PIECES = ["Act4VolcanicWarrensHoodedMentorSeenBefore", "Act4ShrikeIslandHoodedMentorSeenBefore", "Act4PrisonerHoodedMentorSeenBefore", "Act4SirenHoodedMentorSeenBefore"]
# What the server does at a step's place: the flags it asks for there, the flags that come, the quest item flags that go
# (Poe2Act4Quests and the NPCs' options).
SERVER = {
    "a4_search": ((), ("KingsmarchDoryaniTheSearchSeen",), ()),
    "a4_alva": (("KingsmarchDoryaniTheSearchSeen",), ("AlvaKingsmarchCharterGiveSeen",), ()),
    "a4_charter": (("AlvaKingsmarchCharterGiveSeen",), ("BoatCharterHeld",), ()),
    "a4_krutog": ((), ("Act4GoblinGiantBossKilledJustNow", PIECES[0]), ()),
    "a4_matiki": ((), ("G4AscendancyIslandRevealed", "KaruiElderFreed"), ()),
    "a4_scourge": ((), ("G4_7-ScourgeSkiesTrophyKilledJustNow", PIECES[1]), ()),
    "a4_matiki_shrike": ((), ("G4AscendancyIslandRevealed", "KaruiElderFreed"), ()),
    "a4_prisoner": ((), ("Act4PrisonerKilledJustNow", PIECES[2]), ()),
    "a4_diamora": ((), ("Act4SirenKilledJustNow", PIECES[3]), ()),
    "a4_hartlin": ((), ("Act4CaptainHartlinKilledJustNow", "Act4KalguuranVerisiumHeld"), ()),
    "a4_dannig": (("Act4KalguuranVerisiumHeld",), ("Act4KalguuranVerisiumGiven",), ("Act4KalguuranVerisiumHeld",)),
    "a4_spikes": (("Act4KalguuranVerisiumGiven",), ("Act4DannigRuneSpikesHeld",), ()),
    "a4_freya": (("Act4DannigRuneSpikesHeld",), ("Act4FreyaSpokenToWithRuneSpikes", "Act4DeliriumEncounterStarted"), ("Act4DannigRuneSpikesHeld",)),
    "a4_omniphobia": (("Act4DeliriumEncounterStarted",), ("Act4DeliriumEncounterComplete",), ()),
    "a4_tujen": (("Act4DeliriumEncounterComplete",), ("TujenA4DarkMistsCompleteSeen",), ()),
    "a4_book": (("TujenA4DarkMistsCompleteSeen",), ("A4BlindBeastSkillBookUsed",), ()),             # the book is used from the bag
    "a4_yama": ((), ("HallsOfDeadYamaDefeated", "BlankTattoo4Held", "HallsOfDeadContinueForward"), ()),
    "a4_navali": (("BlankTattoo4Held",), ("BlankTattoo4Given",), ("BlankTattoo4Held",)),
    "a4_tattoo": (("BlankTattoo4Given",), ("A4Tattoo4Used",), ()),
    "a4_pieces": (("Act4WeaponPiecesObtained3",), ("Act4HoodedMentorSummonThirdPieceConvoSeen",), ()),
    "a4_torvian": ((), ("ArastasGuardBossKilled",), ()),
    "a4_benedictus": ((), ("ExcavationFirstHeraldDefeated", "ExcavationHoodedMentorWeaponForged"), ()),
    "a4_tavakai": ((), ("Act4BossDefeated", "Act4CompleteGoToInterlude"), ()),
    "a4_cured": (("Act4CompleteGoToInterlude",), ("Act4HoodedMentorOnTavakaiCured",), ()),
}
# The end of Act 3: everything before it done.
START = set(quests.flags_before("G4_town"))
POINTS = {"A4BlindBeastSkillBookUsed", "A4Tattoo4Used"}
MAIN = ["a4_krutog", "a4_scourge", "a4_prisoner", "a4_torvian", "a4_benedictus", "a4_tavakai"]


def play(level=60, broken=(), side=True):
    """The steps as the rules take them. A broken step's place never is ready, so it is put off."""
    flags, played = set(START), []
    while len(played) < 40:
        steps = [s for s in quests.open_steps(flags, side) if s in act4.STEPS and s.id not in broken and s.level <= level]
        if not steps:
            return flags, played
        step = steps[0]
        assert act4.TOWN in quests.hops_to(step.area, flags), f"no way to {step.id}"
        asked, come, gone = SERVER[step.id]
        assert set(asked) <= flags, f"{step.id} is not ready: {set(asked) - flags}"
        flags |= set(come)
        flags -= set(gone)
        if step.area != act4.TOWN:
            flags.add("MakoruSetSail")
        had = sum(p in flags for p in PIECES)
        flags |= {f"Act4WeaponPiecesObtained{k}" for k in range(1, min(had, 3) + 1)}
        assert quests.finished(step, flags), f"{step.id} is not done"
        played.append(step.id)
    raise AssertionError(f"it goes on for ever: {played}")


class Act4(unittest.TestCase):
    def test_it_plays_the_act_with_every_passive_point(self):
        flags, played = play()
        self.assertEqual(played, ["a4_search", "a4_alva", "a4_charter", "a4_krutog", "a4_matiki", "a4_scourge", "a4_hartlin", "a4_dannig", "a4_spikes",
                                  "a4_freya", "a4_omniphobia", "a4_tujen", "a4_book", "a4_prisoner", "a4_yama", "a4_navali", "a4_tattoo", "a4_pieces",
                                  "a4_torvian", "a4_benedictus", "a4_tavakai", "a4_cured"])
        self.assertLessEqual(POINTS | {"Act4BossDefeated"}, flags)

    def test_the_main_steps_alone_get_through(self):
        flags, played = play(side=False)
        self.assertEqual(played, MAIN)
        self.assertIn("Act4BossDefeated", flags)

    def test_another_boss_has_the_piece_that_cannot_be_had(self):
        for lost in MAIN[:3]:
            flags, played = play(broken=(lost,))
            self.assertIn("a4_diamora", played)
            self.assertLessEqual(POINTS | {"Act4BossDefeated"}, flags, lost)

    def test_no_talk_on_the_side_stops_the_act(self):
        talks = [s.id for s in act4.STEPS if not s.main and s.kind == "npc"]
        self.assertIn("Act4BossDefeated", play(broken=talks)[0])

    def test_it_waits_for_the_level_the_bosses_want(self):
        flags, played = play(level=46)
        self.assertNotIn("a4_torvian", played)
        self.assertNotIn("A4Tattoo4Used", flags)

    def test_the_ways_are_shut_until_their_quest_opens_them(self):
        self.assertNotIn(act4.TOWN, quests.hops_to("G4_4_2", set()))
        self.assertNotIn("G4_4_2", quests.hops_to("G4_4_3", {"G4AscendancyIslandRevealed"}))
        self.assertNotIn(act4.TOWN, quests.hops_to("G4_10", {"Act4WeaponPiecesObtained2"}))
        self.assertNotIn(act4.TOWN, quests.hops_to("G4_11_2", {"Act4WeaponPiecesObtained3"}))

    def test_a_test_start_leaves_its_step_to_be_done(self):
        """The steps a character without the quest items on it can be started at."""
        carried = {"a4_dannig", "a4_freya", "a4_navali"}       # the coin, ore or spikes in the bag, which a start does not give
        for step in act4.STEPS:
            if step.id not in carried | {"a4_matiki_shrike", "a4_diamora"}:     # and those that stand in for another step
                self.assertIn(step.id, [s.id for s in quests.open_steps(set(quests.flags_before(step.area, step.id)))], step.id)

    def test_the_feeds_ways_lead_to_every_step(self):
        """From Kingsmarch by its pins, from an island by the port's, over the ways on foot: no island but its own is on the way."""
        def feed(area, exits=(), travel=()):
            return {"area": {"id": area, "town": area == "G4_town"}, "quest_flags": sorted(play()[0]), "landmarks": [], "waypoints": ["G4_town"],
                    "exits": [{"destination": e, "distance": 50.0} for e in exits], "travel": [{"area": a, "by": by, "at": None, "missing": []} for a, by in travel]}
        islands = [a for a in act4.NEXT_TO["G4_town"]]
        for step in act4.STEPS:
            if step.area == "G4_town":
                continue
            here, way = "G4_town", []
            while here != step.area:
                on = [a for a in act4.NEXT_TO[here] if a != "G4_town"]
                how, there = quests.way_to(feed(here, on, [(a, "town") for a in islands]) if here == "G4_town" else feed(here, on, [("G4_town", "isle")]), step.area)
                way.append(there)
                self.assertLess(len(way), 4, step.id)
                here = there
            self.assertEqual(quests.way_to(feed(here, [a for a in act4.NEXT_TO[here] if a != "G4_town"], [("G4_town", "isle")]), "G4_town")[1], "G4_town")
        lost = feed("G4_town", travel=[(a, "town") for a in islands if a != "G4_8b"]) | {"closed": ["G4_8b"]}
        self.assertIsNone(quests.way_to(lost, "G4_8b"))        # nothing else leads on to the Excavation
        self.assertIsNone(quests.way_to(lost, "G4_10"))

    def test_the_tables_agree(self):
        self.assertEqual(set(SERVER), {s.id for s in act4.STEPS})
        self.assertEqual(len(quests.BY_ID), len(quests.STEPS))
        for step in act4.STEPS:
            self.assertIn(step.area, act4.NAMES)
        for area, to in act4.NEXT_TO.items():
            for there in to:
                self.assertIn(area, act4.NEXT_TO[there])
        self.assertEqual([level for _, level in act4.ROUTE], sorted(level for _, level in act4.ROUTE))
        self.assertEqual({s.id for s in act4.STEPS if s.bonus} - {s.id for s in act4.STEPS if s.bonus == acts.POINTS}, set())


if __name__ == "__main__":
    unittest.main()
