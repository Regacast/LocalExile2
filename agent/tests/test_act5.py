"""Act 5 played through in a stand-in by the server's flags, from the end of Act 4 to the camp of the interludes."""
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act5

from .campaign import Campaign, Place, play

START = set(quests.flags_before("G4_town")) | {f for s in quests.act4.STEPS for f in s.done[-1] if not f.endswith("Held")}
BOOKS = {"CyclopsBossSkillBookHeld": "CyclopsBoss-InterludePart1SkillBookUsed", "DwarvenPipeBossSkillBookHeld": "DwarvenPipeBoss-InterludePart2SkillBookUsed"}
CEDRUS = Place("npc", "/CedrusTownAfterFirstConvo", (("CyclopsBossDropHeld",), ("CyclopsBossDropGiven",), ("CyclopsBossDropGiven",)),
               (("CyclopsBossDropGiven",), ("Act5GladiatorArenaRewardTaken",), ("CyclopsBossSkillBookHeld", "Act5GladiatorArenaRewardTaken")))


def boss(type_, *gives):
    return Place("boss", type_, ((), (), gives))


# What each place asks for and gives: the bosses' rows, Cedrus' options and the scenes (Poe2Act5Quests).
PLACES = {
    "G5_1": [boss("/HarbourGuardBoss", "TwilightOrderBossBruteKilled")],
    "G5_town": [CEDRUS],
    "G5_3_1": [boss("/RatKing", "CisternRatKingDefeated")],
    "G5_6": [boss("/CyclopsBoss_", "Act5GladiatorArenaBossKilled", "item:CyclopsBossDropHeld")],
    "G5_7": [Place("npc", "Scenes/InnocenceTemple", ((), ("InnocenceEstatesDialogueSeen",), ("InnocenceTempleDialogueComplete", "InnocenceEstatesDialogueSeen")))],
    "G5_10": [Place("gate", "Scenes/ElwynianDoorSequenceSeen", ((), ("ElwynianDoorSequenceSeen",), ("ElwynianDoorSequenceSeen",)))],
    "G5_4": [boss("/DwarvenPipeBoss", "Act5DenOfPleasureBossKilled", "item:DwarvenPipeBossSkillBookHeld")],
    "G5_11": [boss("/GemlingBoss", "DominusEstateGemlingDefeated")],
    "G5_13": [boss("/EssiePaulius_Paulius", "CradleOfTheNineBossDefeated")],
    "G5_14": [boss("/TwilightOrderHighPriestBoss", "ProcessionBossDefeated")],
    "G5_15": [boss("/TwilightOrderTenderizer", "NobleTerracesBossDefeated"),
              Place("gate", "Scenes/Act5SeaGateOpened", (("NobleTerracesBossDefeated",), ("Act5SeaGateOpened",), ("Act5SeaGateOpened",)))],
    "G5_16": [boss("/LumeriusBoss", "Act5BossDefeated")],
}
# What an area asks for it gives to whoever comes in without it, as the server does (WorldAreas RequiredFlags).
ENTERING = {b: (flag,) for (_, b), flag in act5.CLOSED_UNTIL.items()}


class Strong(Campaign):
    """At the level the Beast wants, with the ways between the areas on foot."""

    def around(self, area):
        to = [b for b in quests.GRAPH[area] if quests._act(b) and {area, b} != {"G4_town", "G5_1"}]
        return {b: self.ring(k, len(to), 60) for k, b in enumerate(to)}, []

    def state(self):
        seen = super().state()
        return seen | {"player": seen["player"] | {"level": 66}}


class NoTerraces(Strong):
    """A server that cannot make the Noble Terraces: whoever goes in from one side comes out on the other."""

    def enter(self, area, at):
        if area == "G5_15":
            area = "G5_16" if self.area == "G5_14" else "G5_14"
        super().enter(area, at)


class Act5(unittest.TestCase):
    def campaign(self, kind=Strong, start=START, area="G4_town", **more):
        return kind(PLACES, ("G4_town", "G5_town", "G6_town"), area, start, waypoints=("G5_1",), entering=ENTERING, books=BOOKS, **more)

    def test_it_is_played_from_the_end_of_act_4_to_the_interludes(self):
        world = self.campaign()
        done, log = play(world, "Act5BossDefeated", 5400)
        self.assertIn("Act5BossDefeated", world.flags, [v for e, v in log if e == "quest_put_off"])
        self.assertEqual(sorted({s.id for s in act5.STEPS} - set(done)), [])
        main = [s.id for s in act5.STEPS if s.main]
        self.assertEqual([i for i in done if i in main], main)
        self.assertLessEqual(set(BOOKS.values()), world.flags)

    def test_without_the_noble_terraces_it_comes_out_at_the_square(self):
        world = self.campaign(NoTerraces)
        done, log = play(world, "Act5BossDefeated", 5400)
        self.assertIn("Act5BossDefeated", world.flags, [v for e, v in log if e == "quest_put_off"])
        self.assertNotIn("G5_15", world.visits)
        self.assertLessEqual(set(BOOKS.values()), world.flags)

    def test_every_point_for_good_is_in_the_list(self):
        self.assertEqual({f for s in act5.STEPS if s.bonus == acts.POINTS for group in s.done for f in group if f.endswith("Used")}, set(BOOKS.values()))
        self.assertLessEqual(set(BOOKS.values()), set(quests.BOOKS))

    def test_a_way_an_area_asks_a_flag_for_is_shut_without_it(self):
        flags = START | {"CisternRatKingDefeated"}
        self.assertNotIn("G5_1", quests.hops_to("G5_town", START))
        self.assertIn("G5_5", quests.hops_to("G5_6", flags))
        self.assertNotIn("G5_town", quests.hops_to("G5_11", flags))
        self.assertNotIn("G4_town", quests.hops_to("G5_1", set()))

    def test_the_servers_list_says_where_the_den_of_pleasure_is(self):
        rows = [{"id": "G5_4", "connections": ["G5_9"]}, {"id": "G5_10", "connections": ["G5_9", "G5_11"]}, {"id": "G5_9", "connections": ["G5_4", "G5_10"]}]
        self.assertEqual(quests.graph()["G5_4"], ("G5_10",))
        self.assertEqual(quests.graph(rows)["G5_4"], ("G5_9",))
        self.assertIn("G5_10", quests.graph(rows)["G5_11"])

    def test_a_test_start_leaves_its_step_to_be_done(self):
        for step in act5.STEPS:
            if step.id != "a5_veronica":        # Veronica in the bag, which a start does not give
                self.assertIn(step.id, [s.id for s in quests.open_steps(set(quests.flags_before(step.area, step.id)))], step.id)

    def test_the_tables_agree(self):
        self.assertEqual([level for _, level in act5.ROUTE], sorted(level for _, level in act5.ROUTE))
        for area in {s.area for s in act5.STEPS} | set(act5.NEXT_TO) | {a for a, _ in act5.ROUTE}:
            self.assertIn(area, act5.NAMES)
        for a, b in act5.CLOSED_UNTIL:
            self.assertIn(b, act5.NEXT_TO[a])


if __name__ == "__main__":
    unittest.main()
