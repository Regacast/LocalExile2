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

It follows a speedrunner's route through Act 1: straight from area to area, past monsters that are not in the way, fighting for experience only when it is short of the level runners enter the next area at. The LLM decides when to go on. The areas and levels are in `[route]` in `config.toml`; `enabled = false` lets the LLM choose among every area instead. After three deaths in an area it goes back until it has gained a level.

In the game: turn on WASD movement, use windowed fullscreen, and set the graphics low enough to leave about 3 GB of GPU memory for the LLM. Put your attack on Q or change `config.toml`.

## Play without the game's client

```powershell
py -m poe2agent offline --minutes 60
```

This starts the server itself, puts a new level 1 character in Clearfell Encampment and plays it. Areas, monsters, loot and quests are the server's, made from the private dataset; no client, login or game window is used. A page opens with a live map: the known walls, the character and its path, monsters, loot and exits, with level, kills, deaths and the LLM's reason. It is at `http://127.0.0.1:8791/`, only on this PC. Ctrl+C stops everything. Nothing is saved between runs.

The dataset must be in the repository's `data` folder. `[offline]` in `config.toml` sets the class, the first area and the server's switches.

## Play the game's client

```powershell
py -m poe2agent play --minutes 60
```

Click on the game. F10 stops the agent. Every run is logged in `agent/runs`: areas, time and kills in each, levels, deaths and the LLM's goals.

Before every key press the agent checks that the window in front is a game connected to this PC's LocalExile2. If not, it lets go of all keys and waits. It does not play on the official servers.

## Settings to try in `config.toml`

| Setting | Change it when |
| --- | --- |
| `llm.device = "cpu"` | the game stutters or runs out of GPU memory |
| `fight.reach`, `keep_distance` | the character uses a bow or spells (about 35 and 15) |
| `screen.pixels_across`, `pixels_up` | clicks miss the loot |
| `llm.model` | you want to compare models, such as `gemma3:4b` or `qwen3:4b` (`ollama pull` them first) |
| `llm.enabled = false` | you want to compare with plain rules |

## Limits

It does not choose passives, gems or gear, talk to NPCs, or know boss attacks. It leaves everything but gold on the ground (`loot.only`), because it cannot wear it. `offline` uses the class's starting slam on groups when it has one, else the weapon's basic attack. The respawn button's place on the screen and the two pixel settings are guesses until checked with the real client.

## Tests

From this folder: `py -m unittest tests.test_agent tests.test_offline tests.test_windows`. They use the stand-in world and an answer written by the server's own code.
