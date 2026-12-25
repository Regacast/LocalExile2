"""The Gateway's read-only state feed (Agents/docs/poe2-agent-feed.md)."""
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

    def _get(self, path):
        connection = http.client.HTTPConnection(self.host, self.port, timeout=self.timeout)
        try:
            connection.request("GET", path)
            answer = connection.getresponse()
            body = answer.read()
            if answer.status != 200:
                raise FeedError(f"{path}: {answer.status} {body[:120].decode(errors='replace')}")
            return json.loads(body)
        except (OSError, http.client.HTTPException, ValueError) as error:
            raise FeedError(f"{path}: {error}") from error
        finally:
            connection.close()

    def health(self):
        return self._get("/health")

    def state(self, radius=120):
        return self._get(f"/state?radius={radius}")

    def map(self, radius=150):
        return self._get(f"/map?radius={radius}")
