"""Whether keys may be sent now: only to a game that plays on LocalExile2 on this PC."""
import ipaddress

LIVE_PORTS = (6112, 20481)      # the official instance and login ports


class Blocked(Exception):
    """No key is sent; the text says why."""


def judge(connections, gateway_port):
    """Why the game in front may not be played, or None. connections: its established (address, port) pairs."""
    remote = [(ipaddress.ip_address(address.removeprefix("::ffff:")), port) for address, port in connections]
    if any(not address.is_loopback and port in LIVE_PORTS for address, port in remote):
        return "the game in front is connected to an online game server"
    if not any(address.is_loopback and port == gateway_port for address, port in remote):
        return "the window in front is not a game connected to LocalExile2 on this PC"
    return None


class Guard:
    """Asks the server and Windows again and again; allow() raises Blocked unless both say yes."""

    def __init__(self, feed, gateway_port, foreground, connections):
        self.feed, self.gateway_port = feed, gateway_port
        self.foreground, self.connections = foreground, connections
        self.checked = None     # (process, time, why not)

    def allow(self, now):
        process = self.foreground()
        if self.checked is None or self.checked[0] != process or not 0 <= now - self.checked[1] < 1:
            why = judge(self.connections(process), self.gateway_port)
            if why is None:
                health = self.feed.health()
                if health.get("server") != "LocalExile2" or not health.get("in_world"):
                    why = "LocalExile2 has no player in the world"
            self.checked = process, now, why
        if self.checked[2] is not None:
            raise Blocked(self.checked[2])
