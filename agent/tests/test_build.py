"""What the character wears, learns and cuts, and how a Witch fights."""
import pathlib
import tomllib
import unittest

from poe2agent.build import next_gem, next_passive, uncut_level, upgrade, worth_a_scroll
from poe2agent.nav import AreaMap
from poe2agent.planner import Planner
from poe2agent.player import Agent
from poe2agent.sim import Sim

CONFIG = tomllib.loads((pathlib.Path(__file__).resolve().parent.parent / "config.toml").read_text(encoding="utf-8"))
CONFIG["llm"]["enabled"] = False
GEAR, PASSIVES, GEMS = CONFIG["gear"], CONFIG["passives"], CONFIG["gems"]


def gear(name, slots, stats, slot=None, usable=True, id=1, rarity="Normal", identified=True):
    """slots: slot -> what it takes off there."""
    return {"id": id, "slot": slot, "name": name, "class": None, "rarity": rarity, "level": 1, "identified": identified, "usable": usable, "stats": stats,
            "places": [{"slot": s, "takes_off": off} for s, off in slots.items()]}


WAND = gear("Withered Wand", {"weapon": ["weapon"]}, {"spell_hit": 7, "spell_seconds": 0.75}, "weapon")
SCEPTRE = gear("Rattling Sceptre", {"offhand": ["offhand"]}, {"grants_minions": 1, "spirit": 100}, "offhand")


def node(id, stats, steps=1, before=None, choices=()):
    return {"id": id, "name": str(id), "notable": False, "steps": steps, "before": before, "stats": stats, "choices": list(choices)}


class Gear(unittest.TestCase):
    worn = {"weapon": WAND, "offhand": SCEPTRE}

    def test_it_fills_an_empty_slot_and_takes_the_better_of_two(self):
        cap = gear("Cap", {"helmet": []}, {"energy_shield": 10})
        self.assertEqual(upgrade(cap, self.worn, GEAR), "helmet")
        worn = {"helmet": gear("Old", {}, {"energy_shield": 9}, "helmet")}
        self.assertIsNone(upgrade(gear("Cap", {"helmet": ["helmet"]}, {"energy_shield": 10}), worn, GEAR))
        self.assertEqual(upgrade(gear("Cap", {"helmet": ["helmet"]}, {"energy_shield": 20}), worn, GEAR), "helmet")

    def test_a_ring_goes_where_it_gains_the_most(self):
        worn = {"ring1": gear("A", {}, {"base_maximum_life": 20}, "ring1"), "ring2": gear("B", {}, {"base_maximum_life": 5}, "ring2")}
        self.assertEqual(upgrade(gear("C", {"ring1": ["ring1"], "ring2": ["ring2"]}, {"base_maximum_life": 15}), worn, GEAR), "ring2")

    def test_she_keeps_her_skeletons_and_wears_nothing_she_cannot(self):
        self.assertIsNone(upgrade(gear("Focus", {"offhand": ["offhand"]}, {"energy_shield": 40}), self.worn, GEAR))
        self.assertIsNone(upgrade(gear("Staff", {"weapon": ["weapon", "offhand"]}, {"spell_hit": 20, "spell_seconds": 1}), self.worn, GEAR))
        self.assertIsNone(upgrade(gear("Cap", {"helmet": []}, {"energy_shield": 50}, usable=False), self.worn, GEAR))


    def test_a_scroll_is_for_what_may_be_better(self):
        def unknown(rarity, slots, **more):
            return gear("Unknown", slots, {}, rarity=rarity, identified=False, **more)
        worn = self.worn | {"helmet": gear("Old", {}, {"energy_shield": 20}, "helmet")}
        self.assertTrue(worth_a_scroll(unknown("Magic", {"boots": []}), worn, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Magic", {"helmet": ["helmet"]}), worn, GEAR))
        self.assertTrue(worth_a_scroll(unknown("Rare", {"helmet": ["helmet"]}), worn, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Rare", {"offhand": ["offhand"]}), worn, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Rare", {"boots": []}, usable=False), worn, GEAR))
        self.assertIsNone(upgrade(unknown("Rare", {"boots": []}), worn, GEAR))


class Passives(unittest.TestCase):
    def test_the_guides_points_come_first_and_the_way_there_before_them(self):
        nodes = [node(1, {"spell_damage_+%": 99}), node(5, {}), node(44871, {}, 2, 5), node(18845, {}, 3, 44871)]
        self.assertEqual(next_passive({"points": 1, "nodes": nodes}, PASSIVES), (5, 0))
        self.assertEqual(next_passive({"points": 1, "nodes": nodes}, PASSIVES, {5}), (1, 0))

    def test_after_the_guide_the_most_for_each_point_counts(self):
        nodes = [node(1, {"spell_damage_+%": 10}), node(2, {}), node(3, {"minion_damage_+%": 30}, 2, 2), node(4, {"melee_damage_+%": 90})]
        self.assertEqual(next_passive({"points": 2, "nodes": nodes}, PASSIVES), (2, 0))

    def test_an_attribute_node_gets_the_attribute_she_needs(self):
        choices = [{"id": 7, "name": "Strength", "stats": {"base_strength": 5}}, {"id": 8, "name": "Intelligence", "stats": {"base_intelligence": 5}}]
        self.assertEqual(next_passive({"points": 1, "nodes": [node(1, {}, choices=choices)]}, PASSIVES), (1, 8))

    def test_nothing_without_points_or_worth(self):
        self.assertIsNone(next_passive(None, PASSIVES))
        self.assertIsNone(next_passive({"points": 1, "nodes": [node(1, {"melee_damage_+%": 9})]}, PASSIVES))


class Gems(unittest.TestCase):
    @staticmethod
    def uncut(level, needs=1, id=9):
        return {"id": id, "level": level, "required_level": needs}

    def test_the_guides_order(self):
        have = []
        for level, name in ((1, "Contagion"), (1, "Ice Nova"), (2, "Contagion"), (2, "Skeletal Sniper"), (2, "Ice Nova"), (2, "Unearth")):
            self.assertEqual(next_gem([self.uncut(level)], [*have, {"name": "Unearth", "level": 1}], 9, GEMS), (9, name))
            have = [g for g in have if g["name"] != name] + [{"name": name, "level": level}]

    def test_it_waits_for_the_level_and_goes_on_past_the_list(self):
        have = [{"name": n, "level": 3} for n in ("Contagion", "Ice Nova", "Unearth", "Essence Drain", "Skeletal Sniper")]
        self.assertIsNone(next_gem([self.uncut(4, needs=10)], have, 9, GEMS))
        self.assertEqual(next_gem([self.uncut(4, needs=10)], have, 10, GEMS), (9, "Contagion"))
        self.assertIsNone(next_gem([self.uncut(1)], have, 10, GEMS))

    def test_the_name_tells_the_level(self):
        self.assertEqual(uncut_level("Uncut Skill Gem (Level 12)"), 12)
        self.assertIsNone(uncut_level("Uncut Support Gem (Level 1)"))


class World(Sim):
    """The simulator with a body that can change what it wears, and whatever state a test puts in."""

    def __init__(self, **state):
        super().__init__()
        self.enter("G1_2", None)
        self.monsters, self.did, self.extra = {}, [], {"gear": [WAND, SCEPTRE], **state}

    def state(self, radius=120):
        return super().state(radius) | self.extra

    def equip(self, item, slot):
        self.did.append(("equip", item, slot))

    def identify(self, item):
        self.did.append(("identify", item))

    def drop(self, item):
        self.did.append(("drop", item))

    def allocate(self, node_, choice):
        self.did.append(("allocate", node_, choice))

    def cut(self, uncut, name):
        self.did.append(("cut", uncut, name))


class Playing(unittest.TestCase):
    @staticmethod
    def play(world, seconds):
        events = []
        agent = Agent(CONFIG, world, world, Planner(CONFIG["llm"], lambda *_, **__: None), lambda event, **values: events.append((event, values)))
        end = world.now + seconds
        while world.now < end:
            agent.step(world.now)
            world.step(0.1)
        return events

    def test_points_and_gems_are_used_and_better_gear_is_put_on(self):
        cap = gear("Cap", {"helmet": []}, {"energy_shield": 10}, id=5)
        world = World(passives={"points": 1, "nodes": [node(4739, {"spell_damage_+%": 10})]}, uncut=[Gems.uncut(1)], gear=[WAND, SCEPTRE, cap])
        self.play(world, 30)
        self.assertEqual({d for d in world.did}, {("allocate", 4739, 0), ("cut", 9, "Contagion"), ("equip", 5, "helmet")})
        self.assertEqual(len(world.did), 9)        # what does not work is tried three times

    def test_unknown_gear_is_identified_and_the_rest_is_dropped(self):
        unknown = gear("Unknown", {"boots": []}, {}, id=6, rarity="Rare", identified=False)
        worse = gear("Worse", {"boots": []}, {"armour": 1}, id=7)
        world = World(gear=[WAND, SCEPTRE, unknown, worse], scrolls=1)
        self.play(world, 8)
        self.assertEqual(world.did[0], ("identify", 6))
        self.assertIn(("drop", 7), world.did)
        self.assertNotIn(("drop", 6), world.did)

    def test_she_steps_back_from_a_pack_and_casts_on(self):
        world = World()
        world.walls = set()
        world.monsters = {i: {"x": world.x + 12, "y": world.y + 3 * i, "life": 1e9, "maximum": 1e9, "aggro": True, "hit": 1e9} for i in range(3)}
        world.step_, seen = world.step, []

        def step(seconds):
            world.step_(seconds)
            seen.append((world.attacking, min(world._far(m["x"], m["y"]) for m in world.monsters.values())))
        world.step = step
        self.play(world, 12)
        late = seen[60:]
        self.assertGreater(max(far for _, far in late), 15)
        self.assertGreater(sum(on for on, _ in late), len(late) / 3)

    def test_nothing_is_changed_in_a_fight(self):
        world = World(gear=[WAND, SCEPTRE, gear("Cap", {"helmet": []}, {"energy_shield": 10}, id=5)])
        world.monsters = {7: {"x": world.x + 20, "y": world.y, "life": 1e9, "maximum": 1e9, "aggro": True, "hit": 1e9}}
        self.play(world, 4)
        self.assertEqual(world.did, [])

    def test_she_attacks_from_afar(self):
        world = World()
        world.walls = set()
        world.monsters = {7: {"x": world.x + 60, "y": world.y, "life": 1e9, "maximum": 1e9, "aggro": False, "hit": 1e9}}
        first = []
        attack = world.attack
        world.attack = lambda on: (on and first.append(world._far(world.monsters[7]["x"], world.monsters[7]["y"])), attack(on))
        self.play(world, 15)
        self.assertTrue(20 < first[0] <= CONFIG["fight"]["caster"]["reach"], first[:1])

    def test_corpses_are_raised_after_a_fight_and_not_forever(self):
        world = World(raisable=3)
        self.play(world, 2)
        self.assertTrue(world.attacking)
        at = world.x, world.y
        self.play(world, 25)
        self.assertNotEqual(at, (world.x, world.y))

    def test_a_wall_blocks_the_sight(self):
        rows = ["".join("#" if x == 20 and y < 30 else "." for x in range(41)) for y in range(41)]
        seen = AreaMap()
        seen.add({"left": 0, "top": 0, "player_x": 10, "player_y": 10, "rows": rows})
        self.assertFalse(seen.sees((10, 10), (30, 10)))
        self.assertTrue(seen.sees((10, 36), (30, 36)))


if __name__ == "__main__":
    unittest.main()
