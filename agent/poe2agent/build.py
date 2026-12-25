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


def upgrade(item, worn, rules):
    """The slot an item is better in than what it takes the place of, or None. worn: slot -> gear."""
    if not rules["enabled"] or not item or not item["usable"] or not item["identified"]:
        return None
    own, best = worth(item["stats"], rules["weights"]), None
    for place in item["places"]:
        gain = own - sum(worth(worn[s]["stats"], rules["weights"]) for s in place["takes_off"] if s in worn)
        if gain >= rules["at_least"] and (best is None or gain > best[0]):
            best = gain, place["slot"]
    return best and best[1]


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
