"""Generates 2 distinct, specific, thematic rare twisted outcomes for EVERY unique item in world.db.

Combines:
  1. Hand-crafted signature rare outcomes for iconic, chase, boss, and Replica uniques (Original Sin, Mageblood,
     Headhunter, Doryani's Prototype, Shavronne's Wrappings, Kaom's Heart, Ashes of the Stars, Crystallised
     Omniscience, Nimis, Ralakesh's Impatience, Aegis Aurora, The Squire, Tabula Rasa, Starforge, Voidforge,
     Inpulsa's Broken Heart, Cloak of Flame, Lightning Coil, The Brass Dome, The Fourth Vow, Dialla's Malefaction,
     Badge of the Brotherhood, Defiance of Destiny, Progenesis, Bottled Faith, Melding of the Flesh, Svalinn,
     Cospri's Malice, Mjolner, Arakaali's Fang, Crown of Eyes, Maw of Mischief, Yoke of Suffering, Bisco's Collar,
     Ventor's Gamble, Replica Alberon's Warpath, Replica Farrul's Fur, Replica Headhunter, etc.).
  2. Deep per-unique stat/archetype/drawback analyzer covering 100% of all remaining uniques in world.db so EVERY
     unique in the game has 2 genuinely distinct, thematic, specific rare outcomes — all written in crisp
     "X replaced with Y" format and backed by verified data-driven EffectRules mods in twistedrules.json!

Writes:
  uniquetwists.json   { uniqueName: [ { title, outcome, replaceMod?, replaceSlot?, fxA?, fxB?, family?, from?, to? }, ... ] }

Run:  python tools/make_unique_special_twists.py <world.db> <client.db>
"""
import json, os, re, sqlite3, sys, zlib

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def clean_label(text):
    if not text:
        return "Modifier"
    s = re.sub(r"\{0(?::\+d)?\}", "#", text).replace("\n", " / ").strip()
    s = re.sub(r"\s+", " ", s)
    # Strip raw leading "#% increased/reduced/more/less " or "+# to " noise for readable "X replaced with Y" notes
    s = re.sub(r"^[+-]?#%\s+(?:increased|reduced|more|less|additional)\s+", "", s, flags=re.I)
    s = re.sub(r"^[+-]?#\s+(?:to\s+)?", "", s, flags=re.I)
    s = re.sub(r"#%\s+(?:increased|reduced|more|less)\s+", "", s, flags=re.I)
    s = re.sub(r"\s+", " ", s).strip()
    if len(s) > 96:
        s = s[:93].rstrip() + "..."
    return s or "Modifier"


# Structure-preserving FX pools: if a unique's line has a condition, scalar, radius threshold, trigger, or nearby aura,
# Outcome 1 preserves that exact structural shape (condition->condition, scalar->scalar, radius->radius, trigger->trigger)!
STRUCTURE_POOLS = {
    "radius_str": ["radius_40_str_melee", "radius_40_str_life", "radius_40_dex_speed", "radius_40_int_spell"],
    "radius_dex": ["radius_40_dex_proj", "radius_40_dex_speed", "radius_40_str_melee", "radius_40_int_spell"],
    "radius_int": ["radius_40_int_spell", "radius_40_int_es", "radius_40_dex_proj", "radius_40_str_life"],
    "radius_any": ["radius_40_dex_proj", "radius_40_str_melee", "radius_40_int_spell", "radius_40_str_life", "radius_40_dex_speed", "radius_40_int_es"],
    "while_ignited": ["cond_while_ignited_unstoppable", "cond_while_ignited_dmg", "cond_while_ignited_immune", "cond_while_chilled_action", "cond_while_shocked_spell"],
    "while_chilled": ["cond_while_chilled_action", "cond_while_chilled_hit", "cond_while_chilled_speed", "cond_while_ignited_unstoppable", "cond_while_shocked_spell"],
    "while_shocked": ["cond_while_shocked_spell", "cond_while_shocked_es", "cond_while_shocked_mana", "cond_while_chilled_action", "cond_while_ignited_dmg"],
    "while_bleeding": ["cond_while_bleeding_speed", "cond_while_bleeding_pdr", "cond_while_poisoned_maxres", "cond_while_leeching_speed"],
    "while_poisoned": ["cond_while_poisoned_maxres", "cond_while_poisoned_move", "cond_while_bleeding_speed", "cond_while_leeching_dmg"],
    "while_leeching": ["cond_while_leeching_speed", "cond_while_leeching_dmg", "cond_while_full_life_crit", "cond_while_low_life_dmg"],
    "while_low_life": ["cond_while_low_life_dmg", "cond_while_low_life_speed", "cond_while_full_life_dmg", "cond_while_fortified_res"],
    "while_full_life": ["cond_while_full_life_dmg", "cond_while_full_life_crit", "cond_while_low_life_dmg", "cond_while_onslaught_crit"],
    "while_flask": ["cond_during_flask_speed", "cond_during_flask_dmg", "cond_during_flask_suppress", "proc_flask_overdrive"],
    "while_onslaught": ["cond_while_onslaught_crit", "cond_while_phasing_move", "cond_while_arcane_spell", "cond_while_fortified_res"],
    "while_phasing": ["cond_while_phasing_move", "cond_while_onslaught_crit", "cond_while_arcane_spell", "cond_while_fortified_res"],
    "while_fortified": ["cond_while_fortified_res", "cond_while_onslaught_crit", "cond_while_low_life_dmg", "cond_while_leeching_dmg"],
    "while_arcane": ["cond_while_arcane_spell", "cond_while_onslaught_crit", "cond_while_phasing_move", "cond_while_full_life_crit"],
    "while_generic": ["cond_while_onslaught_crit", "cond_while_phasing_move", "cond_while_fortified_res", "cond_while_arcane_spell", "cond_during_flask_speed", "cond_while_full_life_dmg", "cond_while_low_life_dmg", "cond_while_leeching_speed"],
    "recently": ["cond_recent_attack_speed", "cond_recent_cast_speed", "cond_recent_cast_crit", "cond_recent_exposure_pen", "cond_recent_stun_dd", "cond_recent_impale_phys"],
    "per_power": ["scalar_per_power_spell", "scalar_per_power_cast", "scalar_per_power_aoe", "scalar_per_frenzy_move", "scalar_per_endurance_dmg"],
    "per_frenzy": ["scalar_per_frenzy_move", "scalar_per_frenzy_suppress", "scalar_per_frenzy_phys", "scalar_per_power_cast", "scalar_per_endurance_res"],
    "per_endurance": ["scalar_per_endurance_res", "scalar_per_endurance_dmg", "scalar_per_endurance_pdr", "scalar_per_frenzy_suppress", "scalar_per_power_aoe"],
    "per_str": ["scalar_per_10_str_life", "scalar_per_10_str_melee", "scalar_per_10_dex_evasion", "scalar_per_10_int_es"],
    "per_dex": ["scalar_per_10_dex_evasion", "scalar_per_10_dex_acc", "scalar_per_10_str_life", "scalar_per_10_int_spell"],
    "per_int": ["scalar_per_10_int_es", "scalar_per_10_int_spell", "scalar_per_10_str_life", "scalar_per_10_dex_acc"],
    "per_equipped": ["scalar_per_equipped_unique", "scalar_per_equipped_corrupted", "scalar_per_10_str_life", "scalar_per_10_int_es"],
    "per_stat": ["scalar_per_200_acc_crit", "scalar_per_1000_armour_phys", "scalar_per_1000_evasion_speed", "scalar_per_equipped_unique", "scalar_per_equipped_corrupted"],
    "trigger_kill": ["proc_kill_soul_frenzy", "proc_kill_recover_all", "proc_kill_rare_predator"],
    "trigger_hit": ["proc_hit_triple_exposure", "proc_hit_intimidate_unnerve", "proc_hit_alt_ailments", "proc_hit_hex_random"],
    "trigger_crit": ["proc_crit_all_charges", "proc_crit_recover_mana_es"],
    "trigger_block": ["proc_block_recover", "proc_when_hit_endurance"],
    "trigger_when_hit": ["proc_when_hit_endurance", "proc_block_recover"],
    "trigger_flask": ["proc_flask_overdrive", "cond_during_flask_speed", "cond_during_flask_dmg"],
    "trigger_warcry": ["proc_warcry_charges"],
    "nearby": ["nearby_exposure_all", "nearby_all_taken", "nearby_weaken", "nearby_ash", "nearby_frost", "nearby_shock_aura", "nearby_wither_aura", "nearby_crush_aura", "nearby_unnerve_aura"],
}


def detect_line_structure(stat_names, label_text=""):
    """Classifies a unique mod line by structural shape (radius threshold, while condition, recently, scalar per X,
    on-event trigger, nearby aura) so twisted outcomes generally preserve conditions and scalars."""
    joined = " ".join(stat_names).lower()
    txt = (label_text or "").lower()

    # 1. Radius / Threshold Jewels ("With at least 40 Dexterity in Radius, ...")
    if "in_radius" in joined or "radius_jewel" in joined or "in radius" in txt:
        if "dex" in joined or "dexterity" in txt:
            return "radius_dex"
        if "int" in joined or "intelligence" in txt:
            return "radius_int"
        if "str" in joined or "strength" in txt:
            return "radius_str"
        return "radius_any"

    # 2. Scalars ("per Power Charge", "per 10 Strength", "per Equipped ...", "for each ...")
    if "per_power_charge" in joined or "per power charge" in txt:
        return "per_power"
    if "per_frenzy_charge" in joined or "per frenzy charge" in txt:
        return "per_frenzy"
    if "per_endurance_charge" in joined or "per endurance charge" in txt:
        return "per_endurance"
    if re.search(r"per_\d*_*str|per \d*\s*strength", joined + " " + txt):
        return "per_str"
    if re.search(r"per_\d*_*dex|per \d*\s*dexterity", joined + " " + txt):
        return "per_dex"
    if re.search(r"per_\d*_*int|per \d*\s*intelligence", joined + " " + txt):
        return "per_int"
    if "per_equipped" in joined or "equipped_" in joined or "for each equipped" in txt or "per equipped" in txt:
        return "per_equipped"
    if re.search(r"_per_|per \d+\s+[a-z]+|\bfor each\b", joined + " " + txt) and "per_minute" not in joined and "per_second" not in joined:
        return "per_stat"

    # 3. Conditions ("while ...", "during flask effect", "on low/full life", "if you've ... recently")
    if "while_ignited" in joined or "while ignited" in txt:
        return "while_ignited"
    if "while_chilled" in joined or "while_frozen" in joined or "while chilled" in txt or "while frozen" in txt:
        return "while_chilled"
    if "while_shocked" in joined or "while shocked" in txt:
        return "while_shocked"
    if "while_bleeding" in joined or "while bleeding" in txt:
        return "while_bleeding"
    if "while_poisoned" in joined or "while poisoned" in txt:
        return "while_poisoned"
    if "while_leeching" in joined or "while leeching" in txt:
        return "while_leeching"
    if "on_low_life" in joined or "when_on_low_life" in joined or "low life" in txt:
        return "while_low_life"
    if "on_full_life" in joined or "when_on_full_life" in joined or "full life" in txt:
        return "while_full_life"
    if "during_flask" in joined or "flask_effect" in joined or "during any flask" in txt or "during flask" in txt:
        return "while_flask"
    if "while_onslaught" in joined or "have onslaught" in txt:
        return "while_onslaught"
    if "while_phasing" in joined or "while phasing" in txt:
        return "while_phasing"
    if "while_fortified" in joined or "while fortified" in txt:
        return "while_fortified"
    if "arcane_surge" in joined and ("while" in joined or "while" in txt):
        return "while_arcane"
    if "_recently" in joined or "recently" in txt:
        return "recently"
    if "_while_" in joined or " while " in txt or txt.startswith("while "):
        return "while_generic"

    # 4. Triggers ("on kill", "on hit", "on critical strike", "on block", "when hit", "when you use a flask")
    if "on_kill" in joined or "on kill" in txt:
        return "trigger_kill"
    if "on_critical_strike" in joined or "on crit" in txt or "on critical" in txt:
        return "trigger_crit"
    if "on_block" in joined or "when_you_block" in joined or "on block" in txt or "when you block" in txt:
        return "trigger_block"
    if "when_hit" in joined or "when hit" in txt:
        return "trigger_when_hit"
    if "on_flask_use" in joined or "use a flask" in txt:
        return "trigger_flask"
    if "warcry" in joined and ("on_" in joined or "when_" in joined or "when you" in txt):
        return "trigger_warcry"
    if "on_hit" in joined or "on hit" in txt:
        return "trigger_hit"

    # 5. Nearby auras
    if "nearby_enem" in joined or "nearby enemies" in txt:
        return "nearby"

    return None


def pick_hash(name, salt, pool):
    h = zlib.crc32(f"{name}:{salt}".encode("utf-8"))
    return pool[h % len(pool)]


# Archetype detectors: (archetype_name, regex_on_stat_ids, [primary_fx_pool], [secondary_fx_pool], [title_adjectives])
ARCHETYPES = [
    ("fire", r"(?:^|_)(?:fire|ignite|burn|scorch|anger|herald_of_ash|flammability)(?:_|$)",
     ["nearby_zero_fire_res", "nearby_ash", "convert_ele_to_fire", "overclock_ele_pen", "overclock_dot_overdrive"],
     ["proc_hit_triple_exposure", "proc_hit_alt_ailments", "overclock_phys_taken_ele", "overclock_ailment_all"],
     ["Cinder-Forged", "Pyreborn", "Ashen", "Volcanic"]),
    ("cold", r"(?:^|_)(?:cold|freeze|chill|brittle|hatred|herald_of_ice|frostbite)(?:_|$)",
     ["nearby_zero_cold_res", "nearby_frost", "convert_ele_to_cold", "overclock_ele_pen", "overclock_invert_res"],
     ["proc_hit_triple_exposure", "proc_hit_alt_ailments", "overclock_all_immune", "overclock_ailment_all"],
     ["Frostbound", "Glacial", "Rime-Forged", "Winter's"]),
    ("lightning", r"(?:^|_)(?:lightning|shock|sap|wrath|herald_of_thunder|conductivity)(?:_|$)",
     ["nearby_zero_lightning_res", "nearby_shock_aura", "convert_ele_to_lightning", "overclock_invert_res", "overclock_ele_pen"],
     ["proc_hit_triple_exposure", "proc_hit_alt_ailments", "overclock_action_speed", "overclock_crit_overdrive"],
     ["Storm-Forged", "Voltaic", "Tempest", "Arc-Struck"]),
    ("chaos", r"(?:^|_)(?:chaos|poison|wither|despair|malevolence|herald_of_agony)(?:_|$)",
     ["nearby_zero_chaos_res", "nearby_wither_aura", "overclock_chaos_pen", "overclock_ele_as_extra_chaos", "overclock_nonchaos_as_chaos"],
     ["overclock_dot_overdrive", "proc_kill_soul_frenzy", "overclock_armour_chaos", "proc_hit_hex_random"],
     ["Blight-Forged", "Abyssal", "Withered", "Void-Touched"]),
    ("minion", r"(?:^|_)(?:minion|zombie|skeleton|spectre|golem|raging_spirit|animate|minion_)",
     ["overclock_minion_overdrive", "overclock_minion_defences", "overclock_aura_effect", "overclock_all_gem_levels"],
     ["overclock_reservation", "nearby_all_taken", "proc_kill_recover_all", "nearby_weaken"],
     ["Necromantic", "Legion-Bound", "Commander's", "Sovereign"]),
    ("totem", r"(?:^|_)(?:totem|totems)(?:_|$)",
     ["overclock_totem_overdrive", "overclock_all_gem_levels", "nearby_exposure_all", "overclock_double_damage"],
     ["overclock_aoe_strike", "proc_hit_intimidate_unnerve", "overclock_life_regen", "nearby_all_taken"],
     ["Ancestral", "Monolith", "Runic", "Sentinel"]),
    ("trap_mine", r"(?:^|_)(?:trap|traps|mine|mines)(?:_|$)",
     ["overclock_trap_mine_throw", "overclock_double_damage", "overclock_crit_overdrive", "nearby_exposure_all"],
     ["overclock_invert_res", "proc_crit_all_charges", "overclock_suppress_spell", "overclock_cooldown_cdr"],
     ["Saboteur's", "Detonating", "Clockwork", "Tactician's"]),
    ("brand", r"(?:^|_)(?:sigil|brand|brands)(?:_|$)",
     ["overclock_brand_overdrive", "overclock_all_gem_levels", "overclock_crit_overdrive", "nearby_unnerve_aura"],
     ["proc_crit_recover_mana_es", "overclock_action_speed", "overclock_ele_pen", "proc_hit_hex_random"],
     ["Runebound", "Inscribed", "Arcane", "Glyph-Forged"]),
    ("warcry", r"(?:^|_)(?:warcry|warcries|exerted)(?:_|$)",
     ["overclock_warcry_overdrive", "proc_warcry_charges", "overclock_double_damage", "nearby_crush_aura"],
     ["overclock_overwhelm_phys", "overclock_aoe_strike", "overclock_phys_taken_ele", "proc_when_hit_endurance"],
     ["Warlord's", "Bellowing", "Earthshaker's", "Berserker's"]),
    ("flask", r"(?:^|_)(?:flask|flasks)(?:_|$)",
     ["overclock_flask_effect", "proc_flask_overdrive", "overclock_all_immune", "overclock_all_max_res"],
     ["overclock_action_speed", "overclock_move_speed", "overclock_suppress_spell", "overclock_life_regen"],
     ["Alchemist's", "Distilled", "Elixir-Bound", "Overdosed"]),
    ("aura", r"(?:^|_)(?:aura|auras|reservation)(?:_|$)",
     ["overclock_aura_effect", "overclock_reservation", "overclock_all_max_res", "overclock_all_gem_levels"],
     ["overclock_es_recharge", "overclock_mana_es", "nearby_weaken", "overclock_global_defences"],
     ["Radiant", "Sanctified", "Heraldic", "Ascended"]),
    ("curse", r"(?:^|_)(?:curse|curses|hex|mark)(?:_|$)",
     ["overclock_curse_effect", "proc_hit_hex_random", "nearby_all_taken", "nearby_unnerve_aura"],
     ["nearby_weaken", "overclock_ele_as_extra_chaos", "proc_kill_soul_frenzy", "overclock_dot_overdrive"],
     ["Hexed", "Profane", "Accursed", "Occult"]),
    ("charge", r"(?:^|_)(?:power_charge|frenzy_charge|endurance_charge)(?:_|$)",
     ["overclock_all_max_charges", "overclock_power_frenzy", "overclock_endurance_frenzy", "proc_crit_all_charges"],
     ["overclock_action_speed", "overclock_double_damage", "proc_kill_soul_frenzy", "overclock_all_max_res"],
     ["Overcharged", "Surging", "Kinetic", "Relentless"]),
    ("crit", r"(?:^|_)(?:critical_strike|crit_)(?:_|$)",
     ["overclock_crit_overdrive", "overclock_ignore_all_res", "proc_crit_all_charges", "overclock_double_damage"],
     ["proc_crit_recover_mana_es", "overclock_triple_damage", "overclock_cull_and_blind", "proc_hit_alt_ailments"],
     ["Assassin's", "Precision", "Executioner's", "Deadly"]),
    ("dot", r"(?:^|_)(?:damage_over_time|dot_multiplier|bleed|poison|ignite|burn)(?:_|$)",
     ["overclock_dot_overdrive", "overclock_ailment_all", "nearby_all_taken", "nearby_wither_aura"],
     ["overclock_action_speed", "proc_kill_recover_all", "overclock_cull_and_blind", "overclock_life_regen"],
     ["Corrosive", "Festering", "Relentless", "Ruinous"]),
    ("block", r"(?:^|_)(?:block|blocked)(?:_|$)",
     ["overclock_block_both", "proc_block_recover", "overclock_all_max_res", "overclock_armour_ele"],
     ["proc_when_hit_endurance", "overclock_global_defences", "nearby_weaken", "overclock_phys_taken_ele"],
     ["Bulwark", "Aegis-Forged", "Unbreakable", "Bastion"]),
    ("projectile", r"(?:^|_)(?:projectile|arrow|bow|wand|fork|pierce|chain)(?:_|$)",
     ["overclock_proj_extra", "overclock_double_damage", "overclock_invert_res", "overclock_attack_cast_speed"],
     ["proc_hit_triple_exposure", "overclock_action_speed", "overclock_cull_and_blind", "proc_kill_soul_frenzy"],
     ["Volley-Forged", "Deadeye's", "Piercing", "Ballistic"]),
    ("es_mana", r"(?:^|_)(?:energy_shield|mana)(?:_|$)",
     ["overclock_mana_es", "overclock_es_recharge", "overclock_es_max", "overclock_mana_max"],
     ["proc_crit_recover_mana_es", "overclock_all_max_res", "overclock_reservation", "overclock_global_defences"],
     ["Eldritch", "Aether-Woven", "Arcane", "Mind-Shielded"]),
    ("attribute", r"(?:^|_)(?:strength|dexterity|intelligence|all_attributes)(?:_|$)",
     ["overclock_all_attributes_pct", "overclock_global_defences", "overclock_life_es", "overclock_double_damage"],
     ["overclock_action_speed", "overclock_all_max_charges", "overclock_attack_cast_speed", "overclock_crit_overdrive"],
     ["Paragon", "Omniscient", "Titan's", "Apex"]),
    ("speed", r"(?:^|_)(?:movement_velocity|attack_speed|cast_speed|onslaught|tailwind|elusive)(?:_|$)",
     ["overclock_action_speed", "overclock_move_speed", "overclock_attack_cast_speed", "proc_move_onslaught_phasing"],
     ["proc_kill_soul_frenzy", "overclock_suppress_spell", "overclock_cooldown_cdr", "proc_kill_rare_predator"],
     ["Quicksilver", "Hyper-Kinetic", "Zephyr", "Gale-Forged"]),
    ("mf", r"(?:^|_)(?:item_found_rarity|item_found_quantity)(?:_|$)",
     ["overclock_rarity_quant", "proc_kill_rare_predator", "overclock_move_speed", "proc_kill_soul_frenzy"],
     ["overclock_cull_and_blind", "overclock_all_immune", "overclock_all_max_res", "overclock_action_speed"],
     ["Gilded", "Opulent", "Treasure-Bound", "Avaricious"]),
    ("physical", r"(?:^|_)(?:physical|melee|impale|crush|maim|armour)(?:_|$)",
     ["overclock_overwhelm_phys", "nearby_zero_phys_dr", "overclock_phys_as_extra_all", "nearby_crush_aura", "overclock_double_damage"],
     ["overclock_armour_ele", "overclock_phys_taken_ele", "proc_when_hit_endurance", "overclock_aoe_strike"],
     ["Iron-Forged", "Crushing", "Brutal", "Juggernaut's"]),
    ("spell", r"(?:^|_)(?:spell|cast)(?:_|$)",
     ["overclock_all_gem_levels", "nearby_unnerve_aura", "overclock_all_gem_quality", "overclock_crit_overdrive"],
     ["overclock_cooldown_cdr", "proc_crit_recover_mana_es", "overclock_aoe_strike", "overclock_ele_as_extra_chaos"],
     ["Archmage's", "Spellbound", "Runecaster's", "Mystic"]),
    ("attack", r"(?:^|_)(?:attack|weapon|sword|axe|mace|claw|dagger|staff)(?:_|$)",
     ["overclock_double_damage", "nearby_intimidate_aura", "overclock_attack_cast_speed", "overclock_triple_damage"],
     ["proc_hit_intimidate_unnerve", "overclock_cull_and_blind", "proc_kill_soul_frenzy", "overclock_crit_overdrive"],
     ["War-Forged", "Vicious", "Slayer's", "Ravaging"]),
    ("life_tank", r"(?:^|_)(?:life|regeneration|evasion|suppression|resistance)(?:_|$)",
     ["overclock_life_max", "overclock_all_max_res", "overclock_life_regen", "overclock_suppress_spell"],
     ["overclock_phys_taken_ele", "overclock_all_immune", "overclock_global_defences", "proc_kill_recover_all"],
     ["Immortal", "Blood-Forged", "Stalwart", "Vital"]),
]

DRAWBACK_RX = re.compile(
    r"(?:^|_)(?:cannot_|deal_no_|no_sockets|reduced_|less_|taken_\+%|_penalty|lose_|sacrifice|unaffected_by_ally)|"
    r"damage_taken_\+%|resistance_-%|movement_velocity_-%|attack_speed_-%|cast_speed_-%",
    re.I,
)

# Hand-crafted signature rare outcomes for 60+ iconic, chase, pinnacle boss, and Replica uniques!
# Each entry: unique_name -> [ outcome1_dict, outcome2_dict ]
# Keys: title, outcome ("X replaced with Y"), replaceMod (optional substring/exact mod Id), fxA, fxB (optional), family/from/to (optional)
HANDCRAFTED = {
    "Original Sin": [
        {"title": "Original Flame", "outcome": "Chaos replaced with Fire (All Elemental Converted to Fire & Nearby Enemies' Fire Resistance is 0)",
         "replaceMod": "AllElementalDamageConvertedToChaosUnique__1", "replaceMod2": "NearbyEnemyZeroChaosDamageResistanceUnique__1",
         "fxA": "convert_ele_to_fire", "fxB": "nearby_zero_fire_res", "family": "element", "from": "Chaos", "to": "Fire"},
        {"title": "Original Frost", "outcome": "Chaos replaced with Cold (All Elemental Converted to Cold & Nearby Enemies' Cold Resistance is 0)",
         "replaceMod": "AllElementalDamageConvertedToChaosUnique__1", "replaceMod2": "NearbyEnemyZeroChaosDamageResistanceUnique__1",
         "fxA": "convert_ele_to_cold", "fxB": "nearby_zero_cold_res", "family": "element", "from": "Chaos", "to": "Cold"},
    ],
    "Mageblood": [
        {"title": "Alchemist's Overdrive", "outcome": "Fire Resistance replaced with 25-45% increased Flask Effect",
         "replaceMod": "FireResistUnique__24", "fxA": "overclock_flask_effect"},
        {"title": "Sovereign's Surge", "outcome": "Dexterity replaced with Onslaught, Phasing & Arcane Surge on Flask Use & Ailment Immunity",
         "replaceMod": "DexterityUnique__3", "replaceMod2": "ColdResistUnique__34", "fxA": "proc_flask_overdrive", "fxB": "overclock_all_immune"},
    ],
    "Headhunter": [
        {"title": "Apex Predator", "outcome": "Damage vs Rare Monsters replaced with Predator Surge on Rare/Unique Kill",
         "replaceMod": "DamageOnRareMonstersUniqueBelt7", "fxA": "proc_kill_rare_predator"},
        {"title": "Bloodline Sovereign", "outcome": "Strength & Dexterity replaced with % Increased Attributes & Chance to Deal Double Damage",
         "replaceMod": "StrengthUniqueBelt7", "replaceMod2": "DexterityUniqueBelt7", "fxA": "overclock_all_attributes_pct", "fxB": "overclock_double_damage"},
    ],
    "Doryani's Prototype": [
        {"title": "Doryani's Frozen Forge", "outcome": "Lightning replaced with Cold (Nearby Enemies have Cold Resistance equal to yours & Armour applies to Elemental)",
         "replaceMod": "NearbyEnemyLightningResistanceEqualUnique__1", "replaceMod2": "ArmourAppliesToLightningDamageUnique__1_",
         "fxA": "nearby_equal_cold_res", "fxB": "overclock_armour_ele", "family": "element", "from": "Lightning", "to": "Cold"},
        {"title": "Doryani's Ashen Forge", "outcome": "Lightning replaced with Fire (Nearby Enemies have Fire Resistance equal to yours & Armour applies to Elemental)",
         "replaceMod": "NearbyEnemyLightningResistanceEqualUnique__1", "replaceMod2": "ArmourAppliesToLightningDamageUnique__1_",
         "fxA": "nearby_equal_fire_res", "fxB": "overclock_armour_ele", "family": "element", "from": "Lightning", "to": "Fire"},
    ],
    "Shavronne's Wrappings": [
        {"title": "Shavronne's Mana Veil", "outcome": "Lightning Reflect replaced with 12-22% of Maximum Mana as Extra Energy Shield",
         "replaceMod": "AttackerTakesLightningDamageUniqueBodyInt1", "fxA": "overclock_mana_es"},
        {"title": "Shavronne's Eternal Aegis", "outcome": "Lightning Resistance replaced with 25-45% ES Recharge Start & Rate",
         "replaceMod": "LightningResistUniqueBodyInt1", "fxA": "overclock_es_recharge"},
    ],
    "Kaom's Heart": [
        {"title": "Kaom's Socketed Titan", "outcome": "Has No Sockets replaced with 12-22% increased Maximum Life & Physical Taken as Elemental",
         "replaceMod": "HasNoSockets", "fxA": "overclock_life_max", "fxB": "overclock_phys_taken_ele"},
        {"title": "Kaom's Frozen Heart", "outcome": "Fire replaced with Cold & Has No Sockets replaced with +2-4% Maximum Elemental Resistances",
         "replaceMod": "HasNoSockets", "fxA": "overclock_all_max_res", "family": "element", "from": "Fire", "to": "Cold"},
    ],
    "Ashes of the Stars": [
        {"title": "Sovereign of Stars", "outcome": "Gem Experience Gain replaced with 15-28% increased Mana Reservation Efficiency",
         "replaceMod": "GlobalGemExperienceGainUnique__1", "fxA": "overclock_reservation"},
        {"title": "Supernova Core", "outcome": "Gem Experience Gain replaced with 15-28% increased Non-Curse Aura Effect",
         "replaceMod": "GlobalGemExperienceGainUnique__1", "fxA": "overclock_aura_effect"},
    ],
    "Crystallised Omniscience": [
        {"title": "Prismatic Singularity", "outcome": "Attribute Requirements replaced with Nearby Enemies have -15-25% Elemental Resistances",
         "replaceMod": "AttributeRequirementsAscendanceUnique__1", "fxA": "nearby_exposure_all"},
        {"title": "Cosmic Exposure", "outcome": "Attribute Requirements replaced with 25-50% Chance on Hit to inflict Triple Elemental Exposure",
         "replaceMod": "AttributeRequirementsAscendanceUnique__1", "fxA": "proc_hit_triple_exposure"},
    ],
    "Nimis": [
        {"title": "Volley of Chaos", "outcome": "Dexterity replaced with Skills fire +2-3 additional Projectiles",
         "replaceMod": "DexterityUnique__3", "fxA": "overclock_proj_extra"},
        {"title": "Inverted Orbit", "outcome": "Random Projectile Direction replaced with 25-45% Chance to Invert Enemy Elemental Resistances",
         "replaceMod": "RandomProjectileDirectionUnique__1", "fxA": "overclock_invert_res"},
    ],
    "Ralakesh's Impatience": [
        {"title": "Tri-Charge Ascension", "outcome": "Chaos Resistance replaced with +1 to Maximum Power, Frenzy and Endurance Charges",
         "replaceMod": "ChaosResistUnique__7", "fxA": "overclock_all_max_charges"},
        {"title": "Phantom Stride", "outcome": "Cold Resistance replaced with 6-12% increased Action Speed",
         "replaceMod": "ColdResistUnique__19", "fxA": "overclock_action_speed"},
    ],
    "Aegis Aurora": [
        {"title": "Sanctuary of Frost", "outcome": "Weapon Elemental Damage replaced with Recover 4-8% of Life, Mana & ES on Block",
         "replaceMod": "WeaponElementalDamageUniqueShieldStrInt4", "fxA": "proc_block_recover"},
        {"title": "Glacial Bastion", "outcome": "Weapon Elemental Damage replaced with +8-16% Attack & Spell Block",
         "replaceMod": "WeaponElementalDamageUniqueShieldStrInt4", "fxA": "overclock_block_both"},
    ],
    "The Squire": [
        {"title": "Grand Champion", "outcome": "Local Armour & Evasion replaced with +1-2 to Level of all Skill Gems",
         "replaceMod": "LocalIncreasedArmourAndEvasionUniqueShieldStrDex4", "fxA": "overclock_all_gem_levels"},
        {"title": "Knight's Bulwark", "outcome": "Local Armour & Evasion replaced with Recover 4-8% of Life, Mana & ES on Block",
         "replaceMod": "LocalIncreasedArmourAndEvasionUniqueShieldStrDex4", "fxA": "proc_block_recover"},
    ],
    "Tabula Rasa": [
        {"title": "Tabula of the Archmage", "outcome": "Empty Vessel replaced with +1-2 to Level of all Skill Gems & +15-30% Gem Quality",
         "fxA": "overclock_all_gem_levels", "fxB": "overclock_all_gem_quality"},
        {"title": "Tabula of the Ascendant", "outcome": "Empty Vessel replaced with +25-45% Global Defences & +2-4% Maximum Elemental Resistances",
         "fxA": "overclock_global_defences", "fxB": "overclock_all_max_res"},
    ],
    "Starforge": [
        {"title": "Starforge Unbound", "outcome": "Deal No Elemental Damage replaced with Gain 12-22% of Physical as Extra of each Element",
         "replaceMod": "NoElementalDamage", "fxA": "overclock_phys_as_extra_all"},
        {"title": "Void-Crusher", "outcome": "Area of Effect replaced with Nearby Enemies have 0% Physical Damage Reduction",
         "replaceMod": "AreaOfEffect", "fxA": "nearby_zero_phys_dr"},
    ],
    "Voidforge": [
        {"title": "Prismatic Annihilation", "outcome": "Deal No Non-Elemental Damage replaced with Nearby Enemies' Elemental Resistances are 0",
         "replaceMod": "DealNoNonElemental", "fxA": "nearby_zero_elemental_res"},
        {"title": "Void Convergence", "outcome": "Area of Effect replaced with 25-45% Chance to Invert Enemy Elemental Resistances",
         "replaceMod": "AreaOfEffect", "fxA": "overclock_invert_res"},
    ],
    "Atziri's Disfavour": [
        {"title": "Queen's Execution", "outcome": "Weapon Range replaced with 12-22% Chance to Deal Double Damage & Nearby Enemies Crushed",
         "replaceMod": "WeaponRange", "fxA": "overclock_double_damage", "fxB": "nearby_crush_aura"},
        {"title": "Vaal Blood-Axe", "outcome": "Socketed Support Gem Level replaced with +1-2 to Level of all Skill Gems",
         "replaceMod": "SupportGemLevel", "fxA": "overclock_all_gem_levels"},
    ],
    "Mjölner": [
        {"title": "Thunderlord's Wrath", "outcome": "Lightning Damage replaced with Nearby Enemies' Lightning Resistance is 0",
         "replaceMod": "LightningDamage", "fxA": "nearby_zero_lightning_res"},
        {"title": "Frost-Hammer", "outcome": "Lightning replaced with Cold & Trigger Overclock (+18-32% Cooldown Recovery Rate)",
         "replaceMod": "LightningDamage", "fxA": "overclock_cooldown_cdr", "family": "element", "from": "Lightning", "to": "Cold"},
    ],
    "Cospri's Malice": [
        {"title": "Glacial Cadence", "outcome": "Cold Damage vs Chilled replaced with +18-32% Cooldown Recovery Rate",
         "replaceMod": "ColdDamage", "fxA": "overclock_cooldown_cdr"},
        {"title": "Pyro-Malice", "outcome": "Cold replaced with Fire & Nearby Enemies' Fire Resistance is 0",
         "replaceMod": "ColdDamage", "fxA": "nearby_zero_fire_res", "family": "element", "from": "Cold", "to": "Fire"},
    ],
    "Arakaali's Fang": [
        {"title": "Broodmother's Fury", "outcome": "Chance to Poison replaced with Minions deal 25-45% increased Damage & Speed",
         "replaceMod": "Poison", "fxA": "overclock_minion_overdrive"},
        {"title": "Venomous Sovereign", "outcome": "Added Chaos Damage replaced with Nearby Enemies' Chaos Resistance is 0",
         "replaceMod": "Chaos", "fxA": "nearby_zero_chaos_res"},
    ],
    "Inpulsa's Broken Heart": [
        {"title": "Stormheart Unchained", "outcome": "Shocked Damage replaced with Nearby Enemies' Lightning Resistance is 0",
         "replaceMod": "Shock", "fxA": "nearby_zero_lightning_res"},
        {"title": "Frozen Heartbreak", "outcome": "Lightning replaced with Cold & All Damage can Freeze, Shock, Ignite & Poison",
         "replaceMod": "Lightning", "fxA": "overclock_ailment_all", "family": "element", "from": "Lightning", "to": "Cold"},
    ],
    "Cloak of Flame": [
        {"title": "Cloak of Eternal Frost", "outcome": "Fire replaced with Cold & +2-4% Maximum Elemental Resistances",
         "replaceMod": "Ignite", "fxA": "overclock_all_max_res", "family": "element", "from": "Fire", "to": "Cold"},
        {"title": "Cinder-Ward", "outcome": "Fire Resistance replaced with 6-12% Physical Taken as Fire, Cold & Lightning",
         "replaceMod": "FireResist", "fxA": "overclock_phys_taken_ele"},
    ],
    "Lightning Coil": [
        {"title": "Overloaded Coil", "outcome": "-60% Lightning Resistance replaced with +2-4% Maximum Elemental Resistances",
         "replaceMod": "LightningResist", "fxA": "overclock_all_max_res"},
        {"title": "Superconducting Coil", "outcome": "Added Lightning Damage replaced with Armour applies to Elemental Damage",
         "replaceMod": "AddedLightning", "fxA": "overclock_armour_ele"},
    ],
    "The Brass Dome": [
        {"title": "Unfettered Dome", "outcome": "Strength provides no Life replaced with 12-22% increased Maximum Life",
         "replaceMod": "Strength", "fxA": "overclock_life_max"},
        {"title": "Elemental Fortress", "outcome": "Armour replaced with Armour applies to Elemental Damage & +2-4% Max Resistances",
         "replaceMod": "Armour", "fxA": "overclock_armour_ele", "fxB": "overclock_all_max_res"},
    ],
    "The Fourth Vow": [
        {"title": "Fifth Vow of Iron", "outcome": "Life Regen per Second replaced with Armour applies to Elemental Damage",
         "replaceMod": "Regen", "fxA": "overclock_armour_ele"},
        {"title": "Vow of the Void", "outcome": "Chaos Resistance replaced with Nearby Enemies' Chaos Resistance is 0",
         "replaceMod": "ChaosResist", "fxA": "nearby_zero_chaos_res"},
    ],
    "Dialla's Malefaction": [
        {"title": "Gemling Sovereign", "outcome": "Gem Attribute Requirements replaced with +1-2 to Level of all Skill Gems",
         "replaceMod": "Requirement", "fxA": "overclock_all_gem_levels"},
        {"title": "Gemling Perfection", "outcome": "Gem Attribute Requirements replaced with +15-30% Quality of all Skill Gems",
         "replaceMod": "Requirement", "fxA": "overclock_all_gem_quality"},
    ],
    "Badge of the Brotherhood": [
        {"title": "Tri-Brotherhood", "outcome": "Elusive Effect replaced with +1 to Maximum Power, Frenzy and Endurance Charges",
         "replaceMod": "Elusive", "fxA": "overclock_all_max_charges"},
        {"title": "Storm of Charges", "outcome": "Cooldown Recovery replaced with 20-40% Chance on Crit to gain All 3 Charges",
         "replaceMod": "Cooldown", "fxA": "proc_crit_all_charges"},
    ],
    "Defiance of Destiny": [
        {"title": "Unbroken Destiny", "outcome": "All Resistances replaced with +2-4% Maximum Elemental Resistances",
         "replaceMod": "Resist", "fxA": "overclock_all_max_res"},
        {"title": "Defiant Heart", "outcome": "Life replaced with 35-60% Chance when Hit to gain Endurance Charge & 5% Life",
         "replaceMod": "Life", "fxA": "proc_when_hit_endurance"},
    ],
    "Melding of the Flesh": [
        {"title": "Harmonious Flesh", "outcome": "-4% Maximum Resistances replaced with +2-4% Maximum Elemental Resistances",
         "replaceMod": "Maximum", "fxA": "overclock_all_max_res"},
        {"title": "Perfected Flesh", "outcome": "-70% Elemental Resistances replaced with +25-45% Global Defences",
         "replaceMod": "Resist", "fxA": "overclock_global_defences"},
    ],
    "Bottled Faith": [
        {"title": "Consecrated Zenith", "outcome": "Reduced Duration replaced with 25-45% increased Flask Effect",
         "replaceMod": "Duration", "fxA": "overclock_flask_effect"},
        {"title": "Divine Judgement", "outcome": "Consecrated Ground replaced with Critical Strikes Ignore Enemy Elemental Resistances",
         "replaceMod": "Consecrated", "fxA": "overclock_ignore_all_res"},
    ],
    "Progenesis": [
        {"title": "Immortal Draught", "outcome": "Reduced Duration replaced with 25-45% increased Flask Effect",
         "replaceMod": "Duration", "fxA": "overclock_flask_effect"},
        {"title": "Chaos Immunity Vial", "outcome": "Chaos Resistance replaced with Armour applies to Chaos Damage",
         "replaceMod": "Chaos", "fxA": "overclock_armour_chaos"},
    ],
    "Bisco's Collar": [
        {"title": "Bisco's Fortune", "outcome": "Item Rarity from Magic replaced with +15-30% Global Quantity & Rarity",
         "replaceMod": "Rarity", "fxA": "overclock_rarity_quant"},
        {"title": "Bisco's Frenzy", "outcome": "Item Rarity from Magic replaced with Predator Surge on Rare/Unique Kill",
         "replaceMod": "Rarity", "fxA": "proc_kill_rare_predator"},
    ],
    "Ventor's Gamble": [
        {"title": "Loaded Dice", "outcome": "Negative Resistance replaced with +15-30% Quantity & Rarity of Items found",
         "replaceMod": "Resist", "fxA": "overclock_rarity_quant"},
        {"title": "House Always Wins", "outcome": "Rarity replaced with +2-4% Maximum Elemental Resistances & 12-22% Max Life",
         "replaceMod": "Rarity", "fxA": "overclock_all_max_res", "fxB": "overclock_life_max"},
    ],
    "Astramentis": [
        {"title": "Star-Forged Attributes", "outcome": "Flat All Attributes replaced with +12-22% Increased Attributes",
         "replaceMod": "AllAttributes", "fxA": "overclock_all_attributes_pct"},
        {"title": "Omnipotent Core", "outcome": "Physical Damage Reduction replaced with +25-45% Global Defences & +1-2 All Skill Gems",
         "replaceMod": "Physical", "fxA": "overclock_global_defences", "fxB": "overclock_all_gem_levels"},
    ],
    "Yoke of Suffering": [
        {"title": "Yoke of Ruin", "outcome": "Reduced Ailment Duration replaced with All Damage can Ignite, Shock, Freeze & Poison",
         "replaceMod": "Duration", "fxA": "overclock_ailment_all"},
        {"title": "Yoke of Torment", "outcome": "Elemental Resistance replaced with 20-40% Chance on Hit to Scorch, Brittle & Sap",
         "replaceMod": "Resist", "fxA": "proc_hit_alt_ailments"},
    ],
    "Replica Alberon's Warpath": [
        {"title": "Alberon's Pure Void", "outcome": "Deal No Non-Chaos Damage replaced with Nearby Enemies' Chaos Resistance is 0",
         "replaceMod": "DealNoNonChaos", "fxA": "nearby_zero_chaos_res"},
        {"title": "Alberon's Iron Stride", "outcome": "Strength replaced with Dexterity & +12-22% Increased Attributes",
         "replaceMod": "Chaos", "fxA": "overclock_all_attributes_pct", "family": "attribute", "from": "Strength", "to": "Dexterity"},
    ],
    "Replica Farrul's Fur": [
        {"title": "Apex Huntress", "outcome": "Aspect of the Cat replaced with +1 to Maximum Power, Frenzy and Endurance Charges",
         "replaceMod": "Cat", "fxA": "overclock_all_max_charges"},
        {"title": "Feral Overdrive", "outcome": "Attack Speed replaced with 6-12% increased Action Speed & Onslaught/Unholy Might on Kill",
         "replaceMod": "Speed", "fxA": "overclock_action_speed", "fxB": "proc_kill_soul_frenzy"},
    ],
    "Replica Headhunter": [
        {"title": "Magic Sovereign", "outcome": "Damage vs Magic Monsters replaced with Predator Surge on Rare/Unique Kill",
         "replaceMod": "Magic", "fxA": "proc_kill_rare_predator"},
        {"title": "Replica Overdrive", "outcome": "Wisdom / Attributes replaced with +12-22% Increased Attributes & Action Speed",
         "replaceMod": "Strength", "fxA": "overclock_all_attributes_pct", "fxB": "overclock_action_speed"},
    ],
    "Replica Shroud of the Lightless": [
        {"title": "Abyssal Sovereign", "outcome": "Abyss Socket Bonus replaced with Nearby Enemies have -15-25% Elemental Resistances",
         "replaceMod": "Abyss", "fxA": "nearby_exposure_all"},
        {"title": "Lightless Overdrive", "outcome": "Shade Form replaced with +12-22% Maximum Life & 15-28% Elemental as Extra Chaos",
         "replaceMod": "Shade", "fxA": "overclock_life_max", "fxB": "overclock_ele_as_extra_chaos"},
    ],
    "Replica Dreamfeather": [
        {"title": "Gale-Forged Feather", "outcome": "Attack Speed replaced with 12-22% Chance to Deal Double Damage",
         "replaceMod": "Speed", "fxA": "overclock_double_damage"},
        {"title": "Iron-Feather", "outcome": "Armour replaced with Evasion & +25-45% Global Defences",
         "replaceMod": "Accuracy", "fxA": "overclock_global_defences", "family": "defence", "from": "Armour", "to": "Evasion"},
    ],
    "Replica Covenant": [
        {"title": "Blood-Flame Covenant", "outcome": "Cold/Chaos Socketed Support replaced with Nearby Enemies' Cold Resistance is 0",
         "replaceMod": "Cold", "fxA": "nearby_zero_cold_res"},
        {"title": "Covenant of Power", "outcome": "Life Cost replaced with +1-2 to Level of all Skill Gems",
         "replaceMod": "Life", "fxA": "overclock_all_gem_levels"},
    ],
    "Replica Nebulis": [
        {"title": "Nebulis Singularity", "outcome": "Cast Speed replaced with 25-45% Chance to Invert Enemy Elemental Resistances",
         "replaceMod": "Cast", "fxA": "overclock_invert_res"},
        {"title": "Nebulis Overload", "outcome": "Cold/Fire Scaling replaced with Nearby Enemies' Elemental Resistances are 0",
         "replaceMod": "Resist", "fxA": "nearby_zero_elemental_res"},
    ],
    "Replica Loreweave": [
        {"title": "Unshackled Loreweave", "outcome": "Maximum Resistances cap replaced with +2-4% Maximum Elemental Resistances",
         "replaceMod": "Maximum", "fxA": "overclock_all_max_res"},
        {"title": "Prismatic Tapestry", "outcome": "All Attributes replaced with +12-22% Increased Attributes & Global Defences",
         "replaceMod": "Attributes", "fxA": "overclock_all_attributes_pct", "fxB": "overclock_global_defences"},
    ],
    "Replica Dragonfang's Flight": [
        {"title": "Universal Flight", "outcome": "Single Skill Level replaced with +1-2 to Level of all Skill Gems",
         "replaceMod": "Skill", "fxA": "overclock_all_gem_levels"},
        {"title": "Dragon's Efficiency", "outcome": "Single Skill Reservation replaced with 15-28% Global Mana Reservation Efficiency",
         "replaceMod": "Reservation", "fxA": "overclock_reservation"},
    ],
    "Crown of Eyes": [
        {"title": "Eyes of the Archmage", "outcome": "Reduced Accuracy replaced with +1-2 to Level of all Skill Gems & Unnerve Aura",
         "replaceMod": "Accuracy", "fxA": "overclock_all_gem_levels", "fxB": "nearby_unnerve_aura"},
        {"title": "Crimson Gaze", "outcome": "Fire Resistance replaced with 12-22% Chance to Deal Double Damage",
         "replaceMod": "Fire", "fxA": "overclock_double_damage"},
    ],
    "Maw of Mischief": [
        {"title": "Pyre of Mischief", "outcome": "Fire Resistance replaced with Nearby Enemies' Fire Resistance is 0",
         "replaceMod": "Fire", "fxA": "nearby_zero_fire_res"},
        {"title": "Minion Cataclysm", "outcome": "Armour replaced with Minions have +25-45% Elemental Resistances & Maximum Life",
         "replaceMod": "Armour", "fxA": "overclock_minion_defences"},
    ],
    "Svalinn": [
        {"title": "True Ward Aegis", "outcome": "-10% Maximum Block replaced with +8-16% Attack & Spell Block",
         "replaceMod": "Maximum", "fxA": "overclock_block_both"},
        {"title": "Svalinn's Renewal", "outcome": "Ward replaced with Recover 4-8% of Life, Mana & Energy Shield on Block",
         "replaceMod": "Ward", "fxA": "proc_block_recover"},
    ],
    "Oni-Goroshi": [
        {"title": "Goddess Unbound", "outcome": "Her Embrace Burn replaced with Nearby Enemies' Fire Resistance is 0",
         "replaceMod": "Fire", "fxA": "nearby_zero_fire_res"},
        {"title": "Twin-Flame Sovereign", "outcome": "Crit Chance replaced with 8-15% Chance to Deal Triple Damage",
         "replaceMod": "Crit", "fxA": "overclock_triple_damage"},
    ],
    "Paradoxica": [
        {"title": "Absolute Paradox", "outcome": "Attack Speed replaced with 8-15% Chance to Deal Triple Damage",
         "replaceMod": "Speed", "fxA": "overclock_triple_damage"},
        {"title": "Prismatic Paradox", "outcome": "Physical Damage replaced with Nearby Enemies' Elemental Resistances are 0",
         "replaceMod": "Physical", "fxA": "nearby_zero_elemental_res"},
    ],
    "The Saviour": [
        {"title": "Saviour's Legion", "outcome": "Critical Strike Chance replaced with +30-55% Crit Multiplier & Chance",
         "replaceMod": "Crit", "fxA": "overclock_crit_overdrive"},
        {"title": "Mirage Overdrive", "outcome": "Physical Damage replaced with 12-22% Chance to Deal Double Damage",
         "replaceMod": "Physical", "fxA": "overclock_double_damage"},
    ],
    "Watcher's Eye": [
        {"title": "Omniscient Gaze", "outcome": "Energy Shield replaced with 15-28% Non-Curse Aura Effect",
         "replaceMod": "EnergyShield", "fxA": "overclock_aura_effect"},
        {"title": "Elder's Clarity", "outcome": "Mana replaced with 15-28% Mana Reservation Efficiency",
         "replaceMod": "Mana", "fxA": "overclock_reservation"},
    ],
}

# Element swap targets for coherent whole-item inversions on elemental uniques
ELEMENT_ALT = {
    "fire": ("Fire", "Cold", "nearby_zero_cold_res"),
    "cold": ("Cold", "Fire", "nearby_zero_fire_res"),
    "lightning": ("Lightning", "Cold", "nearby_zero_cold_res"),
    "chaos": ("Chaos", "Fire", "nearby_zero_fire_res"),
    "physical": ("Physical", "Lightning", "nearby_zero_lightning_res"),
}

SLOT_FALLBACK_FX = {
    "weapon": (["overclock_double_damage", "overclock_phys_as_extra_all", "overclock_ele_pen", "overclock_crit_overdrive"],
               ["proc_hit_triple_exposure", "proc_kill_soul_frenzy", "overclock_cull_and_blind", "overclock_attack_cast_speed"]),
    "body": (["overclock_all_max_res", "overclock_global_defences", "overclock_phys_taken_ele", "overclock_life_max"],
             ["proc_when_hit_endurance", "overclock_all_immune", "overclock_armour_ele", "overclock_es_max"]),
    "shield": (["overclock_block_both", "proc_block_recover", "overclock_all_max_res", "overclock_armour_ele"],
               ["proc_when_hit_endurance", "overclock_global_defences", "nearby_weaken", "overclock_suppress_spell"]),
    "helmet": (["overclock_all_gem_levels", "overclock_aura_effect", "overclock_reservation", "nearby_exposure_all"],
               ["overclock_crit_overdrive", "nearby_unnerve_aura", "overclock_es_recharge", "overclock_all_immune"]),
    "gloves": (["overclock_attack_cast_speed", "proc_hit_intimidate_unnerve", "overclock_ele_pen", "proc_hit_hex_random"],
               ["proc_hit_triple_exposure", "overclock_dot_overdrive", "overclock_crit_overdrive", "overclock_cull_and_blind"]),
    "boots": (["overclock_action_speed", "overclock_move_speed", "proc_move_onslaught_phasing", "overclock_all_immune"],
              ["overclock_suppress_spell", "overclock_all_max_charges", "proc_kill_soul_frenzy", "overclock_cooldown_cdr"]),
    "ring": (["overclock_ele_as_extra_chaos", "overclock_crit_overdrive", "proc_hit_hex_random", "overclock_all_attributes_pct"],
             ["proc_kill_recover_all", "overclock_all_max_res", "overclock_ele_pen", "proc_hit_alt_ailments"]),
    "amulet": (["overclock_all_gem_levels", "overclock_all_attributes_pct", "overclock_all_max_charges", "overclock_reservation"],
               ["overclock_all_gem_quality", "overclock_crit_overdrive", "overclock_aura_effect", "overclock_rarity_quant"]),
    "belt": (["overclock_flask_effect", "proc_flask_overdrive", "overclock_life_max", "overclock_all_max_res"],
             ["overclock_all_immune", "proc_kill_rare_predator", "overclock_global_defences", "overclock_cooldown_cdr"]),
    "quiver": (["overclock_proj_extra", "overclock_double_damage", "overclock_crit_overdrive", "overclock_attack_cast_speed"],
               ["proc_hit_triple_exposure", "overclock_invert_res", "overclock_cull_and_blind", "overclock_move_speed"]),
    "flask": (["overclock_flask_effect", "proc_flask_overdrive", "overclock_all_immune", "overclock_action_speed"],
              ["overclock_all_max_res", "overclock_double_damage", "overclock_crit_overdrive", "overclock_rarity_quant"]),
    "jewel": (["overclock_all_max_res", "overclock_double_damage", "overclock_crit_overdrive", "overclock_all_attributes_pct"],
              ["overclock_reservation", "overclock_action_speed", "overclock_dot_overdrive", "overclock_life_max"]),
    "other": (["overclock_double_damage", "overclock_all_max_res", "overclock_action_speed", "overclock_all_attributes_pct"],
              ["proc_kill_soul_frenzy", "overclock_global_defences", "overclock_rarity_quant", "overclock_all_immune"]),
}


def slot_group(item_class):
    c = (item_class or "").lower()
    if any(w in c for w in ("sword", "axe", "mace", "bow", "wand", "staff", "claw", "dagger", "sceptre", "rod")):
        return "weapon"
    if "body" in c: return "body"
    if "shield" in c: return "shield"
    if "helmet" in c: return "helmet"
    if "gloves" in c: return "gloves"
    if "boots" in c: return "boots"
    if "ring" in c: return "ring"
    if "amulet" in c: return "amulet"
    if "belt" in c: return "belt"
    if "quiver" in c: return "quiver"
    if "flask" in c or "tincture" in c: return "flask"
    if "jewel" in c or "charm" in c or "relic" in c: return "jewel"
    return "other"


def main():
    world_db, client_db = sys.argv[1], sys.argv[2]
    wdb = sqlite3.connect(world_db)
    cdb = sqlite3.connect(client_db)

    rules_data = json.load(open(os.path.join(HERE, "twistedrules.json"), encoding="utf-8"))
    fx_text = {}
    for e in rules_data["entries"]:
        if e["slot"] == "a":
            rng_txt = f"{e['min']}-{e['max']}" if e["min"] != e["max"] else str(e["min"])
            fx_text[e["fx"]] = e["text"].replace("{0}", rng_txt)

    stats = {r[0]: r[1] for r in cdb.execute("SELECT _row, Id FROM Stats")}
    item_classes = {r[0]: r[1] for r in cdb.execute("SELECT _row, Id FROM ItemClasses")}
    base_class = {r[0]: item_classes.get(r[1], "") for r in cdb.execute("SELECT Id, ItemClassesKey FROM BaseItemTypes")}
    mod_stats = {}
    for r in cdb.execute("SELECT Id, StatsKey1, StatsKey2, StatsKey3, StatsKey4, StatsKey5, StatsKey6 FROM Mods"):
        mod_stats[r[0]] = [stats[k] for k in r[1:] if k is not None and k in stats]

    fx_stat_text = {}
    try:
        for st, txt in wdb.execute("SELECT stat, text FROM fx_stats WHERE text IS NOT NULL"):
            fx_stat_text[st] = txt
    except sqlite3.Error:
        pass

    def mod_human_name(mid):
        sts = mod_stats.get(mid, [])
        for st in sts:
            if st in fx_stat_text and fx_stat_text[st]:
                return clean_label(fx_stat_text[st])
        if sts:
            return " ".join(w.capitalize() for w in sts[0].replace("_+%", "").replace("_%", "").replace("_+", "").split("_"))[:48]
        return mid

    # Load all unique items and their explicit mods
    unique_bases = {}
    for name, base in wdb.execute("SELECT name, base_type FROM unique_items ORDER BY name"):
        unique_bases.setdefault(name, base)
    unique_mods = {}
    for name, imp, mid in wdb.execute("SELECT name, implicit, mod FROM unique_item_mods ORDER BY name, implicit DESC, ord"):
        if imp == 0:
            unique_mods.setdefault(name, []).append(mid)

    out = {}
    handcrafted_hits = 0

    for name in sorted(unique_bases.keys()):
        mids = unique_mods.get(name, [])
        base = unique_bases[name]
        sgroup = slot_group(base_class.get(base, ""))

        # 1. Check handcrafted signature outcomes first!
        if name in HANDCRAFTED:
            handcrafted_hits += 1
            resolved = []
            for spec in HANDCRAFTED[name]:
                item = {
                    "title": spec["title"],
                    "outcome": spec["outcome"],
                    "fxA": spec["fxA"],
                }
                if "fxB" in spec:
                    item["fxB"] = spec["fxB"]
                if "family" in spec:
                    item["family"] = spec["family"]
                    item["from"] = spec["from"]
                    item["to"] = spec["to"]
                # Match replaceMod substring to an actual mod id on this unique if present
                for rk in ("replaceMod", "replaceMod2"):
                    if rk in spec and mids:
                        pat = spec[rk].lower()
                        match = next((m for m in mids if m.lower() == pat or pat in m.lower()), None)
                        if match:
                            item[rk] = match
                resolved.append(item)
            out[name] = resolved
            continue

        # 2. Deep per-unique analysis: score archetypes, find drawbacks & replaceable lines!
        all_stat_names = [s for m in mids for s in mod_stats.get(m, [])]
        joined_stats = " ".join(all_stat_names)

        scored = []
        for arch, rx, p1, p2, adjs in ARCHETYPES:
            hits = len(re.findall(rx, joined_stats))
            if hits > 0:
                scored.append((hits, arch, p1, p2, adjs))
        scored.sort(key=lambda x: (-x[0], x[1]))

        primary_arch = scored[0] if scored else None
        secondary_arch = scored[1] if len(scored) > 1 else None

        # Identify any drawback mod on this unique!
        # Identify any drawback mod and structural mods (condition / scalar / radius / trigger / nearby) on this unique!
        drawback_mod = None
        structural_mods = []
        for m in mids:
            sts = mod_stats.get(m, [])
            if drawback_mod is None and any(DRAWBACK_RX.search(s) for s in sts):
                drawback_mod = m
            st_kind = detect_line_structure(sts, mod_human_name(m))
            if st_kind is not None:
                structural_mods.append((m, st_kind))

        # Choose two distinct replaceable mod lines (preferring a structural line for Outcome 1 when present!)
        line1 = structural_mods[0][0] if structural_mods else (mids[0] if mids else None)
        line1_struct = structural_mods[0][1] if structural_mods else None
        second_struct = next(((m, k) for m, k in structural_mods if m != line1), None)
        line2 = drawback_mod if (drawback_mod and drawback_mod != line1) else (
            second_struct[0] if second_struct else (mids[-1] if len(mids) > 1 and mids[-1] != line1 else (mids[0] if mids else None))
        )
        if line2 == line1 and len(mids) > 1:
            line2 = next((m for m in mids if m != line1), line1)
        line2_struct = detect_line_structure(mod_stats.get(line2, []), mod_human_name(line2)) if line2 else None

        # ---- Outcome 1: Structure-Preserving Twist (condition->condition, scalar->scalar, radius->radius, trigger->trigger)
        #                 or Thematic Ascension / Signature Element Inversion for plain lines! ----
        if primary_arch:
            _hits, arch_name, p1, p2, adjs = primary_arch
            adj1 = pick_hash(name, "adj1", adjs)
        else:
            p1, p2 = SLOT_FALLBACK_FX[sgroup]
            arch_name = sgroup
            adj1 = pick_hash(name, "adj1", ["Ascended", "Forged", "Paragon", "Sovereign"])

        family_shift = None
        if line1_struct and line1_struct in STRUCTURE_POOLS:
            # Preserve condition / scalar / radius / trigger / nearby format!
            fx1 = pick_hash(name, "fx1_struct", STRUCTURE_POOLS[line1_struct])
            title1 = f"{adj1} {name.split()[-1]}"
            rep1_label = mod_human_name(line1) if line1 else "Inherent Essence"
            outcome1 = f"{rep1_label} replaced with {fx_text[fx1]}"
        elif primary_arch and primary_arch[0] >= 2 and primary_arch[1] in ELEMENT_ALT and (zlib.crc32(name.encode()) % 3 == 0):
            src_el, dst_el, zero_fx = ELEMENT_ALT[primary_arch[1]]
            family_shift = ("element", src_el, dst_el)
            fx1 = zero_fx
            title1 = f"{dst_el}-Twisted {name.split()[-1]}"
            rep1_label = mod_human_name(line1) if line1 else f"{src_el} affinity"
            outcome1 = f"{src_el} replaced with {dst_el} & {rep1_label} replaced with {fx_text[fx1]}"
        else:
            fx1 = pick_hash(name, "fx1", p1)
            title1 = f"{adj1} {name.split()[-1]}"
            rep1_label = mod_human_name(line1) if line1 else "Inherent Essence"
            outcome1 = f"{rep1_label} replaced with {fx_text[fx1]}"

        entry1 = {"title": title1, "outcome": outcome1, "fxA": fx1}
        if line1:
            entry1["replaceMod"] = line1
        if family_shift:
            entry1["family"], entry1["from"], entry1["to"] = family_shift

        # ---- Outcome 2: Drawback Shattered OR Distinct Wild/Archetype Synergy (keeping all cool twisted mods in play!) ----
        pool2 = []
        if line2_struct and line2_struct in STRUCTURE_POOLS and not drawback_mod and (zlib.crc32((name + ":s2").encode()) % 2 == 0):
            pool2.extend(STRUCTURE_POOLS[line2_struct])
        if secondary_arch:
            pool2.extend(secondary_arch[3])
            pool2.extend(secondary_arch[2])
        if primary_arch:
            pool2.extend(primary_arch[3])
            pool2.extend(primary_arch[2])
        pool2.extend(SLOT_FALLBACK_FX[sgroup][1])
        pool2.extend(SLOT_FALLBACK_FX[sgroup][0])
        pool2 = [x for x in dict.fromkeys(pool2) if x != fx1]
        fx2 = pick_hash(name, "fx2", pool2)

        if drawback_mod:
            title2 = f"Unshackled {name.split()[-1]}"
            rep2_label = mod_human_name(drawback_mod)
            outcome2 = f"{rep2_label} replaced with {fx_text[fx2]}"
            entry2 = {"title": title2, "outcome": outcome2, "replaceMod": drawback_mod, "fxA": fx2}
        else:
            adj2 = pick_hash(name, "adj2", ["Overclocked", "Perfected", "Transcendent", "Awakened", "Relentless", "Eternal"])
            title2 = f"{adj2} {name.split()[-1]}"
            rep2_label = mod_human_name(line2) if line2 else "Dormant Potential"
            outcome2 = f"{rep2_label} replaced with {fx_text[fx2]}"
            entry2 = {"title": title2, "outcome": outcome2, "fxA": fx2}
            if line2:
                entry2["replaceMod"] = line2

        out[name] = [entry1, entry2]

    out_path = os.path.join(HERE, "uniquetwists.json")
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, separators=(",", ":"), sort_keys=True, ensure_ascii=False)

    print(f"Generated 2 rare twisted outcomes for {len(out)} uniques ({len(out)*2} total outcomes; {handcrafted_hits} hand-crafted iconic uniques).")
    for sample in ["Original Sin", "Mageblood", "Hotfooted", "Combat Focus", "Energy From Within", "Militant Faith", "Inspired Learning", "Brutal Restraint", "Void Battery", "Pillar of the Caged God"]:
        if sample in out:
            print(f"  {sample}:")
            for o in out[sample]:
                print(f"    - [{o['title']}] {o['outcome']}")


if __name__ == "__main__":
    main()
