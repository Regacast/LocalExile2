# Agent state feed

An HTTP feed of the running session, for a program on the same PC. It is off by default and listens on `127.0.0.1` only. For a session with a client it is read-only.

Set `Game_POE2_AGENT_FEED_PORT` for the Gateway before starting it:

```powershell
$env:Game_POE2_AGENT_FEED_PORT = '8790'
```

| Request | Answer |
| --- | --- |
| `GET /health` | `server` and `in_world` |
| `GET /state?radius=100` | Area, player (life, mana, energy shield, flasks, skill bar), monsters, ground items, exits, objects, closed chests and quest objectives |
| `GET /map?radius=40` | Rows of `.` (walkable) and `#` (blocked) round the player. `left` and `top` are the cell of the first character |

Positions are grid cells and lists are sorted by distance from the player. `/state` lists what is within `radius` (at most 1000) except exits, which are always listed. `/map` takes at most 150. Before a player is in the world both answer 503, and so does `/map` in an area without a walk map.

## The player without a client

With `Game_POE2_HEADLESS=1` the Gateway takes no client. It plays one new character itself, and the feed (port 8790 when unset) also takes input:

`POST /act` with `Content-Type: application/json` and any of these fields. Cells are relative to the player.

| Field | Meaning |
| --- | --- |
| `move: [x, y]` | Walk that way until the next `move`; `[0, 0]` stops |
| `attack: true`, `aim: [x, y]` | Hold the basic attack on the monster at that place, at the weapon's own rate |
| `dodge: [x, y]`, `flask: 1` or `2`, `pick_up: id`, `respawn: true` | Once |

The Gateway turns these into the messages the client sends for the same keys, so the session's rules hold. `Game_POE2_HEADLESS_CLASS`, `Game_POE2_HEADLESS_AREA` and `Game_POE2_HEADLESS_SEED` choose the class (Warrior), the first area (G1_town) and the layouts (random). Nothing is saved. The code is `Program.Poe2Headless.cs` and `Poe2HeadlessPlayer.cs`.

Names, quests and items come from the private dataset. Without it they are empty or fall back to type ids.

Tests: `AgentViewPoe2Tests` (one compares every message sent with and without polling), `Poe2AgentFeedTests` and `Poe2HeadlessPlayerTests`. Not yet checked with the graphical client.
