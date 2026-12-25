"""What the character becomes: which gear it wears, which passives it takes and which skill gems it cuts. All of it from
the [gear], [passives] and [gems] settings, which follow a levelling guide as far as the server plays it."""
import math
import re


def worth(stats, weights):
    """The sum of what an item's or a passive's stats are worth. A weapon's damage counts per second."""
    stats = dict(stats)
    for hit, seconds, per_second in (("hit", "attack_seconds", "attack_dps"), ("spell_hit", "spell_seconds", "spell_dps")):
        if stats.get(seconds):
            stats[per_second] = stats.get(hit, 0) / stats[seconds]
    return sum(value * weights.get(name, 0) for name, value in stats.items())


ELEMENTS = "fire", "cold", "lightning"


def resists(items, needed):
    """What the worn items' resistances are worth in percent: each element up to what is needed, no more."""
    all_of_them = sum(i["stats"].get("base_resist_all_elements_%", 0) for i in items)
    return sum(min(needed, all_of_them + sum(i["stats"].get(f"base_{e}_damage_resistance_%", 0) for i in items)) for e in ELEMENTS)


def gain(item, place, worn, rules):
    """What the item is worth in this place over what comes off. The server's takes_off does not know of what is only planned."""
    off = {place["slot"], *place["takes_off"]}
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
    """What to buy now, or None, and the gold to save for a better weapon. The best thing for the hands it can pay comes first,
    then a weapon nobody has seen yet; the rest is bought from what is not being saved, and never takes most of the gold."""
    worn = wearing(gear, rules)
    others, offers = [o for o in offers if o["gear"] is None], [o for o in offers if o["gear"]]
    found = []
    for offer in offers:
        slot = upgrade(offer["gear"], worn, rules)
        if slot:
            place = next(p for p in offer["gear"]["places"] if p["slot"] == slot)
            found.append((gain(offer["gear"], place, worn, rules), -offer["gold"], offer, slot))
    found.sort(key=lambda f: f[:2], reverse=True)
    weapons = [f[2] for f in found if f[3] in HANDS]
    for offer in weapons:
        if offer["gold"] <= gold:
            return offer, 0
    if weapons:         # none it can pay: the cheapest is saved for, unless that would take for ever
        price = min(o["gold"] for o in weapons)
        saving = price if price <= gold * shop["save_up_to"] else 0
    spare = gold - saving
    for offer in others:
        if offer["gold"] <= spare and (offer["name"] in shop["gamble"] and scrolls or offer["name"] == "Scroll of Wisdom" and scrolls < shop["scrolls"]):
            return offer, saving
    return next((f[2] for f in found if f[3] not in HANDS and f[2]["gold"] <= min(spare, gold * shop["share"])), None), saving


def junk(gear, worn, rules, scrolls, gambled=False, refused=()):
    """What the bag holds that it will not wear, the cheapest first. What a scroll may show to be better is no junk while there is one."""
    def kept(item):
        if not item["identified"]:
            return scrolls and (worth_a_scroll(item, worn, rules) or gambled and any(p["slot"] in HANDS for p in item["places"]))
        return upgrade(item, worn, rules) and kind(item) not in refused
    return sorted((g for g in gear if not g["slot"] and not kept(g)), key=lambda g: g["sells"])


def kind(item):
    """What an item is whatever its id, which changes as it is moved."""
    return item["name"], item["rarity"], tuple(sorted(item["stats"].items()))


def worth_a_scroll(item, worn, rules):
    """Whether an unidentified item of its rarity is often better than what is worn."""
    hope = rules["unidentified"].get(item["rarity"], 0)
    return rules["enabled"] and item["usable"] and not item["identified"] and any(
        hope - sum(worth(worn[s]["stats"], rules["weights"]) for s in place["takes_off"] if s in worn) >= rules["at_least"] for place in item["places"])


def next_gem(uncut, gems, level, rules, spirit=0):
    """The uncut gem to use now and the name of the gem to make or raise with it, or None. spirit: what is free of it."""
    if not rules["enabled"]:
        return None
    have = {g["name"]: g["level"] for g in gems}
    ready = sorted((u for u in uncut if u["required_level"] <= level), key=lambda u: u["level"])
    skills = [u for u in ready if u.get("kind", "skill") == "skill"]

    def raises(gem, name):
        """A gem she has not the attributes for would lie dead in its slot."""
        return gem.get("raises") is None or name in gem["raises"]
    for name, wanted in rules["order"]:
        match = next((u for u in skills if u["level"] == wanted and (name not in have or raises(u, name))), None)
        if match and have.get(name, 0) < wanted:
            return match["id"], name
    for uncut_gem in reversed(ready):
        if uncut_gem.get("kind") == "spirit" or all(name in have for name in rules["first"]):
            new = persistent(uncut_gem, have, rules, spirit)
            if new:
                return uncut_gem["id"], new
    for name, wanted in rules["later"]:         # new ones, once the first are there
        match = next((u for u in reversed(skills) if u["level"] >= wanted), None)
        if match and name not in have and all(n in have for n in rules["first"]):
            return match["id"], name
    # Past the guide's list a better gem still raises what is there, the most used first.
    kinds = {g["name"]: g.get("kind", "skill") for g in gems}
    for name in dict.fromkeys([*rules["raise"], *have]):
        match = next((u for u in reversed(ready) if name in have and u.get("kind", "skill") == kinds[name] and u["level"] > have[name] and raises(u, name)), None)
        if match:
            return match["id"], name
    return next_support(uncut, rules)


def persistent(uncut, have, rules, spirit):
    """The best persistent skill of minions an uncut gem can become that the free Spirit is enough for."""
    fits = {s["name"] for s in uncut.get("spirits") or () if s["minions"] and s["spirit"] <= spirit and s["name"] not in have}
    return next((name for name in rules["persistent"] if name in fits), None)


def support_value(fit, rules):
    """What a support does for a gem, by the factors the server gives it."""
    gains = {"damage": fit["damage"], "speed": fit["speed"], "area": fit["area"], "cost": 1 / max(0.1, fit["cost"]), "life": fit["life"], "taken": 1 / max(0.1, fit["taken"])}
    return rules["gems"].get(fit["gem"], rules["gems"]["other"]) * sum(rules[what] * math.log(max(0.01, factor)) for what, factor in gains.items())


def best_fit(fits, rules):
    best = max(fits or (), key=lambda f: support_value(f, rules), default=None)
    return best if best and support_value(best, rules) > rules["at_least"] else None


def next_support(uncut, rules):
    """The uncut support gem to use now and the support to cut from it, or None."""
    found = [(best_fit(u["fits"], rules["supports"]), u["id"]) for u in uncut if u.get("kind") == "support"]
    found = [(support_value(f, rules["supports"]), i, f["name"]) for f, i in found if f]
    return max(found)[1:] if found else None


def next_socket(loose, rules):
    """The support gem of the bag to socket and the name of the gem it goes into, or None."""
    return next(((s["id"], fit["gem"]) for s in loose if (fit := best_fit(s["fits"], rules["supports"]))), None) if rules["enabled"] else None


def next_orb(orbs, gear, level, rules):
    """The orb to use now and the worn item it goes on. Magic items are filled up before they become rare."""
    worn = {g["slot"]: g for g in gear if g["slot"]}
    for kind, rarity, share in rules["orbs"]:
        orb = next((o for o in orbs if o["kind"] == kind), None)
        for slot in rules["orb_slots"] if orb else ():
            item = worn.get(slot)
            if item and item["identified"] and item["rarity"] == rarity and item["level"] >= share * level:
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
