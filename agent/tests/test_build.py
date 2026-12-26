"""What the character wears, learns and cuts, and how a Witch fights."""
import pathlib
import tomllib
import unittest

from poe2agent.build import junk, next_buy, next_gem, next_orb, next_passive, next_socket, resists, uncut_level, upgrade, worth_a_scroll
from poe2agent.fight import best_way, blows, strikes_at, struck
from poe2agent.nav import AreaMap
from poe2agent.planner import Planner
from poe2agent.player import Agent
from poe2agent.sim import Sim

CONFIG = tomllib.loads((pathlib.Path(__file__).resolve().parent.parent / "config.toml").read_text(encoding="utf-8"))
CONFIG["llm"]["enabled"] = False
SHOP = CONFIG["shop"]
GEAR, PASSIVES, GEMS = CONFIG["gear"], CONFIG["passives"], CONFIG["gems"]


def gear(name, slots, stats, slot=None, usable=True, id=1, rarity="Normal", identified=True, sells=0):
    """slots: slot -> what it takes off there."""
    return {"id": id, "slot": slot, "name": name, "class": None, "rarity": rarity, "level": 1, "identified": identified, "usable": usable, "stats": stats, "sells": sells,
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

    def test_the_flasks_come_before_the_weapon(self):
        def flask(id, gold, slot, **stats):
            return offer(id, gold, gear(f"{slot} {gold}", {slot: [slot]}, stats))
        worn = (WAND, SCEPTRE, gear("Lesser Life Flask", {}, {"flask_life": 50}, "life_flask"), gear("Lesser Mana Flask", {}, {"flask_mana": 50}, "mana_flask"))
        life, mana = flask(1, 50, "life_flask", flask_life=90), flask(2, 50, "mana_flask", flask_mana=70)
        self.assertEqual(self.buy([offer(3, 60, wand()), mana, life], 60, worn), (1, 0))
        self.assertEqual(self.buy([offer(3, 60, wand()), mana], 60, worn), (3, 0))      # a mana flask may take half of it
        self.assertEqual(self.buy([offer(3, 60, wand()), mana], 110, worn), (2, 0))
        self.assertEqual(self.buy([flask(1, 50, "life_flask", flask_life=50)], 100, worn), (None, 0))

    def test_a_random_wand_is_bought_with_a_scroll_to_see_it(self):
        offers = [unseen(1, 300), unseen(2, 300, "Random Bow"), unseen(3, 25, "Scroll of Wisdom")]
        self.assertEqual(self.buy(offers, 1000), (3, 0))
        self.assertEqual(self.buy(offers, 1000, scrolls=1), (1, 0))
        self.assertEqual(self.buy(offers[1:], 1000, scrolls=2), (None, 0))
        self.assertEqual(self.buy(offers, SHOP["gamble_from"] - 1, scrolls=2), (None, 0))
        self.assertEqual(self.buy(offers, 1000, saving=800, scrolls=2), (None, 800))

    def test_random_boots_are_bought_until_hers_are_fast(self):
        fast, slow = (gear("Boots", {"boots": ["boots"]}, {"energy_shield": 10, "base_movement_velocity_+%": s}, "boots") for s in (10, 0))
        offers = [unseen(1, 250, "Random Boots")]
        self.assertEqual(self.buy(offers, 1000, scrolls=2), (1, 0))
        self.assertEqual(self.buy(offers, 1000, (WAND, SCEPTRE, slow), scrolls=2), (1, 0))
        self.assertEqual(self.buy(offers, 1000, (WAND, SCEPTRE, fast), scrolls=2), (None, 0))

    def test_boots_may_take_most_of_the_gold(self):
        boots = gear("Boots", {"boots": []}, {"base_movement_velocity_+%": 10})
        self.assertEqual(self.buy([offer(1, 80, boots)], 100), (1, 0))
        self.assertEqual(self.buy([offer(1, 80, boots)], 100, saving=50), (None, 50))

    def test_what_it_bought_counts_before_it_is_worn(self):
        self.assertEqual(self.buy([offer(1, 20, CAP), offer(2, 40, wand(20))], 100, (WAND, SCEPTRE, wand(20) | {"id": 8}, CAP | {"id": 9})), (None, 0))


class Junk(unittest.TestCase):
    def ids(self, *bag, scrolls=0, **more):
        return [g["id"] for g in junk([WAND, SCEPTRE, *bag], {"weapon": WAND, "offhand": SCEPTRE}, GEAR, scrolls, **more)]

    def test_what_she_wears_or_will_wear_is_no_junk(self):
        old = gear("Old Wand", {"weapon": ["weapon"]}, {"spell_hit": 5, "spell_seconds": 0.75}, id=4, sells=9)
        rag = gear("Rag", {"body": []}, {}, id=5, sells=6)
        self.assertEqual(self.ids(old, rag, wand() | {"id": 6}, CAP | {"id": 7}), [5, 4])

    def test_what_a_scroll_may_show_to_be_better_waits_for_it(self):
        boots = gear("Boots", {"boots": []}, {}, id=4, rarity="Rare", identified=False, sells=50)
        unseen_wand = gear("Withered Wand", {"weapon": ["weapon"]}, {}, id=5, identified=False, sells=40)
        self.assertEqual(self.ids(boots, unseen_wand, scrolls=1), [5])
        self.assertEqual(self.ids(boots, unseen_wand, scrolls=1, gambled=True), [])
        self.assertEqual(self.ids(boots, unseen_wand, gambled=True), [5, 4])


class Camp(unittest.TestCase):
    """The way round the camp's vendors, with a window that answers as the server's does."""

    def setUp(self):
        self.world, self.events = Sim(), []
        self.agent = Agent(CONFIG, self.world, self.world, Planner(CONFIG["llm"], print), lambda event, **v: self.events.append((event, v)))
        self.agent.calibration.vectors.update({"w": (0, 1), "s": (0, -1), "a": (-1, 0), "d": (1, 0)})
        self.gold, self.level, self.open, self.clicked, self.bag = 100, 3, None, [], [WAND, SCEPTRE]
        self.stock = {"Magic": [offer(1, 60, wand()), offer(2, 20, wand(10))], "Weapons": [offer(3, 15, CAP)], "Gamble": []}
        body = self.world
        body.buy, body.leave_shop, body.shop, body.sell = self.buy, self.leave, self.click, self.sell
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

    def sell(self, id):
        found = next(g for g in self.bag if g["id"] == id and not g["slot"])
        self.bag.remove(found)
        self.gold += found["sells"]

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

    def test_the_wand_first_then_the_armour_and_each_vendor_again_for_what_is_new(self):
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.clicked, self.gold), (["Bone Wand", "Cap"], ["Magic", "Weapons"], 25))
        self.level, self.gold = 4, 100
        self.assertFalse(self.round())
        self.assertEqual(self.clicked, ["Magic", "Weapons"])            # hardly anything is new
        self.level = 5
        self.assertFalse(self.round())
        self.assertEqual(self.clicked, ["Magic", "Weapons"] * 2)        # new weapon bases
        self.level, self.gold = 7, 950
        self.assertFalse(self.round())
        self.assertEqual(self.clicked[4:], ["Magic", "Weapons", "Gamble"])

    def test_the_junk_is_sold_first_and_pays_for_the_wand(self):
        self.gold = 0
        self.bag += [gear(n, {"helmet": []}, {}, id=i, sells=p) for i, n, p in ((11, "Rag", 40), (12, "Bone", 25), (13, "Straw", 1))]
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.gold), (["Bone Wand"], 5))
        self.assertEqual([v["gold"] for e, v in self.events if e == "sold"], [65])
        self.assertIn(13, [g["id"] for g in self.bag])      # worth no click

    def test_a_rare_is_seen_before_it_is_sold(self):
        self.stock = {"Magic": [unseen(1, 25, "Scroll of Wisdom")], "Weapons": [], "Gamble": []}
        rare, state, self.scrolls = gear("Rag", {"helmet": []}, {}, id=11, rarity="Rare", identified=False, sells=6), self.state, 0

        def buy(id):
            self.gold, self.scrolls = self.gold - 25, self.scrolls + 1

        def identify(id):
            self.scrolls -= 1
            self.bag[-1] = rare | {"identified": True, "sells": 200}

        def improving(town=True):
            found = state(town) | {"scrolls": self.scrolls}
            if found["shop"] is not None:
                self.agent.improve(found, self.now)
            return found
        self.world.buy, self.world.identify, self.state = buy, identify, improving
        self.world.equip = self.world.allocate = self.world.cut = self.world.socket = lambda *_: None
        self.gold, self.scrolls = 30, 0
        self.bag.append(rare)
        self.assertFalse(self.round(40))
        self.assertEqual([v["gold"] for e, v in self.events if e == "sold"], [200])
        self.gold, self.scrolls, self.events[:] = 10, 0, []        # with no gold for a scroll it goes as it is
        self.bag.append(rare | {"id": 12})
        self.assertFalse(self.round(40))
        self.assertEqual([v["gold"] for e, v in self.events if e == "sold"], [6])

    def test_it_sells_at_a_vendor_it_has_seen_and_gives_up_on_one_that_takes_nothing(self):
        self.agent.shops = {"Magic": 3, "Gamble": 3, "Weapons": 3}
        self.bag.append(gear("Rag", {"helmet": []}, {}, id=11, sells=40))
        self.assertFalse(self.round())
        self.assertEqual((self.clicked, len(self.bag)), (["Magic"], 2 + len(self.bought())))
        self.bag.append(gear("Rag", {"helmet": []}, {}, id=12, sells=40))
        self.world.sell = lambda id: None
        self.assertFalse(self.round(40))

    def test_it_comes_back_with_the_gold_for_the_wand_it_saves_for(self):
        self.stock["Magic"] = [offer(1, 200, wand())]
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.agent.memory["saving"]), ([], 200))
        self.gold = 210
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.agent.memory["saving"], self.gold), (["Bone Wand"], 0, 10))

    def test_it_looks_again_with_the_gold_for_what_was_too_dear(self):
        self.stock, self.gold = {"Magic": [], "Weapons": [offer(3, 60, CAP)], "Gamble": []}, 40
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.clicked), ([], ["Magic", "Weapons"]))
        self.gold = 79
        self.assertFalse(self.round())
        self.assertEqual(self.clicked, ["Magic", "Weapons"])
        self.gold = 200
        self.assertFalse(self.round())
        self.assertEqual((self.bought(), self.clicked), (["Cap"], ["Magic", "Weapons", "Weapons"]))
        self.gold = 5000
        self.level = 3
        self.assertFalse(self.round())
        self.assertEqual(self.clicked[3:], ["Gamble"])          # nothing better is left at the others

    def test_a_weapon_saved_for_that_is_gone_does_not_send_it_back_for_ever(self):
        self.agent.shops, self.agent.memory["saving"] = {"Magic": 3, "Gamble": 3, "Weapons": 3}, 50
        self.stock["Magic"] = []
        self.assertFalse(self.round())
        self.assertEqual((self.clicked, self.agent.memory["saving"]), (["Magic"], 0))

    def test_a_window_that_never_opens_or_an_offer_never_sold_is_given_up(self):
        self.world.shop = self.clicked.append
        self.assertFalse(self.round(190))
        self.assertEqual([v["vendor"] for e, v in self.events if e == "shop_missed"], ["Magic", "Weapons"])
        self.level, self.world.shop, self.world.buy = 5, self.click, lambda id: None
        self.assertFalse(self.round(40))
        self.assertEqual(self.agent.shops, {"Magic": 5, "Weapons": 5})

    def test_at_the_levels_that_sell_something_better_it_goes_back_from_a_near_waypoint(self):
        gone = []
        self.world.travel, self.world.use, self.agent.quests, self.gold, self.level = gone.append, lambda place: None, True, 500, 5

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
        self.agent.shops["Magic"], self.level = 5, 9
        self.assertFalse(trip())                    # no better bases or flasks yet
        self.level, self.gold = 10, 240
        self.assertFalse(trip())
        self.gold = 260
        self.assertTrue(trip())
        self.agent.shops["Magic"] = 10
        self.bag.append(gear("Rag", {"helmet": []}, {}, id=11, sells=40))
        self.assertFalse(trip(bag_free=5))          # the bag is full of what does not pay for the way
        self.bag.append(gear("Mail", {"body": []}, {}, id=12, sells=240))
        self.assertFalse(trip())
        self.assertTrue(trip(bag_free=5))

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


    def test_a_wand_without_a_bolt_of_its_own_never_takes_the_place_of_one_with(self):
        attuned = gear("Attuned Wand", {"weapon": ["weapon"]}, {"spell_skill_gem_level_+": 5})
        self.assertIsNone(upgrade(attuned, self.worn, GEAR))
        self.assertEqual(upgrade(attuned, {"weapon": attuned | {"stats": {}}}, GEAR), "weapon")

    def test_what_the_server_does_not_count_on_gear_is_worth_nothing(self):
        focus = gear("Focus", {"offhand": []}, {"minion_damage_+%": 40, "chaos_damage_+%": 40, "base_cast_speed_+%": 20, "spell_damage_+%": 40})
        self.assertIsNone(upgrade(focus, {"weapon": WAND}, GEAR))
        self.assertEqual(upgrade(wand(10), {"weapon": WAND}, GEAR), "weapon")       # but on the wand it raises the bolt

    def test_boots_are_for_their_speed(self):
        slow, fast = gear("A", {"boots": ["boots"]}, {"energy_shield": 45}), gear("B", {"boots": ["boots"]}, {"energy_shield": 20, "base_movement_velocity_+%": 10})
        self.assertEqual(upgrade(fast, {"boots": slow}, GEAR), "boots")

    def test_a_scroll_is_for_what_may_be_better(self):
        def unknown(rarity, slots, **more):
            return gear("Unknown", slots, {}, rarity=rarity, identified=False, **more)
        worn = self.worn | {"helmet": gear("Old", {}, {"energy_shield": 20}, "helmet")}
        self.assertTrue(worth_a_scroll(unknown("Magic", {"boots": []}), worn, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Magic", {"helmet": ["helmet"]}), worn, GEAR))
        self.assertTrue(worth_a_scroll(unknown("Rare", {"helmet": ["helmet"]}), worn, GEAR))
        slow, fast = (gear("Boots", {}, {"energy_shield": 20, "base_movement_velocity_+%": s}, "boots") for s in (0, 10))
        self.assertTrue(worth_a_scroll(unknown("Magic", {"boots": ["boots"]}), {"boots": slow}, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Magic", {"boots": ["boots"]}), {"boots": fast}, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Rare", {"offhand": ["offhand"]}), worn, GEAR))
        self.assertFalse(worth_a_scroll(unknown("Rare", {"boots": []}, usable=False), worn, GEAR))
        self.assertIsNone(upgrade(unknown("Rare", {"boots": []}), worn, GEAR))


class Passives(unittest.TestCase):
    def test_the_guides_points_come_first_and_the_way_there_before_them(self):
        nodes = [node(1, {"spell_damage_+%": 99}), node(5, {}), node(44871, {}, 2, 5), node(18845, {}, 3, 44871)]
        self.assertEqual(next_passive({"points": 1, "nodes": nodes}, PASSIVES), (5, 0))
        self.assertEqual(next_passive({"points": 1, "nodes": nodes}, PASSIVES, {5}), (1, 0))

    def test_the_long_way_to_a_guides_node_is_walked(self):
        """The feed shows nodes up to 8 points away, so the order names every node on the way."""
        order = PASSIVES["order"]
        self.assertEqual(len(order), len(set(order)))
        nodes = [node(1, {"maximum_energy_shield_+%": 15}), node(47555, {}), node(39886, {}, 2, 47555)]
        self.assertEqual(next_passive({"points": 1, "nodes": nodes}, PASSIVES), (47555, 0))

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
        for level, name in ((1, "Contagion"), (1, "Ice Nova"), (2, "Contagion"), (2, "Skeletal Sniper"), (2, "Ice Nova")):
            self.assertEqual(next_gem([self.uncut(level)], [*have, {"name": "Unearth", "level": 1 if level == 1 or name != "Ice Nova" else 2}], 9, GEMS), (9, name))
            have = [g for g in have if g["name"] != name] + [{"name": name, "level": level}]

    def test_it_waits_for_the_level_and_goes_on_past_the_list(self):
        have = [{"name": n, "level": 3} for n in ("Contagion", "Ice Nova", "Unearth", "Essence Drain", "Skeletal Sniper")]
        self.assertIsNone(next_gem([self.uncut(4, needs=10)], have, 9, GEMS))
        self.assertEqual(next_gem([self.uncut(4, needs=10)], have, 10, GEMS), (9, "Enfeeble"))
        have.append({"name": "Enfeeble", "level": 4})
        self.assertEqual(next_gem([self.uncut(4, needs=10)], have, 10, GEMS), (9, "Essence Drain"))
        self.assertIsNone(next_gem([self.uncut(1)], have, 10, GEMS))

    def test_the_name_tells_the_kind_and_level(self):
        self.assertEqual(uncut_level("Uncut Skill Gem (Level 12)"), ("skill", 12))
        self.assertEqual(uncut_level("Uncut Support Gem (Level 1)"), ("support", 1))
        self.assertIsNone(uncut_level("Skeletal Sniper"))

    def test_a_character_of_a_later_level_makes_the_first_ones_of_what_it_has(self):
        """The offline world's test start: four uncut gems of one level and nothing socketed."""
        have, bag = [], [self.uncut(9, 20, i) for i in range(4)]
        while bag:
            id, name = next_gem(bag, have, 24, GEMS)
            bag, have = [u for u in bag if u["id"] != id], [*have, {"name": name, "level": 9}]
        self.assertEqual([g["name"] for g in have], ["Contagion", "Unearth", "Essence Drain", "Enfeeble"])

    def spirit(self, level, *fits, kind="skill"):
        return self.uncut(level) | {"kind": kind, "spirits": [{"name": n, "spirit": s, "minions": True} for n, s in fits]}

    def test_more_minions_as_far_as_the_spirit_goes(self):
        have = [{"name": n, "level": 5} for n in (*GEMS["first"], "Ice Nova", "Enfeeble", "Pain Offering")]
        uncut = self.spirit(5, ("Skeletal Sniper", 37), ("Skeletal Arsonist", 47), ("Skeletal Frost Mage", 49))
        self.assertEqual(next_gem([uncut], have, 14, GEMS, spirit=60), (9, "Skeletal Sniper"))
        self.assertIsNone(next_gem([uncut], have, 14, GEMS, spirit=30))
        self.assertEqual(next_gem([uncut], [*have, {"name": "Skeletal Sniper", "level": 5}], 14, GEMS, spirit=60), (9, "Skeletal Arsonist"))

    def test_what_a_player_cannot_cut_from_it_is_left(self):
        """The server's list has the Skeletal Reaver and Warrior at any level; the game cuts them from level 9 and never."""
        have = [{"name": n, "level": 9} for n in (*GEMS["first"], "Ice Nova", "Enfeeble", "Pain Offering", "Despair")]
        fits = ("Skeletal Reaver", 35), ("Skeletal Warrior", 30), ("Summon Infernal Hound", 30)
        self.assertIsNone(next_gem([self.spirit(5, *fits)], have, 40, GEMS, spirit=100))
        self.assertEqual(next_gem([self.spirit(9, *fits)], have, 40, GEMS, spirit=100), (9, "Skeletal Reaver"))

    def test_the_main_skills_are_raised_before_a_new_minion(self):
        have = [{"name": n, "level": level} for n, level in (("Contagion", 1), ("Unearth", 4), ("Essence Drain", 5), ("Skeletal Sniper", 3))]
        uncut = self.spirit(5, ("Skeletal Arsonist", 47))
        self.assertEqual(next_gem([uncut], have, 14, GEMS, spirit=60), (9, "Contagion"))
        have[0]["level"] = 5
        self.assertEqual(next_gem([uncut], have, 14, GEMS, spirit=60), (9, "Skeletal Arsonist"))
        self.assertEqual(next_gem([uncut], have, 14, GEMS), (9, "Enfeeble"))

    def test_raging_spirits_come_with_a_fire_spell_of_the_worst_gem(self):
        have = [{"name": n, "level": 5} for n in (*GEMS["first"], "Ice Nova")]
        self.assertEqual(next_gem([self.spirit(4, ("Raging Spirits", 30), ("Herald of Ash", 30), kind="spirit")], have, 14, GEMS, spirit=30), (9, "Raging Spirits"))
        bag = [self.uncut(5, id=1), self.uncut(1, id=2)]
        self.assertEqual(next_gem(bag, have, 14, GEMS)[1], "Enfeeble")
        have.append({"name": "Raging Spirits", "level": 4, "kind": "spirit"})
        self.assertEqual(next_gem(bag, have, 14, GEMS), (2, "Flame Wall"))
        have += [{"name": n, "level": 5} for n in ("Enfeeble", "Pain Offering")] + [{"name": "Flame Wall", "level": 1}]
        self.assertIsNone(next_gem(bag, have, 14, GEMS))                    # it stays at its first level
        better = self.spirit(5, kind="spirit")
        self.assertEqual(next_gem([better], have, 14, GEMS), (9, "Raging Spirits"))
        self.assertIsNone(next_gem([better | {"raises": []}], have, 14, GEMS))      # the attributes are missing

    def test_what_the_server_refused_leaves_the_gem_for_the_next_use(self):
        have = [{"name": n, "level": 3} for n in GEMS["first"]]
        self.assertEqual(next_gem([self.uncut(5)], have, 9, GEMS), (9, "Essence Drain"))
        self.assertEqual(next_gem([self.uncut(5)], have, 9, GEMS, refused={("skill", 5, "Essence Drain")}), (9, "Contagion"))

    @staticmethod
    def fit(gem, name, **factors):
        return {"gem": gem, "name": name} | {"damage": 1, "speed": 1, "area": 1, "cost": 1, "life": 1, "taken": 1} | factors

    def test_the_support_that_does_most_goes_where_it_does(self):
        uncut = self.uncut(1) | {"kind": "support", "fits": [self.fit("Contagion", "Magnified Area I", area=1.3, cost=1.2), self.fit("Essence Drain", "Controlled Destruction", damage=1.3),
                                                            self.fit("Ice Nova", "Cold Penetration", damage=1.4), self.fit("Unearth", "Nothing")]}
        self.assertEqual(next_gem([uncut], [], 9, GEMS), (9, "Controlled Destruction"))
        self.assertIsNone(next_gem([uncut | {"fits": uncut["fits"][3:]}], [], 9, GEMS))
        loose = [{"id": 4, "name": "Rapid Casting I", "fits": [self.fit("Enfeeble", "Rapid Casting I", speed=1.2), self.fit("Contagion", "Rapid Casting I", speed=1.2)]}]
        self.assertEqual(next_socket(loose, [], GEMS), (4, "Contagion"))
        self.assertIsNone(next_socket([{"id": 4, "name": "Rapid Casting I", "fits": []}], [], GEMS))

    def test_supports_no_guide_uses_are_left(self):
        fits = [self.fit("Contagion", "Hourglass", damage=1.3), self.fit("Essence Drain", "Brutality II", damage=1.3, cost=1.2), self.fit("Unearth", "Cold Penetration", damage=1.4)]
        self.assertIsNone(next_gem([self.uncut(2) | {"kind": "support", "fits": fits}], [], 9, GEMS))
        self.assertIsNone(next_socket([{"id": 4, "name": f["name"], "fits": [f]} for f in fits], [], GEMS))

    def test_one_support_of_a_kind_in_a_gem(self):
        have = [{"name": "Essence Drain", "level": 3, "supports": ["Rapid Casting I"]}]
        fits = [self.fit("Essence Drain", "Rapid Casting II", speed=1.2)]
        self.assertIsNone(next_socket([{"id": 4, "name": "Rapid Casting II", "fits": fits}], have, GEMS))
        self.assertIsNone(next_gem([self.uncut(4) | {"kind": "support", "fits": fits}], have, 9, GEMS))
        self.assertEqual(next_socket([{"id": 4, "name": "Rapid Casting II", "fits": [*fits, self.fit("Contagion", "Rapid Casting II", speed=1.2)]}], have, GEMS), (4, "Contagion"))


class Orbs(unittest.TestCase):
    orbs = [{"id": i, "kind": k, "name": k, "stack": 1} for i, k in enumerate(("CurrencyUpgradeToMagic", "CurrencyAddModToMagic", "CurrencyUpgradeMagicToRare", "CurrencyAddModToRare"))]

    def first(self, *worn, level=5, stack=1):
        return next(((o["kind"], i["slot"]) for o, i in next_orb([o | {"stack": stack} for o in self.orbs], worn, level, GEAR)), None)

    def test_boots_and_weapon_first_and_each_orb_on_what_it_works_on(self):
        cap, boots = gear("Cap", {}, {}, "helmet"), gear("Boots", {}, {}, "boots")
        self.assertEqual(self.first(cap, WAND), ("CurrencyUpgradeToMagic", "weapon"))
        self.assertEqual(self.first(cap, WAND, boots), ("CurrencyUpgradeToMagic", "boots"))
        self.assertEqual(self.first(cap | {"rarity": "Magic"}, stack=3), ("CurrencyAddModToMagic", "helmet"))
        self.assertIsNone(self.first(cap | {"rarity": "Unique"}, stack=3))
        self.assertIsNone(self.first(cap | {"rarity": "Magic", "identified": False}, stack=3))
        self.assertIsNone(self.first(cap | {"slot": None}, WAND | {"slot": None}, stack=3))       # what lies in the bag

    def test_the_last_orbs_wait_for_the_next_weapon_or_boots(self):
        self.assertIsNone(self.first(gear("Cap", {}, {}, "helmet"), stack=2))
        self.assertEqual(self.first(gear("Cap", {}, {}, "helmet"), stack=3), ("CurrencyUpgradeToMagic", "helmet"))

    def test_a_dear_orb_waits_for_level_16_and_is_not_for_what_is_soon_replaced(self):
        wand_ = WAND | {"rarity": "Rare", "item_level": 16}
        self.assertIsNone(self.first(wand_ | {"item_level": 12}, level=12))
        self.assertEqual(self.first(wand_, level=16), ("CurrencyAddModToRare", "weapon"))
        self.assertEqual(self.first(WAND | {"rarity": "Magic", "item_level": 16}, level=16), ("CurrencyAddModToMagic", "weapon"))       # filled up first
        self.assertIsNone(self.first(wand_, level=30))


class Resistances(unittest.TestCase):
    fire, cold = "base_fire_damage_resistance_%", "base_cold_damage_resistance_%"

    def test_no_more_than_the_cap_counts(self):
        items = [gear("A", {}, {self.fire: 70}), gear("B", {}, {self.fire: 20, "base_resist_all_elements_%": 10})]
        self.assertEqual(resists(items, 75), 75 + 10 + 10)
        self.assertEqual(resists(items, 105), 100 + 10 + 10)

    def test_a_ring_with_what_is_missing_is_better_where_the_server_counts_it(self):
        worn = {"body": gear("Robe", {}, {self.fire: 75}, "body"), "ring1": gear("Fire", {}, {self.fire: 30}, "ring1")}
        ring = gear("Cold", {"ring1": ["ring1"]}, {self.cold: 20})
        self.assertEqual(upgrade(ring, worn, GEAR | {"resist_needed": 75}), "ring1")
        self.assertIsNone(upgrade(ring, worn, GEAR | {"resist_needed": 0}))
        self.assertIsNone(upgrade(gear("More fire", {"ring1": ["ring1"]}, {self.fire: 45}), worn, GEAR | {"resist_needed": 75}))


class Fighting(unittest.TestCase):
    @staticmethod
    def danger(shape, x, y, to_x=0, to_y=0, radius=4, when=0.5, speed=0, angle=0):
        return {"shape": shape, "x": x, "y": y, "to_x": to_x, "to_y": to_y, "radius": radius, "in": when, "speed": speed, "angle": angle}

    @staticmethod
    def monster(x, y, on_you=True, aggro=True):
        return {"x": x, "y": y, "distance": (x * x + y * y) ** .5, "on_you": on_you, "aggro": aggro, "reach": 8, "speed": 20}

    def way(self, monsters=(), dangers=(), target=None, wall=lambda a, b: True):
        return best_way((0, 0), {"monsters": list(monsters), "dangers": list(dangers), "minions": []}, 37, wall, CONFIG["fight"] | CONFIG["fight"]["caster"], target)

    def test_where_the_shapes_strike(self):
        self.assertEqual((struck(self.danger("circle", 0, 0), (3, 0), 0), struck(self.danger("circle", 0, 0), (5, 0), 0)), (1, 0))
        line = self.danger("line", 0, 0, 40, 0, radius=3, when=0.1, speed=40)
        self.assertEqual((struck(line, (20, 1), 0), struck(line, (20, 4), 0), struck(line, (50, 0), 0)), (2, 0, 0))
        self.assertAlmostEqual(strikes_at(line, (20, 0)), 0.6)
        cone = self.danger("cone", 0, 0, 10, 0, radius=20, angle=30)
        self.assertEqual((struck(cone, (10, 0), 0), struck(cone, (0, 10), 0), struck(cone, (-5, 0), 0)), (10, 0, 0))

    def test_she_leaves_the_place_of_a_blow_and_steps_out_of_a_shots_line(self):
        self.assertIsNone(self.way())
        self.assertGreater(sum(v * v for v in self.way(dangers=[self.danger("circle", 0, 0, radius=5)])), 25)
        self.assertGreater(abs(self.way(dangers=[self.danger("line", 30, 0, -10, 0, radius=3, when=0, speed=45)])[1]), 3)

    def test_she_backs_off_from_a_pack_but_not_into_a_wall_or_a_sleeping_one(self):
        pack = [self.monster(10, y) for y in (-4, 0, 4)]
        self.assertLess(self.way(pack, target=(10, 0))[0], 0)
        self.assertGreater(abs(self.way(pack, target=(10, 0), wall=lambda a, b: b[0] >= -5)[1]), 5)
        sleeping = [self.monster(-40, y, on_you=False, aggro=False) for y in (-5, 0, 5)]
        self.assertGreater(abs(self.way(pack + sleeping, target=(10, 0))[1]), 5)

    def test_blows_come_from_who_is_near_her_and_what_flies_at_her(self):
        self.assertEqual(blows([self.monster(30, 0, on_you=False)], [], (0, 0)), [])
        far, near = blows([self.monster(48, 0), self.monster(6, 0, on_you=False)], [], (0, 0))[::-1]
        self.assertAlmostEqual(far, 40 / 20 + 0.35)
        self.assertAlmostEqual(near, 0.65)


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

    def socket(self, support, name):
        self.did.append(("socket", support, name))

    def use_orb(self, orb, slot):
        self.did.append(("orb", orb, slot))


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
        self.assertEqual({d for d in world.did}, {("allocate", 4739, 0), *(("cut", 9, n) for n in GEMS["first"][:2] + ["Ice Nova"]), ("equip", 5, "helmet"), ("drop", 5)})
        self.assertEqual(len(world.did), 16)       # what does not work is tried three times and then the next, and what cannot be worn is junk

    def test_a_loose_support_is_socketed_and_an_orb_used_on_the_weapon(self):
        loose = {"id": 4, "name": "Rapid Casting", "fits": [Gems.fit("Contagion", "Rapid Casting", speed=1.2)]}
        world = World(supports=[loose], orbs=Orbs.orbs)
        self.play(world, 10)
        self.assertEqual(world.did, [("socket", 4, "Contagion")] * 3 + [("orb", 0, "weapon"), ("orb", 0, "offhand")])

    @staticmethod
    def field():
        """She in the middle of open ground."""
        world = World()
        world.size, world.walls, world.exits, world.x, world.y = 400, set(), [], 200, 200
        return world

    def test_a_rare_is_fetched_from_as_far_as_it_is_seen_and_after_a_fight(self):
        wand = gear("Bone Wand", {"weapon": []}, {}, id=77, rarity="Rare", identified=False, sells=6)
        for lies, seconds in ((255, 9), (230, 24)):
            world, near = self.field(), [1e9]
            state, step = world.state, world.step
            def fighting():
                return lies == 230 and 3 < world.now < 15
            def view(radius=120):
                far = ((world.x - lies) ** 2 + (world.y - 200) ** 2) ** 0.5
                monster = {"id": 7, "name": "Zombie", "type": "Zombie", "rarity": "Normal", "level": 1, "life": 50, "maximum_life": 50, "x": world.x + 15, "y": world.y,
                           "distance": 15, "aggro": True, "on_you": True, "reach": 5, "speed": 1, "cursed": False}
                return state(radius) | {"monsters": [monster] if fighting() else [], "items": [{"id": 5, "name": "Bone Wand", "class": "Wand", "rarity": "Rare",
                    "stack": 1, "x": lies, "y": 200, "distance": round(far, 1), "gear": wand, "quest": False, "fits": True}] if world.now > 2 else []}
            def watch(dt):
                step(dt)
                near[0] = min(near[0], ((world.x - lies) ** 2 + (world.y - 200) ** 2) ** 0.5) if world.now > (15 if lies == 230 else 2) else 1e9
            world.state, world.step, world.sell = view, watch, lambda id: None
            self.play(world, seconds)
            self.assertLess(near[0], 6, lies)

    def boss(self, level, x, awake=False, seconds=20):
        world = self.field()
        state, world.level = world.state, level
        world.state = lambda radius=120: state(radius) | {"monsters": [{"id": 7, "name": "Beira", "type": "Metadata/Monsters/UrchinHagBoss", "rarity": "Unique",
            "level": 4, "life": 500, "maximum_life": 500, "x": x, "y": 200, "distance": abs(world.x - x) + abs(world.y - 200), "aggro": awake, "on_you": awake,
            "reach": 5, "speed": 20, "cursed": False}]}
        nearest, step = [1e9], world.step
        def watch(dt):
            step(dt)
            nearest[0] = min(nearest[0], ((world.x - x) ** 2 + (world.y - 200) ** 2) ** 0.5)
        world.step = watch
        events = self.play(world, seconds)
        return world, nearest[0], [e for e, _ in events]

    def test_she_keeps_off_a_boss_above_her(self):
        _, nearest, events = self.boss(1, 270)
        self.assertIn("too_strong", events)
        self.assertGreater(nearest, 35)

    def test_she_runs_from_one_that_has_seen_her(self):
        world, _, _ = self.boss(1, 230, awake=True, seconds=8)
        self.assertGreater(abs(world.x - 230) + abs(world.y - 200), 60)

    def test_she_leaves_the_ground_marked_for_a_blast(self):
        world = self.field()
        state, step, hurt = world.state, world.step, []
        def blast():        # every four seconds one where she stands, 1.5 seconds before it lands
            turn = world.now % 4
            if turn < 0.1:
                world.mark = world.x, world.y
            return [{"shape": "circle", "x": world.mark[0], "y": world.mark[1], "to_x": world.mark[0], "to_y": world.mark[1],
                     "radius": 30, "in": 1.5 - turn, "speed": 0, "angle": 0}] if turn < 1.5 else []
        def watch(dt):
            step(dt)
            for d in blast():
                if d["in"] <= 0.1:
                    hurt.append(((world.x - d["x"]) ** 2 + (world.y - d["y"]) ** 2) ** 0.5 < 30)
        world.mark = 200, 200
        world.state = lambda radius=120: state(radius) | {"dangers": blast()}
        world.step = watch
        self.play(world, 24)
        self.assertGreater(len(hurt), 3)
        self.assertLessEqual(sum(hurt), 1)          # the first falls while she still learns her keys

    def test_at_its_level_it_is_a_boss_like_any(self):
        _, nearest, events = self.boss(4, 270)
        self.assertNotIn("too_strong", events)
        self.assertLess(nearest, 45)

    def test_unknown_gear_is_identified_and_the_rest_is_dropped(self):
        unknown = gear("Unknown", {"boots": []}, {}, id=6, rarity="Rare", identified=False)
        worse = gear("Worse", {"boots": []}, {"armour": 1}, id=7)
        world = World(gear=[WAND, SCEPTRE, unknown, worse], scrolls=1)
        self.play(world, 8)
        self.assertEqual(world.did[0], ("identify", 6))
        self.assertIn(("drop", 7), world.did)
        self.assertNotIn(("drop", 6), world.did)

    def test_things_to_sell_are_picked_up_near_her_and_only_with_room(self):
        def lying(item, away=6, **more):
            world = World(gear=[WAND, SCEPTRE], scrolls=0)
            world.walls, world.sell, clicks = set(), lambda id: None, []
            x, y = int(world.x) + 26 + away, int(world.y)     # she tries the four keys first, which ends 26 cells further on
            world.state = lambda radius=120, seen=world.state: (s := seen(radius)) | {"items": [
                {"id": 900, "name": item["name"], "class": None, "rarity": item["rarity"], "stack": 1, "x": x, "y": y, "distance": world._far(x, y),
                 "gear": item, "quest": False, "fits": True} | more]}
            world.click = lambda *_: clicks.append(1)
            self.play(world, 8)
            return bool(clicks), world.did
        rag = gear("Rag", {"body": []}, {}, rarity="Rare", identified=False, usable=False, sells=30)
        self.assertEqual(lying(rag), (True, []))
        self.assertEqual(lying(rag | {"sells": 2}), (True, []))         # a rare pays once it is seen
        self.assertEqual(lying(rag | {"sells": 2, "rarity": "Magic"}), (False, []))
        self.assertEqual(lying(rag, away=140), (False, []))
        self.assertEqual(lying(rag, fits=False), (False, []))

    def test_what_is_worth_more_than_gold_is_worth_a_few_steps_more(self):
        world = World(gear=[WAND, SCEPTRE], scrolls=0)
        world.sell = lambda id: None
        agent = Agent(CONFIG, world, world, Planner(CONFIG["llm"], print), lambda *_, **__: None)
        agent.calibration.vectors.update({"w": (0, 1), "s": (0, -1), "a": (-1, 0), "d": (1, 0)})
        state = world.state()
        agent.notice(state, 0)
        agent.goal, agent.walk = "quest:x", lambda *_, **__: True
        at = state["player"]["x"], state["player"]["y"]

        def goes(item, name="Thing", far=20):
            lies = {"id": 900, "name": name, "class": None, "rarity": "Normal", "stack": 1, "x": at[0] + far, "y": at[1], "distance": far, "gear": item, "quest": False, "fits": True}
            return agent.loot(state | {"items": [lies]}, at, 0)
        rag = gear("Rag", {"body": []}, {}, rarity="Rare", identified=False, usable=False, sells=30)
        self.assertTrue(goes(rag))
        self.assertTrue(goes(CAP))
        self.assertTrue(goes(None, "Regal Orb"))
        self.assertFalse(goes(rag | {"rarity": "Magic"}))
        self.assertFalse(goes(None, "Gold"))
        self.assertTrue(goes(rag, far=60))
        self.assertFalse(goes(rag, far=80))

    def test_the_higher_her_level_the_less_she_stoops_for(self):
        world = World()
        agent = Agent(CONFIG, world, type("Body", (), {"sell": None})(), Planner(CONFIG["llm"], print), print)
        rag = gear("Rag", {"body": []}, {}, sells=20)
        for agent.level, stoops in (None, True), (5, True), (10, True), (11, False), (30, False):
            self.assertEqual(agent.sells(rag), stoops)

    def test_a_full_bag_gives_up_its_cheapest_junk_for_something_better(self):
        cheap, dear = (gear(n, {"body": []}, {}, id=i, usable=False, sells=p) for n, i, p in (("Rag", 21, 8), ("Mail", 22, 60)))
        world = World(gear=[WAND, SCEPTRE, dear, cheap])
        world.walls, world.sell = set(), lambda id: None
        x, y = int(world.x) + 3, int(world.y)
        better, seen = gear("Cap", {"helmet": []}, {"energy_shield": 10}), world.state
        world.state = lambda radius=120: seen(radius) | {"items": [
            {"id": 900, "name": "Cap", "class": None, "rarity": "Normal", "stack": 1, "x": x, "y": y, "distance": world._far(x, y),
             "gear": better, "quest": False, "fits": ("drop", 21) in world.did}]}
        self.play(world, 6)
        self.assertEqual([d for d in world.did if d[0] == "drop"], [("drop", 21)])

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
        self.assertGreater(max(far for _, far in late), 5 + CONFIG["fight"]["caster"]["room"])       # the monsters' reach and the room she keeps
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
        world.attack = lambda on: (on and 7 in world.monsters and first.append(world._far(world.monsters[7]["x"], world.monsters[7]["y"])), attack(on))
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
