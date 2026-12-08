-- Disable effect-rules / fx_modifiers / fx_per_attribute entries now handled natively by upstream/main (3919e2ca7)

UPDATE fx_rules
SET enabled = 0,
    note = COALESCE(note || ' | ', '') || 'Disabled: handled natively by upstream/main 3919e2ca7'
WHERE engine = 'effects'
  AND id IN (
    'wave14_aoe_fire_max_life_when_hit',
    'life_200_on_attack_hit',
    'unholy_might_on_kill_3s',
    'flasks_dispel_burning',
    'flask_hinder_nearby_if_not_full_life',
    'flask_remove_curses_on_use',
    'recover_life_on_chill_non_chilled',
    'recover_life_on_mana_flask_use',
    'remove_shock_on_flask_use'
  );

UPDATE fx_modifiers
SET enabled = 0,
    note = COALESCE(note || ' | ', '') || 'Disabled: handled natively by upstream/main 3919e2ca7'
WHERE stat IN (
    'enchantment_boots_added_cold_damage_when_hit_minimum',
    'enchantment_boots_added_cold_damage_when_hit_maximum',
    'enchantment_boots_minimum_added_fire_damage_on_kill_4s',
    'enchantment_boots_maximum_added_fire_damage_on_kill_4s',
    'enchantment_boots_minimum_added_lightning_damage_when_you_havent_killed_for_4_seconds',
    'enchantment_boots_maximum_added_lightning_damage_when_you_havent_killed_for_4_seconds',
    'enchantment_boots_attack_and_cast_speed_+%_for_4_seconds_on_kill',
    'enchantment_boots_damage_penetrates_elemental_resistance_%_while_you_havent_killed_for_4_seconds',
    'enchantment_boots_life_leech_on_kill_permyriad',
    'enchantment_boots_life_regen_per_minute_%_for_4_seconds_when_hit',
    'enchantment_boots_mana_costs_when_hit_+%',
    'enchantment_boots_movement_speed_+%_when_not_hit_for_4_seconds',
    'enchantment_boots_status_ailment_chance_+%_when_havent_crit_for_4_seconds',
    'enchantment_boots_stun_avoid_%_on_kill',
    'enchantment_boots_minimum_added_chaos_damage_for_4_seconds_when_crit_4s',
    'enchantment_boots_maximum_added_chaos_damage_for_4_seconds_when_crit_4s',
    'extra_damage_taken_from_crit_-%_if_taken_critical_strike_recently',
    'armour_and_evasion_rating_+_while_fortified',
    'energy_shield_delay_during_flask_effect_-%',
    'stun_threshold_reduction_+%_while_using_flask',
    'mana_regeneration_rate_per_minute_while_wielding_staff',
    'mana_regeneration_rate_per_minute_while_holding_shield',
    'mana_regeneration_rate_per_minute_while_dual_wielding',
    'melee_critical_strike_multiplier_+_while_wielding_shield',
    'map_player_cannot_recharge_energy_shield',
    'map_players_movement_skills_cooldown_speed_+%'
  );

UPDATE fx_per_attribute
SET enabled = 0,
    note = COALESCE(note || ' | ', '') || 'Disabled: handled natively by upstream/main 3919e2ca7'
WHERE stat IN (
    'area_damage_+%_per_12_strength',
    'accuracy_rating_+_per_2_dexterity'
  );
