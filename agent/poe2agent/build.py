"""What the character becomes: which gear it wears, which passives it takes and which skill gems it cuts. All of it from
the [gear], [passives] and [gems] settings, which follow a levelling guide."""
import re


def worth(stats, weights):
    """The sum of what an item's or a passive's stats are worth. A weapon's damage counts per second."""
    stats = dict(stats)
    for hit, seconds, per_second in (("hit", "attack_seconds", "attack_dps"), ("spell_hit", "spell_seconds", "spell_dps")):
        if stats.get(seconds):
            stats[per_second] = stats.get(hit, 0) / stats[seconds]
    return sum(value * weights.get(name, 0) for name, value in stats.items())


def loses(place, worn, rules):
    """What comes off is worth, for an item put in this place. The server's takes_off does not know of what is only planned."""
    return sum(worth(worn[s]["stats"], rules["weights"]) for s in {place["slot"], *place["takes_off"]} if s in worn)


def upgrade(item, worn, rules):
    """The slot an item is better in than what it takes the place of, or None. worn: slot -> gear."""
    if not rules["enabled"] or not item or not item["usable"] or not item["identified"]:
        return None
    own, best = worth(item["stats"], rules["weights"]), None
    for place in item["places"]:
        gain = own - loses(place, worn, rules)
        if gain >= rules["at_least"] and (best is None or gain > best[0]):
            best = gain, place["slot"]
    return best and best[1]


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
            gain = worth(offer["gear"]["stats"], rules["weights"]) - loses(place, worn, rules)
            found.append((gain, -offer["gold"], offer, slot))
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


def next_gem(uncut, gems, level, rules):
    """The uncut gem to use now and the name of the gem to make or raise with it, or None."""
    have = {g["name"]: g["level"] for g in gems}
    ready = sorted((u for u in uncut if u["required_level"] <= level), key=lambda u: u["level"])
    if not rules["enabled"]:
        return None
    for name, wanted in rules["order"]:
        match = next((u for u in ready if u["level"] == wanted), None)
        if match and have.get(name, 0) < wanted:
            return match["id"], name
    # Past the guide's list a better gem still raises what is there, the most used first.
    for name in dict.fromkeys(name for name, _ in rules["order"]):
        match = next((u for u in reversed(ready) if name in have and u["level"] > have[name]), None)
        if match:
            return match["id"], name
    return None


def uncut_level(name):
    found = re.fullmatch(r"Uncut Skill Gem \(Level (\d+)\)", name or "")
    return int(found[1]) if found else None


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
