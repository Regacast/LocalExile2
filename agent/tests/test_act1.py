"""Act 1 from the Cemetery on, played through in a stand-in by the server's flags."""
import unittest

from poe2agent.acts import act1

from .campaign import Campaign, Place, play
from .test_quests import OPENED

UNA = [(("RingOfTheCountHeld",), ("RingOfTheCountUsed",), ("RingOfTheCountUsed",)), (("RingOfTheCountUsed",), (), ("UnaFindTheSeedSeen",)),
       (("UnaLuteQuestHaveLute",), ("UnaLuteQuestDeliveredLute",), ("UnaLuteQuestDeliveredLute",)),
       (("UnaLuteQuestDeliveredLute",), ("UnaSkillBookUsed",), ("UnaSkillBookHeld",))]
PLACES = {
    "G1_town": [Place("npc", "/UnaHoodedOneInjured", *UNA), Place("npc", "/Finn", (("CanopyQuestBossDefeated",), (), ("OminousAltarsQuestRewardTaken",))),
                Place("npc", "/ExecutionerFemaleNPCTown", (("ExecutionerFemaleNPCIntroduction",), (), ("TheExecutionerRewardTaken",))),
                Place("npc", "/HoodedMentorAfterIronCount", (("IronCountKilled",), ("Visited-G2_1",), ("TravelledToPlainsOfVastiri", "go:G2_1")))],
    "G1_9": [Place("boss", "/WifeMonster", ((), (), ("item:GraveyardKey1Held",)))],
    "G1_8": [Place("boss", "/HusbandMonster", ((), (), ("item:GraveyardKey2Held",)))],
    "G1_7": [Place("gate", "/GraveyardArenaDoorBlocker", (("GraveyardKey1Held", "GraveyardKey2Held"), (), ("GraveyardKeysUsed",))),
             Place("boss", "/BitterGuyBoss", ((), (), ("BitterGuyDestroyed", "item:RingOfTheCountHeld")))],
    "G1_11": [Place("boss", "/CrowBellBoss_", ((), (), ("item:CrowbellSkillBookHeld",)))],
    "G1_12": [Place("boss", "/VoodooKingBoss3", ((), (), ("CanopyQuestBossDefeated", "item:SpiritDraught1Held")))],
    "G1_13_1": [Place("chest", "/Lutebox", ((), (), ("item:UnaLuteQuestHaveLute",)))],
    "G1_13_2": [Place("boss", "/GuillotineExecutioner", ((), (), ("ExecutionerSlain",))),
                Place("npc", "/ExecutionerFemaleNPC", (("ExecutionerSlain",), (), ("ExecutionerFemaleNPCIntroduction",)))],
    "G1_15": [Place("boss", "/ManorGargoyleBoss", ((), (), ("item:ManorGargoyleHeld",)), floor=1), Place("boss", "/BaronBossHumanForm", ((), (), ("IronCountKilled",)), floor=2)],
}
BOOKS = {"CrowbellSkillBookHeld": "CrowbellSkillBookUsed", "UnaSkillBookHeld": "UnaSkillBookUsed",
         "SpiritDraught1Held": "SpiritDraught1Used", "ManorGargoyleHeld": "ManorGargoyleUsed"}
# Ogham Manor: up a stair to the middle, and by the lift to the Count and back.
MANOR = {"G1_15": [("Stairs", 0, 1), ("Stairs", 1, 0), ("Lift", 1, 2), ("Lift", 2, 1)]}


class Act1(unittest.TestCase):
    def test_it_is_played_from_the_cemetery_to_the_way_east(self):
        world = Campaign(PLACES, ("G1_town", "G2_town"), "G1_7", OPENED, waypoints=("G1_town",), floors=MANOR, books=BOOKS)
        done, log = play(world, "Visited-G2_1", 2400)
        self.assertEqual(world.area, "G2_1", [v for e, v in log if e == "quest_put_off"])
        steps = [s for s in act1.STEPS if s.id not in ("runes", "spikes", "stakes", "una", "summon", "roots", "devourer", "devourer_reward", "beira")]
        self.assertEqual(sorted(done), sorted(s.id for s in steps))
        self.assertEqual([i for i in done if i in {s.id for s in steps if s.main}], ["asinia", "draven", "gate", "lachlann", "geonor"])
        self.assertLessEqual(set(BOOKS.values()), world.flags)
        self.assertIn("way", world.clicked)         # the lift


if __name__ == "__main__":
    unittest.main()
