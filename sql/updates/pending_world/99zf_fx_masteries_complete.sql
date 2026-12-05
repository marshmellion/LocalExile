-- Mastery Completion Pass: move 4 conditional masteries into data-driven fx_modifiers
-- (EvasionEnergyShield4, Fortify6, Leech4, Rage5) so StatConditions folds them cleanly
-- onto their live-consumed target stats.

INSERT OR REPLACE INTO fx_modifiers (stat, ord, quantity, how, scale, conditions, target, enabled, checked, note, counts_as, per) VALUES
('evasion_rating_+%_if_energy_shield_recharge_started_in_past_2_seconds', 0, 'evasion_rating', 'increased', 1.0,
 '[{"if":"recently","event":"energy_shield_recharge_started","seconds":2}]', 'self', 1, 1,
 'Evasion & ES Mastery: 100% increased Evasion Rating if Energy Shield Recharge has started in the past 2 seconds',
 'evasion_rating_+%', NULL);
UPDATE fx_stats SET handled = 'modifier', ref = 'fx_modifiers', why = NULL, fit = NULL
WHERE stat = 'evasion_rating_+%_if_energy_shield_recharge_started_in_past_2_seconds';

INSERT OR REPLACE INTO fx_modifiers (stat, ord, quantity, how, scale, conditions, target, enabled, checked, note, counts_as, per) VALUES
('damage_over_time_taken_+%_while_you_have_at_least_20_fortification', 0, 'degen_effect_+%', 'increased', 1.0,
 '[{"if":"state","is":"while_you_have_at_least_20_fortification"}]', 'self', 1, 1,
 'Fortify Mastery: 10% reduced Damage over Time taken while you have at least 20 Fortification',
 'degen_effect_+%', NULL);
UPDATE fx_stats SET handled = 'modifier', ref = 'fx_modifiers', why = NULL, fit = NULL
WHERE stat = 'damage_over_time_taken_+%_while_you_have_at_least_20_fortification';

INSERT OR REPLACE INTO fx_modifiers (stat, ord, quantity, how, scale, conditions, target, enabled, checked, note, counts_as, per) VALUES
('damage_recouped_as_life_%_if_leech_removed_by_filling_recently', 0, 'damage_taken_goes_to_life_over_4_seconds_%', 'flat', 1.0,
 '[{"if":"recently","event":"leech_removed_by_filling"}]', 'self', 1, 1,
 'Leech Mastery: 25% of Damage taken Recouped as Life if Leech was removed by Filling Unreserved Life Recently',
 'damage_taken_goes_to_life_over_4_seconds_%', NULL);
UPDATE fx_stats SET handled = 'modifier', ref = 'fx_modifiers', why = NULL, fit = NULL
WHERE stat = 'damage_recouped_as_life_%_if_leech_removed_by_filling_recently';

INSERT OR REPLACE INTO fx_modifiers (stat, ord, quantity, how, scale, conditions, target, enabled, checked, note, counts_as, per) VALUES
('maximum_total_life_recovery_per_second_from_leech_+%_while_at_max_rage', 0, 'maximum_life_leech_rate_+%', 'increased', 1.0,
 '[{"if":"state","is":"while_you_are_at_maximum_rage"}]', 'self', 1, 1,
 'Rage Mastery: 25% increased Maximum total Life Recovery per second from Leech while at Maximum Rage',
 'maximum_life_leech_rate_+%', NULL);
UPDATE fx_stats SET handled = 'modifier', ref = 'fx_modifiers', why = NULL, fit = NULL
WHERE stat = 'maximum_total_life_recovery_per_second_from_leech_+%_while_at_max_rage';
