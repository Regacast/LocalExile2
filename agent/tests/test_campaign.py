"""A run that lasts: saves, a server that stops, faults of the agent."""
import contextlib
import io
import os
import pathlib
import tempfile
import time
import unittest

from poe2agent.feed import FeedError
from poe2agent import quests
from poe2agent.__main__ import summary
from poe2agent.offline import Keeper, keep_memory, newest_save, recall, test_start


class StandIn:
    """Server, agent and world in one."""
    process = type("Process", (), {"returncode": 134})
    log_file, save = "server.log", "run.save.json"

    def __init__(self, *outcomes, fails=0):
        self.running, self.started, self.outcomes, self.fails = True, 0.0, list(outcomes), fails
        self.now, self.starts, self.over, self.events, self.sent = 0.0, [], 0, [], {"move": (1, 0)}

    def step(self, _):
        if self.outcomes and (what := self.outcomes.pop(0)):
            raise what

    def again(self, in_town):
        self.starts.append(in_town)
        self.started = self.now
        if self.fails:
            self.fails -= 1
            raise SystemExit("the server stopped (code 1)")
        self.running = True

    def start_over(self):
        self.over += 1

    def release(self):
        pass

    def log(self, event, **_):
        self.events.append(event)

    def keeper(self):
        return Keeper(self, self, self, self.log, lambda: self.now)


class Lasting(unittest.TestCase):
    def test_a_server_that_stops_is_started_again_from_its_save(self):
        it = StandIn()
        keeper = it.keeper()
        it.now, it.running = 5000, False
        keeper.step(0)
        self.assertEqual((it.starts, it.over, it.sent, it.events), ([False], 1, {}, ["server_stopped", "server_back"]))
        it.now, it.running = 5010, False        # at once again: from the act's town
        keeper.step(0)
        self.assertEqual(it.starts, [False, True])
        it.now, it.running = 9000, False        # it had run for long: no failure in a row
        keeper.step(0)
        self.assertEqual(it.starts, [False, True, False])

    def test_it_gives_up_on_a_server_that_never_comes_back(self):
        it = StandIn(fails=99)
        it.now, it.running = 5000, False
        with self.assertRaises(SystemExit) as end:
            it.keeper().step(0)
        self.assertEqual(it.starts, [False, True, True, True, True])
        self.assertIn("run.save.json", str(end.exception))

    def test_a_server_that_does_not_answer_is_started_again_but_a_slow_area_is_waited_for(self):
        it = StandIn(*[FeedError("no player")] * 9)
        keeper = it.keeper()
        for it.now in (1000, 1300, 1590):
            keeper.step(0)
        self.assertEqual((it.starts, it.events), ([], ["waiting"]))
        it.now = 1601
        keeper.step(0)
        self.assertEqual(it.starts, [False])

    def test_a_fault_of_the_agent_does_not_end_the_run(self):
        it = StandIn(*[KeyError("x")] * 12, None, *[KeyError("x")] * 99)
        keeper = it.keeper()
        for _ in range(13):
            keeper.step(0)
        self.assertEqual((it.over, it.events), (1, ["agent_fault"] * 2))
        with self.assertRaises(SystemExit):
            for _ in range(200):
                it.outcomes.append(KeyError("x"))
                keeper.step(0)


class Files(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = pathlib.Path(folder.name)

    def test_the_newest_save_is_a_campaigns_and_never_a_test_starts(self):
        self.assertIsNone(newest_save(self.folder))
        for age, name in enumerate(("test-3.save.json", "run-2.save.json", "run-1.save.json", "run-2.save.json.bak", "run-2.save.memory.json")):
            (self.folder / name).write_text("{}")
            os.utime(self.folder / name, (time.time() - age * 60,) * 2)
        (self.folder / "run-2.save.json.bak").touch()
        self.assertEqual(newest_save(self.folder).name, "run-2.save.json")

    def test_what_the_agent_learnt_comes_back(self):
        path = self.folder / "run.memory.json"
        self.assertEqual(recall(path), {})
        keep_memory(path, {"deaths": 3, "quest_deaths": {"rust_king": (2, 9)}})
        self.assertEqual(recall(path), {"deaths": 3, "quest_deaths": {"rust_king": [2, 9]}})
        path.write_text("{")
        self.assertEqual(recall(path), {})


RUN = {"deaths": 7, "seconds_by_act": {"2": 5400.0, "1": 900.2}, "save": "x", "test_start": None}


class Progress(unittest.TestCase):
    def state(self, **run):
        return {"area": {"id": "G2_3"}, "player": {"level": 21}, "quest_flags": ["IronCountKilled", "CrowbellSkillBookUsed", "UnaSkillBookUsed"], "run": RUN | run}

    def test_it_counts_acts_books_and_time(self):
        self.assertEqual(len(set(quests.BOOKS)), 12)
        self.assertEqual(quests.progress(self.state()), {"act": 2, "area": "G2_3", "level": 21, "deaths": 7, "minutes_by_act": {"1": 15, "2": 90},
                                                         "books": 2, "books_in_all": 12, "test_start": None})
        # Without the headless server's count, as with the game's window.
        self.assertEqual(quests.progress(self.state() | {"run": None})["minutes_by_act"], {})

    def told(self, state):
        logged, agent = [], type("Agent", (), {"state": state, "level": 21, "memory": {"deaths": 1, "visits": {"G2_3": 1}, "kills": 5}, "spent": {"cast": 7.4}})
        with contextlib.redirect_stdout(io.StringIO()) as said:
            summary(lambda event, **values: logged.append((event, values)), agent)
        return logged[0][1], said.getvalue()

    def test_the_summary_says_how_far_it_came(self):
        values, said = self.told(self.state())
        self.assertEqual(said, "Act 2, level 21, 7 deaths, 2 of 12 passive books. Played act 1: 0:15 h, act 2: 1:30 h.\n")
        self.assertEqual((values["books"], values["deaths"], values["test_start"]), (2, 7, None))
        self.assertEqual(self.told(self.state() | {"run": None})[0]["deaths"], 1)
        self.assertEqual(self.told(None), ({"level": 21, "deaths": 1, "areas": ["G2_3"], "kills": 5, "spent": {"cast": 7}}, ""))

    def test_a_test_start_cannot_be_taken_for_a_campaign(self):
        values, said = self.told(self.state(test_start="level 21 Witch in G2_3"))
        self.assertEqual(values["test_start"], "level 21 Witch in G2_3")
        self.assertIn("NOT A CAMPAIGN RUN", said)


class TestStart(unittest.TestCase):
    def test_it_has_the_acts_before_done(self):
        given = test_start("G2_town:16")
        flags = set(given["Game_POE2_HEADLESS_TEST_FLAGS"].split(","))
        self.assertEqual(given["Game_POE2_HEADLESS_TEST_START"], "G2_town:16")
        self.assertEqual([s.id for s in quests.act1.STEPS if not quests.finished(s, flags)], [])
        self.assertIn("IronCountKilled", flags)
        self.assertFalse([f for f in flags if f.endswith("Held")])
        self.assertLessEqual({"CrowbellSkillBookUsed", "UnaSkillBookUsed"}, flags)

    def test_it_can_start_in_the_middle_of_an_act(self):
        flags = set(quests.flags_before("G1_7", "lachlann"))
        self.assertIn("GraveyardKeysUsed", flags)
        self.assertNotIn("BitterGuyDestroyed", flags)
        self.assertIn("X", test_start("G1_7:8", "lachlann", "X, ")["Game_POE2_HEADLESS_TEST_FLAGS"].split(","))
        with self.assertRaises(ValueError):
            quests.flags_before("G1_7", "no_such_step")


if __name__ == "__main__":
    unittest.main()
