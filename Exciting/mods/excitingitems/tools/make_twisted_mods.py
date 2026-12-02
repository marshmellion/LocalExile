"""Builds the Blueprint of the Forged's twisted modifiers (Twisted.cs reads them).

For every stat combination that unique modifiers use (Mods.dat, item domain, unique generation), the twists below
rewrite its stat names: an element and everything tied to it (its ailment, its aura, its herald, its golem, its curse),
a defence, a pool, an attribute, attacks and spells, a weapon, a charge, a buff, a way of delivering skills, a player
stat handed to minions (or a minion's stat taken back) ... A twisted combination is kept only when every stat in it
exists, has a line of text in the client, and is one the server works with (an id the server's code or data names).
Hand-written twists (SPECIALS) turn a unique's signature line into another line altogether: Original Sin's chaos into
fire, cold or lightning, and so on.

Writes
  content/twistedmods.json   the client pack: a Mods row per twisted combination no existing modifier carries
  twistedmods.json           the mod's map: source stat combination -> [[modifier id, label, stat values?], ...]

Run:  python3 tools/make_twisted_mods.py <client.db> <server source folder>
Ids come from the stat names, so items keep their modifiers when this runs again.
"""
import json, os, re, sqlite3, sys, zlib
from itertools import product

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# ---- families: a list of members; a member is a list of slots; a slot is a list of spellings. A stat that carries
# one member's spellings has each of them swapped for the same slot of another member (first spelling that exists).
ELEMENTS = {
    "Fire": [["fire"], ["ignite", "burn"], ["ignited", "burning"], ["anger"], ["herald_of_ash"], ["flame_golem", "fire_golem"],
             ["flammability"], ["scorch"], ["scorched"], ["purity_of_fire"], ["fire_exposure"], ["ruby"]],
    "Cold": [["cold"], ["freeze", "chill"], ["chilled", "frozen"], ["hatred"], ["herald_of_ice"], ["ice_golem"],
             ["frostbite"], ["brittle"], ["brittled", "brittle"], ["purity_of_ice"], ["cold_exposure"], ["sapphire"]],
    "Lightning": [["lightning"], ["shock"], ["shocked"], ["wrath"], ["herald_of_thunder"], ["lightning_golem"],
                  ["conductivity"], ["sap"], ["sapped"], ["purity_of_lightning"], ["lightning_exposure"], ["topaz"]],
    "Chaos": [["chaos"], ["poison"], ["poisoned"], ["malevolence"], ["herald_of_agony"], ["chaos_golem"],
              ["despair"], ["wither"], ["withered"], ["purity_of_elements"], ["chaos_exposure"], ["amethyst"]],
    "Physical": [["physical"], ["bleed", "bleeding"], ["bleeding"], ["pride"], ["herald_of_purity"], ["stone_golem"],
                 ["vulnerability"], ["maim"], ["maimed"], ["determination"], ["physical_exposure"], ["granite"]],
}
FAMILIES = {
    "element": ELEMENTS,
    "defence": {"Armour": [["armour"]], "Evasion": [["evasion"]], "Energy Shield": [["energy_shield"]], "Ward": [["ward"]]},
    "pool": {"Life": [["life"]], "Mana": [["mana"]], "Energy Shield": [["energy_shield"]]},
    "attribute": {"Strength": [["strength"], ["str"]], "Dexterity": [["dexterity"], ["dex"]], "Intelligence": [["intelligence"], ["int"]]},
    "style": {"Attacks": [["attack"], ["attacks"]], "Spells": [["spell"], ["spells"]]},
    "reach": {"Melee": [["melee"]], "Projectiles": [["projectile"]], "Area": [["area_of_effect"]]},
    "charge": {"Power Charges": [["power_charge"], ["power_charges"], ["power"]],
               "Frenzy Charges": [["frenzy_charge"], ["frenzy_charges"], ["frenzy"]],
               "Endurance Charges": [["endurance_charge"], ["endurance_charges"], ["endurance"]]},
    "delivery": {"Totems": [["totem"], ["totems"]], "Traps": [["trap"], ["traps"]], "Mines": [["mine"], ["mines"]], "Brands": [["brand"], ["brands"]]},
    "weapon": {"Swords": [["sword"], ["swords"]], "Axes": [["axe"], ["axes"]], "Maces": [["mace"], ["maces"]], "Bows": [["bow"], ["bows"]],
               "Claws": [["claw"], ["claws"]], "Daggers": [["dagger"], ["daggers"]], "Wands": [["wand"], ["wands"]], "Staves": [["staff"], ["staves"]]},
    "hold": {"Dual Wielding": [["dual_wielding"]], "a Shield": [["holding_a_shield", "holding_shield"]], "Two Handed": [["two_handed"]]},
    "crit": {"Critical Chance": [["critical_strike_chance"]], "Critical Multiplier": [["critical_strike_multiplier"]]},
    "buff": {"Onslaught": [["onslaught"]], "Arcane Surge": [["arcane_surge"]], "Unholy Might": [["unholy_might"]], "Phasing": [["phasing"]],
             "Elusive": [["elusive"]], "Tailwind": [["tailwind"]], "Fortify": [["fortify"]], "Rampage": [["rampage"]]},
    "curse": {"Temporal Chains": [["temporal_chains"]], "Enfeeble": [["enfeeble"]], "Punishment": [["punishment"]],
              "Elemental Weakness": [["elemental_weakness"]], "Poacher's Mark": [["poachers_mark"]], "Warlord's Mark": [["warlords_mark"]],
              "Assassin's Mark": [["assassins_mark"]], "Sniper's Mark": [["snipers_mark"]]},
    "aura": {"Grace": [["grace"]], "Discipline": [["discipline"]], "Haste": [["haste"]], "Vitality": [["vitality"]], "Clarity": [["clarity"]],
             "Precision": [["precision"]], "Zealotry": [["zealotry"]]},
    "leech": {"Leech": [["leech"]], "Regeneration": [["regeneration"]]},
    "flask": {"Life Flasks": [["life_flask"]], "Mana Flasks": [["mana_flask"]], "Utility Flasks": [["utility_flask"]]},
    "skilltype": {"Auras": [["aura"], ["auras"]], "Curses": [["curse"], ["curses"]], "Warcries": [["warcry"], ["warcries"]],
                  "Heralds": [["herald"], ["heralds"]], "Golems": [["golem"], ["golems"]], "Minions": [["minion"], ["minions"]],
                  "Movement Skills": [["movement_skill"], ["movement_skills"]], "Vaal Skills": [["vaal_skill"], ["vaal_skills"]]},
    "minionkind": {"Zombies": [["zombie"], ["zombies"]], "Skeletons": [["skeleton"], ["skeletons"]], "Spectres": [["spectre"], ["spectres"]],
                   "Raging Spirits": [["raging_spirit"], ["raging_spirits"]], "Spiders": [["spider"], ["spiders"]], "Animated Guardians": [["animated_guardian"]]},
    "recent": {"Killed": [["killed_recently"]], "Crit": [["crit_recently"]], "Blocked": [["blocked_recently"]], "Been Hit": [["been_hit_recently"]],
               "Used a Movement Skill": [["used_a_movement_skill_recently"]], "Used a Warcry": [["used_a_warcry_recently"]],
               "Stunned an Enemy": [["stunned_an_enemy_recently"]], "Hit": [["hit_recently"]]},
    "state": {"Full Life": [["full_life"]], "Low Life": [["low_life"]], "Full Energy Shield": [["full_energy_shield"]], "Low Mana": [["low_mana"]]},
    "motion": {"Moving": [["moving"]], "Stationary": [["stationary"]]},
    "loot": {"Rarity": [["rarity"]], "Quantity": [["quantity"]]},
    "influence": {"Shaper": [["shaper"]], "Elder": [["elder"]], "Crusader": [["crusader"]], "Hunter": [["hunter"]],
                  "Redeemer": [["redeemer"]], "Warlord": [["warlord"]]},
    "socket": {"Red": [["red"]], "Green": [["green"]], "Blue": [["blue"]], "White": [["white"]]},
    "aspect": {"Cat": [["cat"], ["cats"]], "Avian": [["avian"], ["avians"]], "Crab": [["crab"]], "Spider": [["spider"]]},
    "projectile": {"Fork": [["fork"], ["forks"]], "Pierce": [["pierce"], ["pierces"]], "Chain": [["chain"], ["chains"]], "Return": [["return"], ["returns"]]},
    "speed": {"Attack Speed": [["attack_speed"]], "Cast Speed": [["cast_speed"]], "Movement Speed": [["movement_speed"]]},
}
FAMILY_LABEL = {"recent": "{to} Recently, not {from}"}   # others: "{to} for {from}"

# ---- shapes: stats of one pattern that stand in for each other (another support gem, another granted skill, another
# keystone ...). Up to SHAPE_PICKS of them per source stat; the label names the new one.
SHAPES = [
    (r"^local_display_socketed_gems_supported_by_level_x_(.+)$", "Supported by {}"),
    (r"^local_display_socketed_(\w+?)_gems_supported_by_level_x_(.+)$", "Supported by {}"),
    (r"^local_display_grants_skill_(.+?)(?:_level)?$", "Grants {}"),
    (r"^local_display_grants_level_X_(.+)$", "Grants {}"),
    (r"^keystone_(.+)$", "{}"),
    (r"^local_socketed_(.+)_gem_level_\+$", "+Levels to {} Gems"),
    (r"^local_display_cast_level_x_(.+)_on_(.+)$", "Casts {}"),
    (r"^local_display_trigger_level_x_(.+)_on_(.+)$", "Triggers {}"),
    (r"^base_number_of_(.+)_allowed$", "More {} allowed"),
    (r"^additive_(.+)_modifiers_apply_to_(.+)$", "{} modifiers apply instead"),
    (r"^(.+)_reserves_no_mana$", "{} reserves no Mana"),
    (r"^(.+)_no_reservation$", "{} has no Reservation"),
]
SHAPE_PICKS = 6

# ---- hand-written twists of signature lines: source stat -> [(label, [(stat, min, max), ...]), ...]. Values None keep
# the source's own roll.
SPECIALS = {
    "convert_all_elemental_damage_to_chaos": [
        ("Sin of Fire", [("base_cold_damage_%_to_convert_to_fire", 100, 100), ("base_lightning_damage_%_to_convert_to_fire", 100, 100)]),
        ("Sin of Cold", [("base_lightning_damage_%_to_convert_to_cold", 100, 100), ("base_physical_damage_%_to_convert_to_cold", 50, 50)]),
        ("Sin of Lightning", [("base_physical_damage_%_to_convert_to_lightning", 100, 100)]),
        ("Sin of Flame", [("convert_all_physical_damage_to_fire", 1, 1)]),
    ],
    "elemental_damage_taken_%_as_chaos": [
        ("Taken as Fire", [("physical_damage_taken_%_as_fire", None, None)]),
        ("Taken as Cold", [("physical_damage_taken_%_as_cold", None, None)]),
        ("Taken as Lightning", [("physical_damage_taken_%_as_lightning", None, None)]),
    ],
    "convert_all_physical_damage_to_fire": [
        ("Sin of Chaos", [("convert_all_elemental_damage_to_chaos", 1, 1)]),
        ("Lightning Strikes", [("base_physical_damage_%_to_convert_to_lightning", 100, 100)]),
        ("Frozen Steel", [("base_physical_damage_%_to_convert_to_cold", 100, 100)]),
    ],
    "base_cannot_be_stunned": [("Cannot be Frozen", [("base_cannot_be_frozen", 1, 1)]), ("Cannot be Ignited", [("base_cannot_be_ignited", 1, 1)]),
                               ("Cannot be Shocked", [("base_cannot_be_shocked", 1, 1)])],
    "base_cannot_be_frozen": [("Cannot be Stunned", [("base_cannot_be_stunned", 1, 1)])],
    "base_unaffected_by_poison": [("Immune to Ignite", [("base_immune_to_ignite", 1, 1)]), ("Immune to Shock", [("base_immune_to_shock", 1, 1)])],
    "base_cannot_leech": [("Cannot Evade", [("base_cannot_evade", 1, 1)])],
    "base_cannot_evade": [("Cannot Leech", [("base_cannot_leech", 1, 1)])],
}

# Every list column of Mods and its text columns besides Id and Name: a new row sets them all (see main()).
SHARED_COLUMNS = ["Families", "SpawnWeight_TagsKeys", "SpawnWeight_Values", "TagsKeys", "GrantedEffectsPerLevelKeys", "AuraFlags",
                  "MonsterMetadata", "MonsterKillAchievements", "ArchnemesisType", "FullAreaClear_AchievementItemsKey", "AchievementItemsKey",
                  "GenerationWeight_TagsKeys", "GenerationWeight_Values", "ModifyMapsAchievements", "CraftingItemClassRestrictions",
                  "MonsterOnDeath", "HeistAchievements", "ImplicitTagsKeys", "BuffTemplate2", "GrantedEffectRuthless"]
TEXT_COLUMNS = {"MonsterMetadata", "MonsterOnDeath"}

# The minion twist: a player stat handed to minions, or a minion stat taken back.
MINION_PREFIX = "minion_"


def stat_text_index(con):
    """Stat id -> True when some description block names it."""
    described = set()
    for (block,) in con.execute("select block from stat_descriptions"):
        lines = block.replace("\r", "").split("\n")
        for i, line in enumerate(lines):
            if line.strip() in ("description", "no_description") or line.startswith("description"):
                if i + 1 < len(lines):
                    parts = lines[i + 1].split()
                    if parts and parts[0].isdigit() and not line.strip().startswith("no_description"):
                        described.update(parts[1:1 + int(parts[0])])
    return described


def implemented_stats(src):
    gen = open(os.path.join(src, "src/GameServer.Gateway/Data/Stat.g.cs"), encoding="utf-8").read()
    pascal = dict(re.findall(r"public const uint (\w+) = \d+; // (\S+)", gen))
    used = set()
    for root, dirs, files in os.walk(src):
        dirs[:] = [d for d in dirs if d not in (".git", "tests", "bin", "obj", "Exciting", "mods", "client-mods", "Mods")]
        for f in files:
            path = os.path.join(root, f)
            if f == "Stat.g.cs":
                continue
            if f.endswith(".cs"):
                text = open(path, encoding="utf-8", errors="ignore").read()
                used.update(pascal[m] for m in re.findall(r"\bStat\.(\w+)", text) if m in pascal)
                used.update(re.findall(r'"([a-z0-9_%+]+)"', text))
            elif f.endswith((".json", ".jsonc", ".tsv", ".csv")) and os.path.getsize(path) < 30_000_000:
                used.update(re.findall(r"[a-z0-9_%+]{6,}", open(path, encoding="utf-8", errors="ignore").read()))
    return used & set(pascal.values())


def spellings(member):
    return [s for slot in member for s in slot]


def swap(stat, source, target, ok):
    """The stat with each of the source member's spellings changed to the target's same slot, or None."""
    choices = []
    found = False
    for slot_from, slot_to in zip(source, target):
        for sp in slot_from:
            if re.search(r"(?:^|_)" + re.escape(sp) + r"(?=_|$)", stat):
                choices.append((sp, slot_to))
                found = True
                break
    if not found:
        return stat  # untouched
    # Longest spellings first so "power_charges" is changed before "power".
    choices.sort(key=lambda c: -len(c[0]))
    for picks in product(*[c[1] for c in choices]):
        out = stat
        for (sp, _), to in zip(choices, picks):
            out = re.sub(r"(^|_)" + re.escape(sp) + r"(?=_|$)", lambda m: m.group(1) + to, out)
        if out != stat and ok(out):
            return out
    return None


def title(capture):
    return " ".join(w.capitalize() for w in capture.replace("_", " ").split())


def main():
    db, src = sys.argv[1], sys.argv[2]
    con = sqlite3.connect(db)
    stats = {row: sid for row, sid in con.execute("select _row, Id from Stats")}
    ids = set(stats.values())
    described = stat_text_index(con)
    works = implemented_stats(src)
    exists = lambda s: s in ids and s in described
    known = lambda s: exists(s) and s in works
    keys = [f"StatsKey{i}" for i in range(1, 7)]
    rows = con.execute(f"select Id, Domain, GenerationType, {', '.join(keys)}, GrantedEffectsPerLevelKeys from Mods").fetchall()
    # Every list and text column of a source row, to write fresh on its copy: the patcher copies a row's fixed bytes, so
    # a list the pack does not set stays shared with its template's, and the game crashed on hovering any item with a
    # modifier that had been copied that way (1.26.0).
    mod_cols = [r[1] for r in con.execute("pragma table_info(Mods)")]
    own = [c for c in SHARED_COLUMNS if c in mod_cols]
    full = {r[0]: dict(zip(own, r[1:])) for r in con.execute(f"select Id, {', '.join(own)} from Mods")}
    by_stats = {}       # stat tuple -> an item modifier that carries exactly it
    carrier = {}        # stat -> a modifier (any domain) that carries it, for a new row's granted skill
    sources = {}        # stat tuple of unique modifiers -> one modifier id carrying it
    grants = set()      # modifiers that grant a skill or support
    for r in rows:
        mid, domain, gen = r[0], r[1], r[2]
        t = tuple(stats[k] for k in r[3:9] if k is not None)
        if not t:
            continue
        if r[9] not in (None, "", "[]"):
            grants.add(mid)
        for s in t:
            carrier.setdefault(s, mid)
        if domain == 1:
            by_stats.setdefault(t, mid)
            if gen == 3:
                sources.setdefault(t, mid)
    out_map, new_rows, seen_new = {}, [], {}

    def target_mod(t, from_id, copy_from=None):
        if t in by_stats:
            return by_stats[t]
        if t in seen_new:
            return seen_new[t]
        if copy_from is None:
            # A line that shows a granted skill or support needs the row that grants it.
            shown = [s for s in t if "display_" in s]
            if shown:
                if shown[0] not in carrier or len(t) > 1:
                    return None
                copy_from = carrier[shown[0]]
        mid = "LocalExileTwist" + format(zlib.crc32(",".join(t).encode()), "08X")
        seen_new[t] = mid
        base = copy_from or from_id
        row = {"table": "Mods", "copyOf": {"Id": base}, "set": {"Id": mid, "Name": ""}}
        for column, value in full[base].items():
            if column in ("Id", "Name"):
                continue
            if column in TEXT_COLUMNS:
                row["set"][column] = value or ""
            else:
                row["set"][column] = json.loads(value) if isinstance(value, str) and value.startswith("[") else []
        row["set"].update({"Domain": 1, "GenerationType": 3, "Families": [], "SpawnWeight_TagsKeys": [], "SpawnWeight_Values": [],
                           "GenerationWeight_TagsKeys": [], "GenerationWeight_Values": []})
        if copy_from is None and from_id in grants:
            row["set"]["GrantedEffectsPerLevelKeys"] = []   # the source's granted skill does not come along
        for i in range(8):
            row["set"][f"StatsKey{i + 1}"] = {"row": {"table": "Stats", "Id": t[i]}} if i < len(t) else None
        new_rows.append(row)
        return mid

    def add(t, entry):
        if entry[0] is None:
            return
        lst = out_map.setdefault(",".join(t), [])
        if all(e[0] != entry[0] for e in lst):
            lst.append(entry)

    def twisted(t, fn):
        """Every stat through fn(stat, ok); known stats first, then any that exist. (tuple, known) or None."""
        for ok, is_known in ((known, 1), (exists, 0)):
            new = []
            for s in t:
                w = fn(s, ok)
                if w is None:
                    new = None
                    break
                new.append(w)
            if new and tuple(new) != t and len(set(new)) == len(new):
                return tuple(new), int(is_known and all(known(s) for s in new))
        return None

    shape_pools = []
    for pattern, label in SHAPES:
        rx = re.compile(pattern)
        pool = sorted((s for s in ids if rx.match(s) and exists(s)), key=lambda s: zlib.crc32(s.encode()))
        shape_pools.append((rx, label, pool))

    skip = re.compile(r"heist_|hungry_loop|^map_|sanctum|_drop_|league|achievement")
    for t, from_id in sorted(sources.items()):
        if any(skip.search(s) for s in t):
            continue
        # family swaps
        for fam, members in FAMILIES.items():
            fmt = FAMILY_LABEL.get(fam, "{to} for {from}")
            for src_name, src_member in members.items():
                if not any(re.search(r"(?:^|_)" + re.escape(sp) + r"(?=_|$)", s) for s in t for sp in spellings(src_member)):
                    continue
                for dst_name, dst_member in members.items():
                    if dst_name == src_name:
                        continue
                    got = twisted(t, lambda s, ok: swap(s, src_member, dst_member, ok))
                    if got:
                        add(t, [target_mod(got[0], from_id), fmt.format(to=dst_name, **{"from": src_name}), None, got[1]])
        # minions
        if len(t) <= 3:
            if all(s.startswith(MINION_PREFIX) for s in t):
                back = tuple(s[len(MINION_PREFIX):] for s in t)
                if all(exists(s) for s in back):
                    add(t, [target_mod(back, from_id), "Yours, not your Minions'", None, int(all(known(s) for s in back))])
            elif not any(s.startswith(MINION_PREFIX) for s in t):
                given = tuple(MINION_PREFIX + s for s in t)
                if all(exists(s) for s in given):
                    add(t, [target_mod(given, from_id), "Given to your Minions", None, int(all(known(s) for s in given))])
        # shapes (one-stat lines): another of the same kind
        if len(t) == 1:
            for rx, label, pool in shape_pools:
                m = rx.match(t[0])
                if not m:
                    continue
                start = zlib.crc32(t[0].encode())
                others = [s for s in pool if s != t[0]]
                others.sort(key=lambda s: (0 if known(s) else 1, (zlib.crc32(s.encode()) - start) & 0xFFFFFFFF))
                for s in others[:SHAPE_PICKS]:
                    name = title(rx.match(s).group(1))
                    copy = carrier.get(s) if (s,) not in by_stats else None
                    add(t, [target_mod((s,), from_id, copy), label.format(name), None, int(known(s))])
        # hand-written
        if len(t) == 1 and t[0] in SPECIALS:
            for label, parts in SPECIALS[t[0]]:
                if not all(exists(p[0]) for p in parts):
                    continue
                nt = tuple(p[0] for p in parts)
                values = [[p[1], p[2]] for p in parts]
                add(t, [target_mod(nt, from_id), label, values, int(all(known(p[0]) for p in parts))])

    pack = {"rows": [{"table": "ModType", "copyOf": {"Name": "SocketedCursesUncastableUnique"},
                      "set": {"Name": "LocalExileTwisted", "Stats": [], "ModSellPriceTypesKeys": []}}]}
    for row in new_rows:
        row["set"]["ModTypeKey"] = {"row": {"table": "ModType", "Name": "LocalExileTwisted"}}
        pack["rows"].append(row)
    with open(os.path.join(HERE, "content", "twistedmods.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write("// Blueprint of the Forged: twisted modifiers (tools/make_twisted_mods.py writes this).\n")
        json.dump(pack, f, separators=(",", ":"))
    with open(os.path.join(HERE, "twistedmods.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(out_map, f, separators=(",", ":"), sort_keys=True)
    twists = [e for v in out_map.values() for e in v]
    print(f"source combinations {len(sources)}, twisted {len(out_map)}, twists {len(twists)} ({sum(e[3] for e in twists)} on stats the server names), "
          f"distinct twisted modifiers {len({e[0] for e in twists})}, new rows {len(new_rows)}")


if __name__ == "__main__":
    main()
