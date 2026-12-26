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
| `GET /areas` | The areas the server has: `id`, `act`, `level`, `town` and `connections`, the areas next to it |
| `GET /map?radius=40` | Rows of `.` (walkable) and `#` (blocked) round the player. `left` and `top` are the cell of the first character |

Positions are grid cells and lists are sorted by distance from the player. `/state` lists what is within `radius` (at most 1000) except exits and `landmarks`, which are always listed. `/map` takes at most 150. Before a player is in the world both answer 503, and so does `/map` in an area without a walk map.

What the character is built from:

| Field | Meaning |
| --- | --- |
| `gear` | Worn (`slot`) and in the bag (`slot` null): `identified`, `usable`, `stats` by Stats Id with the feed's own `attack_dps`, `spell_hit`, `spell_seconds`, `spirit` and `grants_minions`, and `places`: each slot it fits with what comes off. Item ids count per inventory. An item on the ground has the same under `gear` |
| `passives` | Points left and the nodes that can be taken; null without the tree or a point to spend |
| `gems` | Socketed gems: `kind`, `mana`, `spirit`, `active`, `supports` and the free `sockets` |
| `uncut` | Uncut gems in the bag with the level most gems cut from them need, `raises` (the socketed gems it can raise), `spirits` (persistent skills it can become, with their Spirit) and for a support gem `fits`: what it can become and for which gem, with the factors the server gives `damage`, `speed`, `area`, `cost` and the minions' `life` and damage `taken` |
| `supports`, `orbs` | Support gems in the bag with what they fit, and the currency orbs that change worn gear |
| `minions`, `raisable`, `scrolls` | Living minions, corpses in Unearth's reach, Scrolls of Wisdom |

In a fight:

| Field | Meaning |
| --- | --- |
| `player` | also `spirit` (free and in all), `busy` (seconds until its action ends) and `resists` (whether the server counts resistances) |
| `monsters` | also `on_you` (it goes for the player, not a minion), `reach`, `speed` and `cursed` |
| `dangers` | Blows under way, shots in flight and burning ground: `shape` (`circle`, `line`, `cone`), place, `radius`, `in` (seconds until it strikes, 0 for all the time), `speed` of a line that flies and `angle` of a cone |

What its quests need:

| Field | Meaning |
| --- | --- |
| `landmarks` | Living bosses, NPCs, quest objects (`use`), quest chests, gates and other places one has only to come near (`gate`), the waypoint, a town portal, the stairs and lifts within the area (`way`), a quest's item on the ground (`item`) and a place where one falls while the player is near (`spot`), with `kind`, `type`, place and `ready`: whether there is something to do there with the character's quest flags. `via` is the `way` to take first when the place is on another floor (an exit has it too). One that is clicked from afar, like the Water Goddess, is listed where one can stand. In Acts 5 and 6 a `type` that begins with `Scenes/` is a part of the story the server plays when the player comes near (`Poe2LateScenes`): an `npc` it does not serve, or a `gate` named after the flag it sets. An NPC that sells has `shop`: `Magic`, `Weapons` or `Gamble` in the camp |
| `quest_flags`, `waypoints` | The flags set, and the ids of the areas whose waypoint it has been at |
| `travel` | Where the character can go from here besides the exits: `area`, `by`, `at` (the landmark to stand within 20 cells of, null for anywhere) and `missing` (quest flags without which the game does not show that pin yet) |
| `exits_by_click` | True with the live rules: an exit is taken by `use` with its id from within 6 cells, not by walking into it. The stairs within the area too: `use` with a stair's id walks up to it |
| `closed` | Areas the server could not make, for 15 minutes; their exits are gone meanwhile |
| `no_way_to` | Areas next to this one that its level has no way out to: a fault of the server's level, so that nobody looks for it. No place is told |
| `run` | Headless only: `deaths`, `seconds_by_act`, the `save` file and `test_start`, null for a campaign played from its beginning |
| `quest_items` | Books in the bag that give passive points when used |
| `talking` | A dialogue is open |
| `shop` | The open vendor window's stock: `id`, `name`, `gold` and `gear` (null for what is not worn, and for a gamble); null without one |

An item on the ground has `quest` true when a quest needs it.

`by` in `travel` is one of:

| Value | The way |
| --- | --- |
| `waypoint` | The World panel's pin of an area whose waypoint is known, from a waypoint (C→S `0x5b`) |
| `caravan` | A stop of the Act 2 caravan, from inside it (`0x143`) |
| `town` | A pin of one of a town's own connections: Act 4's islands from Kingsmarch, the Vastiri Outskirts from the first camp (`0x5b`) |
| `isle` | Kingsmarch's pin, from anywhere on an island without a waypoint (`0x5b`) |
| `portal` | A portal to the act's town, cast on the spot (`0xd0`, 1.5 seconds) and walked into |
| `back` | The town's portal back to where the last one was cast |

## Fair play

Unless `Game_POE2_AGENT_FAIR=0`, the feed tells only what a player would know, and `fair` in the state is true (`InstanceSessionPoe2.AgentFair.cs`). Monsters, items, objects and chests are left out beyond `Game_POE2_AGENT_VIEW` cells (70, an estimate of half the screen) or behind a wall. A blow is told once it is under way by a monster in sight, a shot or burning ground when it is itself in sight. A monster kind's `speed` is a guess (25) until one was seen to come, its `reach` (8) until one was seen to strike. Exits and landmarks are told once they were that near, and stay known for that instance of the area; in a town all are. The map goes no further than the view, whatever `radius` asks. `quest_flags` and `missing` hold only flags the quest log reads or that are the character's own items, rewards, meetings, visits and deeds (`Poe2Quests.PlayerKnows`). It also holds for the feed beside a graphical client.

## The player without a client

`Game_POE2_GEAR_GEM_LEVELS=1` makes "+N to Level of all Minion Skills" and its like on worn gear raise the socketed gems, and gives a weapon's own skill a level that goes with the item level (inferred, see `InstanceSessionPoe2.GearGemLevels.cs`).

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
| `use: id` | Click a landmark, but for a boss, a gate or a `spot`. The Gateway follows the dialogue that opens to its end: every option that moves a quest on, last the one that goes to the next act, then the first reward |
| `shop: id` | Click an NPC that sells: its quest options first, then the vendor window. It closes 10 seconds after the last purchase |
| `buy: id`, `sell: id`, `leave: true` | Buy a line of the open window, sell a thing of the bag, or close it. Gear lists its price as `sells` and its item level as `item_level`, an item on the ground whether it `fits`, the state the bag's free cells as `bag_free` |
| `use_item: id` | Use a quest item of the bag |
| `travel: area`, `by: way` | Go to an area of `travel`; `by` picks one way when there are several |
| `fresh: area` | The next visit to the area finds a new layout, as Ctrl and a click makes a new instance in the game |
| `save: true` | Write the save now |
| `cut: id`, `gem: name` | Cut an uncut skill, spirit or support gem, or raise the socketed gem of that name to its level |
| `socket: id`, `gem: name` | Put a support gem of the bag into a socketed gem |
| `orb: id`, `on: slot` | Use an orb of the bag on the item worn there |
| `sprint: true` | Hold the roll key while walking, half as fast again, until `sprint: false`, a stop or a skill |

The Gateway turns these into the messages the client sends for the same keys, so the session's rules hold. `Game_POE2_HEADLESS_CLASS`, `Game_POE2_HEADLESS_AREA` and `Game_POE2_HEADLESS_SEED` choose the class (Witch), the first area (G1_town) and the layouts (random). `Game_POE2_HEADLESS_SPEED` (1 to 10) runs the game's clock faster.

An area keeps its layout for the run. A seed that does not generate, or whose exits the ground does not join, gives way to another; an area no seed works for is closed for 15 minutes and the character goes back to where it came from, or to its act's town.

`Game_POE2_HEADLESS_SAVE` names a JSON file for the character: experience, gold, items, flags, waypoints, passives, gems, skill slots, weapon set, area, deaths and time per act. It is written at every area change and every 30 seconds, to a temporary file that then replaces it; the version before stays as `.bak`. `Game_POE2_HEADLESS_RESUME=1` goes on from it. It is this character's own save and has nothing to do with the client's. Without the variable nothing is saved. `Game_POE2_HEADLESS_RESUME_IN_TOWN=1` starts in the act's town instead of the area it was saved in.

For developers, `Game_POE2_HEADLESS_TEST_START=G3_town:33` with `Game_POE2_HEADLESS_TEST_FLAGS=A,B` makes a character for a later area with a level, gear and gems it did not earn (`Program.Poe2HeadlessTestStart.cs`). The log, the save and `run.test_start` say so.

The code is `Program.Poe2Headless.cs`, `Poe2HeadlessPlayer.cs`, `Poe2HeadlessLayouts.cs`, `Poe2HeadlessRun.cs` and `InstanceSessionPoe2.AgentTravel.cs`.

Names, quests and items come from the private dataset. Without it they are empty or fall back to type ids.

Tests: `AgentViewPoe2Tests` (one compares every message sent with and without polling), `Poe2AgentFeedTests`, `Poe2HeadlessPlayerTests`, `Poe2HeadlessCombatTests`, `AgentFairPoe2Tests`, `Poe2HeadlessQuestTests`, `Poe2HeadlessShopTests`, `Poe2HeadlessTravelTests` and `Poe2HeadlessRunTests`. Not yet checked with the graphical client.
