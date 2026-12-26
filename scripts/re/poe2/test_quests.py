"""Self-check of quests.py's bonuses for good, on hand-made rows (no game files needed)."""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import quests  # noqa: E402

FLAGS = ["SpiritDraught1Used", "MedallionsUsedMaster", "MedallionSerpentActive", "BookUsed", "MillerDefeated", "FinnPotionUsed", "ShrineActivated"]
STATS = ["base_spirit", "num_charm_slots", quests.PLACEHOLDER, "base_maximum_life"]


def skill(name, flag, *stats):
    row = {"Id": name, "QuestFlag": flag, "Stats": [s for s, _ in stats]}
    return row | {f"Stat{n}Value": stats[n - 1][1] if n <= len(stats) else 0 for n in range(1, 5)}


def reward(flag, points, *stats):
    return {"QuestFlag": flag, "_1": points, "_7": points, "RewardStats": [s for s, _ in stats], "RewardStatsValues": [v for _, v in stats]}


TABLES = {
    "Stats": [{"Id": s} for s in STATS],
    "PassiveSkills": [
        skill("QuestFlagRewardPassiveSpiritDraught1Used", 0, (0, 30)),
        skill("QuestFlagRewardPassiveMedallion", 1),                            # heads the choice below
        skill("QuestFlagRewardPassiveMedallionSerpentActive____", 1, (1, 1)),   # hangs on the choice's own flag
        skill("QuestFlagRewardPassiveOther", 6, (3, 5)),
        skill("strength1", None, (3, 9)),
    ],
    "QuestStaticRewards": [reward(0, 0, (2, 1)), reward(3, 2), reward(4, 0, (2, 1)), reward(5, 0, (3, 10))],
}


class Bonuses(unittest.TestCase):
    def test_a_placeholder_gives_way_to_the_passive_skills_stats(self):
        with mock.patch.object(quests.dat, "table", TABLES.__getitem__):
            got = quests.passive_rewards(FLAGS)
        self.assertEqual(got["SpiritDraught1Used"], {"points": 0, "weaponSet": 0, "stats": [["base_spirit", 1, 30]]})
        self.assertEqual(got["MedallionSerpentActive"]["stats"], [["num_charm_slots", 2, 1]])
        self.assertNotIn("MedallionsUsedMaster", got)
        self.assertEqual(got["ShrineActivated"]["stats"], [["base_maximum_life", 4, 5]])
        self.assertEqual(got["BookUsed"], {"points": 2, "weaponSet": 2, "stats": []})
        self.assertEqual(got["FinnPotionUsed"]["stats"], [["base_maximum_life", 4, 10]])


if __name__ == "__main__":
    unittest.main()
