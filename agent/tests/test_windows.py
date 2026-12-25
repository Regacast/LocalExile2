"""The Windows code against stand-ins for user32 and iphlpapi, so it also runs elsewhere."""
import ctypes
import importlib
import struct
import sys
import unittest
from unittest import mock

from poe2agent.guard import Blocked
from tests.test_agent import config


class Windows(unittest.TestCase):
    def setUp(self):
        self.dlls = {"user32": mock.MagicMock(), "iphlpapi": mock.MagicMock()}
        with mock.patch.object(ctypes, "WinDLL", lambda name, **_: self.dlls[name], create=True):
            sys.modules.pop("poe2agent.windows", None)
            self.windows = importlib.import_module("poe2agent.windows")
        self.dlls["user32"].SendInput.return_value = 1
        self.guard = mock.MagicMock()
        self.body = self.windows.WindowsBody(config(), self.guard)

    def test_holds_and_lets_go(self):
        self.body.move(("w", "d"))
        self.body.attack(True)
        self.body.move(("w",))
        self.assertEqual(self.body.down, {"w", "q"})
        self.body.release()
        self.assertEqual(self.body.down, set())
        self.assertEqual(self.dlls["user32"].SendInput.call_count, 6)

    def test_no_press_when_the_guard_says_no_but_keys_still_go_up(self):
        self.body.move(("w",))
        self.guard.allow.side_effect = Blocked("no")
        for press in (lambda: self.body.attack(True), lambda: self.body.click(1, 1), self.body.respawn):
            with self.assertRaises(Blocked):
                press()
        self.assertEqual(self.dlls["user32"].SendInput.call_count, 1)
        self.dlls["user32"].SetCursorPos.assert_not_called()
        self.body.release()
        self.assertEqual(self.body.down, set())

    def test_reads_the_connection_tables(self):
        port = lambda p: int.from_bytes(p.to_bytes(2, "big"), sys.byteorder)
        four = [struct.pack("<I4sI4sII", state, bytes(4), 0, bytes(address), port(p), pid) for state, address, p, pid in (
            (5, (127, 0, 0, 1), 6112, 77), (2, (127, 0, 0, 1), 6112, 77), (5, (203, 0, 113, 5), 443, 88))]
        six = [struct.pack("<16sII16sIIII", bytes(16), 0, 0, bytes(15) + b"\1", 0, port(6112), 5, 77)]

        def answer(table, size, order, family, kind, reserved):
            if table is not None:
                rows = four if family == 2 else six
                data = struct.pack("<I", len(rows)) + b"".join(rows)
                ctypes.memmove(table, data, len(data))
            return 0
        self.dlls["iphlpapi"].GetExtendedTcpTable.side_effect = answer
        self.assertEqual(self.windows.established(77), [("127.0.0.1", 6112), ("::1", 6112)])
        self.assertEqual(self.windows.established(88), [("203.0.113.5", 443)])


if __name__ == "__main__":
    unittest.main()
