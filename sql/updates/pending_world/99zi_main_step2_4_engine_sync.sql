-- Restore main's Step 2-4 rules held aside in 88a_main_step2_4_step_aside.sql on a fresh world.db build,
-- replacing our older rows of the same ids. On an existing world.db (where 89_fx_actions_complete.sql already ran),
-- fx_hold2_rules is empty and 2026_12_07_144042_effect_rules_step2_4.sql already inserted main's rows.
DELETE FROM fx_rule_sources WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_when WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_if WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_do WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rules WHERE id IN (SELECT id FROM fx_hold2_rules);
INSERT INTO fx_rules (id, book, title, replaces, status, enabled, checked, origin, note, position)
SELECT id, book, title, replaces, status, enabled, checked, origin, note, position FROM fx_hold2_rules;
INSERT INTO fx_rule_sources (rule, ord, kind, key) SELECT rule, ord, kind, key FROM fx_hold2_sources;
INSERT INTO fx_rule_when (rule, ord, trigger, args) SELECT rule, ord, trigger, args FROM fx_hold2_when;
INSERT INTO fx_rule_if (rule, grp, ord, condition, negate, args) SELECT rule, grp, ord, condition, negate, args FROM fx_hold2_if;
INSERT INTO fx_rule_do (rule, ord, action, args, target, target_args, value, timers)
SELECT rule, ord, action, args, target, target_args, value, timers FROM fx_hold2_do;
DROP TABLE fx_hold2_do;
DROP TABLE fx_hold2_if;
DROP TABLE fx_hold2_when;
DROP TABLE fx_hold2_sources;
DROP TABLE fx_hold2_rules;

-- All 23 Step 2-4 rules from main (2026_12_07_144042_effect_rules_step2_4.sql) belong to main's engine (engine NULL).
UPDATE fx_rules SET engine = NULL
WHERE id IN (
    'frenzy_charge_on_hit_%_vs_no_evasion_rating',
    'percent_life_on_kill_poisoned', 'permyriad_life_on_kill_per_poison', 'percent_life_on_kill_cursed',
    'percent_es_on_kill_cursed', 'percent_life_on_kill_per_wither', 'percent_life_lost_on_kill', 'percent_es_lost_on_kill',
    'percent_life_on_block', 'percent_mana_on_block', 'percent_es_on_block', 'percent_armour_es_on_block',
    'staff_attack_block_life', 'staff_spell_block_es', 'es_recharge_on_block', 'restore_ward_on_block',
    'unholy_might_on_block', 'elusive_on_block_dual_wield', 'intimidate_on_block_shield',
    'onslaught_on_hit_duration', 'onslaught_on_taunted_kill',
    'nearby_enemies_onslaught_on_kill', 'nearby_enemies_chaotic_might_on_kill'
);

-- Disable our superseded effect-rules rows whose stats are now driven by main's Step 2-4 rules / engine
-- so neither engine double-fires them.
UPDATE fx_rules SET enabled = 0
WHERE engine = 'effects' AND id IN (
    'recover_life_per_poison_on_kill',
    'lose_life_on_kill',
    'lose_es_on_kill',
    'unholy_might_on_block_3s',
    'gain_onslaught_on_hit_duration_ms'
);

UPDATE effect_rules SET enabled = 0
WHERE stat = 'gain_onslaught_on_hit_duration_ms';
