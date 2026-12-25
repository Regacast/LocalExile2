"""A run that lasts: saves, a server that stops, faults of the agent."""
import os
import pathlib
import tempfile
import time
import unittest

from poe2agent.feed import FeedError
from poe2agent.offline import Keeper, keep_memory, newest_save, recall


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


if __name__ == "__main__":
    unittest.main()
