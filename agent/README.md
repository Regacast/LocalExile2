# Local agent

Plays LocalExile2 on the same PC. Ordinary code walks, fights, drinks flasks and picks up loot about ten times a second. A small local LLM (through [Ollama](https://ollama.com)) chooses the goals: keep exploring, or walk to one of the exits. It uses no paid service and sends nothing off the PC.

It needs Python 3.11 or newer (nothing to install with pip), the built server with its data, and Ollama. `play` also needs Windows and the game's client.

## Set up

```powershell
ollama pull llama3.2:3b
cd agent
py -m poe2agent check
py -m poe2agent sim
```

`check` tests the server and the LLM without pressing a key. `sim` plays a small stand-in world, so it works before the server is set up.

It follows a speedrunner's route through Act 1: straight from area to area, past monsters that are not in the way, fighting for experience only when it is short of the level runners enter the next area at. From that level on the LLM decides when to go. The areas and levels are in `[route]` in `config.toml`; `enabled = false` lets the LLM choose among every area instead. After three deaths in an area it goes back until it has gained a level.

In the game: turn on WASD movement, use windowed fullscreen, and set the graphics low enough to leave about 3 GB of GPU memory for the LLM. Put your attack on Q or change `config.toml`.

## Play without the game's client

```powershell
py -m poe2agent offline --minutes 60
```

This starts the server itself, puts a new level 1 Witch in Clearfell Encampment and plays it. Areas, monsters, loot and quests are the server's, made from the private dataset; no client, login or game window is used. A page opens with a live map: the known walls, the character and its path, monsters, loot and exits, with level, kills, deaths and the LLM's reason. It is at `http://127.0.0.1:8791/`, only on this PC. Ctrl+C stops everything.

```powershell
py -m poe2agent offline --resume
```

The server saves the character in `agent/runs/run-….save.json` at every area change and every half minute; `--resume` goes on from the newest one, `--resume FILE` from another. It has nothing to do with the client's saves. A server that stops or no longer answers is started again from the save, the second time in a row in the act's town, and after five quick failures the run ends. At its end a run says how far it came: act, level, deaths, time in each act, and how many of the 12 passive books it has. The map page shows the same.

The dataset must be in the repository's `data` folder. `[offline]` in `config.toml` sets the class, the first area and the server's switches.

`speed` in `[offline]` runs the game up to 10 times as fast; `--minutes` counts the game's minutes. 4 or 5 is known to work.

### Fair play

By default the server tells the player only what a person at the game would know: monsters, items and chests on the screen with no wall between, the ground as far as the screen, exits and quest places once she has been near them (a camp's from the start), her own things, and of the quest markers those the quest log, her items or her own deeds show. She has to look for the way, so a run takes longer. How far the screen reaches (70 cells) is an estimate.

`Game_POE2_AGENT_FAIR = "0"` in `[offline.server]` tells her all the server knows. That is for finding faults, not for judging how far she gets.

### Finding the way

She looks for a way out or a quest place she has not seen as speedrunners do: along one outer wall, away from where she came in, and dead ends last. Where a guide says otherwise, `TELLS` in `poe2agent/acts` has its word for it, with its source. When she only fights for experience she still takes the nearest unseen place first.

She walks round ways out she does not mean to take.

Tried on this server's own layouts of nine ways through Act 1, seconds of walking until the way out was reached, the mean of 12 layouts each (a search was stopped at 600):

| Way | Nearest place first | As now |
| --- | --- | --- |
| Clearfell to the Grelwood | 241 | 36 |
| Grelwood to the Grim Tangle | 198 | 198 |
| Grelwood to the Red Vale | 398 | 76 |
| Grim Tangle to the Cemetery | 199 | 106 |
| Hunting Grounds to the Farmlands | 247 | 101 |
| Hunting Grounds to Freythorn | 275 | 75 |
| Farmlands to the Village | 288 | 134 |
| Village to the Ramparts | 171 | 110 |
| Ramparts to the Manor | 406 | 99 |

The numbers behind it were chosen on layouts 1 to 6; on 7 to 12 alone it does as well. The later acts were not measured.

### The later acts

They are on when `data/poe2` has `monster-varieties-later.json`, `monster-packs-later.json` and `server-objects-later.json`, which `scripts/re/poe2/install_data.py --later-acts` makes (`[offline.server]`, `"auto"`). `--late-bosses` adds `bosses-late.json`, the later bosses' own moves. The log's `later_acts` line says whether they are on.

She travels as the client does: waypoints, the Act 2 caravan's stops, Kingsmarch's islands, the towns' pins of the next act, and a town portal when the way back is long. A way she cannot reach is given up after a while: she leaves the area, which has another layout when she comes back. An area the server cannot make is tried with other seeds, then left out for a while.

To try a later area without playing for hours:

```powershell
py -m poe2agent offline --test-start G3_town:33
```

This puts a level 33 character in that area, with the quests of the acts before done, those acts' towns as waypoints, magic gear, flasks and uncut gems of its level, and its passive points to spend. `--test-until STEP` also does that act's steps listed before one, `--test-flags A,B` sets more quest flags. It did not earn any of this, so it is never a campaign run: its files are named `test-…`, `--resume` alone never takes them, and the log, the summary, the save and the map page say TEST START for as long as it lasts.

### Quests

In `offline` the quests come first (`[quests]`), as steps in `poe2agent/acts`, a file for each act: the area, the place or boss, the level to start at, and what it gives. What can be done in an area comes before the way elsewhere. A step begun is finished before another, unless she dies at it or cannot go on. Too weak for all of them, she fights where the route suits her level. She takes waypoints back to the camp.

- **The way on:** the Red Vale's runes, Renly's spikes, the Hooded One, Una, the Grim Tangle's roots, Asinia and Draven for their keys, the memorial gate, Lachlann.
- **Passive points for good:** the Crowbell in the Hunting Grounds and Una's lute in the Ogham Farmlands, 2 passive and 2 weapon set points each. The books are used at once.
- **Left out:** the Rust King of the Red Vale. This server does not place him, and gives the runes without him.
- **Other rewards:** the Devourer (gold, a support gem), the King in the Mists (a charm), the Executioner (an uncut gem). Then Count Geonor.

This dataset gives nothing lasting for Beira, Candlemass and the King in the Mists' skull, so she does not go out of her way for them. Finn's potion (10 life) and the Scarecrow's drop are left out too: nothing on this server gives them. `side = false` leaves out all that the way on does not need.

Seen on real maps so far: up to the Grim Tangle's open roots and the way into the Cemetery. The steps after that are only tested in the stand-in world or not at all. The roots need a `quest-objects.json` written since `quest_objects.py` writes `baseEvents`; without it the server leaves out Una's call point.

**Act 2** begins with the Hooded One's way east, once the Count is dead:

- **The way on:** Rathbreaker, Zarka's caravan, Asala and Risu in the camp, Jamanra at the Halani Gates; then the Mastodon Tusks, the Flame Ruby and the Water Goddess' essence, from which Zarka makes the horn; Tor Gul in the Spires of Deshar, Jamanra on the Dreadnought, and the Hooded One's story.
- **Passive points for good:** Kabala in Keth, and the final letter from a Fallen Dekhara in Deshar, for which Shambrin gives a book. 2 passive and 2 weapon set points each.
- **Left out:** the Ascent to Power, Balbala, and the relics of the Valley of the Titans.

Act 2 is played through in the stand-in world only, not yet on real maps. Between the Buried Shrines (level 23) and Deshar (28) she has to gain some levels first. Travelling to Deshar counts as blowing the horn: this server has no sandstorm to part.

### The Witch

She plays a minion build after two levelling guides: [Act 1](https://allthings.how/path-of-exile-2-witch-minion-leveling-build/) and [levels 9 to 24](https://allthings.how/path-of-exile-2-minion-witch-levels-9-24/). She starts with what the Riverbank gives, which these runs skip: a wand, a Rattling Sceptre with its two Skeletal Warriors, and an uncut gem.

- **Skills:** Unearth on corpses, Ice Nova when they are close, a curse first on big ones (on a pack only out of a full pool: it costs as much as seven Essence Drains), Contagion on packs (once she has Essence Drain only on one that has not reached her yet), Essence Drain on the target and then on the others of its pack, an offering on big ones, Flame Wall while that brings Raging Spirits, else the wand's bolt. Curses go only on monsters their gem's level reaches. She sends her minions at what goes for her.
- **Staying alive:** she casts while no blow would land before the cast is over. Else she goes where the least strikes, behind her minions, away from packs that sleep, and out of what the feed's `dangers` tells of. Rolling breaks off a cast. With little life left she sprints back the way she came. `[fight.caster]` has the numbers.
- **Gems:** `[gems]` is the order she cuts and raises them in, as uncut gems drop. Past the list each use of a gem has a worth and the best is taken: Essence Drain, Contagion and Unearth are raised before anything new, then come the minions the free Spirit is enough for (`persistent`, Raging Spirits first, with Flame Wall to bring them) and new skills (`later`), none from an uncut gem below the level a player needs for it. Support gems go where they do most as this server counts them (`[gems.supports]`), but the main skills only take those of `only`, and no gem those of `never`.
- **Orbs:** Transmutation, Augmentation, Regal, Exalted and Alchemy on what she wears, boots and weapon first, the last two of each kind on nothing else. The dear ones wait for the weapon of level 16 (`gear.orbs`).
- **Passives:** `[passives]` lists the points by node id, up to about level 50: Raw Power, Pure Energy, Dampening Shield and Melding for the energy shield, then the clusters that raise her spells and the minions alike, up to Comradery and Bringer of Order. After those she takes the best value for the points it costs, by `[passives.weights]`. Weapon set points stay unspent: each costs a common point too, and she fights with one set. The ascendancy needs a trial.
- **Gear:** she wears what is worth more by `[gear.weights]`, identifies better-looking finds with Scrolls of Wisdom, and drops the rest. Resistances count up to 75 %, and 30 more after Act 3, but only when the server counts them (`Game_POE2_COMBAT_RULES`, off by default).

- **Shopping:** she goes back to the camp only at the levels where a speedrunner does, those with new weapon bases, faster boots or better flasks (`shop.trip_levels`), with enough gold and from a near waypoint. When a quest takes her to the camp she looks at the vendors again every second level: Una's stock, then Renly's, and Finn's random wands only with plenty of gold. A better life flask comes first, then a mana flask, the best wand or sceptre she can pay, boots with movement speed and other armour. She puts things on outside the camp.
- **Selling:** gear she will not wear but a vendor pays enough for (`shop.sell_from`, `sell_per_level`) goes into the bag when it lies near, and is sold before she buys. She picks up every unidentified rare and reads a scroll on it first: a vendor pays many times as much then. She goes back with a full bag when it pays for the way; else the cheapest makes room for something better.
- **Blasts:** ground marked for a wide blast, such as the Vile Hags', she leaves at once the nearest way, by a roll and a sprint where a walk is too slow.
- **Bosses above her:** a quest's boss whose level she has not reached is walked round, 45 cells off. One that has seen her she runs from, for 25 seconds at most.

What differs from the guides: with the live rules (below) Contagion takes one enemy and carries curses and Essence Drain to the next ones, as in the game. Without them it takes every enemy in its area and carries nothing but itself, and the tree has none of the Witch's own nodes.

Another class: set `class` in `[offline]`, empty the two `order` lists, and change the weights.

### The live rules

`Game_POE2_LIVE_RULES = "1"` in `[offline.server]` (the default here; the server's own default is off) brings the server as near the live game as it can come. It turns on the rules the server keeps behind their own switches: full monster damage instead of half, armour, evasion, resistances, critical hits, regeneration, ailments, stuns, the monsters' modifiers and skills, ground effects, ascendancies and charms. And it adds:

- **Minions:** the life and damage the game has for a player's minions, not a monster's. At level 1 they hit softer than before and live over three times as long; from about level 12 they hit harder.
- **Passives and gear:** increases by damage type, to damage over time, to cast speed, and to minions' life, speed, resistances and return.
- **Contagion:** one enemy, stronger with each spread, and it carries curses and Essence Drain.
- **The classes' own nodes** of the passive tree, once `passive-tree.json` has been written again by `scripts/re/poe2/passive_tree.py` (these also without the switch).

The minions need `default-monster-stats.json` written again by `scripts/re/poe2/monster_varieties.py`; with an older file they stay as they were. To turn one rule off alone, set its own switch beside it, for example `Game_POE2_MONSTER_DAMAGE = "50"`. Spells still have no critical hits, and most conditional passives ("if you've hit recently") do nothing. Runs from before these rules cannot be compared with runs under them.

## Play the game's client

```powershell
py -m poe2agent play --minutes 60
```

Click on the game. F10 stops the agent. Every run is logged in `agent/runs`: areas, time and kills in each, levels, deaths and the LLM's goals.

Before every key press the agent checks that the window in front is a game connected to this PC's LocalExile2. If not, it lets go of all keys and waits. It does not play on the official servers.

## Settings to try in `config.toml`

| Setting | Change it when |
| --- | --- |
| `shop.sell_from`, `loot.within_to_sell` | she spends too long picking up things to sell |
| `shop.trip_levels`, `shop.return_with`, `shop.gamble_from`, `shop.share` | she goes shopping too often, or spends on the wrong things |
| `quests.side`, `quests.patience` | she spends too long beside the main way, or gives a quest up too early |
| `llm.device = "cpu"` | the game stutters or runs out of GPU memory |
| `fight.reach`, `keep_distance` | the character uses a bow (about 35 and 15); a wand has its own in `fight.caster` |
| `fight.caster.risk_down_to`, `cast_every`, `room` | the Witch dies too often, or runs more than she casts |
| `screen.pixels_across`, `pixels_up` | clicks miss the loot |
| `llm.model` | you want to compare models, such as `gemma3:4b` or `qwen3:4b` (`ollama pull` them first) |
| `llm.enabled = false` | you want to compare with plain rules |

## Limits

It talks to NPCs for quests and to buy and sell (`offline`), crafts only with single orbs, and knows a boss's move only once it is under way. It chooses passives, gems and gear in `offline` only; with the client it picks up gold and leaves those to you. Besides better gear, gear to sell, uncut gems and scrolls it leaves everything but gold on the ground (`loot.only`). A Warrior in `offline` uses the class's starting slam on groups else the weapon's basic attack. The respawn button's place on the screen and the two pixel settings are guesses until checked with the real client.

## Tests

From this folder: `py -m unittest tests.test_act1 tests.test_act2 tests.test_agent tests.test_build tests.test_campaign tests.test_offline tests.test_quests tests.test_travel tests.test_windows`. They use the stand-in world and an answer written by the server's own code.

`python tests/arena.py` lets her fight four made-up groups in the real server session and prints deaths and seconds. Give it another checkout to compare with; build `tests/GameServer.Gateway.Tests` in Release first in both. Its monsters are guesses, so only the difference between two versions means something.
