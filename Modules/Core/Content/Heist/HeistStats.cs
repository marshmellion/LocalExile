using GameServer.Core;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Modules.Heist;

/// <summary>
/// Aggregates all active Heist modifiers for a mission from:
/// (1) equipped Thief's Trinket (row 54, when unlocked),
/// (2) all 4 equipment slots on each assigned Rogue (rows 45..53),
/// (3) each assigned Rogue's signature perk (scaled by job level), and
/// (4) the Contract or Blueprint item's own mods.
/// </summary>
public sealed class HeistModifiers
{
    public Dictionary<uint, int> Stats { get; } = [];
    public Dictionary<string, int> NamedStats { get; } = new(StringComparer.Ordinal);
    public int ExtraLockdownChests { get; set; }
    public int VinderiDoubleAllPct { get; set; }
    public bool HasHuck { get; set; }
    public bool HasTrinket { get; set; }
    public byte[] Crew { get; init; } = [];

    public int Get(string statName) => NamedStats.GetValueOrDefault(statName);
    public int Get(uint statId) => Stats.GetValueOrDefault(statId);

    void AddStat(uint statId, string? statName, int value)
    {
        if (value == 0) return;
        Stats[statId] = Stats.GetValueOrDefault(statId) + value;
        if (!string.IsNullOrEmpty(statName))
            NamedStats[statName] = NamedStats.GetValueOrDefault(statName) + value;
    }

    static readonly Dictionary<uint, string> IdToName = BuildStatNameMap();

    static Dictionary<uint, string> BuildStatNameMap()
    {
        var map = new Dictionary<uint, string>();
        foreach (var r in ClientTables.TableOrEmpty("Stats"))
            if (r.TextOrNull("Id") is { Length: > 0 } id)
                map[(uint)r.Index] = id;
        return map;
    }

    public static HeistModifiers Compute(Player player, IReadOnlyList<byte> crew, Item? missionItem = null)
    {
        var result = new HeistModifiers { Crew = [.. crew] };
        var items = ItemsOf(player);
        var mods = ItemsFor(player).Mods;
        var progress = HeistProgress.Load(player);

        void CollectItem(Item item)
        {
            foreach (var mod in item.Mods)
            {
                if (mods.ByHash(mod.Hash) is not { } def) continue;
                for (int i = 0; i < def.Stats.Count && i < mod.Values.Count; i++)
                {
                    uint sid = def.Stats[i].Id;
                    IdToName.TryGetValue(sid, out string? sname);
                    result.AddStat(sid, sname, mod.Values[i]);
                }
            }
        }

        // 1. Equipped Thief's Trinket (row 54, active once Trinket slot is unlocked).
        if (ClientHasQuestFlag(player, Quests.HeistTrinketSlotUnlocked))
        {
            foreach (var entry in items.Items(HeistTables.TrinketRow))
            {
                result.HasTrinket = true;
                CollectItem(entry.Item);
            }
        }

        // 2. Mission Contract / Blueprint item mods.
        if (missionItem is not null) CollectItem(missionItem);

        // 3. Assigned Rogues' equipped gear (rows 45..53) + signature Rogue perks.
        foreach (byte rogueRow in crew.Distinct())
        {
            if (rogueRow >= InstanceHeist.RogueCount) continue;
            byte invRow = (byte)(HeistTables.FirstNpcEquipmentRow + rogueRow);
            foreach (var entry in items.Items(invRow))
                CollectItem(entry.Item);

            // Rogue primary job level for scaling signature perk.
            int primaryLvl = 1;
            if (rogueRow < HeistTables.Rogues.Length && HeistTables.Rogues[rogueRow].Jobs.Length > 0)
                primaryLvl = HeistProgress.EffectiveJobLevel(player, progress, rogueRow, HeistTables.Rogues[rogueRow].Jobs[0]);

            string name = HeistTables.RogueName(rogueRow);
            if (name.Contains("Karst", StringComparison.OrdinalIgnoreCase))
            {
                // Karst: reduced alert from opening chests (8% per level -> -40% at lvl 5)
                result.AddStat(Stat.HeistContractAlertLevelFromChestsPlusPct, "heist_contract_alert_level_from_chests_+%", -8 * primaryLvl);
            }
            else if (name.Contains("Tibbs", StringComparison.OrdinalIgnoreCase))
            {
                // Tibbs: open 1-2 extra reward chests during lockdown
                result.ExtraLockdownChests += primaryLvl >= 4 ? 2 : 1;
            }
            else if (name.Contains("Isla", StringComparison.OrdinalIgnoreCase))
            {
                // Isla: +10% lockdown timer per level (+50% at lvl 5)
                result.AddStat(Stat.HeistContractLockdownTimerPlusPct, "heist_contract_lockdown_timer_+%", 10 * primaryLvl);
            }
            else if (name.Contains("Tullina", StringComparison.OrdinalIgnoreCase))
            {
                // Tullina: reduced chest alert & bonus quantity
                result.AddStat(Stat.HeistContractAlertLevelFromChestsPlusPct, "heist_contract_alert_level_from_chests_+%", -4 * primaryLvl);
                result.AddStat(0, "heist_item_quantity_+%", 5 * primaryLvl);
            }
            else if (name.Contains("Niles", StringComparison.OrdinalIgnoreCase))
            {
                // Niles: +1 lockdown chest (plus +1 Niles reveal on contract completion)
                result.ExtraLockdownChests += 1;
            }
            else if (name.Contains("Nenet", StringComparison.OrdinalIgnoreCase))
            {
                // Nenet: reduced global alert (-4% per level -> -20% at lvl 5)
                result.AddStat(Stat.HeistContractAlertLevelPlusPct, "heist_contract_alert_level_+%", -4 * primaryLvl);
            }
            else if (name.Contains("Vinderi", StringComparison.OrdinalIgnoreCase))
            {
                // Vinderi: chance to duplicate all chest contents (up to 14% at lvl 5), +30% alert
                result.VinderiDoubleAllPct += 2 + (int)Math.Round(primaryLvl * 2.4);
                result.AddStat(Stat.HeistContractAlertLevelPlusPct, "heist_contract_alert_level_+%", 30);
            }
            else if (name.Contains("Huck", StringComparison.OrdinalIgnoreCase))
            {
                // Huck: combat buff + XP while inside Heist
                result.HasHuck = true;
                result.AddStat(0, "heist_contract_npc_experience_gain_+%", 10 + 4 * primaryLvl);
            }
        }

        return result;
    }

    public float AlertMultiplier(bool fromChest)
    {
        int inc = Get("heist_contract_alert_level_+%")
            + (fromChest ? Get("heist_contract_alert_level_from_chests_+%")
                : Get("heist_contract_alert_level_from_monsters_+%") + Get("heist_contract_alert_level_from_guards_+%") + Get("heist_contract_alert_level_from_patrols_+%"));
        int more = Get("heist_contract_alert_level_+%_final");
        double mult = Math.Max(0.15, (100.0 + inc) / 100.0) * Math.Max(0.25, (100.0 + more) / 100.0);
        return (float)Math.Clamp(mult, 0.15, 2.5);
    }

    public int AvoidAlarmChancePct(bool fromChest, bool isBlueprint)
    {
        int chance = fromChest
            ? Get("heist_contract_avoid_alarm_chance_%_on_open_chest")
            : Get("heist_contract_avoid_alarm_chance_%_on_kill");
        if (isBlueprint) chance += Get("heist_blueprint_avoid_alarm_chance_%");
        return Math.Clamp(chance, 0, 80);
    }

    public float LockdownDurationSeconds(float baseSeconds = 20f)
    {
        int inc = Get("heist_contract_lockdown_timer_+%") + Get("heist_contract_lockdown_timer_+%_halved") / 2;
        int flat = Get("heist_contract_lockdown_timer_+_halved") / 2;
        return Math.Clamp(baseSeconds * (float)Math.Max(0.3, (100.0 + inc) / 100.0) + flat, 8f, 90f);
    }

    public float JobDurationSeconds(float baseSeconds, byte jobRow)
    {
        string? jobKey = jobRow switch
        {
            0 => "heist_job_lockpicking_speed_+%",
            1 => "heist_job_brute_force_speed_+%",
            2 => "heist_job_perception_speed_+%",
            3 => "heist_job_demolition_speed_+%",
            4 => "heist_job_counter_thaumaturgy_speed_+%",
            5 => "heist_job_trap_disarmament_speed_+%",
            6 => "heist_job_agility_speed_+%",
            7 => "heist_job_deception_speed_+%",
            8 => "heist_job_engineering_speed_+%",
            _ => null,
        };
        int speedInc = (jobKey is not null ? Get(jobKey) : 0) + Get("heist_contract_objective_completion_time_+%");
        return Math.Clamp(baseSeconds / (float)Math.Max(0.35, (100.0 + speedInc) / 100.0), 0.6f, 6.0f);
    }

    public int DuplicateChancePct(string rewardTypeId)
    {
        int specific = rewardTypeId switch
        {
            "Currency" => Get("heist_chests_double_currency_%") + Get("heist_drops_double_currency_%"),
            "DivinationCards" => Get("heist_chests_double_divination_cards_%"),
            "Essences" => Get("heist_chests_double_essences_%"),
            "Maps" => Get("heist_chests_double_maps_%"),
            "Fragments" => Get("heist_chests_double_map_fragments_%") + Get("heist_chests_double_scarabs_%"),
            "Legion" => Get("heist_chests_double_legion_splinters_%"),
            "Breach" => Get("heist_chests_double_breach_splinters_%"),
            "Delirium" => Get("heist_chests_double_delirium_orbs_and_splinters_%"),
            "Blight" => Get("heist_chests_double_oils_%") + Get("heist_chests_double_blighted_maps_and_catalysts_%"),
            "Metamorphosis" or "Ultimatum" => Get("heist_chests_double_catalysts_%"),
            "Trinkets" => Get("heist_chests_double_jewels_%"),
            _ => 0,
        };
        return Math.Clamp(VinderiDoubleAllPct + specific, 0, 100);
    }

    public int ExtraRewardRollChancePct(string rewardTypeId) => Math.Clamp(rewardTypeId switch
    {
        "Armour" => Get("heist_additional_armour_rewards_from_reward_chests_%"),
        "Weapon" => Get("heist_additional_weapons_rewards_from_reward_chests_%"),
        "Trinkets" => Get("heist_additional_jewellery_rewards_from_reward_chests_%"),
        "Uniques" => Get("heist_additional_uniques_rewards_from_reward_chests_%"),
        "DivinationCards" => Get("heist_additional_divination_rewards_from_reward_chests_%"),
        "Essences" => Get("heist_additional_essences_rewards_from_reward_chests_%"),
        "Gems" => Get("heist_additional_gems_rewards_from_reward_chests_%"),
        "Fossils" => Get("heist_additional_delve_rewards_from_reward_chests_%"),
        "Blight" => Get("heist_additional_blight_rewards_from_reward_chests_%"),
        "Delirium" => Get("heist_additional_delirium_rewards_from_reward_chests_%"),
        "Gold" => Get("heist_additional_gold_rewards_from_reward_chests_%"),
        _ => 0,
    }, 0, 100);

    public int BonusXpPct => Get("heist_contract_npc_experience_gain_+%");
    public int BonusWhakanoRevealChancePct => Math.Clamp(Get("heist_contract_additional_whakano_intelligence_chance_on_completion_%"), 0, 100);
    public int PrimaryTargetValueBonusPct => Get("heist_contract_primary_target_value_+%");
    public int TravelCostDeltaPct => Get("heist_contract_travel_cost_+%") + Get("heist_contract_gang_cost_+%") + Get("heist_contract_npc_cost_+%");
    public int QuantityPct => Get("heist_item_quantity_+%") + Get("map_item_drop_quantity_+%");
    public int RarityPct => Get("heist_item_rarity_+%") + Get("map_item_drop_rarity_+%");

    /// <summary>Applies all 21 Thief's Trinket currency upgrade conversions to a currency item id.</summary>
    public string ApplyTrinketCurrencyConversion(string currencyId, Random rng)
    {
        bool Roll(string stat) => Get(stat) is int pct and > 0 && rng.Next(100) < pct;
        return currencyId switch
        {
            "Metadata/Items/Currency/CurrencyRerollRare" => // Chaos Orb
                Roll("heist_currency_chaos_drops_as_divine_%") ? "Metadata/Items/Currency/CurrencyModValues"
                : Roll("heist_currency_chaos_drops_as_exalted_%") ? "Metadata/Items/Currency/CurrencyAddModToRare"
                : Roll("heist_currency_chaos_drops_as_ancient_%") ? "Metadata/Items/Currency/CurrencyAncientOrb"
                : currencyId,
            "Metadata/Items/Currency/CurrencyUpgradeMagicToRare" => // Regal Orb
                Roll("heist_currency_regal_drops_as_divine_%") ? "Metadata/Items/Currency/CurrencyModValues"
                : Roll("heist_currency_regal_drops_as_exalted_%") ? "Metadata/Items/Currency/CurrencyAddModToRare"
                : Roll("heist_currency_regal_drops_as_ancient_%") ? "Metadata/Items/Currency/CurrencyAncientOrb"
                : currencyId,
            "Metadata/Items/Currency/CurrencyRerollMagic" => // Orb of Alteration
                Roll("heist_currency_alteration_drops_as_regal_%") ? "Metadata/Items/Currency/CurrencyUpgradeMagicToRare"
                : Roll("heist_currency_alteration_drops_as_chaos_%") ? "Metadata/Items/Currency/CurrencyRerollRare"
                : Roll("heist_currency_alteration_drops_as_alchemy_%") ? "Metadata/Items/Currency/CurrencyUpgradeToRare"
                : currencyId,
            "Metadata/Items/Currency/CurrencyAddModToMagic" => // Orb of Augmentation
                Roll("heist_currency_augmentation_drops_as_regal_%") ? "Metadata/Items/Currency/CurrencyUpgradeMagicToRare"
                : Roll("heist_currency_augmentation_drops_as_chaos_%") ? "Metadata/Items/Currency/CurrencyRerollRare"
                : Roll("heist_currency_augmentation_drops_as_alchemy_%") ? "Metadata/Items/Currency/CurrencyUpgradeToRare"
                : currencyId,
            "Metadata/Items/Currency/CurrencyUpgradeToMagic" => // Orb of Transmutation
                Roll("heist_currency_transmutation_drops_as_chaos_%") ? "Metadata/Items/Currency/CurrencyRerollRare"
                : Roll("heist_currency_transmutation_drops_as_alchemy_%") ? "Metadata/Items/Currency/CurrencyUpgradeToRare"
                : currencyId,
            "Metadata/Items/Currency/CurrencyConvertToNormal" => // Orb of Scouring
                Roll("heist_currency_scouring_drops_as_annulment_%") ? "Metadata/Items/Currency/CurrencyRemoveMod"
                : Roll("heist_currency_scouring_drops_as_regret_%") ? "Metadata/Items/Currency/CurrencyPassiveRefund"
                : currencyId,
            "Metadata/Items/Currency/CurrencyPassiveRefund" => // Orb of Regret
                Roll("heist_currency_regret_drops_as_annulment_%") ? "Metadata/Items/Currency/CurrencyRemoveMod"
                : currencyId,
            "Metadata/Items/Currency/CurrencyRerollSocketColours" => // Chromatic
                Roll("heist_currency_chromatic_drops_as_fusing_%") ? "Metadata/Items/Currency/CurrencyRerollSocketLinks"
                : Roll("heist_currency_chromatic_drops_as_jewellers_%") ? "Metadata/Items/Currency/CurrencyRerollSocketNumbers"
                : currencyId,
            "Metadata/Items/Currency/CurrencyRerollSocketNumbers" => // Jeweller's
                Roll("heist_currency_jewellers_drops_as_fusing_%") ? "Metadata/Items/Currency/CurrencyRerollSocketLinks"
                : Roll("heist_currency_jewellers_drops_as_chromatic_%") ? "Metadata/Items/Currency/CurrencyRerollSocketColours"
                : currencyId,
            "Metadata/Items/Currency/CurrencyRerollSocketLinks" => // Fusing
                Roll("heist_currency_fusing_drops_as_chromatic_%") ? "Metadata/Items/Currency/CurrencyRerollSocketColours"
                : currencyId,
            _ => currencyId,
        };
    }

    /// <summary>Applies Rogue Weapon auras and Huck's combat aura to the player while inside a Heist mission.</summary>
    public void ApplyPlayerCombatStats(StatSheet sheet, bool escaping)
    {
        if (HasHuck)
        {
            sheet.Add(Stat.DamagePlusPct, 25);
            sheet.Add(Stat.AttackSpeedPlusPct, 15);
            sheet.Add(Stat.BaseCastSpeedPlusPct, 15);
            sheet.Add(Stat.BaseMovementVelocityPlusPct, 15);
        }

        // Rogue Weapon auras (approximate level-scaled aura bonuses while crew accompanies you in Heist).
        void Aura(string key, Action<int> apply) { if (Get(key) is int lvl and > 0) apply(lvl); }
        Aura("heist_npc_uses_level_x_haste_aura", l => { sheet.Add(Stat.AttackSpeedPlusPct, 10 + l / 2); sheet.Add(Stat.BaseCastSpeedPlusPct, 10 + l / 2); sheet.Add(Stat.BaseMovementVelocityPlusPct, 6 + l / 4); });
        Aura("heist_npc_uses_level_x_determination_aura", l => { sheet.Add(Stat.PhysicalDamageReductionRating, 250 + l * 85); sheet.Add(Stat.PhysicalDamageReductionRatingPlusPct, 25 + l); });
        Aura("heist_npc_uses_level_x_grace_aura", l => { sheet.Add(Stat.EvasionRating, 250 + l * 85); sheet.Add(Stat.EvasionRatingPlusPct, 25 + l); });
        Aura("heist_npc_uses_level_x_discipline_aura", l => sheet.Add(Stat.BaseMaximumEnergyShield, 45 + l * 10));
        Aura("heist_npc_uses_level_x_hatred_aura", l => sheet.Add(Stat.PhysicalDamagePctToAddAsCold, 12 + l / 2));
        Aura("heist_npc_uses_level_x_wrath_aura", l => { sheet.Add(Stat.AttackMinimumAddedLightningDamage, 8 + l); sheet.Add(Stat.AttackMaximumAddedLightningDamage, 60 + l * 10); });
        Aura("heist_npc_uses_level_x_anger_aura", l => { sheet.Add(Stat.GlobalMinimumAddedFireDamage, 15 + l * 4); sheet.Add(Stat.GlobalMaximumAddedFireDamage, 25 + l * 6); });
        Aura("heist_npc_uses_level_x_zealotry_aura", l => { sheet.Add(Stat.SpellDamagePlusPct, 15 + l); sheet.Add(Stat.SpellCriticalStrikeChancePlusPct, 20 + l * 2); });
        Aura("heist_npc_uses_level_x_malevolence_aura", l => sheet.Add(Stat.DamageOverTimePlusPct, 15 + l));
        Aura("heist_npc_uses_level_x_pride_aura", l => sheet.Add(Stat.PhysicalDamagePlusPct, 20 + l));
        Aura("heist_npc_uses_level_x_fire_resist_aura", l => sheet.Add(Stat.BaseFireDamageResistancePct, 15 + l));
        Aura("heist_npc_uses_level_x_cold_resist_aura", l => sheet.Add(Stat.BaseColdDamageResistancePct, 15 + l));
        Aura("heist_npc_uses_level_x_lightning_resist_aura", l => sheet.Add(Stat.BaseLightningDamageResistancePct, 15 + l));

        if (!escaping)
        {
            if (Get("damage_+%_while_not_escaping_heist") is int d and > 0) sheet.Add(Stat.DamagePlusPct, d);
            if (Get("movement_speed_+%_while_not_escaping_heist") is int ms and > 0) sheet.Add(Stat.BaseMovementVelocityPlusPct, ms);
            if (Get("critical_strike_chance_+%_while_not_escaping_heist") is int cc and > 0) sheet.Add(Stat.CriticalStrikeChancePlusPct, cc);
            if (Get("critical_strike_multiplier_+_while_not_escaping_heist") is int cm and > 0) sheet.Add(Stat.BaseCriticalStrikeMultiplierPlus, cm);
        }
        if (Get("player_and_minion_life_regeneration_rate_per_minute_%") is int lreg and > 0)
            sheet.Add(Stat.LifeRegenerationRatePerMinutePct, lreg);
        if (Get("player_and_minion_mana_regeneration_rate_+%") is int mreg and > 0)
            sheet.Add(Stat.ManaRegenerationRatePlusPct, mreg);
    }
}
