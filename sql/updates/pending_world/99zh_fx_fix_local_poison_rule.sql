-- Retire invalid wave20_local_poison_on_hit fx_rule (local_poison_on_hit is handled in MonsterPoisons.cs / ProxyAndLeagueStatEffects.cs)
DELETE FROM fx_rule_do WHERE rule = 'wave20_local_poison_on_hit';
DELETE FROM fx_rule_if WHERE rule = 'wave20_local_poison_on_hit';
DELETE FROM fx_rule_when WHERE rule = 'wave20_local_poison_on_hit';
DELETE FROM fx_rule_sources WHERE rule = 'wave20_local_poison_on_hit';
DELETE FROM fx_rules WHERE id = 'wave20_local_poison_on_hit';
UPDATE fx_stats SET handled = 'code', ref = 'MonsterPoisons.cs, ProxyAndLeagueStatEffects.cs' WHERE stat = 'local_poison_on_hit';
