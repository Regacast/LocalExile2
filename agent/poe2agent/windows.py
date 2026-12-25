"""Keys and mouse for the game window on Windows. Every press asks the guard first."""
import ctypes
import socket
import struct
import time
from ctypes import wintypes

SCAN = {**{k: c for k, c in zip("1234567890", range(0x02, 0x0C))}, **{k: c for k, c in zip("qwertyuiop", range(0x10, 0x1A))},
        **{k: c for k, c in zip("asdfghjkl", range(0x1E, 0x27))}, **{k: c for k, c in zip("zxcvbnm", range(0x2C, 0x33))}, "space": 0x39}
MOUSE = {"left_mouse": (0x0002, 0x0004), "right_mouse": (0x0008, 0x0010)}
KEY_UP, KEY_SCAN = 0x0002, 0x0008
ESTABLISHED, OWNER_PID_ALL, AF_INET, AF_INET6 = 5, 5, 2, 23

user32 = ctypes.WinDLL("user32", use_last_error=True)
iphlpapi = ctypes.WinDLL("iphlpapi")
user32.GetForegroundWindow.restype = wintypes.HWND
user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
user32.GetClientRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
user32.ClientToScreen.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.POINT)]
user32.GetAsyncKeyState.restype = ctypes.c_short


class _Keyboard(ctypes.Structure):
    _fields_ = [("vk", wintypes.WORD), ("scan", wintypes.WORD), ("flags", wintypes.DWORD), ("time", wintypes.DWORD),
                ("extra", ctypes.c_size_t)]


class _Mouse(ctypes.Structure):
    _fields_ = [("dx", wintypes.LONG), ("dy", wintypes.LONG), ("data", wintypes.DWORD), ("flags", wintypes.DWORD),
                ("time", wintypes.DWORD), ("extra", ctypes.c_size_t)]


class _Either(ctypes.Union):
    _fields_ = [("keyboard", _Keyboard), ("mouse", _Mouse)]


class _Input(ctypes.Structure):
    _fields_ = [("type", wintypes.DWORD), ("value", _Either)]


user32.SendInput.argtypes = [wintypes.UINT, ctypes.POINTER(_Input), ctypes.c_int]


def foreground_process():
    process = wintypes.DWORD()
    user32.GetWindowThreadProcessId(user32.GetForegroundWindow(), ctypes.byref(process))
    return process.value


def established(process):
    """The (address, port) pairs a process is connected to."""
    found = []
    for family, row_format, address_at, port_at, pid_at in (
            (AF_INET, "<I4sI4sII", 3, 4, 5), (AF_INET6, "<16sII16sIIII", 3, 5, 7)):
        size = wintypes.ULONG(0)
        iphlpapi.GetExtendedTcpTable(None, ctypes.byref(size), False, family, OWNER_PID_ALL, 0)
        table = ctypes.create_string_buffer(size.value + 4096)      # connections can open between the two calls
        size.value = len(table)
        if iphlpapi.GetExtendedTcpTable(table, ctypes.byref(size), False, family, OWNER_PID_ALL, 0):
            raise OSError("Windows did not list the connections")
        count, row = struct.unpack_from("<I", table)[0], struct.calcsize(row_format)
        for i in range(count):
            fields = struct.unpack_from(row_format, table, 4 + i * row)
            state = fields[0] if family == AF_INET else fields[6]
            if state == ESTABLISHED and fields[pid_at] == process:
                found.append((socket.inet_ntop(socket.AF_INET if family == AF_INET else socket.AF_INET6, fields[address_at]),
                              socket.ntohs(fields[port_at] & 0xFFFF)))
    return found


class WindowsBody:
    def __init__(self, config, guard):
        user32.SetProcessDPIAware()
        self.config, self.guard = config, guard
        self.down, self.attacking = set(), False
        for name in (*config["keys"].values(),):
            if name not in SCAN and name not in MOUSE and name != config["keys"]["stop"]:
                raise ValueError(f"config.toml: unknown key {name!r}")

    # ---- raw input
    def _send(self, name, press):
        if press:
            self.guard.allow(time.monotonic())
        if name in MOUSE:
            event = _Input(0, _Either(mouse=_Mouse(0, 0, 0, MOUSE[name][0 if press else 1], 0, 0)))
        else:
            event = _Input(1, _Either(keyboard=_Keyboard(0, SCAN[name], KEY_SCAN | (0 if press else KEY_UP), 0, 0)))
        if user32.SendInput(1, ctypes.byref(event), ctypes.sizeof(_Input)) != 1:
            raise OSError("Windows refused the input: run the agent with the same rights as the game")
        (self.down.add if press else self.down.discard)(name)

    def _hold(self, name, wanted):
        if wanted != (name in self.down):
            self._send(name, wanted)

    def _point(self, x_share, y_share, right=0.0, up=0.0):
        self.guard.allow(time.monotonic())
        window, area, corner = user32.GetForegroundWindow(), wintypes.RECT(), wintypes.POINT(0, 0)
        user32.GetClientRect(window, ctypes.byref(area))
        user32.ClientToScreen(window, ctypes.byref(corner))
        scale = area.bottom / 1080
        x, y = right * self.config["screen"]["pixels_across"] * scale, -up * self.config["screen"]["pixels_up"] * scale
        # Never as far as the flasks and the skill bar: only the direction matters beyond that.
        longest = area.bottom * 0.3
        shrink = min(1.0, longest / max(1.0, (x * x + y * y) ** 0.5))
        user32.SetCursorPos(int(corner.x + area.right * x_share + x * shrink), int(corner.y + area.bottom * y_share + y * shrink))

    # ---- what the agent uses
    def move(self, keys):
        for key in "wasd":
            self._hold(key, key in keys)

    def attack(self, on):
        self._hold(self.config["keys"]["attack"], on)

    def aim(self, right, up):
        self._point(0.5, 0.48, right, up)

    def tap(self, key):
        self._send(key, True)
        time.sleep(0.04)
        self._send(key, False)

    def click(self, right, up):
        self.aim(right, up)
        time.sleep(0.03)
        self.tap("left_mouse")

    def respawn(self):
        self._point(*self.config["screen"].get("respawn_button", (0.5, 0.8)))
        time.sleep(0.05)
        self.tap("left_mouse")

    def release(self):
        for name in tuple(self.down):
            self._send(name, False)

    def stop_pressed(self):
        name = self.config["keys"]["stop"].lower()
        code = 0x6F + int(name[1:]) if name[0] == "f" and name[1:].isdigit() else ord(name.upper())
        return bool(user32.GetAsyncKeyState(code) & 0x8001)
