"""The interludes played through in a stand-in by the server's flags, from Lumerius' death to the last book in the Ziggurat Refuge."""
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act5, act6

from . import test_act5
from .campaign import Place, play
from .test_act5 import Strong, boss

START = test_act5.START | {f for s in act5.STEPS for f in s.done[-1] if not f.endswith("Held")}
BOOKS = {"OrianaSkillBookHeld": "Oriana-InterludePart3SkillBookUsed", "BeastKilledSkillBookHeld": "BeastKilled-InterludeFinalSkillBookUsed"}
RESCUED = "AsalasNightmareRescued", "DoryaniRedRealmRescued", "TavakaiNightmareRescued"
TOLD = "DoryaniGoToZigguratEndgameSeen"


def dream(type_, killed, rescued):
    return [boss(type_, killed), Place("gate", "Scenes/" + rescued, ((killed,), (rescued,), (rescued,)))]


PLACES = {
    "G6_1": [Place("npc", "Scenes/HoodedMentorPathOfExileSummon", (("A6NightmareNPCsRescued",), ("Act6OrianasDreamGrowthDestroyed",), ("Act6OrianasDreamGrowthDestroyed",)))],
    "G6_2": dream("/AsalaDreamBoss", "AsalasNightmareBossKilled", RESCUED[0]),
    "G6_3": dream("/DreamDoryani", "DoryaniNightmareBossKilled", RESCUED[1]),
    "G6_4": dream("/TavakaiDreamBoss", "TavakaiNightmareBossKilled", RESCUED[2]),
    "G6_5": [boss("/CountessDreamBoss", "Act6OrianaBossDefeated", "item:OrianaSkillBookHeld")],
    "G6_6_2": [boss("/TheBeastPhase1", "Act6BeastBossSeen"), boss("/TheBeastPhase2_", "Beast_Killed"),
               Place("npc", "/DoryaniEndgameTransition", (("Beast_Killed",), (TOLD,), (TOLD,)))],
    "G_Endgame_Town": [Place("npc", "/DoryaniEndgameTown", (("Beast_Killed",), ("A6BeastRewardTaken",), ("A6BeastRewardTaken", "BeastKilledSkillBookHeld")))],
}
ENTERING = {b: (flag,) for (_, b), flag in act6.CLOSED_UNTIL.items()}


class Interludes(Strong):
    """The server counts the dreamers set free, and the Ziggurat Refuge is a pin of every waypoint once Doryani has spoken."""

    def state(self):
        if all(f in self.flags for f in RESCUED):
            self.flags.add("A6NightmareNPCsRescued")
        if TOLD in self.flags:
            self.known.add("G_Endgame_Town")
        return super().state()


class Act6(unittest.TestCase):
    def campaign(self, start=START, area="G5_16", kind=Interludes):
        return kind(test_act5.PLACES | PLACES, ("G5_town", "G6_town", "G_Endgame_Town"), area, start, waypoints=("G5_town",),
                    entering=test_act5.ENTERING | ENTERING, books=test_act5.BOOKS | BOOKS)

    def played(self, world, seconds=5400):
        done, log = play(world, "BeastKilled-InterludeFinalSkillBookUsed", seconds)
        self.assertIn("BeastKilled-InterludeFinalSkillBookUsed", world.flags, (done, world.area, [v for e, v in log if e == "quest_put_off"]))
        self.assertLessEqual(set(BOOKS.values()), world.flags)
        return done

    def test_it_is_played_from_lumerius_to_the_last_book(self):
        done = self.played(self.campaign())
        # The book Oriana dropped is in the bag before the next step is thought of.
        self.assertLessEqual({s.id for s in act6.STEPS} - set(done), {"a6_oriana_book"})
        order = [i for i in done if i in ("a6_growth", "a6_oriana", "a6_beast", "a6_refuge", "a6_book")]
        self.assertEqual(order, ["a6_growth", "a6_oriana", "a6_beast", "a6_refuge", "a6_book"])

    def test_both_acts_are_played_in_one_from_the_end_of_act_4(self):
        world = self.campaign(test_act5.START, "G4_town")
        self.played(world, 10800)
        self.assertLessEqual(set(quests.BOOKS[-4:]), world.flags)

    def test_the_beast_waits_until_it_is_strong_enough(self):
        flags = START | {*RESCUED, "A6NightmareNPCsRescued", "Act6OrianasDreamGrowthDestroyed", "Act6OrianaBossDefeated", "Oriana-InterludePart3SkillBookUsed"}
        beast, = (s for s in quests.open_steps(flags) if s.area[:2] == "G6")
        self.assertEqual((beast.id, beast.level), ("a6_beast", 64))

    def test_the_dreams_can_be_had_in_any_order(self):
        first = [s.id for s in quests.open_steps(START) if s.area[:2] == "G6"]
        self.assertEqual(first, ["a6_asala", "a6_doryani", "a6_tavakai"])
        two = START | set(RESCUED[1:])
        self.assertEqual([s.id for s in quests.open_steps(two) if s.area[:2] == "G6"], ["a6_asala"])

    def test_the_interludes_are_shut_until_lumerius_is_dead(self):
        self.assertNotIn(act6, quests.opened(test_act5.START))
        self.assertNotIn("G5_16", quests.hops_to("G6_town", test_act5.START | {"Act5SeaGateOpened"}))
        self.assertIn("G5_16", quests.hops_to("G6_town", START))
        self.assertNotIn("G5_town", quests.GRAPH["G6_town"])        # the camp is reached over the Square, not from the Hideaway

    def test_every_point_for_good_is_in_the_list(self):
        self.assertEqual({f for s in act6.STEPS if s.bonus == acts.POINTS for group in s.done for f in group if f.endswith("Used")}, set(BOOKS.values()))
        self.assertEqual(set(quests.BOOKS[-4:]), set(BOOKS.values()) | set(test_act5.BOOKS.values()))

    def test_a_test_start_leaves_its_step_to_be_done(self):
        for step in act6.STEPS:
            self.assertIn(step.id, [s.id for s in quests.open_steps(set(quests.flags_before(step.area, step.id)))], step.id)

    def test_the_tables_agree(self):
        self.assertEqual([level for _, level in act6.ROUTE], sorted(level for _, level in act6.ROUTE))
        for area in {s.area for s in act6.STEPS} | set(act6.NEXT_TO):
            self.assertIn(area, act6.NAMES)
        for area, to in act6.NEXT_TO.items():
            for there in to:
                self.assertIn(area, act6.NEXT_TO[there])


if __name__ == "__main__":
    unittest.main()
