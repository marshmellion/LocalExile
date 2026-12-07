-- Main's Step 2-4 rules (2026_12_07_144042_effect_rules_step2_4.sql) share two ids with our older pending files
-- (89_fx_actions_complete.sql and 91_fx_passives_ascendancies_and_uniques.sql). On a fresh world.db build, step
-- main's two rows aside here before 89_ and 91_ insert theirs; 99zi_main_step2_4_engine_sync.sql restores main's rows.
CREATE TABLE fx_hold2_rules AS SELECT id, book, title, replaces, status, enabled, checked, origin, note, position FROM fx_rules
WHERE NOT EXISTS (SELECT 1 FROM updates WHERE name = 'updates/pending_world/89_fx_actions_complete.sql')
  AND id IN ('nearby_enemies_onslaught_on_kill', 'nearby_enemies_chaotic_might_on_kill');
CREATE TABLE fx_hold2_sources AS SELECT rule, ord, kind, key FROM fx_rule_sources WHERE rule IN (SELECT id FROM fx_hold2_rules);
CREATE TABLE fx_hold2_when AS SELECT rule, ord, trigger, args FROM fx_rule_when WHERE rule IN (SELECT id FROM fx_hold2_rules);
CREATE TABLE fx_hold2_if AS SELECT rule, grp, ord, condition, negate, args FROM fx_rule_if WHERE rule IN (SELECT id FROM fx_hold2_rules);
CREATE TABLE fx_hold2_do AS SELECT rule, ord, action, args, target, target_args, value, timers FROM fx_rule_do WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_sources WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_when WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_if WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rule_do WHERE rule IN (SELECT id FROM fx_hold2_rules);
DELETE FROM fx_rules WHERE id IN (SELECT id FROM fx_hold2_rules);
