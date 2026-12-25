"""What the character wears, learns and cuts, and how a Witch fights."""
import pathlib
import tomllib
import unittest

from poe2agent.build import next_buy, next_gem, next_passive, uncut_level, upgrade, worth_a_scroll
from poe2agent.nav import AreaMap
from poe2agent.planner import Planner
from poe2agent.player import Agent
from poe2agent.sim import Sim

CONFIG = tomllib.loads((pathlib.Path(__file__).resolve().parent.parent / "config.toml").read_text(encoding="utf-8"))
CONFIG["llm"]["enabled"] = False
SHOP = CONFIG["shop"]
GEAR, PASSIVES, GEMS = CONFIG["gear"], CONFIG["passives"], CONFIG["gems"]


def gear(name, slots, stats, slot=None, usable=True, id=1, rarity="Normal", identified=True):
    """slots: slot -> what it takes off there."""
    return {"id": id, "slot": slot, "name": name, "class": None, "rarity": rarity, "level": 1, "identified": identified, "usable": usable, "stats": stats,
            "places": [{"slot": s, "takes_off": off} for s, off in slots.items()]}


WAND = gear("Withered Wand", {"weapon": ["weapon"]}, {"spell_hit": 7, "spell_seconds": 0.75}, "weapon")
SCEPTRE = gear("Rattling Sceptre", {"offhand": ["offhand"]}, {"grants_minions": 1, "spirit": 100}, "offhand")


def node(id, stats, steps=1, before=None, choices=()):
    return {"id": id, "name": str(id), "notable": False, "steps": steps, "before": before, "stats": stats, "choices": list(choices)}


def offer(id, gold, item):
    return {"id": id, "name": item["name"], "gold": gold, "gear": item | {"id": id}}


def unseen(id, gold, name="Random Wand"):
    return {"id": id, "name": name, "gold": gold, "gear": None}


def wand(more=30, slot=None):
    return gear("Bone Wand", {"weapon": ["weapon"]}, {"spell_hit": 7, "spell_seconds": 0.75, "spell_damage_+%": more}, slot)


CAP = gear("Cap", {"helmet": []}, {"energy_shield": 10})


class Shop(unittest.TestCase):
    def buy(self, offers, gold, worn=(WAND, SCEPTRE), saving=0, scrolls=0):
        found, saving = next_buy(offers, list(worn), gold, GEAR, SHOP, saving, scrolls)
        return found and found["id"], saving

    def test_the_best_weapon_it_can_pay_comes_first(self):
        offers = [offer(1, 20, CAP), offer(2, 40, wand(20)), offer(3, 90, wand(40)), offer(4, 300, wand(80))]
        self.assertEqual(self.buy(offers, 100), (3, 0))
        self.assertEqual(self.buy(offers, 50), (2, 0))

    def test_what_is_no_better_is_left(self):
        self.assertEqual(self.buy([offer(1, 5, WAND), offer(2, 5, wand() | {"usable": False})], 100), (None, 0))

    def test_it_saves_for_a_weapon_that_is_not_too_dear(self):
        self.assertEqual(self.buy([offer(1, 20, CAP), offer(2, 150, wand())], 100), (None, 150))
        self.assertEqual(self.buy([offer(1, 20, CAP), offer(2, 1000, wand())], 100), (1, 0))
        self.assertEqual(self.buy([offer(1, 20, CAP)], 100, saving=90), (None, 90))      # at the next vendor
        self.assertEqual(self.buy([offer(1, 20, CAP)], 100, saving=70), (1, 70))

    def test_armour_and_jewellery_never_take_most_of_the_gold(self):
        amulet = gear("Azure Amulet", {"amulet": []}, {"base_maximum_mana": 200})
        self.assertEqual(self.buy([offer(1, 1500, amulet)], 1825), (None, 0))
        self.assertEqual(self.buy([offer(1, 1500, amulet)], 4000), (1, 0))

    def test_a_random_wand_is_bought_with_a_scroll_to_see_it(self):
        offers = [unseen(1, 300), unseen(2, 300, "Random Bow"), unseen(3, 25, "Scroll of Wisdom")]
        self.assertEqual(self.buy(offers, 1000), (3, 0))
        self.assertEqual(self.buy(offers, 1000, scrolls=1), (1, 0))
        self.assertEqual(self.buy(offers[1:], 1000, scrolls=2), (None, 0))
        self.assertEqual(self.buy(offers, 290, scrolls=2), (None, 0))
        self.assertEqual(self.buy(offers, 350, saving=100, scrolls=2), (None, 100))

    def test_what_it_bought_counts_before_it_is_worn(self):
        self.assertEqual(self.buy([offer(1, 20, CAP), offer(2, 40, wand(20))], 100, (WAND, SCEPTRE, wand(20) | {"id": 8}, CAP | {"id": 9})), (None, 0))


class Camp(unittest.TestCase):
    """The way round the camp's vendors, with a window that answers as the server's does."""

    def setUp(self):
        self.world, self.events = Sim(), []
        self.agent = Agent(CONFIG, self.world, self.world, Planner(CONFIG["llm"], print), lambda event, **v: self.events.append((event, v)))
        self.agent.calibration.vectors.update({"w": (0, 1), "s": (0, -1), "a": (-1, 0), "d": (1, 0)})
        self.gold, self.level, self.open, self.clicked, self.bag = 100, 3, None, [], [WAND, SCEPTRE]
        self.stock = {"Magic": [offer(1, 60, wand()), offer(2, 20, wand(10))], "Weapons": [offer(3, 15, CAP)], "Gamble": []}
        body = self.world
        body.buy, body.leave_shop, body.shop = self.buy, self.leave, self.click
        self.now = 0.0

    def click(self, vendor):
        self.clicked.append(vendor)
        self.open = vendor

    def leave(self):
        self.open = None

    def buy(self, id):
        found = next(o for o in self.stock[self.open] if o["id"] == id)
        self.stock[self.open].remove(found)
        self.gold -= found["gold"]
        self.bag.append(found["gear"])

    def state(self, town=True):
        base = self.world.state(1000)
        return base | {"area": base["area"] | {"town": town}, "player": base["player"] | {"gold": self.gold, "level": self.level}, "gear": self.bag,
                       "shop": self.stock[self.open] if self.open else None,
                       "landmarks": [{"id": k, "kind": "npc", "name": k, "type": k, "x": base["player"]["x"] + 3, "y": base["player"]["y"], "distance": 3.0,
                                      "ready": False, "shop": k} for k in self.stock]}

    def round(self, seconds=20):
        """Whether it still has something to do at a vendor afterwards."""
        busy = False
        for _ in range(int(seconds * 5)):
            self.now += 0.2
            state, player = self.state(), self.world.state(1000)["player"]
            if state["shop"] is not None:
                self.agent.trade(state, self.now)
                busy = True
            else:
                busy = self.agent.visit_shop(state, (player["x"], player["y"]), self.now)
        return busy

    def bought(self):
        return [v["name"] for e, v in self.events if e == "buy"]

    def test_the_wand_first_then_the_armour_and_each_vendor_once_a_level(self):
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.clicked, self.gold), (["Bone Wand", "Cap"], ["Magic", "Gamble", "Weapons"], 25))
        self.level, self.gold = 4, 100
        self.assertFalse(self.round())
        self.assertEqual(self.clicked, ["Magic", "Gamble", "Weapons"] * 2)

    def test_it_comes_back_with_the_gold_for_the_wand_it_saves_for(self):
        self.stock["Magic"] = [offer(1, 200, wand())]
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.agent.memory["saving"]), ([], 200))
        self.gold = 210
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.agent.memory["saving"], self.gold), (["Bone Wand"], 0, 10))

    def test_a_weapon_saved_for_that_is_gone_does_not_send_it_back_for_ever(self):
        self.agent.shops, self.agent.memory["saving"] = {"Magic": 3, "Gamble": 3, "Weapons": 3}, 50
        self.stock["Magic"] = []
        self.assertFalse(self.round())
        self.assertEqual((self.clicked, self.agent.memory["saving"]), (["Magic"], 0))

    def test_a_window_that_never_opens_or_an_offer_never_sold_is_given_up(self):
        self.world.shop = self.clicked.append
        self.assertFalse(self.round(190))
        self.assertEqual([v["vendor"] for e, v in self.events if e == "shop_missed"], ["Magic", "Gamble", "Weapons"])
        self.level, self.world.shop, self.world.buy = 4, self.click, lambda id: None
        self.assertFalse(self.round(40))
        self.assertEqual(self.agent.shops, {"Magic": 4, "Gamble": 4, "Weapons": 4})

    def test_with_gold_and_a_new_level_it_goes_back_from_a_near_waypoint(self):
        gone = []
        self.world.travel, self.world.use, self.agent.quests, self.gold = gone.append, lambda place: None, True, 500

        def trip(far=3.0, now=0.0, **more):
            state = self.state(town=False)
            x, y = state["player"]["x"], state["player"]["y"]
            state |= {"waypoints": ["G1_town"], "landmarks": [{"id": 9, "kind": "waypoint", "name": "Waypoint", "type": "w", "x": x + far, "y": y, "distance": far,
                                                                "ready": True, "shop": None}]} | more
            return self.agent.shopping_trip(state, (x, y), now)
        self.assertTrue(trip())
        self.assertEqual(gone, ["G1_town"])
        self.assertFalse(trip(far=900.0))
        self.assertFalse(trip(waypoints=[]))
        self.assertFalse(trip(now=100.0))           # it cannot get there: on with the quest
        self.agent.shops["Magic"], self.level = 4, 4
        self.assertFalse(trip())
        self.level, self.gold = 5, 300
        self.assertFalse(trip())

    def test_poor_or_away_from_the_camp_it_does_not_shop(self):
        self.assertFalse(self.agent.visit_shop(self.state(town=False), (0, 0), 0))
        self.gold = 5
        self.assertFalse(self.agent.visit_shop(self.state(), (0, 0), 0))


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
