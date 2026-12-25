# Agent state feed

An HTTP feed of the running session, for a program on the same PC. It is off by default and listens on `127.0.0.1` only. For a session with a client it is read-only.

Set `Game_POE2_AGENT_FEED_PORT` for the Gateway before starting it:

```powershell
$env:Game_POE2_AGENT_FEED_PORT = '8790'
```

| Request | Answer |
| --- | --- |
| `GET /health` | `server` and `in_world` |
| `GET /state?radius=100` | Area, player (life, mana, energy shield, flasks, skill bar), monsters, ground items, exits, objects, closed chests, quest objectives, gear, passives, gems and minions |
| `GET /map?radius=40` | Rows of `.` (walkable) and `#` (blocked) round the player. `left` and `top` are the cell of the first character |

Positions are grid cells and lists are sorted by distance from the player. `/state` lists what is within `radius` (at most 1000) except exits and `landmarks`, which are always listed. `/map` takes at most 150. Before a player is in the world both answer 503, and so does `/map` in an area without a walk map.

What the character is built from:

| Field | Meaning |
| --- | --- |
| `gear` | Worn (`slot`) and in the bag (`slot` null): `identified`, `usable`, `stats` by Stats Id with the feed's own `attack_dps`, `spell_hit`, `spell_seconds`, `spirit` and `grants_minions`, and `places`: each slot it fits with what comes off. Item ids count per inventory. An item on the ground has the same under `gear` |
| `passives` | Points left and the nodes that can be taken; null without the tree or a point to spend |
| `gems`, `uncut` | Socketed skill gems, and uncut ones in the bag with the level most gems cut from them need |
| `minions`, `raisable`, `scrolls` | Living minions, corpses in Unearth's reach, Scrolls of Wisdom |

What its quests need:

| Field | Meaning |
| --- | --- |
| `landmarks` | Living bosses, NPCs, quest objects (`use`), quest chests, the memorial gate and the waypoint, with `kind`, `type`, place and `ready`: whether there is something to do there with the character's quest flags. An NPC that sells has `shop`: `Magic`, `Weapons` or `Gamble` in the camp |
| `quest_flags`, `waypoints` | The flags set, and the ids of the areas whose waypoint it has been at |
| `quest_items` | Books in the bag that give passive points when used |
| `talking` | A dialogue is open |
| `shop` | The open vendor window's stock: `id`, `name`, `gold` and `gear` (null for what is not worn, and for a gamble); null without one |

An item on the ground has `quest` true when a quest needs it.

## The player without a client

With `Game_POE2_HEADLESS=1` the Gateway takes no client. It plays one new character itself, and the feed (port 8790 when unset) also takes input:

`POST /act` with `Content-Type: application/json` and any of these fields. Cells are relative to the player.

| Field | Meaning |
| --- | --- |
| `move: [x, y]` | Walk that way until the next `move`; `[0, 0]` stops |
| `attack: true`, `aim: [x, y]` | Hold the attack on the monster at that place: with a wand the best of the socketed spells, else the starting slam on groups or the basic attack, at their own rates |
| `dodge: [x, y]`, `flask: 1` or `2`, `pick_up: id`, `respawn: true` | Once |
| `equip: id`, `slot: name` | Wear an item of the bag; what comes off falls to the ground. Not in a town |
| `identify: id`, `drop: id` | Use a Scroll of Wisdom on an item of the bag, or drop it (not in a town) |
| `passive: [node, choice]` | Spend a point; `choice` is 0 for a node without one |
| `use: id` | Click a landmark. The Gateway follows the dialogue that opens to its end: every option that moves a quest on, then the first reward |
| `shop: id` | Click an NPC that sells: its quest options first, then the vendor window. It closes 10 seconds after the last purchase |
| `buy: id`, `sell: id`, `leave: true` | Buy a line of the open window, sell a thing of the bag, or close it. Gear lists its price as `sells`, an item on the ground whether it `fits`, the state the bag's free cells as `bag_free` |
| `use_item: id` | Use a quest item of the bag |
| `travel: area` | From within 20 cells of the waypoint to an area whose waypoint is known |
| `cut: id`, `gem: name` | Cut an uncut gem, or raise the socketed gem of that name to its level |

The Gateway turns these into the messages the client sends for the same keys, so the session's rules hold. `Game_POE2_HEADLESS_CLASS`, `Game_POE2_HEADLESS_AREA` and `Game_POE2_HEADLESS_SEED` choose the class (Witch), the first area (G1_town) and the layouts (random). `Game_POE2_HEADLESS_SPEED` (1 to 10) runs the game's clock faster. Nothing is saved. The code is `Program.Poe2Headless.cs` and `Poe2HeadlessPlayer.cs`.

Names, quests and items come from the private dataset. Without it they are empty or fall back to type ids.

Tests: `AgentViewPoe2Tests` (one compares every message sent with and without polling), `Poe2AgentFeedTests`, `Poe2HeadlessPlayerTests`, `Poe2HeadlessQuestTests` and `Poe2HeadlessShopTests`. Not yet checked with the graphical client.
