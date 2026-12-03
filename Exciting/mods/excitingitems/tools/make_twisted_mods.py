"""Builds Exciting Items' Blueprint of the Forged twisted modifiers and data-driven signature rules.

For every stat combination that unique modifiers use (Mods.dat, item domain, unique generation):
  1. Family swaps rewrite stat names cleanly across elements (and their ailments, auras, heralds, golems, curses,
     exposures, zero-res overrides, deal-no-non-X, armour-applies-to-X), defences (Armour / Evasion / ES / Ward),
     pools (Life / Mana / ES), attributes (Str / Dex / Int), speeds (Attack / Cast / Movement), charges, styles,
     reach, delivery, weapons, block/suppression, scaling utility, buffs, curses, auras, flasks, minions, etc.
  2. Every swap emits an explicit "X replaced with Y" label PLUS structured (family, from, to) metadata so Twisted.cs
     replaces ALL instances of that element/stat/word coherently across the entire item.
  3. Data-driven custom twisted mods (FX_TWISTS) ride on two dedicated untouched local stat pairs (Pair A & Pair B)
     with exact stat_descriptions.txt lines and real EffectRules definitions (twistedrules.json), unlocking
     previously-untouchable signature mods like Original Sin's "Nearby Enemies' X Resistance is 0", Doryani's
     "Nearby Enemies have X Resistance equal to yours", arbitrary-direction "All Elemental/Physical/Chaos Damage
     Converted to X", and 55+ thematic rare signature effects!

Writes:
  content/twistedmods.json   the client pack: new Mods rows + stat_descriptions.txt lines for Pair A & Pair B
  twistedmods.json           source stat combo -> [[modId, "X replaced with Y", values?, known, family?, from?, to?], ...]
  twistedrules.json          data-driven EffectRules definitions loaded by Twisted.cs at mod startup

Run:  python tools/make_twisted_mods.py <client.db> <server source folder>
"""
import json, os, re, sqlite3, sys, zlib
from itertools import product

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Two dedicated untouched local, non-virtual, undescribed stat pairs (verified 0 usages across Mods.dat,
# stat_descriptions, LocalExile server code, and all other mods; completely separate from CustomImplicits).
# Using two pairs lets a single Twisted Replica carry up to two custom data-driven signature lines at once
# (e.g., Original Sin carrying BOTH "All Elemental Damage Converted to Fire" AND "Nearby Enemies' Fire Resistance is 0").
TWIST_PAIR_A = ("local_mtx_weapon_effect_soul_stun_effect", "local_mtx_treasure_explosion_on_kill")
TWIST_PAIR_B = ("local_mtx_bee_swarm_on_hit", "local_mtx_mirage_weapon_effect")

# ---- families: a list of members; a member is a list of slots; a slot is a list of spellings.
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
    "defence": {
        "Armour": [["physical_damage_reduction_rating", "armour"]],
        "Evasion": [["evasion_rating", "evasion"]],
        "Energy Shield": [["energy_shield"]],
        "Ward": [["ward"]],
    },
    "pool": {
        "Life": [["life"]],
        "Mana": [["mana"]],
        "Energy Shield": [["energy_shield"]],
    },
    "attribute": {
        "Strength": [["strength"], ["str"]],
        "Dexterity": [["dexterity"], ["dex"]],
        "Intelligence": [["intelligence"], ["int"]],
    },
    "speed": {
        "Attack Speed": [["attack_speed"]],
        "Cast Speed": [["cast_speed"]],
        "Movement Speed": [["movement_velocity", "movement_speed"]],
    },
    "style": {"Attacks": [["attack"], ["attacks"]], "Spells": [["spell"], ["spells"]]},
    "reach": {"Melee": [["melee"]], "Projectiles": [["projectile"]], "Area": [["area_of_effect"]]},
    "charge": {
        "Power Charges": [["power_charge"], ["power_charges"], ["power"]],
        "Frenzy Charges": [["frenzy_charge"], ["frenzy_charges"], ["frenzy"]],
        "Endurance Charges": [["endurance_charge"], ["endurance_charges"], ["endurance"]],
    },
    "delivery": {"Totems": [["totem"], ["totems"]], "Traps": [["trap"], ["traps"]], "Mines": [["mine"], ["mines"]], "Brands": [["brand"], ["brands"]]},
    "weapon": {
        "Swords": [["sword"], ["swords"]], "Axes": [["axe"], ["axes"]], "Maces": [["mace"], ["maces"]], "Bows": [["bow"], ["bows"]],
        "Claws": [["claw"], ["claws"]], "Daggers": [["dagger"], ["daggers"]], "Wands": [["wand"], ["wands"]], "Staves": [["staff"], ["staves"]],
    },
    "hold": {"Dual Wielding": [["dual_wielding"]], "a Shield": [["holding_a_shield", "holding_shield"]], "Two Handed": [["two_handed"]]},
    "crit": {"Critical Strike Chance": [["critical_strike_chance"]], "Critical Strike Multiplier": [["critical_strike_multiplier"]]},
    "block_suppress": {
        "Spell Suppression": [["spell_suppression_chance"]],
        "Spell Block": [["spell_block"]],
        "Attack Block": [["additional_block", "attack_block"]],
    },
    "utility_scale": {
        "Area of Effect": [["skill_area_of_effect"]],
        "Projectile Speed": [["projectile_speed"]],
        "Skill Duration": [["skill_effect_duration"]],
        "Cooldown Recovery": [["cooldown_speed"]],
    },
    "buff": {
        "Onslaught": [["onslaught"]], "Arcane Surge": [["arcane_surge"]], "Unholy Might": [["unholy_might"]], "Phasing": [["phasing"]],
        "Elusive": [["elusive"]], "Tailwind": [["tailwind"]], "Fortify": [["fortify"]], "Rampage": [["rampage"]],
    },
    "curse": {
        "Temporal Chains": [["temporal_chains"]], "Enfeeble": [["enfeeble"]], "Punishment": [["punishment"]],
        "Elemental Weakness": [["elemental_weakness"]], "Poacher's Mark": [["poachers_mark"]], "Warlord's Mark": [["warlords_mark"]],
        "Assassin's Mark": [["assassins_mark"]], "Sniper's Mark": [["snipers_mark"]],
    },
    "aura": {
        "Grace": [["grace"]], "Discipline": [["discipline"]], "Haste": [["haste"]], "Vitality": [["vitality"]], "Clarity": [["clarity"]],
        "Precision": [["precision"]], "Zealotry": [["zealotry"]],
    },
    "leech": {"Leech": [["leech"]], "Regeneration": [["regeneration"]]},
    "flask": {"Life Flasks": [["life_flask"]], "Mana Flasks": [["mana_flask"]], "Utility Flasks": [["utility_flask"]]},
    "skilltype": {
        "Auras": [["aura"], ["auras"]], "Curses": [["curse"], ["curses"]], "Warcries": [["warcry"], ["warcries"]],
        "Heralds": [["herald"], ["heralds"]], "Golems": [["golem"], ["golems"]], "Minions": [["minion"], ["minions"]],
        "Movement Skills": [["movement_skill"], ["movement_skills"]], "Vaal Skills": [["vaal_skill"], ["vaal_skills"]],
    },
    "minionkind": {
        "Zombies": [["zombie"], ["zombies"]], "Skeletons": [["skeleton"], ["skeletons"]], "Spectres": [["spectre"], ["spectres"]],
        "Raging Spirits": [["raging_spirit"], ["raging_spirits"]], "Spiders": [["spider"], ["spiders"]], "Animated Guardians": [["animated_guardian"]],
    },
    "recent": {
        "Killed": [["killed_recently"]], "Crit": [["crit_recently"]], "Blocked": [["blocked_recently"]], "Been Hit": [["been_hit_recently"]],
        "Used a Movement Skill": [["used_a_movement_skill_recently"]], "Used a Warcry": [["used_a_warcry_recently"]],
        "Stunned an Enemy": [["stunned_an_enemy_recently"]], "Hit": [["hit_recently"]],
    },
    "state": {"Full Life": [["full_life"]], "Low Life": [["low_life"]], "Full Energy Shield": [["full_energy_shield"]], "Low Mana": [["low_mana"]]},
    "motion": {"Moving": [["moving"]], "Stationary": [["stationary"]]},
    "loot": {"Rarity": [["rarity"]], "Quantity": [["quantity"]]},
    "influence": {"Shaper": [["shaper"]], "Elder": [["elder"]], "Crusader": [["crusader"]], "Hunter": [["hunter"]],
                  "Redeemer": [["redeemer"]], "Warlord": [["warlord"]]},
    "socket": {"Red": [["red"]], "Green": [["green"]], "Blue": [["blue"]], "White": [["white"]]},
    "aspect": {"Cat": [["cat"], ["cats"]], "Avian": [["avian"], ["avians"]], "Crab": [["crab"]], "Spider": [["spider"]]},
    "projectile": {"Fork": [["fork"], ["forks"]], "Pierce": [["pierce"], ["pierces"]], "Chain": [["chain"], ["chains"]], "Return": [["return"], ["returns"]]},
}
FAMILY_LABEL = {"recent": "{from} Recently replaced with {to} Recently"}  # default: "{from} replaced with {to}"

# ---- shapes: stats of one pattern that stand in for each other ----
SHAPES = [
    (r"^local_display_socketed_gems_supported_by_level_x_(.+)$", "Supported by {}"),
    (r"^local_display_socketed_(\w+?)_gems_supported_by_level_x_(.+)$", "Supported by {}"),
    (r"^local_display_grants_skill_(.+?)(?:_level)?$", "Grants {}"),
    (r"^local_display_grants_level_X_(.+)$", "Grants {}"),
    (r"^keystone_(.+)$", "Keystone {}"),
    (r"^local_socketed_(.+)_gem_level_\+$", "+Levels to {} Gems"),
    (r"^local_display_cast_level_x_(.+)_on_(.+)$", "Casts {}"),
    (r"^local_display_trigger_level_x_(.+)_on_(.+)$", "Triggers {}"),
    (r"^base_number_of_(.+)_allowed$", "Max {}"),
    (r"^additive_(.+)_modifiers_apply_to_(.+)$", "{} Modifiers Apply"),
    (r"^(.+)_reserves_no_mana$", "{} Reserves No Mana"),
    (r"^(.+)_no_reservation$", "{} Has No Reservation"),
]
SHAPE_PICKS = 6

# ---- Data-Driven Custom Twisted Mod Parts (Pair A & Pair B + twistedrules.json -> EffectRules.Add) ----
# Each entry: (id, text, default_min, default_max, rules_list)
# Rule tuple: (when, conds, do_list) where do item is (action, args, target, targetArgs, value, timers)
def _r_stand(action, args, target="self", target_args=None, value=None, timers=None):
    return ("active", [], [(action, args, target, target_args or {}, value or {}, timers if timers is not None else [{"timer": "source"}])])

def _r_stand_if(conds, do_list):
    return ("active", conds, [(a, ar, t, ta, v, tm if tm is not None else [{"timer": "source"}]) for a, ar, t, ta, v, tm in do_list])

def _r_event(when, conds, do_list):
    return (when, conds, do_list)

def _t(sec):
    return [{"timer": "duration", "seconds": {"fixed": sec}}]

FX_TWISTS = [
    # --- 1. Resistance Override Parts (Original Sin / Doryani / Elemental Mastery) ---
    ("nearby_zero_fire_res", "Nearby Enemies' Fire Resistance is 0", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "fire", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_zero_cold_res", "Nearby Enemies' Cold Resistance is 0", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "cold", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_zero_lightning_res", "Nearby Enemies' Lightning Resistance is 0", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "lightning", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_zero_chaos_res", "Nearby Enemies' Chaos Resistance is 0", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "chaos", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_zero_elemental_res", "Nearby Enemies' Elemental Resistances are 0", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "elemental", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_zero_phys_dr", "Nearby Enemies have 0% Physical Damage Reduction", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "physical", "mode": "zero"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_equal_fire_res", "Nearby Enemies have Fire Resistance equal to yours", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "fire", "mode": "equal_to_source"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_equal_cold_res", "Nearby Enemies have Cold Resistance equal to yours", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "cold", "mode": "equal_to_source"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_equal_lightning_res", "Nearby Enemies have Lightning Resistance equal to yours", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "lightning", "mode": "equal_to_source"}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_equal_chaos_res", "Nearby Enemies have Chaos Resistance equal to yours", 1, 1, [
        _r_stand("override_resistance", {"damage_type": "chaos", "mode": "equal_to_source"}, "enemies_near", {"radius": 60}),
    ]),

    # --- 2. Full Any-Direction Conversion Parts (Original Sin / Avatar / Volkuur) ---
    ("convert_ele_to_fire", "All Elemental Damage Converted to Fire Damage", 1, 1, [
        _r_stand("convert_all", {"from": "elemental", "to": "fire"}),
    ]),
    ("convert_ele_to_cold", "All Elemental Damage Converted to Cold Damage", 1, 1, [
        _r_stand("convert_all", {"from": "elemental", "to": "cold"}),
    ]),
    ("convert_ele_to_lightning", "All Elemental Damage Converted to Lightning Damage", 1, 1, [
        _r_stand("convert_all", {"from": "elemental", "to": "lightning"}),
    ]),
    ("convert_ele_to_physical", "All Elemental Damage Converted to Physical Damage", 1, 1, [
        _r_stand("convert_all", {"from": "elemental", "to": "physical"}),
    ]),
    ("convert_ele_to_chaos", "All Elemental Damage Converted to Chaos Damage", 1, 1, [
        _r_stand("convert_all", {"from": "elemental", "to": "chaos"}),
    ]),
    ("convert_phys_to_fire", "All Physical Damage Converted to Fire Damage", 1, 1, [
        _r_stand("convert_all", {"from": "physical", "to": "fire"}),
    ]),
    ("convert_phys_to_cold", "All Physical Damage Converted to Cold Damage", 1, 1, [
        _r_stand("convert_all", {"from": "physical", "to": "cold"}),
    ]),
    ("convert_phys_to_lightning", "All Physical Damage Converted to Lightning Damage", 1, 1, [
        _r_stand("convert_all", {"from": "physical", "to": "lightning"}),
    ]),
    ("convert_phys_to_chaos", "All Physical Damage Converted to Chaos Damage", 1, 1, [
        _r_stand("convert_all", {"from": "physical", "to": "chaos"}),
    ]),
    ("convert_chaos_to_fire", "All Chaos Damage Converted to Fire Damage", 1, 1, [
        _r_stand("convert_all", {"from": "chaos", "to": "fire"}),
    ]),
    ("convert_chaos_to_cold", "All Chaos Damage Converted to Cold Damage", 1, 1, [
        _r_stand("convert_all", {"from": "chaos", "to": "cold"}),
    ]),
    ("convert_chaos_to_lightning", "All Chaos Damage Converted to Lightning Damage", 1, 1, [
        _r_stand("convert_all", {"from": "chaos", "to": "lightning"}),
    ]),
    ("convert_chaos_to_physical", "All Chaos Damage Converted to Physical Damage", 1, 1, [
        _r_stand("convert_all", {"from": "chaos", "to": "physical"}),
    ]),

    # --- 3. Standing Nearby Enemy Debuff Auras ---
    ("nearby_ash", "Nearby Enemies take {0}% increased Fire Damage and have 20% reduced Movement Speed", 18, 25, [
        _r_stand("grant", {"bundle": {"name": "Twisted Ash Aura", "stats": {"fire_damage_taken_+%": {"from": "roll", "scale": 1}, "movement_velocity_+%": -20}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_frost", "Nearby Enemies take {0}% increased Cold Damage and have 20% reduced Movement Speed", 18, 25, [
        _r_stand("grant", {"bundle": {"name": "Twisted Frost Aura", "stats": {"cold_damage_taken_+%": {"from": "roll", "scale": 1}, "movement_velocity_+%": -20}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_shock_aura", "Nearby Enemies take {0}% increased Lightning Damage", 18, 28, [
        _r_stand("grant", {"bundle": {"name": "Twisted Storm Aura", "stats": {"lightning_damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_wither_aura", "Nearby Enemies take {0}% increased Chaos Damage", 18, 28, [
        _r_stand("grant", {"bundle": {"name": "Twisted Wither Aura", "stats": {"chaos_damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_crush_aura", "Nearby Enemies take {0}% increased Physical Damage", 18, 28, [
        _r_stand("grant", {"bundle": {"name": "Twisted Crush Aura", "stats": {"physical_damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_intimidate_aura", "Nearby Enemies take {0}% increased Attack Damage", 12, 18, [
        _r_stand("grant", {"bundle": {"name": "Twisted Intimidate Aura", "stats": {"attack_damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_unnerve_aura", "Nearby Enemies take {0}% increased Spell Damage", 12, 18, [
        _r_stand("grant", {"bundle": {"name": "Twisted Unnerve Aura", "stats": {"spell_damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_exposure_all", "Nearby Enemies have -{0}% to all Elemental Resistances", 15, 25, [
        _r_stand("grant", {"bundle": {"name": "Twisted Elemental Exposure Aura", "stats": {
            "base_fire_damage_resistance_%": {"from": "roll", "scale": -1},
            "base_cold_damage_resistance_%": {"from": "roll", "scale": -1},
            "base_lightning_damage_resistance_%": {"from": "roll", "scale": -1},
        }}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_all_taken", "Nearby Enemies take {0}% increased Damage from all Sources", 10, 18, [
        _r_stand("grant", {"bundle": {"name": "Twisted Vulnerability Aura", "stats": {"damage_taken_+%": {"from": "roll", "scale": 1}}}}, "enemies_near", {"radius": 60}),
    ]),
    ("nearby_weaken", "Nearby Enemies deal {0}% reduced Damage", 12, 20, [
        _r_stand("grant", {"bundle": {"name": "Twisted Enfeeble Aura", "stats": {"damage_+%": {"from": "roll", "scale": -1}}}}, "enemies_near", {"radius": 60}),
    ]),

    # --- 4. Standing Overclock / Build-Defining Power Bundles (Self) ---
    ("overclock_flask_effect", "Flasks applied to you have {0}% increased Effect", 25, 45, [
        _r_stand("quantity", {"stats": {"flask_effect_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_max_res", "+{0}% to all maximum Elemental Resistances", 2, 4, [
        _r_stand("quantity", {"stats": {"additional_maximum_all_elemental_resistances_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_double_damage", "{0}% chance to Deal Double Damage", 12, 22, [
        _r_stand("quantity", {"stats": {"chance_to_deal_double_damage_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_triple_damage", "{0}% chance to Deal Triple Damage", 8, 15, [
        _r_stand("quantity", {"stats": {"base_chance_to_deal_triple_damage_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_action_speed", "{0}% increased Action Speed", 6, 12, [
        _r_stand("quantity", {"stats": {"action_speed_-%": -1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_gem_levels", "+{0} to Level of all Skill Gems", 1, 2, [
        _r_stand("quantity", {"stats": {"all_skill_gem_level_+": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_gem_quality", "+{0}% to Quality of all Skill Gems", 15, 30, [
        _r_stand("quantity", {"stats": {"all_skill_gem_quality_+": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_max_charges", "+{0} to Maximum Power, Frenzy and Endurance Charges", 1, 1, [
        _r_stand("quantity", {"stats": {"max_power_charges": 1, "max_frenzy_charges": 1, "max_endurance_charges": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_power_frenzy", "+{0} to Maximum Power and Frenzy Charges", 1, 2, [
        _r_stand("quantity", {"stats": {"max_power_charges": 1, "max_frenzy_charges": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_endurance_frenzy", "+{0} to Maximum Endurance and Frenzy Charges", 1, 2, [
        _r_stand("quantity", {"stats": {"max_endurance_charges": 1, "max_frenzy_charges": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_mana_es", "Gain {0}% of Maximum Mana as Extra Maximum Energy Shield", 12, 22, [
        _r_stand("quantity", {"stats": {"maximum_mana_%_to_add_as_maximum_energy_shield": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_life_es", "Gain {0}% of Maximum Life as Extra Maximum Energy Shield", 10, 18, [
        _r_stand("quantity", {"stats": {"maximum_life_%_to_add_as_maximum_energy_shield": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_phys_as_extra_all", "Gain {0}% of Physical Damage as Extra Damage of each Element", 12, 22, [
        _r_stand("quantity", {"stats": {
            "physical_damage_%_to_add_as_fire": 1,
            "physical_damage_%_to_add_as_cold": 1,
            "physical_damage_%_to_add_as_lightning": 1,
        }}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_ele_as_extra_chaos", "Gain {0}% of Elemental Damage as Extra Chaos Damage", 15, 28, [
        _r_stand("quantity", {"stats": {"elemental_damage_%_to_add_as_chaos": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_nonchaos_as_chaos", "Gain {0}% of Non-Chaos Damage as Extra Chaos Damage", 12, 22, [
        _r_stand("quantity", {"stats": {"non_chaos_damage_to_add_as_chaos_damage_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_attributes_pct", "{0}% increased Attributes", 12, 22, [
        _r_stand("quantity", {"stats": {"all_attributes_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_minion_overdrive", "Minions deal {0}% increased Damage and have {0}% increased Attack and Cast Speed", 25, 45, [
        _r_stand("quantity", {"stats": {"minion_damage_+%": 1, "minion_attack_speed_+%": 1, "minion_cast_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_minion_defences", "Minions have +{0}% to all Elemental Resistances and {0}% increased Maximum Life", 25, 45, [
        _r_stand("quantity", {"stats": {"minion_elemental_resistance_%": 1, "minion_maximum_life_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_crit_overdrive", "+{0}% to Global Critical Strike Multiplier and {0}% increased Critical Strike Chance", 30, 55, [
        _r_stand("quantity", {"stats": {"base_critical_strike_multiplier_+": 1, "critical_strike_chance_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_dot_overdrive", "+{0}% to Damage over Time Multiplier", 20, 38, [
        _r_stand("quantity", {"stats": {"dot_multiplier_+": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_ailment_all", "All Damage can Ignite, Shock, Freeze and Poison", 1, 1, [
        _r_stand("quantity", {"stats": {"all_damage_can_ignite": 1, "all_damage_can_shock": 1, "all_damage_can_freeze": 1, "all_damage_can_poison": 1}}, "self"),
    ]),
    ("overclock_aura_effect", "{0}% increased effect of Non-Curse Auras from your Skills", 15, 28, [
        _r_stand("quantity", {"stats": {"non_curse_aura_effect_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_curse_effect", "{0}% increased Effect of your Curses and +1 to Maximum Curses", 15, 30, [
        _r_stand("quantity", {"stats": {"curse_effect_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
        _r_stand("quantity", {"stats": {"number_of_additional_curses_allowed": 1}}, "self"),
    ]),
    ("overclock_reservation", "{0}% increased Mana Reservation Efficiency of Skills", 15, 28, [
        _r_stand("quantity", {"stats": {"base_mana_reservation_efficiency_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_suppress_spell", "+{0}% chance to Suppress Spell Damage", 18, 32, [
        _r_stand("quantity", {"stats": {"base_spell_suppression_chance_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_block_both", "+{0}% Chance to Block Attack and Spell Damage", 8, 16, [
        _r_stand("quantity", {"stats": {"additional_block_%": 1, "base_spell_block_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_phys_taken_ele", "{0}% of Physical Damage from Hits taken as Fire, Cold and Lightning Damage", 6, 12, [
        _r_stand("quantity", {"stats": {
            "physical_damage_taken_%_as_fire": 1,
            "physical_damage_taken_%_as_cold": 1,
            "physical_damage_taken_%_as_lightning": 1,
        }}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_ele_pen", "Damage Penetrates {0}% of Enemy Elemental Resistances", 12, 24, [
        _r_stand("quantity", {"stats": {"base_reduce_enemy_fire_resistance_%": 1, "base_reduce_enemy_cold_resistance_%": 1, "base_reduce_enemy_lightning_resistance_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_chaos_pen", "Damage Penetrates {0}% of Enemy Chaos Resistance", 12, 24, [
        _r_stand("quantity", {"stats": {"base_reduce_enemy_chaos_resistance_%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_proj_extra", "Skills fire {0} additional Projectiles", 2, 3, [
        _r_stand("quantity", {"stats": {"number_of_additional_projectiles": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_aoe_strike", "{0}% increased Area of Effect", 25, 45, [
        _r_stand("quantity", {"stats": {"base_skill_area_of_effect_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_trap_mine_throw", "{0}% increased Trap and Mine Throwing Speed and +2 to Maximum Traps and Mines", 18, 32, [
        _r_stand("quantity", {"stats": {"trap_throwing_speed_+%": 1, "mine_laying_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
        _r_stand("quantity", {"stats": {"number_of_additional_traps_allowed": 2, "number_of_additional_remote_mines_allowed": 2}}, "self"),
    ]),
    ("overclock_totem_overdrive", "+1 to maximum number of Summoned Totems and {0}% increased Totem Placement Speed", 25, 45, [
        _r_stand("quantity", {"stats": {"summon_totem_cast_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
        _r_stand("quantity", {"stats": {"number_of_additional_totems_allowed": 1}}, "self"),
    ]),
    ("overclock_brand_overdrive", "+1 to Maximum Brands Attached and {0}% increased Brand Activation Frequency", 20, 35, [
        _r_stand("quantity", {"stats": {"sigil_repeat_frequency_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
        _r_stand("quantity", {"stats": {"base_total_number_of_sigils_allowed": 1}}, "self"),
    ]),
    ("overclock_warcry_overdrive", "{0}% increased Warcry Buff Effect and {0}% increased Warcry Cooldown Recovery Rate", 25, 45, [
        _r_stand("quantity", {"stats": {"warcry_buff_effect_+%": 1, "warcry_cooldown_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_es_recharge", "{0}% faster start of Energy Shield Recharge and {0}% increased Energy Shield Recharge Rate", 25, 45, [
        _r_stand("quantity", {"stats": {"energy_shield_delay_-%": 1, "energy_shield_recharge_rate_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_life_regen", "Regenerate {0}% of Life per second", 4, 8, [
        _r_stand("quantity", {"stats": {"life_regeneration_rate_per_minute_%": 60}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_cooldown_cdr", "{0}% increased Cooldown Recovery Rate", 18, 32, [
        _r_stand("quantity", {"stats": {"base_cooldown_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_rarity_quant", "{0}% increased Quantity and {0}% increased Rarity of Items found", 15, 30, [
        _r_stand("quantity", {"stats": {"base_item_found_quantity_+%": 1, "base_item_found_rarity_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_all_immune", "Cannot be Frozen, Ignited, Shocked or Stunned", 1, 1, [
        _r_stand("quantity", {"stats": {"base_cannot_be_frozen": 1, "base_cannot_be_ignited": 1, "base_cannot_be_shocked": 1, "base_cannot_be_stunned": 1}}, "self"),
    ]),
    ("overclock_global_defences", "{0}% increased Global Defences", 25, 45, [
        _r_stand("quantity", {"stats": {"global_defences_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_life_max", "{0}% increased maximum Life", 12, 22, [
        _r_stand("quantity", {"stats": {"maximum_life_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_es_max", "{0}% increased maximum Energy Shield", 18, 32, [
        _r_stand("quantity", {"stats": {"maximum_energy_shield_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_mana_max", "{0}% increased maximum Mana and {0}% increased Mana Regeneration Rate", 20, 40, [
        _r_stand("quantity", {"stats": {"maximum_mana_+%": 1, "mana_regeneration_rate_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_attack_cast_speed", "{0}% increased Attack and Cast Speed", 15, 28, [
        _r_stand("quantity", {"stats": {"attack_speed_+%": 1, "base_cast_speed_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_move_speed", "{0}% increased Movement Speed", 20, 35, [
        _r_stand("quantity", {"stats": {"base_movement_velocity_+%": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_cull_and_blind", "Hits have Culling Strike and 25% chance to Blind Enemies", 1, 1, [
        _r_stand("quantity", {"stats": {"culling_strike": 1, "global_chance_to_blind_on_hit_%": 25}}, "self"),
    ]),
    ("overclock_invert_res", "Hits have {0}% chance to treat Enemy Monster Elemental Resistance values as inverted", 25, 45, [
        _r_stand("quantity", {"stats": {"treat_enemy_resistances_as_negated_on_elemental_damage_hit_%_chance": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_overwhelm_phys", "Hits Overwhelm {0}% of Enemy Physical Damage Reduction", 25, 50, [
        _r_stand("quantity", {"stats": {"enemy_phys_reduction_%_penalty_vs_hit": 1}}, "self", {}, {"from": "roll", "scale": 100}),
    ]),
    ("overclock_ignore_all_res", "Critical Strikes Ignore Enemy Monster Elemental Resistances", 1, 1, [
        _r_stand("quantity", {"stats": {"critical_strikes_ignore_enemy_monster_elemental_resistances": 1}}, "self"),
    ]),
    ("overclock_armour_ele", "Armour also applies to Elemental Damage taken from Hits", 1, 1, [
        _r_stand("quantity", {"stats": {"armour_%_applies_to_fire_cold_lightning_damage": 100}}, "self"),
    ]),
    ("overclock_armour_chaos", "Armour also applies to Chaos Damage taken from Hits", 1, 1, [
        _r_stand("quantity", {"stats": {"base_armour_applies_to_chaos_damage": 1}}, "self"),
    ]),

    # --- 5. Trigger / Proc Rare Signature Powers ---
    ("proc_kill_soul_frenzy", "{0}% chance on Kill to gain Onslaught, Unholy Might and a Frenzy Charge", 35, 65, [
        _r_event("kill", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("buff", {"buff": "onslaught"}, "self", {}, {}, _t(8)),
            ("buff", {"buff": "old_unholy_might", "values": [30]}, "self", {}, {}, _t(8)),
            ("charge", {"type": "frenzy"}, "self", {}, {"fixed": 1}, []),
        ]),
    ]),
    ("proc_crit_all_charges", "{0}% chance on Critical Strike to gain Power, Frenzy and Endurance Charges", 20, 40, [
        _r_event("hit", [(0, "critical", False, {}), (0, "chance", False, {"percent": {"from": "roll"}})], [
            ("charge", {"type": "power"}, "self", {}, {"fixed": 1}, []),
            ("charge", {"type": "frenzy"}, "self", {}, {"fixed": 1}, []),
            ("charge", {"type": "endurance"}, "self", {}, {"fixed": 1}, []),
        ]),
    ]),
    ("proc_hit_triple_exposure", "{0}% chance on Hit to inflict Fire, Cold and Lightning Exposure", 25, 50, [
        _r_event("hit", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("debuff", {"debuff": "fire_exposure"}, "enemy", {}, {}, _t(4)),
            ("debuff", {"debuff": "cold_exposure"}, "enemy", {}, {}, _t(4)),
            ("debuff", {"debuff": "lightning_exposure"}, "enemy", {}, {}, _t(4)),
        ]),
    ]),
    ("proc_block_recover", "Recover {0}% of Life, Mana and Energy Shield when you Block", 4, 8, [
        _r_event("block", [], [
            ("recover", {"pool": "life", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
            ("recover", {"pool": "mana", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
            ("recover", {"pool": "energy shield", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
        ]),
    ]),
    ("proc_flask_overdrive", "Gain Onslaught, Phasing and Arcane Surge for 6 seconds when you use a Flask", 1, 1, [
        _r_event("flask_use", [], [
            ("buff", {"buff": "onslaught"}, "self", {}, {}, _t(6)),
            ("buff", {"buff": "phasing"}, "self", {}, {}, _t(6)),
            ("buff", {"buff": "arcane_surge"}, "self", {}, {}, _t(6)),
        ]),
    ]),
    ("proc_kill_recover_all", "Recover {0}% of Life and Energy Shield on Kill", 4, 8, [
        _r_event("kill", [], [
            ("recover", {"pool": "life", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
            ("recover", {"pool": "energy shield", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
        ]),
    ]),
    ("proc_hit_intimidate_unnerve", "{0}% chance on Hit to Intimidate and Unnerve Enemies for 4 seconds", 25, 50, [
        _r_event("hit", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("debuff", {"debuff": "intimidated"}, "enemy", {}, {}, _t(4)),
            ("debuff", {"debuff": "unnerved"}, "enemy", {}, {}, _t(4)),
        ]),
    ]),
    ("proc_warcry_charges", "Gain 2 Endurance and 2 Power Charges when you use a Warcry", 1, 1, [
        _r_event("skill_use", [(0, "skill_type", False, {"is": "warcry"})], [
            ("charge", {"type": "endurance"}, "self", {}, {"fixed": 2}, []),
            ("charge", {"type": "power"}, "self", {}, {"fixed": 2}, []),
        ]),
    ]),
    ("proc_move_onslaught_phasing", "Gain Onslaught and Phasing for 4 seconds when you use a Movement Skill", 1, 1, [
        _r_event("skill_use", [(0, "skill_type", False, {"is": "movement"})], [
            ("buff", {"buff": "onslaught"}, "self", {}, {}, _t(4)),
            ("buff", {"buff": "phasing"}, "self", {}, {}, _t(4)),
        ]),
    ]),
    ("proc_when_hit_endurance", "{0}% chance when Hit to gain an Endurance Charge and Recover 5% of Life", 35, 60, [
        _r_event("when_hit", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("charge", {"type": "endurance"}, "self", {}, {"fixed": 1}, []),
            ("recover", {"pool": "life", "of": "maximum"}, "self", {}, {"fixed": 5}, []),
        ]),
    ]),
    ("proc_kill_rare_predator", "Gain Onslaught, Unholy Might and Arcane Surge for 10 seconds on Killing a Rare or Unique Enemy", 1, 1, [
        _r_event("kill", [(0, "enemy_rarity", False, {"is": "rare_or_unique"})], [
            ("buff", {"buff": "onslaught"}, "self", {}, {}, _t(10)),
            ("buff", {"buff": "old_unholy_might", "values": [30]}, "self", {}, {}, _t(10)),
            ("buff", {"buff": "arcane_surge"}, "self", {}, {}, _t(10)),
        ]),
    ]),
    ("proc_hit_alt_ailments", "{0}% chance on Hit to Scorch, Brittle and Sap Enemies for 4 seconds", 20, 40, [
        _r_event("hit", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("ailment", {"ailment": "scorch"}, "enemy", {}, {}, _t(4)),
            ("ailment", {"ailment": "brittle"}, "enemy", {}, {}, _t(4)),
            ("ailment", {"ailment": "sap"}, "enemy", {}, {}, _t(4)),
        ]),
    ]),
    ("proc_hit_hex_random", "{0}% chance on Hit to Curse Enemies with a random Hex", 25, 50, [
        _r_event("hit", [(0, "chance", False, {"percent": {"from": "roll"}})], [
            ("curse", {"curse": "random"}, "enemy", {}, {"fixed": 15}, []),
        ]),
    ]),
    ("proc_crit_recover_mana_es", "Recover {0}% of Mana and Energy Shield on Critical Strike", 3, 6, [
        _r_event("hit", [(0, "critical", False, {})], [
            ("recover", {"pool": "mana", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
            ("recover", {"pool": "energy shield", "of": "maximum"}, "self", {}, {"from": "roll"}, []),
        ]),
    ]),

    # --- 7. Structure-Preserving Conditional Twists ("while ...") ---
    ("cond_while_ignited_dmg", "{0}% increased Damage while Ignited", 30, 55, [
        _r_stand("grant", {"stat": "damage_+%_while_ignited"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_ignited_unstoppable", "{0}% increased Damage while Ignited and Action Speed cannot be reduced below base while Ignited", 20, 40, [
        _r_stand("grant", {"stat": "damage_+%_while_ignited"}, "self", {}, {"from": "roll"}),
        _r_stand("grant", {"stat": "action_speed_cannot_be_reduced_below_base_while_ignited"}, "self", {}, {"fixed": 1}),
    ]),
    ("cond_while_ignited_immune", "{0}% increased Movement Speed while Ignited and Immune to Freeze and Chill while Ignited", 15, 28, [
        _r_stand("grant", {"stat": "movement_velocity_+%_while_ignited"}, "self", {}, {"from": "roll"}),
        _r_stand("grant", {"stat": "immune_to_freeze_and_chill_while_ignited"}, "self", {}, {"fixed": 1}),
    ]),
    ("cond_while_chilled_action", "{0}% increased Action Speed while Chilled", 8, 16, [
        _r_stand("grant", {"stat": "action_speed_+%_while_chilled"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_chilled_hit", "{0}% increased Damage with Hits while Chilled", 35, 65, [
        _r_stand("grant", {"stat": "hit_damage_+%_while_chilled"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_chilled_speed", "{0}% increased Attack and Cast Speed while Chilled", 16, 30, [
        _r_stand("grant", {"stat": "attack_speed_+%_while_chilled"}, "self", {}, {"from": "roll"}),
        _r_stand("grant", {"stat": "cast_speed_+%_while_chilled"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_shocked_spell", "{0}% increased Spell Damage while Shocked", 40, 75, [
        _r_stand("grant", {"stat": "spell_damage_+%_while_shocked"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_shocked_es", "Regenerate {0}% of Energy Shield per second while Shocked", 3, 6, [
        _r_stand("grant", {"stat": "energy_shield_regeneration_%_per_minute_while_shocked"}, "self", {}, {"from": "roll", "scale": 60}),
    ]),
    ("cond_while_shocked_mana", "{0}% increased Mana Regeneration Rate while Shocked", 50, 90, [
        _r_stand("grant", {"stat": "mana_regeneration_rate_+%_while_shocked"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_bleeding_speed", "{0}% increased Movement Speed while Bleeding", 20, 40, [
        _r_stand("grant", {"stat": "movement_speed_+%_while_bleeding"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_bleeding_pdr", "+{0}% additional Physical Damage Reduction while Bleeding", 8, 16, [
        _r_stand("grant", {"stat": "additional_physical_damage_reduction_%_while_bleeding"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_poisoned_maxres", "+{0}% to all Maximum Resistances while Poisoned", 2, 4, [
        _r_stand("grant", {"stat": "additional_maximum_all_resistances_%_while_poisoned"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_poisoned_move", "{0}% increased Movement Speed while Poisoned", 18, 36, [
        _r_stand("grant", {"stat": "movement_speed_+%_while_poisoned"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_leeching_speed", "{0}% increased Attack and Cast Speed while Leeching", 16, 30, [
        _r_stand("grant", {"stat": "attack_and_cast_speed_+%_while_leeching"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_leeching_dmg", "{0}% increased Damage while Leeching", 35, 65, [
        _r_stand("grant", {"stat": "damage_+%_while_leeching"}, "self", {}, {"from": "roll"}),
    ]),
    ("cond_while_low_life_dmg", "{0}% increased Damage while on Low Life", 45, 85, [
        _r_stand_if([(0, "low_life", False, {})], [
            ("grant", {"stat": "damage_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_low_life_speed", "{0}% increased Attack and Cast Speed while on Low Life", 18, 32, [
        _r_stand_if([(0, "low_life", False, {})], [
            ("grant", {"stat": "attack_and_cast_speed_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_full_life_dmg", "{0}% increased Damage while on Full Life", 40, 75, [
        _r_stand_if([(0, "full_life", False, {})], [
            ("grant", {"stat": "damage_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_full_life_crit", "+{0}% to Critical Strike Multiplier while on Full Life", 35, 65, [
        _r_stand_if([(0, "full_life", False, {})], [
            ("grant", {"stat": "base_critical_strike_multiplier_+"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_during_flask_speed", "{0}% increased Attack and Cast Speed during any Flask Effect", 16, 28, [
        _r_stand_if([(0, "during_flask", False, {"which": "any"})], [
            ("grant", {"stat": "attack_and_cast_speed_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_during_flask_dmg", "{0}% increased Damage during any Flask Effect", 35, 65, [
        _r_stand_if([(0, "during_flask", False, {"which": "any"})], [
            ("grant", {"stat": "damage_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_during_flask_suppress", "+{0}% chance to Suppress Spell Damage during any Flask Effect", 15, 28, [
        _r_stand_if([(0, "during_flask", False, {"which": "any"})], [
            ("grant", {"stat": "base_spell_suppression_chance_%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_onslaught_crit", "+{0}% to Critical Strike Multiplier while you have Onslaught", 35, 65, [
        _r_stand_if([(0, "has_buff", False, {"buff": "onslaught"})], [
            ("grant", {"stat": "base_critical_strike_multiplier_+"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_phasing_move", "{0}% increased Movement Speed while Phasing", 16, 30, [
        _r_stand_if([(0, "has_buff", False, {"buff": "phasing"})], [
            ("grant", {"stat": "base_movement_velocity_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_fortified_res", "+{0}% to all Maximum Elemental Resistances while Fortified", 2, 4, [
        _r_stand_if([(0, "has_buff", False, {"buff": "fortify"})], [
            ("grant", {"stat": "additional_maximum_all_resistances_%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_while_arcane_spell", "{0}% increased Spell Damage while you have Arcane Surge", 40, 75, [
        _r_stand_if([(0, "has_buff", False, {"buff": "arcane_surge"})], [
            ("grant", {"stat": "spell_damage_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),

    # --- 8. Structure-Preserving Recently Twists ("if you've ... Recently") ---
    ("cond_recent_attack_speed", "{0}% increased Attack Speed if you've Attacked Recently", 18, 34, [
        _r_stand_if([(0, "recently", False, {"event": "attacked"})], [
            ("grant", {"stat": "attack_speed_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_recent_cast_speed", "{0}% increased Cast Speed if you've Cast a Spell Recently", 18, 34, [
        _r_stand_if([(0, "recently", False, {"event": "cast_spell"})], [
            ("grant", {"stat": "cast_speed_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_recent_cast_crit", "+{0}% to Critical Strike Multiplier if you've Cast a Spell Recently", 35, 65, [
        _r_stand_if([(0, "recently", False, {"event": "cast_spell"})], [
            ("grant", {"stat": "base_critical_strike_multiplier_+"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_recent_exposure_pen", "Damage Penetrates {0}% Elemental Resistances if you've Inflicted Exposure Recently", 12, 22, [
        _r_stand_if([(0, "recently", False, {"event": "inflicted_exposure"})], [
            ("grant", {"stat": "reduce_enemy_elemental_resistance_%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_recent_stun_dd", "{0}% chance to Deal Double Damage if you've Stunned an Enemy Recently", 15, 28, [
        _r_stand_if([(0, "recently", False, {"event": "stunned_an_enemy"})], [
            ("grant", {"stat": "chance_to_deal_double_damage_%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("cond_recent_impale_phys", "{0}% increased Physical Damage if you've Impaled an Enemy Recently", 45, 85, [
        _r_stand_if([(0, "recently", False, {"event": "impaled"})], [
            ("grant", {"stat": "physical_damage_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),

    # --- 9. Structure-Preserving Scalar Twists ("per Charge / per 10 Attribute / per Equipped / per Stat") ---
    ("scalar_per_power_spell", "{0}% increased Spell Damage per Power Charge", 8, 16, [
        _r_stand("grant", {"stat": "spell_damage_+%_per_power_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_power_cast", "{0}% increased Cast Speed per Power Charge", 4, 8, [
        _r_stand("grant", {"stat": "cast_speed_+%_per_power_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_power_aoe", "{0}% increased Area of Effect per Power Charge", 6, 12, [
        _r_stand("grant", {"stat": "skill_area_of_effect_+%_per_power_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_frenzy_move", "{0}% increased Movement Speed per Frenzy Charge", 4, 8, [
        _r_stand("grant", {"stat": "movement_velocity_+%_per_frenzy_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_frenzy_suppress", "+{0}% chance to Suppress Spell Damage per Frenzy Charge", 4, 8, [
        _r_stand("grant", {"stat": "spell_suppression_chance_%_per_frenzy_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_frenzy_phys", "{0}% increased Physical Damage per Frenzy Charge", 10, 18, [
        _r_stand("grant", {"stat": "physical_damage_+%_per_frenzy_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_endurance_res", "+{0}% to all Elemental Resistances per Endurance Charge", 6, 12, [
        _r_stand("grant", {"stat": "resist_all_elements_%_per_endurance_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_endurance_dmg", "{0}% increased Damage per Endurance Charge", 8, 16, [
        _r_stand("grant", {"stat": "damage_+%_per_endurance_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_endurance_pdr", "{0}% additional Physical Damage Reduction per Endurance Charge", 2, 4, [
        _r_stand("grant", {"stat": "physical_damage_reduction_%_per_endurance_charge"}, "self", {}, {"from": "roll"}),
    ]),
    ("scalar_per_10_str_life", "+{0} to Maximum Life per 10 Strength", 2, 4, [
        _r_stand("grant", {"stat": "base_maximum_life"}, "self", {}, {"from": "roll", "per": {"of": "stat:strength", "every": 10}}),
    ]),
    ("scalar_per_10_str_melee", "{0}% increased Melee Damage per 10 Strength", 2, 4, [
        _r_stand("grant", {"stat": "melee_damage_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:strength", "every": 10}}),
    ]),
    ("scalar_per_10_dex_evasion", "{0}% increased Evasion Rating per 10 Dexterity", 2, 4, [
        _r_stand("grant", {"stat": "evasion_rating_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:dexterity", "every": 10}}),
    ]),
    ("scalar_per_10_dex_acc", "+{0} to Accuracy Rating per 10 Dexterity", 15, 30, [
        _r_stand("grant", {"stat": "accuracy_rating"}, "self", {}, {"from": "roll", "per": {"of": "stat:dexterity", "every": 10}}),
    ]),
    ("scalar_per_10_int_es", "{0}% increased Maximum Energy Shield per 10 Intelligence", 2, 4, [
        _r_stand("grant", {"stat": "maximum_energy_shield_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:intelligence", "every": 10}}),
    ]),
    ("scalar_per_10_int_spell", "{0}% increased Spell Damage per 10 Intelligence", 2, 4, [
        _r_stand("grant", {"stat": "spell_damage_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:intelligence", "every": 10}}),
    ]),
    ("scalar_per_equipped_unique", "{0}% increased Global Defences per Equipped Unique Item", 5, 10, [
        _r_stand("grant", {"stat": "global_defences_+%"}, "self", {}, {"from": "roll", "per": "equipped:unique"}),
    ]),
    ("scalar_per_equipped_corrupted", "{0}% increased Damage per Equipped Corrupted Item", 8, 15, [
        _r_stand("grant", {"stat": "damage_+%"}, "self", {}, {"from": "roll", "per": "equipped:corrupted"}),
    ]),
    ("scalar_per_200_acc_crit", "{0}% increased Critical Strike Chance per 200 Accuracy Rating", 3, 6, [
        _r_stand("grant", {"stat": "critical_strike_chance_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:accuracy_rating", "every": 200}}),
    ]),
    ("scalar_per_1000_armour_phys", "{0}% increased Physical Damage per 1000 Armour", 2, 4, [
        _r_stand("grant", {"stat": "physical_damage_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:physical_damage_reduction_rating", "every": 1000}}),
    ]),
    ("scalar_per_1000_evasion_speed", "{0}% increased Attack Speed per 1000 Evasion Rating", 1, 2, [
        _r_stand("grant", {"stat": "attack_speed_+%"}, "self", {}, {"from": "roll", "per": {"of": "stat:evasion_rating", "every": 1000}}),
    ]),

    # --- 10. Structure-Preserving Threshold Radius Jewel Twists ("With at least 40 <Attr> in Radius, ...") ---
    ("radius_40_str_melee", "With at least 40 Strength in Radius, {0}% increased Melee Damage and Area of Effect", 18, 32, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "strength", "min": {"fixed": 40}})], [
            ("grant", {"stat": "melee_damage_+%"}, "self", {}, {"from": "roll"}, None),
            ("grant", {"stat": "base_skill_area_of_effect_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("radius_40_str_life", "With at least 40 Strength in Radius, {0}% increased Maximum Life and Armour", 8, 14, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "strength", "min": {"fixed": 40}})], [
            ("grant", {"stat": "maximum_life_+%"}, "self", {}, {"from": "roll"}, None),
            ("grant", {"stat": "physical_damage_reduction_rating_+%"}, "self", {}, {"from": "roll", "scale": 2}, None),
        ]),
    ]),
    ("radius_40_dex_proj", "With at least 40 Dexterity in Radius, Skills fire +{0} additional Projectiles", 1, 2, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "dexterity", "min": {"fixed": 40}})], [
            ("grant", {"stat": "number_of_additional_projectiles"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("radius_40_dex_speed", "With at least 40 Dexterity in Radius, {0}% increased Attack and Movement Speed", 12, 22, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "dexterity", "min": {"fixed": 40}})], [
            ("grant", {"stat": "attack_speed_+%"}, "self", {}, {"from": "roll"}, None),
            ("grant", {"stat": "base_movement_velocity_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
    ("radius_40_int_spell", "With at least 40 Intelligence in Radius, {0}% increased Spell Damage and Cast Speed", 20, 36, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "intelligence", "min": {"fixed": 40}})], [
            ("grant", {"stat": "spell_damage_+%"}, "self", {}, {"from": "roll"}, None),
            ("grant", {"stat": "cast_speed_+%"}, "self", {}, {"from": "roll", "scale": 0.5}, None),
        ]),
    ]),
    ("radius_40_int_es", "With at least 40 Intelligence in Radius, {0}% increased Maximum Energy Shield and Mana", 12, 22, [
        _r_stand_if([(0, "stat_at_least", False, {"stat": "intelligence", "min": {"fixed": 40}})], [
            ("grant", {"stat": "maximum_energy_shield_+%"}, "self", {}, {"from": "roll"}, None),
            ("grant", {"stat": "maximum_mana_+%"}, "self", {}, {"from": "roll"}, None),
        ]),
    ]),
]

# Hand-written direct twists for previously-untouchable signature stat combos!
# Each entry: (mod_id_or_fx_key, label_in_X_replaced_with_Y, values_or_None, family_or_None, from_or_None, to_or_None)
# If mod_id starts with "fx:", it resolves to our Pair A/B data-driven FX_TWISTS row!
SPECIAL_FX_MAP = {
    # Original Sin line 1: All Elemental Damage Converted to Chaos -> Fire/Cold/Lightning/Physical!
    "convert_all_elemental_damage_to_chaos": [
        ("fx:convert_ele_to_fire", "Chaos replaced with Fire", None, "element", "Chaos", "Fire"),
        ("fx:convert_ele_to_cold", "Chaos replaced with Cold", None, "element", "Chaos", "Cold"),
        ("fx:convert_ele_to_lightning", "Chaos replaced with Lightning", None, "element", "Chaos", "Lightning"),
        ("fx:convert_ele_to_physical", "Chaos replaced with Physical", None, "element", "Chaos", "Physical"),
    ],
    # Original Sin line 2: Nearby Enemies' Chaos Resistance is 0 -> Fire/Cold/Lightning/Physical/Elemental!
    "local_display_nearby_enemy_no_chaos_damage_resistance,zero_chaos_resistance": [
        ("fx:nearby_zero_fire_res", "Chaos replaced with Fire", None, "element", "Chaos", "Fire"),
        ("fx:nearby_zero_cold_res", "Chaos replaced with Cold", None, "element", "Chaos", "Cold"),
        ("fx:nearby_zero_lightning_res", "Chaos replaced with Lightning", None, "element", "Chaos", "Lightning"),
        ("fx:nearby_zero_phys_dr", "Chaos replaced with Physical", None, "element", "Chaos", "Physical"),
        ("fx:nearby_zero_elemental_res", "Chaos Resistance is 0 replaced with Elemental Resistances are 0", None, None, None, None),
    ],
    "local_display_nearby_enemy_no_chaos_damage_resistance": [
        ("fx:nearby_zero_fire_res", "Chaos replaced with Fire", None, "element", "Chaos", "Fire"),
        ("fx:nearby_zero_cold_res", "Chaos replaced with Cold", None, "element", "Chaos", "Cold"),
        ("fx:nearby_zero_lightning_res", "Chaos replaced with Lightning", None, "element", "Chaos", "Lightning"),
        ("fx:nearby_zero_phys_dr", "Chaos replaced with Physical", None, "element", "Chaos", "Physical"),
    ],
    # Doryani's Prototype: Nearby Enemies have Lightning Resistance equal to yours -> Fire/Cold/Chaos!
    "nearby_enemies_lightning_resist_equal_to_yours": [
        ("fx:nearby_equal_fire_res", "Lightning replaced with Fire", None, "element", "Lightning", "Fire"),
        ("fx:nearby_equal_cold_res", "Lightning replaced with Cold", None, "element", "Lightning", "Cold"),
        ("fx:nearby_equal_chaos_res", "Lightning replaced with Chaos", None, "element", "Lightning", "Chaos"),
    ],
    # Avatar of Fire / Convert all Physical to Fire -> Cold/Lightning/Chaos!
    "convert_all_physical_damage_to_fire": [
        ("fx:convert_phys_to_cold", "Fire replaced with Cold", None, "element", "Fire", "Cold"),
        ("fx:convert_phys_to_lightning", "Fire replaced with Lightning", None, "element", "Fire", "Lightning"),
        ("fx:convert_phys_to_chaos", "Fire replaced with Chaos", None, "element", "Fire", "Chaos"),
        ("fx:convert_ele_to_chaos", "Physical to Fire replaced with Elemental to Chaos", None, None, None, None),
    ],
    # Common previously-untwisted stats that appear on 100+ uniques!
    "additional_all_attributes": [
        ("fx:overclock_all_attributes_pct", "Flat All Attributes replaced with % Increased Attributes", None, None, None, None),
        ("fx:overclock_global_defences", "All Attributes replaced with Global Defences", None, None, None, None),
    ],
    "base_resist_all_elements_%": [
        ("fx:overclock_all_max_res", "All Elemental Resistances replaced with Maximum Elemental Resistances", None, None, None, None),
        ("fx:overclock_suppress_spell", "All Elemental Resistances replaced with Spell Suppression", None, None, None, None),
    ],
    "local_physical_damage_+%": [
        ("fx:overclock_phys_as_extra_all", "Physical Damage replaced with Phys as Extra of Each Element", None, None, None, None),
        ("fx:overclock_double_damage", "Physical Damage replaced with Chance to Deal Double Damage", None, None, None, None),
    ],
    "local_critical_strike_chance_+%": [
        ("fx:overclock_crit_overdrive", "Local Crit Chance replaced with Global Crit Chance & Multiplier", None, None, None, None),
        ("fx:overclock_double_damage", "Local Crit Chance replaced with Chance to Deal Double Damage", None, None, None, None),
    ],
    "local_has_no_sockets": [
        ("fx:overclock_life_max", "Has No Sockets replaced with % Increased Maximum Life", None, None, None, None),
        ("fx:overclock_phys_taken_ele", "Has No Sockets replaced with Physical Taken as Elemental", None, None, None, None),
    ],
    "chaos_damage_does_not_bypass_energy_shield": [
        ("fx:overclock_mana_es", "Chaos ES Protection replaced with Mana as Extra Energy Shield", None, None, None, None),
        ("fx:overclock_es_recharge", "Chaos ES Protection replaced with Energy Shield Recharge Overdrive", None, None, None, None),
    ],
    "all_skill_gem_level_+": [
        ("fx:overclock_all_gem_quality", "+All Skill Gem Levels replaced with +All Skill Gem Quality", None, None, None, None),
        ("fx:overclock_reservation", "+All Skill Gem Levels replaced with Mana Reservation Efficiency", None, None, None, None),
    ],
    "light_radius_+%": [
        ("fx:overclock_aoe_strike", "Light Radius replaced with Area of Effect", None, None, None, None),
        ("fx:overclock_rarity_quant", "Light Radius replaced with Item Quantity & Rarity", None, None, None, None),
    ],
    "base_stun_recovery_+%": [
        ("fx:overclock_all_immune", "Stun Recovery replaced with Ailment & Stun Immunity", None, None, None, None),
        ("fx:overclock_action_speed", "Stun Recovery replaced with Action Speed", None, None, None, None),
    ],
    "local_additional_block_chance_%": [
        ("fx:overclock_block_both", "Attack Block replaced with Attack & Spell Block", None, None, None, None),
        ("fx:proc_block_recover", "Attack Block replaced with Recover Life, Mana & ES on Block", None, None, None, None),
    ],
}

# Hand-written pure-stat twists using existing Stats.dat rows (X replaced with Y format)
SPECIALS = {
    "elemental_damage_taken_%_as_chaos": [
        ("Chaos replaced with Fire", [("physical_damage_taken_%_as_fire", None, None)], "element", "Chaos", "Fire"),
        ("Chaos replaced with Cold", [("physical_damage_taken_%_as_cold", None, None)], "element", "Chaos", "Cold"),
        ("Chaos replaced with Lightning", [("physical_damage_taken_%_as_lightning", None, None)], "element", "Chaos", "Lightning"),
    ],
    "base_cannot_be_stunned": [
        ("Cannot be Stunned replaced with Cannot be Frozen", [("base_cannot_be_frozen", 1, 1)], None, None, None),
        ("Cannot be Stunned replaced with Cannot be Ignited", [("base_cannot_be_ignited", 1, 1)], None, None, None),
        ("Cannot be Stunned replaced with Cannot be Shocked", [("base_cannot_be_shocked", 1, 1)], None, None, None),
    ],
    "base_cannot_be_frozen": [
        ("Cannot be Frozen replaced with Cannot be Stunned", [("base_cannot_be_stunned", 1, 1)], None, None, None),
        ("Cannot be Frozen replaced with Cannot be Ignited", [("base_cannot_be_ignited", 1, 1)], None, None, None),
    ],
    "base_unaffected_by_poison": [
        ("Unaffected by Poison replaced with Immune to Ignite", [("base_immune_to_ignite", 1, 1)], "element", "Chaos", "Fire"),
        ("Unaffected by Poison replaced with Immune to Shock", [("base_immune_to_shock", 1, 1)], "element", "Chaos", "Lightning"),
    ],
    "base_cannot_leech": [("Cannot Leech replaced with Cannot Evade", [("base_cannot_evade", 1, 1)], None, None, None)],
    "base_cannot_evade": [("Cannot Evade replaced with Cannot Leech", [("base_cannot_leech", 1, 1)], None, None, None)],
    "base_armour_applies_to_lightning_damage": [
        ("Lightning replaced with Fire", [("armour_%_applies_to_fire_damage", 100, 100)], "element", "Lightning", "Fire"),
        ("Lightning replaced with Cold", [("armour_%_applies_to_cold_damage", 100, 100)], "element", "Lightning", "Cold"),
        ("Lightning replaced with Chaos", [("base_armour_applies_to_chaos_damage", 1, 1)], "element", "Lightning", "Chaos"),
    ],
    "base_armour_applies_to_chaos_damage": [
        ("Chaos replaced with Fire", [("armour_%_applies_to_fire_damage", 100, 100)], "element", "Chaos", "Fire"),
        ("Chaos replaced with Cold", [("armour_%_applies_to_cold_damage", 100, 100)], "element", "Chaos", "Cold"),
        ("Chaos replaced with Lightning", [("base_armour_applies_to_lightning_damage", 1, 1)], "element", "Chaos", "Lightning"),
    ],
}

SHARED_COLUMNS = ["Families", "SpawnWeight_TagsKeys", "SpawnWeight_Values", "TagsKeys", "GrantedEffectsPerLevelKeys", "AuraFlags",
                  "MonsterMetadata", "MonsterKillAchievements", "ArchnemesisType", "FullAreaClear_AchievementItemsKey", "AchievementItemsKey",
                  "GenerationWeight_TagsKeys", "GenerationWeight_Values", "ModifyMapsAchievements", "CraftingItemClassRestrictions",
                  "MonsterOnDeath", "HeistAchievements", "ImplicitTagsKeys", "BuffTemplate2", "GrantedEffectRuthless"]
TEXT_COLUMNS = {"MonsterMetadata", "MonsterOnDeath"}
MINION_PREFIX = "minion_"


def stat_text_index(con):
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
            elif f.endswith((".json", ".jsonc", ".tsv", ".csv", ".sql")) and os.path.getsize(path) < 30_000_000:
                used.update(re.findall(r"[a-z0-9_%+]{6,}", open(path, encoding="utf-8", errors="ignore").read()))
    return used & set(pascal.values())


def spellings(member):
    return [s for slot in member for s in slot]


def swap(stat, source, target, ok):
    choices = []
    found = False
    for slot_from, slot_to in zip(source, target):
        for sp in slot_from:
            if re.search(r"(?:^|_)" + re.escape(sp) + r"(?=_|$)", stat):
                choices.append((sp, slot_to))
                found = True
                break
    if not found:
        return stat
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
    rows = con.execute(f"select Id, Domain, GenerationType, {', '.join(keys)}, GrantedEffectsPerLevelKeys from Mods where Id not like 'LocalExile%'").fetchall()
    mod_cols = [r[1] for r in con.execute("pragma table_info(Mods)")]
    own = [c for c in SHARED_COLUMNS if c in mod_cols]
    full = {r[0]: dict(zip(own, r[1:])) for r in con.execute(f"select Id, {', '.join(own)} from Mods where Id not like 'LocalExile%'")}
    by_stats, carrier, sources, grants = {}, {}, {}, set()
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
            row["set"]["GrantedEffectsPerLevelKeys"] = []
        for i in range(8):
            row["set"][f"StatsKey{i + 1}"] = {"row": {"table": "Stats", "Id": t[i]}} if i < len(t) else None
        new_rows.append(row)
        return mid

    def add(t_key, entry):
        if entry[0] is None:
            return
        lst = out_map.setdefault(t_key, [])
        if all(e[0] != entry[0] for e in lst):
            lst.append(entry)

    def twisted(t, fn):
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

    # ---- Build Data-Driven Custom Twisted Mods (Pair A & Pair B) + twistedrules.json ----
    fx_mod_ids = {}  # fx_id -> (mod_id_A, mod_id_B, min, max, text)
    fx_texts_a, fx_texts_b = [], []
    fx_rules_json = []
    for idx, (fx_id, text, lo, hi, rules_list) in enumerate(FX_TWISTS, start=1):
        mod_a = f"LocalExileTwistFxA_{fx_id}"
        mod_b = f"LocalExileTwistFxB_{fx_id}"
        fx_mod_ids[fx_id] = (mod_a, mod_b, lo, hi, text)
        desc_text = text.replace("{0}", "{1}")
        fx_texts_a.append((idx, desc_text))
        fx_texts_b.append((idx, desc_text))
        for tag, (idx_stat, val_stat), mid in (("a", TWIST_PAIR_A, mod_a), ("b", TWIST_PAIR_B, mod_b)):
            new_rows.append({
                "table": "Mods",
                "copyOf": {"Id": "AllDefensesImplicitJetRing"},
                "set": {
                    "Id": mid, "Name": "", "Level": 1, "Domain": 1, "GenerationType": 3,
                    "ModTypeKey": {"row": {"table": "ModType", "Name": "LocalExileTwisted"}},
                    "StatsKey1": {"row": {"table": "Stats", "Id": idx_stat}}, "Stat1Min": idx, "Stat1Max": idx,
                    "StatsKey2": {"row": {"table": "Stats", "Id": val_stat}}, "Stat2Min": lo, "Stat2Max": hi,
                    "StatsKey3": None, "StatsKey4": None, "StatsKey5": None, "StatsKey6": None, "StatsKey7": None, "StatsKey8": None,
                    "Families": [], "TagsKeys": [], "ImplicitTagsKeys": [], "GrantedEffectsPerLevelKeys": [],
                    "SpawnWeight_TagsKeys": [], "SpawnWeight_Values": [], "GenerationWeight_TagsKeys": [], "GenerationWeight_Values": [],
                    "CraftingItemClassRestrictions": [], "HasHardmodeStatValues": False,
                },
            })
            built_rules = []
            for r_when, r_conds, r_dos in rules_list:
                conds = list(r_conds) + [(0, "stat_at_least", False, {"stat": idx_stat, "min": idx, "max": idx})]
                built_rules.append({
                    "source": "item",
                    "key": val_stat,
                    "when": [{"trigger": r_when, "args": {}}],
                    "if": [{"group": g, "condition": c, "negate": neg, "args": a} for g, c, neg, a in conds],
                    "do": [{"action": a, "args": aa, "target": tg, "targetArgs": tga, "value": v, "timers": tm}
                           for a, aa, tg, tga, v, tm in r_dos],
                })
            fx_rules_json.append({
                "id": f"{fx_id}_{tag}",
                "fx": fx_id,
                "slot": tag,
                "mod": mid,
                "index": idx,
                "min": lo,
                "max": hi,
                "text": text,
                "rules": built_rules,
            })

    # ---- Build standard + special family swaps for every unique source stat combination ----
    shape_pools = []
    for pattern, label in SHAPES:
        rx = re.compile(pattern)
        pool = sorted((s for s in ids if rx.match(s) and exists(s)), key=lambda s: zlib.crc32(s.encode()))
        shape_pools.append((rx, label, pool))

    skip = re.compile(r"heist_|hungry_loop|^map_|sanctum|_drop_|league|achievement")
    for t, from_id in sorted(sources.items()):
        if any(skip.search(s) for s in t):
            continue
        t_key = ",".join(t)

        # Family swaps with explicit "X replaced with Y" label + (family, from, to) cohesion metadata!
        for fam, members in FAMILIES.items():
            fmt = FAMILY_LABEL.get(fam, "{from} replaced with {to}")
            for src_name, src_member in members.items():
                if not any(re.search(r"(?:^|_)" + re.escape(sp) + r"(?=_|$)", s) for s in t for sp in spellings(src_member)):
                    continue
                for dst_name, dst_member in members.items():
                    if dst_name == src_name:
                        continue
                    got = twisted(t, lambda s, ok: swap(s, src_member, dst_member, ok))
                    if got:
                        add(t_key, [target_mod(got[0], from_id), fmt.format(to=dst_name, **{"from": src_name}), None, got[1], fam, src_name, dst_name])

        # Minion <-> Player swaps
        if len(t) <= 3:
            if all(s.startswith(MINION_PREFIX) for s in t):
                back = tuple(s[len(MINION_PREFIX):] for s in t)
                if all(exists(s) for s in back):
                    add(t_key, [target_mod(back, from_id), "Minion stats replaced with Player stats", None, int(all(known(s) for s in back)), "minion_owner", "Minion", "Player"])
            elif not any(s.startswith(MINION_PREFIX) for s in t):
                given = tuple(MINION_PREFIX + s for s in t)
                if all(exists(s) for s in given):
                    add(t_key, [target_mod(given, from_id), "Player stats replaced with Minion stats", None, int(all(known(s) for s in given)), "minion_owner", "Player", "Minion"])

        # Shape swaps (one-stat lines): "Old replaced with New"
        if len(t) == 1:
            for rx, label, pool in shape_pools:
                m = rx.match(t[0])
                if not m:
                    continue
                old_name = title(m.group(m.lastindex))
                old_label = label.format(old_name)
                start = zlib.crc32(t[0].encode())
                others = [s for s in pool if s != t[0]]
                others.sort(key=lambda s: (0 if known(s) else 1, (zlib.crc32(s.encode()) - start) & 0xFFFFFFFF))
                for s in others[:SHAPE_PICKS]:
                    m2 = rx.match(s)
                    new_name = title(m2.group(m2.lastindex))
                    new_label = label.format(new_name)
                    copy = carrier.get(s) if (s,) not in by_stats else None
                    add(t_key, [target_mod((s,), from_id, copy), f"{old_label} replaced with {new_label}", None, int(known(s))])

        # Pure-stat hand-written specials
        if len(t) == 1 and t[0] in SPECIALS:
            for label, parts, fam, src_n, dst_n in SPECIALS[t[0]]:
                if not all(exists(p[0]) for p in parts):
                    continue
                nt = tuple(p[0] for p in parts)
                values = [[p[1], p[2]] for p in parts]
                entry = [target_mod(nt, from_id), label, values, int(all(known(p[0]) for p in parts))]
                if fam:
                    entry.extend([fam, src_n, dst_n])
                add(t_key, entry)

    # Data-driven FX_TWISTS direct entries (Original Sin, Doryani's Prototype, Avatar of Fire, All Attributes, etc.)
    for src_key, spec_list in SPECIAL_FX_MAP.items():
        for target_ref, label, vals, fam, src_n, dst_n in spec_list:
            if target_ref.startswith("fx:"):
                fx_id = target_ref[3:]
                if fx_id not in fx_mod_ids:
                    continue
                mod_a, _mod_b, lo, hi, _txt = fx_mod_ids[fx_id]
                entry = [mod_a, label, vals, 1]
                if fam:
                    entry.extend([fam, src_n, dst_n])
                add(src_key, entry)

    # Write content/twistedmods.json (Mods rows + stat_descriptions.txt blocks for Pair A and Pair B)
    pack_rows = [{"table": "ModType", "copyOf": {"Name": "SocketedCursesUncastableUnique"},
                  "set": {"Name": "LocalExileTwisted", "Stats": [], "ModSellPriceTypesKeys": []}}]
    for row in new_rows:
        row["set"]["ModTypeKey"] = {"row": {"table": "ModType", "Name": "LocalExileTwisted"}}
        pack_rows.append(row)

    desc_lines = (
        ["description", f"\t2 {TWIST_PAIR_A[0]} {TWIST_PAIR_A[1]}", f"\t{len(fx_texts_a)}"]
        + [f"\t\t{i} # \"{t}\"" for i, t in fx_texts_a]
        + ["", "description", f"\t2 {TWIST_PAIR_B[0]} {TWIST_PAIR_B[1]}", f"\t{len(fx_texts_b)}"]
        + [f"\t\t{i} # \"{t}\"" for i, t in fx_texts_b]
        + [""]
    )
    pack = {
        "rows": pack_rows,
        "files": [{"path": "Metadata/StatDescriptions/stat_descriptions.txt", "appendLines": desc_lines}],
    }
    with open(os.path.join(HERE, "content", "twistedmods.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write("// Blueprint of the Forged: twisted modifiers & data-driven signature effects (tools/make_twisted_mods.py).\n")
        json.dump(pack, f, separators=(",", ":"), ensure_ascii=False)
    with open(os.path.join(HERE, "twistedmods.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(out_map, f, separators=(",", ":"), sort_keys=True, ensure_ascii=False)
    with open(os.path.join(HERE, "twistedrules.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"pairA": list(TWIST_PAIR_A), "pairB": list(TWIST_PAIR_B), "entries": fx_rules_json}, f, separators=(",", ":"), ensure_ascii=False)

    twists = [e for v in out_map.values() for e in v]
    print(f"source combinations {len(sources)}, twisted {len(out_map)}, twists {len(twists)} ({sum(e[3] for e in twists)} known), "
          f"fx_twists {len(FX_TWISTS)} (x2 slots = {len(fx_rules_json)} rules), new rows {len(new_rows)}")


if __name__ == "__main__":
    main()
