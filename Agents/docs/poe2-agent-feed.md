# Agent state feed

A read-only HTTP feed of the running session, for a program on the same PC. It is off by default, listens on `127.0.0.1` only and cannot act in the game.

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

Names, quests and items come from the private dataset. Without it they are empty or fall back to type ids.

Tests: `AgentViewPoe2Tests` (one compares every message sent with and without polling) and `Poe2AgentFeedTests`. Not yet checked with the graphical client.
