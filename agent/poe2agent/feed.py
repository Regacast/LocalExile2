"""The Gateway's state feed (Agents/docs/poe2-agent-feed.md)."""
import http.client
import json
import urllib.parse


class FeedError(Exception):
    """No usable state: the server is off, or no player is in the world."""


LOCAL_HOSTS = ("127.0.0.1", "localhost")


class Feed:
    def __init__(self, url, timeout=2.0):
        parts = urllib.parse.urlsplit(url)
        if parts.scheme != "http" or parts.hostname not in LOCAL_HOSTS:
            raise ValueError(f"the feed must be on this PC (http://127.0.0.1:port), not {url}")
        self.host, self.port, self.timeout = parts.hostname, parts.port or 80, timeout

    def _ask(self, method, path, body=None):
        connection = http.client.HTTPConnection(self.host, self.port, timeout=self.timeout)
        try:
            connection.request(method, path, None if body is None else json.dumps(body),
                               {} if body is None else {"Content-Type": "application/json"})
            answer = connection.getresponse()
            text = answer.read()
            if answer.status != 200:
                raise FeedError(f"{path}: {answer.status} {text[:120].decode(errors='replace')}")
            return json.loads(text)
        except (OSError, http.client.HTTPException, ValueError) as error:
            raise FeedError(f"{path}: {error}") from error
        finally:
            connection.close()

    def health(self):
        return self._ask("GET", "/health")

    def state(self, radius=120):
        return self._ask("GET", f"/state?radius={radius}")

    def map(self, radius=150):
        return self._ask("GET", f"/map?radius={radius}")

    def areas(self):
        """The areas the server has, each with its act, level and the areas next to it. Empty from a server that does not say."""
        try:
            return self._ask("GET", "/areas")
        except FeedError:
            return []
