"""Writes data/poe2/gem-stat-keys.json: what the server needs to send a player's skill gem with all its numbers
(Poe2GemRecordStats). The client takes a skill's stats from its record only, so a record without them has an empty
tooltip and an area marker of no size.

    python scripts/re/poe2/gem_stat_keys.py [--data-dir data/poe2]

"build" is the profile (Game_POE2_BUILD), "keys" the client's key (Stats row + 1) of every stat the gems of gems.json
name and of the values the server works out (COMPUTED), "variations" a skill's GrantedEffects SkillID, art variation and
hit effect (the three columns the client's skill stat builder turns into stats) by GrantedEffects Id, when any is not 0.
"""
import argparse
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

TYPES = ("physical", "fire", "cold", "lightning", "chaos")
COMPUTED = ["skill_behaviour_variation", "skill_art_variation", "damage_hit_effect_index",
            "active_skill_area_of_effect_radius", "active_skill_secondary_area_of_effect_radius",
            "total_skill_area_of_effect_+%_including_final", "total_skill_area_of_effect_radius_+%_including_final",
            "skill_effect_duration", "minion_duration", "spell_cast_duration_ms", "hundred_times_casts_per_second",
            "hundred_times_average_damage_per_skill_use", "hundred_times_damage_per_second",
            *(f"{kind}_{end}_{t}_damage" for kind in ("spell", "secondary") for end in ("minimum", "maximum")
              for t in (*TYPES, "total")),
            *(f"intermediary_{t}_skill_dot_{area}damage_to_deal_per_minute" for t in TYPES for area in ("", "area_"))]


def names(gems):
    out = set()
    for g in gems:
        for s in g["effect"].get("sets") or []:
            out |= set(s.get("flags") or []) | set(s.get("stats") or {})
        for level in g["levels"]:
            for s in (level[3].get("sets") or [] if len(level) > 3 and level[3] else []):
                out |= set(s.get("stats") or {})
    return out


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--data-dir", default=os.path.join(REPO, "data", "poe2"))
    args = parser.parse_args()
    with open(os.path.join(args.data_dir, "gems.json"), encoding="utf-8") as f:
        gems = json.load(f)["skills"]
    rows = {r["Id"]: i for i, r in enumerate(dat.table("Stats"))}
    wanted = names(gems)
    missing = sorted(n for n in wanted if n not in rows)
    if missing:
        raise SystemExit(f"gems.json is of another build than Stats.datc64, which lacks {missing[:5]}")
    unknown = [n for n in COMPUTED if n not in rows]
    if unknown:
        print(f"not in this build, not sent: {', '.join(unknown)}")
    effects = {e["Id"]: e for e in dat.table("GrantedEffects")}
    variations = {}
    for g in gems:
        e = effects.get(g["effect"]["id"]) or {}
        found = [e.get(c) or 0 for c in ("SkillID", "_22", "_23")]   # as bosses.record_variations
        if any(found):
            variations[g["effect"]["id"]] = found
    out = {"build": os.environ.get("Game_POE2_BUILD") or "1.0",
           "keys": {n: rows[n] + 1 for n in sorted(wanted | set(COMPUTED)) if n in rows}, "variations": variations}
    path = os.path.join(args.data_dir, "gem-stat-keys.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, separators=(",", ":"))
    print(f"{path}: {len(out['keys'])} stats, {len(variations)} variations")


if __name__ == "__main__":
    main()
