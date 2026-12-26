"""What the character becomes: which gear it wears, which passives it takes and which skill gems it cuts. All of it from
the [gear], [passives] and [gems] settings, which follow a levelling guide as far as the server plays it."""
import math
import re


def worth(stats, weights):
    """The sum of what an item's or a passive's stats are worth. A weapon's damage counts per second, its own spell's with
    the spell damage on the weapon: that is all the spell damage of gear does here."""
    stats = dict(stats)
    for hit, seconds, per_second in (("hit", "attack_seconds", "attack_dps"), ("spell_hit", "spell_seconds", "spell_dps")):
        if stats.get(seconds):
            stats[per_second] = stats.get(hit, 0) / stats[seconds] * (1 + stats.get("spell_damage_+%", 0) / 100 if hit == "spell_hit" else 1)
    return sum(value * weights.get(name, 0) for name, value in stats.items())


ELEMENTS = "fire", "cold", "lightning"


def resists(items, needed):
    """What the worn items' resistances are worth in percent: each element up to what is needed, no more."""
    all_of_them = sum(i["stats"].get("base_resist_all_elements_%", 0) for i in items)
    return sum(min(needed, all_of_them + sum(i["stats"].get(f"base_{e}_damage_resistance_%", 0) for i in items)) for e in ELEMENTS)


def gain(item, place, worn, rules):
    """What the item is worth in this place over what comes off. The server's takes_off does not know of what is only planned."""
    off = {place["slot"], *place["takes_off"]}
    if "weapon" in off and "weapon" in worn and worn["weapon"]["stats"].get("spell_hit") and not item["stats"].get("spell_hit"):
        return float("-inf")        # half of the wands have no bolt of their own: she would fight with her fists
    more = worth(item["stats"], rules["weights"]) - sum(worth(worn[s]["stats"], rules["weights"]) for s in off if s in worn)
    if rules.get("resist_needed"):
        before, stays = worn.values(), [g for s, g in worn.items() if s not in off]
        more += rules["resist"] * (resists([*stays, item], rules["resist_needed"]) - resists(before, rules["resist_needed"]))
    return more


def upgrade(item, worn, rules):
    """The slot an item is better in than what it takes the place of, or None. worn: slot -> gear."""
    if not rules["enabled"] or not item or not item["usable"] or not item["identified"]:
        return None
    best = max(((gain(item, place, worn, rules), place["slot"]) for place in item["places"]), default=None)
    return best[1] if best and best[0] >= rules["at_least"] else None


HANDS = "weapon", "offhand"
FLASKS = "life_flask", "mana_flask"


def wearing(gear, rules):
    """slot -> gear once what waits in the bag is on: nobody changes in a town."""
    worn = {g["slot"]: g for g in gear if g["slot"]}
    for item in gear:
        slot = None if item["slot"] else upgrade(item, worn, rules)
        if slot:
            for off in next(p["takes_off"] for p in item["places"] if p["slot"] == slot):
                worn.pop(off, None)
            worn[slot] = item
    return worn


def next_buy(offers, gear, gold, rules, shop, saving=0, scrolls=0):
    """What to buy now, or None, and the gold to save for a better weapon. A better flask comes first, life
    before mana, unless it takes too much of the gold, then the best thing for the hands it can pay, then boots, then a weapon nobody has seen
    yet; the rest is bought from what is not being saved, and never takes most of the gold."""
    worn = wearing(gear, rules)
    others, offers = [o for o in offers if o["gear"] is None], [o for o in offers if o["gear"]]
    found = []
    for offer in offers:
        slot = upgrade(offer["gear"], worn, rules)
        if slot:
            place = next(p for p in offer["gear"]["places"] if p["slot"] == slot)
            found.append((gain(offer["gear"], place, worn, rules), -offer["gold"], offer, slot))
    found.sort(key=lambda f: f[:2], reverse=True)
    for flask, most in zip(FLASKS, shop["flask_shares"]):
        better = next((f[2] for f in found if f[3] == flask), None)
        if better and better["gold"] <= gold * most:
            return better, saving
    found = [f for f in found if f[3] not in FLASKS]
    weapons = [f[2] for f in found if f[3] in HANDS]
    for offer in weapons:
        if offer["gold"] <= gold:
            return offer, 0
    if weapons:         # none it can pay: the cheapest is saved for, unless that would take for ever
        price = min(o["gold"] for o in weapons)
        saving = price if price <= gold * shop["save_up_to"] else 0
    spare = gold - saving
    boots = next((f[2] for f in found if f[3] == "boots"), None)
    if boots and boots["gold"] <= spare * shop["boots_share"]:
        return boots, saving
    rares = sum(map(unseen_rare, gear))
    slow = not worn.get("boots", {"stats": {}})["stats"].get("base_movement_velocity_+%")
    gamble = [name for name in shop["gamble"] if slow or name != "Random Boots"]
    for offer in others:
        if offer["name"] == "Scroll of Wisdom" and (scrolls < rares and offer["gold"] <= gold or scrolls < shop["scrolls"] and offer["gold"] <= spare) or \
                offer["name"] in gamble and scrolls and offer["gold"] <= spare and gold >= shop["gamble_from"]:
            return offer, saving
    return next((f[2] for f in found if f[3] not in HANDS and f[2]["gold"] <= min(spare, gold * shop["share"])), None), saving


def junk(gear, worn, rules, scrolls, gambled=False, refused=()):
    """What the bag holds that it will not wear, the cheapest first. What a scroll may show to be better is no junk while there
    is one, nor any rare: a vendor pays for it many times as much once it is seen."""
    def kept(item):
        if not item["identified"]:
            return scrolls and (unseen_rare(item) or worth_a_scroll(item, worn, rules) or gambled and any(p["slot"] in HANDS for p in item["places"]))
        return upgrade(item, worn, rules) and kind(item) not in refused
    return sorted((g for g in gear if not g["slot"] and not kept(g)), key=lambda g: g["sells"])


def unseen_rare(item):
    return item["rarity"] == "Rare" and not item["identified"]


def kind(item):
    """What an item is whatever its id, which changes as it is moved."""
    return item["name"], item["rarity"], tuple(sorted(item["stats"].items()))


def worth_a_scroll(item, worn, rules):
    """Whether an unidentified item of its rarity is often better than what is worn. Boots may have movement speed."""
    hope = rules["unidentified"].get(item["rarity"], float("-inf")) + (rules["unidentified_boots"] if any(p["slot"] == "boots" for p in item["places"]) else 0)
    return rules["enabled"] and item["usable"] and not item["identified"] and any(
        hope - sum(worth(worn[s]["stats"], rules["weights"]) for s in place["takes_off"] if s in worn) >= rules["at_least"] for place in item["places"])


def next_gem(uncut, gems, level, rules, spirit=0, refused=()):
    """The uncut gem to use now and the name of the gem to make or raise with it, or None. spirit: what is free of it;
    refused: (kind, level, name) of what the server did not take."""
    if not rules["enabled"]:
        return None
    ready = sorted((u for u in uncut if u["required_level"] <= level), key=lambda u: u["level"])
    return next(((u["id"], name) for u, name in cuts(ready, gems, rules, spirit) if gem_key(u, name) not in refused), None)


def gem_key(uncut, name):
    return uncut.get("kind", "skill"), uncut["level"], name


def cuts(ready, gems, rules, spirit):
    """Every use of the uncut gems, the best first. ready: the worst first."""
    have = {g["name"]: g["level"] for g in gems}
    skills = [u for u in ready if u.get("kind", "skill") == "skill"]

    def raises(gem, name):
        """A gem she has not the attributes for would lie dead in its slot."""
        return gem.get("raises") is None or name in gem["raises"]
    for name, wanted in rules["order"]:
        if have.get(name, 0) < wanted:
            yield from ((u, name) for u in skills if u["level"] == wanted and (name not in have or raises(u, name)))
    # The first ones are made of better gems too when they are missing.
    least = {name: level for name, level in reversed(rules["order"])}
    for name in rules["first"]:
        if name not in have:
            yield from ((u, name) for u in reversed(skills) if u["level"] >= least[name])
    settled = all(name in have for name in rules["first"])
    kinds = {g["name"]: g.get("kind", "skill") for g in gems}
    found = []
    for u in ready:
        what = u.get("kind", "skill")
        for name, level in have.items():        # a better gem raises what is there: a level more counts for as much as the skill does in a fight
            if kinds[name] == what and u["level"] > level and raises(u, name):
                found.append((rules["raise"].get(name, rules["raise"]["other"]) * (u["level"] - level), u, name))
        if settled and what == "skill":
            # A skill that stays at its level is made of the worst gem that does.
            found += [(new["worth"] - u["level"] / 1000, u, new["name"]) for new in rules["later"]
                      if new["name"] not in have and u["level"] >= new["from"] and new.get("with", new["name"]) in {*have, new["name"]}]
        if settled or what == "spirit":
            found += [(value, u, name) for value, name in persistent(u, have, rules, spirit)]
    yield from ((u, name) for value, u, name in sorted(found, key=lambda f: (-f[0], -f[1]["level"])) if value > 0)
    yield from supports_to_cut(ready, gems, rules["supports"])


def persistent(uncut, have, rules, spirit):
    """What an uncut gem can become that stays on and that the free Spirit is enough for, with what each is worth. A player
    makes none from a gem below its lowest level, which the server does not say."""
    fits = {s["name"] for s in uncut.get("spirits") or () if s["spirit"] <= spirit and s["name"] not in have}
    return [(new["worth"], new["name"]) for new in rules["persistent"] if new["name"] in fits and uncut["level"] >= new["from"]]


def family(support):
    """A support's name without its level: a gem takes one Rapid Casting, whether the first or the second."""
    return re.sub(r" [IVX]+$", "", support)


def support_value(fit, rules, have=()):
    """What a support does for a gem, by the factors the server gives it; nothing for one the guides leave out or one of a kind it has."""
    kind = family(fit["name"])
    if kind in rules["never"] or kind not in rules["only"].get(fit["gem"], [kind]) or kind in map(family, have):
        return 0
    gains = {"damage": fit["damage"], "speed": fit["speed"], "area": fit["area"], "cost": 1 / max(0.1, fit["cost"]), "life": fit["life"], "taken": 1 / max(0.1, fit["taken"])}
    return rules["gems"].get(fit["gem"], rules["gems"]["other"]) * sum(rules[what] * math.log(max(0.01, factor)) for what, factor in gains.items())


def supports_to_cut(ready, gems, rules):
    """The uncut support gems with what each can become, the most useful first."""
    have = {g["name"]: g.get("supports", ()) for g in gems}
    found = [(support_value(f, rules, have.get(f["gem"], ())), u, f["name"]) for u in ready if u.get("kind") == "support" for f in u.get("fits") or ()]
    return [(u, name) for value, u, name in sorted(found, key=lambda f: -f[0]) if value > rules["at_least"]]


def next_socket(loose, gems, rules, refused=()):
    """The support gem of the bag to socket and the name of the gem it goes into, or None."""
    have = {g["name"]: g.get("supports", ()) for g in gems}
    fits = [(support_value(f, rules["supports"], have.get(f["gem"], ())), s["id"], f["gem"]) for s in loose for f in s["fits"] if (s["name"], f["gem"]) not in refused]
    best = max(fits, key=lambda f: f[0], default=None)
    return best[1:] if rules["enabled"] and best and best[0] > rules["supports"]["at_least"] else None


def next_orb(orbs, gear, level, rules):
    """The orb to use now and the worn item it goes on. Magic items are filled up before they become rare. The last few of each
    kind wait for the slots that come first: a new weapon or new boots may be for sale at the next level."""
    worn = {g["slot"]: g for g in gear if g["slot"]}
    for kind, rarity, share, from_level in rules["orbs"]:
        orb = next((o for o in orbs if o["kind"] == kind), None)
        for slot in rules["orb_slots"] if orb and level >= from_level else ():
            item = worn.get(slot)
            # A wand or sceptre of an early base is a new one all the same: its skill goes with the item level.
            made = item and (slot in HANDS and item.get("item_level") or item["level"])
            if item and item["identified"] and item["rarity"] == rarity and made >= share * level and (slot in rules["orb_slots_first"] or orb["stack"] > rules["orbs_kept"]):
                yield orb, item


def uncut_level(name):
    found = re.fullmatch(r"Uncut (Skill|Support|Spirit) Gem \(Level (\d+)\)", name or "")
    return (found[1].lower(), int(found[2])) if found else None


def next_passive(passives, rules, refused=()):
    """The node to take now and its choice (0 without one), or None: the guide's next one, then the best value for the points."""
    if not rules["enabled"] or not passives or not passives["points"]:
        return None
    nodes = {n["id"]: n for n in passives["nodes"]}

    def way(node):
        found = [node]
        while found[-1]["before"] is not None:
            found.append(nodes[found[-1]["before"]])
        return found[::-1]

    def value(node):
        return worth(node["stats"], rules["weights"]) + max((worth(c["stats"], rules["weights"]) for c in node["choices"]), default=0)
    ways = {i: way(n) for i, n in nodes.items()}
    ways = {i: w for i, w in ways.items() if not any(n["id"] in refused for n in w)}
    target = next((i for i in rules["order"] if i in ways), None)
    if target is None:
        target = max(ways, key=lambda i: sum(map(value, ways[i])) / len(ways[i]), default=None)
        if target is None or not any(map(value, ways[target])):
            return None
    first = ways[target][0]
    choice = max(first["choices"], key=lambda c: worth(c["stats"], rules["weights"]), default=None)
    return first["id"], choice["id"] if choice else 0
