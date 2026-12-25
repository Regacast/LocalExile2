"""Act 2, played through in a stand-in by the server's flags, from the outskirts to the jungle."""
import unittest

from poe2agent import acts, quests
from poe2agent.acts import act2

from .campaign import Campaign, Place, play

CAME = ["IronCountKilled", "TravelledToPlainsOfVastiri"]
TAKEN = [("FlameRubyHeld", "ZarkaA2RubyReceived"), ("MastodonTusksHeld", "ZarkaA2TusksReceived"), ("EssenceOfTheWaterGodHeld", "ZarkaA2EssenceReceived")]
# What each place asks for and gives, as the NPCTalk rows and the bosses' rows have it.
PLACES = {
    "G2_1": [Place("boss", "/RathbreakerBoss", ((), (), ("RathbreakerDefeated",))),
             Place("npc", "/MarakethVastiriOutskirts", (("RathbreakerDefeated",), (act2.UNLOCKED,), (act2.UNLOCKED,)))],
    "G2_town": [
        Place("npc", "/RisuCaravan", ((), ("LockedGateSeen",), ("DefectorQuestGiveSeen", "LockedGateSeen")), (("LockedGateSeen",), (), ("RisuRevealedTraitorsPassage",))),
        Place("npc", "/MarakethMatriarchCouncil", ((), ("AsalaA2PursuingTheBeastSeen",), ("AsalaA2PursuingTheBeastSeen",)),
              (("GiantSkeletonSnakeBossDefeated",), ("A2PerennialKingSlain", "MatriarchGrantedArea_G2_12_1"), ("MatriarchGrantedArea_G2_12_1",)),
              (("HoodedOneA2Revealed",), ("Visited-G3_1",), ("go:G3_1",))),
        Place("npc", "/MarakethMystic", ((act2.UNLOCKED,), ("MatriarchGatesRewardTaken",), ("MatriarchGatesRewardTaken",)),
              (("DesertSandstormSeen",), (act2.HORN_WANTED,), (act2.HORN_WANTED,)), (("DesertSandstormSeen",), ("OpenTheDesertGatesRewardTaken",), ("OpenTheDesertGatesRewardTaken",)),
              *(((held,), (given,), (given,)) for held, given in TAKEN),
              (tuple(given for _, given in TAKEN), ("AncientGateKeyHeld", "SandstormHornUsed"), (act2.GATHERED,)),
              ((act2.GATHERED,), ("AncientGateKeyHeld", "SandstormHornUsed"), ("AncientGateKeyHeld",))),
        Place("npc", "/MarakethTrader", (("SuicideNoteHeld",), ("SuicideNoteDelivered",), ("SuicideNoteDelivered", "SuicideNoteUnavailable")),
              (("SuicideNoteDelivered",), ("FinalLetterSkillBookUsed",), ("FinalLetterSkillBookHeld",))),
        Place("npc", "/HoodedMentorReveal", (("A2PerennialKingSlain",), ("HoodedOneA2Revealed",), ("HoodedOneA2Revealed",))),
    ],
    "G2_10_2": [Place("boss", "/RudjaDreadEngineer", ((), (), ("RudjaFoundryDefeated",)))],
    "G2_3": [Place("boss", "/PerennialKingHumanBoss", ((), (), (act2.KING_FLED, "DesertSandstormSeen")))],
    "G2_4_1": [Place("boss", "/SerpentClanCasterBoss", ((), (), ("item:SerpentClanCasterBossDropHeld",)))],
    "G2_5_2": [Place("boss", "/MastodonBoss", ((), (), ("MastodonTusksBossKilled", "item:MastodonTusksHeld")))],
    "G2_7": [Place("boss", "/TitanBoss", ((), (), ("TitanQuestBossKilled", "item:FlameRubyHeld")))],
    "G2_4_3": [Place("npc", "/WaterGoddessUnnamed", ((), ("WaterGoddessPleaMade",), ("WaterGoddessPleaMade",))),
               Place("use", "/WaterGoddess_BurnInteract", (("WaterGoddessPleaMade",), ("WaterGoddessBurned",), ("WaterGoddessBurned",))),
               Place("spot", "/EssenceOfTheWaterGod", (("WaterGoddessBurned",), ("EssenceOfTheWaterGodHeld", "ZarkaA2EssenceReceived"), ("item:EssenceOfTheWaterGodHeld",)))],
    "G2_8": [Place("chest", "/SpireCorpseChest", ((), ("SuicideNoteHeld", "SuicideNoteDelivered"), ("item:SuicideNoteHeld",)))],
    "G2_9_2": [Place("boss", "/GiantSkeletonSnakeBoss_", ((), (), ("GiantSkeletonSnakeBossDefeated",)))],
    "G2_12": [Place("boss", "/PerennialKingStage2/PerennialKing", ((), (), ("A2PerennialKingSlain",)))],
}
BOOKS = {"SerpentClanCasterBossDropHeld": "SerpentClanCasterBossDropUsed", "FinalLetterSkillBookHeld": "FinalLetterSkillBookUsed"}
# The flags the client's Data has an area give to whoever comes in.
ENTERING = {"G2_town": (act2.UNLOCKED,), "G2_8": ("SandstormHornUsed",), "G2_12": ("GiantSkeletonSnakeBossDefeated",), "G3_1": ("TravelledToAct3",)}


class Act2(unittest.TestCase):
    def test_it_is_played_from_the_outskirts_to_the_jungle(self):
        world = Campaign(PLACES, ("G1_town", "G2_town"), "G2_1", CAME, entering=ENTERING, books=BOOKS)
        done, log = play(world, "Visited-G3_1", 3600)
        self.assertEqual(world.area, "G3_1", [v for e, v in log if e == "quest_put_off"])
        self.assertEqual(sorted({s.id for s in act2.STEPS} - set(done)), [])
        main = [s.id for s in act2.STEPS if s.main]
        self.assertEqual(sorted((i for i in done if i in main), key=main.index), [i for i in done if i in main])
        self.assertLessEqual(set(BOOKS.values()), world.flags)
        self.assertIn("caravan", {how for _, how, _, _ in world.travels_made})
        self.assertEqual([t for t in world.travels_made if t[3]], [])       # never to a stop the client does not show yet

    def test_every_point_for_good_is_in_the_list(self):
        self.assertEqual({flag for s in act2.STEPS if s.bonus == acts.POINTS for group in s.done for flag in group if flag.endswith("Used")}, set(BOOKS.values()))

    def test_one_who_is_past_a_part_of_it_is_not_sent_back(self):
        def main(*flags):
            return next(s.id for s in quests.open_steps({*CAME, act2.UNLOCKED, *flags}) if s.main)
        self.assertEqual(main("SandstormHornUsed"), "torgul")
        self.assertEqual(main("RisuRevealedTraitorsPassage", act2.KING_FLED, "DesertSandstormSeen", act2.HORN_WANTED, "ZarkaA2TusksReceived", "FlameRubyHeld"), "goddess")

    def test_a_test_start_can_begin_with_any_main_step(self):
        for step in act2.STEPS:
            if step.main:
                flags = set(quests.flags_before(step.area, step.id))
                self.assertEqual(next((s.id for s in quests.open_steps(flags) if s.main), None), step.id)
                self.assertIn("G2_1" if step.area == "G2_1" else "G2_town", quests.hops_to(step.area, flags), step.id)

    def test_the_stops_open_with_the_story(self):
        flags = {*CAME, act2.UNLOCKED}
        self.assertNotIn("G2_town", quests.hops_to("G2_3", flags))
        self.assertIn("G2_town", quests.hops_to("G2_3", flags | {"RisuRevealedTraitorsPassage"}))
        self.assertNotIn("G2_town", quests.hops_to("G2_9_2", flags | {act2.HORN_WANTED}))
        self.assertIn("G2_town", quests.hops_to("G2_9_2", flags | {act2.GATHERED}))


if __name__ == "__main__":
    unittest.main()
