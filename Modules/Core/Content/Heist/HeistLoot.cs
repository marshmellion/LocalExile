using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Storage;

namespace GameServer.Modules.Heist;

/// <summary>
/// Accurate Heist reward-chest loot roller (all 28 <c>HeistChestRewardTypes</c> + Trinket/Brooch/Vinderi modifiers)
/// and Grand Heist Curio Display Case generator backed by <c>world.db</c> <c>heist_curio_rewards</c>
/// (all 103 Replica Uniques, Experimented Bases, Enchanted Armaments, Tailoring/Tempering Orbs, Thief's Trinkets,
/// Curio-exclusive Uniques, Currency stacks, and Scarabs).
/// </summary>
public static class HeistLoot
{
    public sealed record CurioCaseOffer(string Label, string Category, Item Item, ItemCatalog.BaseType BaseType);

    static readonly (string Id, int Weight, int MinStack, int MaxStack)[] CurrencyPool =
    [
        ("Metadata/Items/Currency/CurrencyRerollMagic", 240, 2, 6),          // Alteration
        ("Metadata/Items/Currency/CurrencyAddModToMagic", 180, 2, 5),        // Augmentation
        ("Metadata/Items/Currency/CurrencyUpgradeToMagic", 160, 2, 6),       // Transmutation
        ("Metadata/Items/Currency/CurrencyRerollSocketColours", 190, 2, 5),  // Chromatic
        ("Metadata/Items/Currency/CurrencyRerollSocketNumbers", 180, 2, 5),  // Jeweller's
        ("Metadata/Items/Currency/CurrencyRerollSocketLinks", 160, 1, 4),    // Fusing
        ("Metadata/Items/Currency/CurrencyUpgradeToRare", 150, 1, 3),        // Alchemy
        ("Metadata/Items/Currency/CurrencyRerollRare", 190, 1, 4),           // Chaos
        ("Metadata/Items/Currency/CurrencyConvertToNormal", 110, 1, 3),      // Scouring
        ("Metadata/Items/Currency/CurrencyPassiveRefund", 95, 1, 3),         // Regret
        ("Metadata/Items/Currency/CurrencyUpgradeMagicToRare", 90, 1, 3),    // Regal
        ("Metadata/Items/Currency/CurrencyCorrupt", 85, 1, 3),               // Vaal
        ("Metadata/Items/Currency/CurrencyGemQuality", 70, 1, 2),            // GCP
        ("Metadata/Items/Currency/CurrencyMapQuality", 90, 2, 4),            // Chisel
        ("Metadata/Items/Currency/CurrencyFlaskQuality", 75, 1, 3),          // Glassblower's
        ("Metadata/Items/Currency/CurrencyRerollImplicit", 55, 1, 2),        // Blessed
        ("Metadata/Items/Currency/CurrencyRemoveMod", 30, 1, 1),             // Annulment
        ("Metadata/Items/Currency/CurrencyAddModToRare", 26, 1, 1),          // Exalted
        ("Metadata/Items/Currency/CurrencyModValues", 22, 1, 1),             // Divine
        ("Metadata/Items/Currency/CurrencyAncientOrb", 18, 1, 1),            // Ancient
    ];

    static readonly Dictionary<string, (string Id, int Min, int Max)> CurioCurrencyByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Blessed Orb"] = ("Metadata/Items/Currency/CurrencyRerollImplicit", 2, 6),
        ["Cartographer's Chisel"] = ("Metadata/Items/Currency/CurrencyMapQuality", 5, 15),
        ["Chaos Orb"] = ("Metadata/Items/Currency/CurrencyRerollRare", 5, 20),
        ["Enkindling Orb"] = ("Metadata/Items/Currency/CurrencyFlaskEnchantment", 2, 6),
        ["Gemcutter's Prism"] = ("Metadata/Items/Currency/CurrencyGemQuality", 3, 10),
        ["Instilling Orb"] = ("Metadata/Items/Currency/CurrencyFlaskTriggerEnchantment", 2, 6),
        ["Orb of Binding"] = ("Metadata/Items/Currency/CurrencyUpgradeToRareAndSetSockets", 4, 12),
        ["Orb of Horizons"] = ("Metadata/Items/Currency/CurrencyRerollMapType", 3, 10),
        ["Orb of Regret"] = ("Metadata/Items/Currency/CurrencyPassiveRefund", 4, 12),
        ["Orb of Scouring"] = ("Metadata/Items/Currency/CurrencyConvertToNormal", 5, 15),
        ["Orb of Unmaking"] = ("Metadata/Items/Currency/CurrencyAtlasPassiveRefund", 3, 10),
        ["Regal Orb"] = ("Metadata/Items/Currency/CurrencyUpgradeMagicToRare", 3, 10),
        ["Vaal Orb"] = ("Metadata/Items/Currency/CurrencyCorrupt", 4, 12),
        ["Tailoring Orb"] = ("Metadata/Items/Currency/CurrencyHeistArmourEnchant", 1, 1),
        ["Tempering Orb"] = ("Metadata/Items/Currency/CurrencyHeistWeaponEnchant", 1, 1),
        ["Divine Orb"] = ("Metadata/Items/Currency/CurrencyModValues", 1, 3),
        ["Exalted Orb"] = ("Metadata/Items/Currency/CurrencyAddModToRare", 1, 4),
        ["Orb of Annulment"] = ("Metadata/Items/Currency/CurrencyRemoveMod", 1, 4),
        ["Sacred Orb"] = ("Metadata/Items/Currency/CurrencyRerollDefences", 1, 2),
    };

    /// <summary>Rolls Contraband loot for a Heist small chest or large Reward Room chest.</summary>
    public static List<ItemDrops.Drop> RollChestLoot(
        Player player,
        string rewardTypeId,
        bool isLargeRewardChest,
        int areaLevel,
        HeistModifiers mods,
        Random rng)
    {
        var catalog = ItemsFor(player);
        var rolls = RollsFor(player);
        var uniques = UniquesFor(player);
        int level = Math.Clamp(areaLevel, 45, 84);
        var result = new List<ItemDrops.Drop>();

        double quantScale = Math.Max(0.5, (100.0 + mods.QuantityPct) / 100.0);
        int baseRolls = isLargeRewardChest ? rng.Next(4, 7) : rng.Next(2, 4);
        int totalRolls = Math.Clamp((int)Math.Round(baseRolls * quantScale), 1, 12);
        if (mods.ExtraRewardRollChancePct(rewardTypeId) is int extraPct and > 0 && rng.Next(100) < extraPct)
            totalRolls += isLargeRewardChest ? 2 : 1;

        for (int i = 0; i < totalRolls; i++)
            AddCategoryDrop(result, catalog, rolls, uniques, rewardTypeId, level, mods, rng);

        // Small chance for Rogue Equipment or Contracts from chests.
        if (rng.Next(100) < (isLargeRewardChest ? 18 : 8)
            && HeistItems.BuildRogueEquipment(catalog, rolls, level, rng) is { } gear
            && catalog.ByHash(gear.TypeHash) is { } gType)
            result.Add(new(gear, gType));

        // Rogue's Markers from chests (doubled by heist_coins_from_world_chests_double_%).
        if (catalog.Find(HeistTables.HeistCoinPath) is { Supported: true } coinType && rng.Next(100) < (isLargeRewardChest ? 70 : 45))
        {
            int coins = (isLargeRewardChest ? rng.Next(45, 110) : rng.Next(18, 50)) + Math.Max(0, level - 50) * 2;
            if (mods.Get("heist_coins_from_world_chests_double_%") is int dbl and > 0 && rng.Next(100) < dbl)
                coins *= 2;
            result.Add(new(ItemCatalog.Create(coinType) with { StackSize = (ushort)Math.Clamp(coins, 1, coinType.MaxStack) }, coinType));
        }

        // Vinderi + Brooch category duplication.
        int dupChance = mods.DuplicateChancePct(rewardTypeId);
        if (dupChance > 0 && rng.Next(100) < dupChance)
        {
            int originalCount = result.Count;
            for (int i = 0; i < originalCount; i++)
                result.Add(result[i]);
        }

        // Mark all chest drops as Contraband!
        for (int i = 0; i < result.Count; i++)
            result[i] = result[i] with { Item = HeistItems.MarkContraband(result[i].Item) };

        return result;
    }

    static void AddCategoryDrop(
        List<ItemDrops.Drop> drops,
        ItemCatalog catalog,
        ItemRolls rolls,
        UniqueCatalog uniques,
        string rewardTypeId,
        int level,
        HeistModifiers mods,
        Random rng)
    {
        switch (rewardTypeId)
        {
            case "Currency":
            case "Harbinger":
                AddCurrency(drops, catalog, mods, rng);
                break;
            case "DivinationCards":
                AddByClass(drops, catalog, "DivinationCard", level, rng);
                break;
            case "Essences":
                AddMatching(drops, catalog, t => t.Id.Contains("CurrencyEssence", StringComparison.OrdinalIgnoreCase), level, rng);
                break;
            case "Fossils":
                AddMatching(drops, catalog, t => t.Id.Contains("DelveStackableSocketableCurrency", StringComparison.OrdinalIgnoreCase)
                    || t.Class == "DelveSocketableCurrency" || t.Class == "DelveStackableSocketableCurrency", level, rng);
                break;
            case "Delirium":
                AddMatching(drops, catalog, t => t.Id.Contains("Affliction", StringComparison.OrdinalIgnoreCase)
                    || t.Id.Contains("Delirium", StringComparison.OrdinalIgnoreCase), level, rng);
                break;
            case "Blight":
                AddMatching(drops, catalog, t => t.Id.Contains("Oil", StringComparison.OrdinalIgnoreCase) && t.Class == "StackableCurrency", level, rng);
                break;
            case "Legion":
                AddMatching(drops, catalog, t => t.Id.Contains("LegionSplinter", StringComparison.OrdinalIgnoreCase)
                    || t.Id.Contains("LegionFragment", StringComparison.OrdinalIgnoreCase), level, rng);
                break;
            case "Breach":
                AddMatching(drops, catalog, t => t.Id.Contains("BreachFragment", StringComparison.OrdinalIgnoreCase)
                    || t.Id.Contains("BreachBlessing", StringComparison.OrdinalIgnoreCase), level, rng);
                break;
            case "Fragments":
                AddMatching(drops, catalog, t => t.Class == "MapFragment" && !t.Id.Contains("Quest", StringComparison.OrdinalIgnoreCase), level, rng);
                break;
            case "Maps":
                AddMatching(drops, catalog, t => t.Class == "Map" && t.DropLevel <= level + 2, level, rng);
                break;
            case "Gems":
                AddGem(drops, catalog, level, rng);
                break;
            case "Uniques":
                AddUnique(drops, catalog, uniques, level, rng);
                break;
            case "Gold":
                if (catalog.Find("Metadata/Items/Currency/CurrencyGold") is { Supported: true } gold)
                    drops.Add(new(ItemCatalog.Create(gold) with { StackSize = (ushort)Math.Clamp(rng.Next(250, 950) + level * 12, 50, 50000) }, gold));
                else AddCurrency(drops, catalog, mods, rng);
                break;
            case "Armour":
                AddEquipment(drops, catalog, rolls, uniques, t => t.Class is "Body Armour" or "Helmet" or "Gloves" or "Boots" or "Shield", level, mods, rng);
                break;
            case "Weapon":
                AddEquipment(drops, catalog, rolls, uniques, t => t.Class is "Claw" or "Dagger" or "Wand" or "One Hand Sword" or "Two Hand Sword"
                    or "One Hand Axe" or "Two Hand Axe" or "One Hand Mace" or "Two Hand Mace" or "Bow" or "Staff" or "Warstaff" or "Sceptre" or "Rune Dagger", level, mods, rng);
                break;
            case "Trinkets": // Accessories (Rings, Amulets, Belts, Jewels)
                AddEquipment(drops, catalog, rolls, uniques, t => t.Class is "Ring" or "Amulet" or "Belt" or "Jewel", level, mods, rng);
                break;
            default: // Generic / Metamorphosis / Ultimatum / Talismans
                if (rng.Next(100) < 45) AddCurrency(drops, catalog, mods, rng);
                else if (rng.Next(100) < 25) AddByClass(drops, catalog, "DivinationCard", level, rng);
                else AddEquipment(drops, catalog, rolls, uniques, t => t.Class is "Ring" or "Amulet" or "Belt" or "Body Armour" or "Helmet" or "Gloves" or "Boots", level, mods, rng);
                break;
        }
    }

    static void AddCurrency(List<ItemDrops.Drop> drops, ItemCatalog catalog, HeistModifiers mods, Random rng)
    {
        int totalWeight = CurrencyPool.Sum(c => c.Weight);
        int draw = rng.Next(totalWeight);
        var chosen = CurrencyPool[^1];
        foreach (var entry in CurrencyPool)
            if ((draw -= entry.Weight) < 0) { chosen = entry; break; }

        string finalId = mods.ApplyTrinketCurrencyConversion(chosen.Id, rng);
        if (catalog.Find(finalId) is not { Supported: true } type)
            type = catalog.Find(chosen.Id);
        if (type is not { Supported: true }) return;

        int stack = finalId != chosen.Id && finalId is "Metadata/Items/Currency/CurrencyModValues" or "Metadata/Items/Currency/CurrencyAddModToRare" or "Metadata/Items/Currency/CurrencyAncientOrb"
            ? 1
            : rng.Next(chosen.MinStack, chosen.MaxStack + 1);
        drops.Add(new(ItemCatalog.Create(type) with { StackSize = (ushort)Math.Clamp(stack, 1, Math.Max(1, (int)type.MaxStack)) }, type));
    }

    static void AddByClass(List<ItemDrops.Drop> drops, ItemCatalog catalog, string cls, int level, Random rng) =>
        AddMatching(drops, catalog, t => t.Class == cls, level, rng);

    static void AddMatching(List<ItemDrops.Drop> drops, ItemCatalog catalog, Func<ItemCatalog.BaseType, bool> predicate, int level, Random rng)
    {
        var pool = catalog.All.Where(t => t.Supported && t.DropLevel <= level + 4 && predicate(t)).ToArray();
        if (pool.Length == 0) return;
        var type = pool[rng.Next(pool.Length)];
        drops.Add(new(ItemCatalog.Create(type) with { ItemLevel = (byte)level }, type));
    }

    static void AddGem(List<ItemDrops.Drop> drops, ItemCatalog catalog, int level, Random rng)
    {
        var pool = catalog.All.Where(t => t.Supported && t.Class is "Active Skill Gem" or "Support Skill Gem" && t.DropLevel <= level).ToArray();
        if (pool.Length == 0) return;
        var type = pool[rng.Next(pool.Length)];
        byte quality = (byte)(rng.Next(100) < 60 ? rng.Next(8, 21) : 0);
        drops.Add(new(ItemCatalog.Create(type) with { ItemLevel = (byte)level, Quality = quality }, type));
    }

    static void AddUnique(List<ItemDrops.Drop> drops, ItemCatalog catalog, UniqueCatalog uniques, int level, Random rng)
    {
        var defs = GameDataCatalog.Uniques
            .Where(u => !u.Name.StartsWith("Replica ", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (defs.Length == 0) return;
        for (int tries = 0; tries < 10; tries++)
        {
            var def = defs[rng.Next(defs.Length)];
            if (uniques.Create(def, rng) is { } uq && catalog.ByHash(uq.TypeHash) is { Supported: true } type)
            {
                drops.Add(new(uq with { ItemLevel = (byte)level, Identified = false }, type));
                return;
            }
        }
    }

    static void AddEquipment(
        List<ItemDrops.Drop> drops,
        ItemCatalog catalog,
        ItemRolls rolls,
        UniqueCatalog uniques,
        Func<ItemCatalog.BaseType, bool> predicate,
        int level,
        HeistModifiers mods,
        Random rng)
    {
        // Thief's Trinket: heist_chests_unique_rarity_% chance for a Unique!
        int uniqueChance = Math.Clamp(6 + mods.Get("heist_chests_unique_rarity_%"), 0, 50);
        if (rng.Next(100) < uniqueChance)
        {
            AddUnique(drops, catalog, uniques, level, rng);
            return;
        }

        var pool = catalog.All.Where(t => t.Supported && t.DropLevel <= level && t.DropLevel >= Math.Max(1, level - 25) && predicate(t)).ToArray();
        if (pool.Length == 0) pool = catalog.All.Where(t => t.Supported && predicate(t)).ToArray();
        if (pool.Length == 0) return;
        var type = pool[rng.Next(pool.Length)];
        var item = ItemCatalog.Create(type) with { ItemLevel = (byte)level };
        item = rolls.Roll(item, ItemRarity.Rare, rng);

        // Apply Thief's Trinket item modifiers!
        bool identified = mods.Get("heist_items_drop_identified_%") is int idPct and > 0 && rng.Next(100) < idPct;
        bool corrupted = mods.Get("heist_items_drop_corrupted_%") is int corPct and > 0 && rng.Next(100) < corPct;
        var influences = item.Influences;
        if (mods.Get("heist_items_have_shaper_influence_%") is int shPct and > 0 && rng.Next(100) < shPct)
            influences |= ItemInfluence.Shaper;
        if (mods.Get("heist_items_have_elder_influence_%") is int elPct and > 0 && rng.Next(100) < elPct)
            influences |= ItemInfluence.Elder;

        item = item with { Identified = identified, Corrupted = corrupted, Influences = influences };

        if (type.Components.Contains("Sockets") && item.Sockets.Count > 0)
        {
            if (mods.Get("heist_items_have_one_additional_socket_%") is int socPct and > 0 && rng.Next(100) < socPct && item.Sockets.Count < 6)
                item = item with { Sockets = [.. item.Sockets, new ItemSocket(SocketColour.Red)] };
            if (mods.Get("heist_items_are_fully_linked_%") is int linkPct and > 0 && rng.Next(100) < linkPct && item.Sockets.Count >= 2)
                item = item with { Links = [(byte)item.Sockets.Count] };
        }

        drops.Add(new(item, type));
    }

    // ---- Grand Heist Curio Display Cases (world.db heist_curio_rewards) ---------------------------------------------

    /// <summary>
    /// Rolls 5 distinct Grand Heist Curio Display Case rewards using <c>world.db</c> <c>heist_curio_rewards</c>
    /// weights (all 103 Replica Uniques, Experimented Bases, Enchanted Armaments, Tailoring/Tempering Orbs,
    /// Thief's Trinkets, Curio-exclusive Uniques, Rare/Common Currency stacks, and Scarabs), honoring any
    /// Blueprint Reward Implicits (<c>HeistBlueprintRewardAlways*</c>).
    /// </summary>
    public static List<CurioCaseOffer> RollCurioDisplayCases(
        Player player,
        Item? blueprintItem,
        int areaLevel,
        Random rng,
        int count = 5)
    {
        var catalog = ItemsFor(player);
        var rolls = RollsFor(player);
        var uniques = UniquesFor(player);
        int level = Math.Clamp(areaLevel, 68, 84);

        // Check Blueprint Reward Implicits (e.g. "Heist Targets are always Replica Uniques / Experimented Bases / Trinkets").
        Func<GameDataStore.HeistCurioRewardRow, bool>? filter = null;
        if (blueprintItem is not null)
        {
            foreach (var mod in blueprintItem.Mods)
            {
                if (catalog.Mods.ByHash(mod.Hash) is not { } def) continue;
                foreach (var st in def.Stats)
                {
                    if (st.Id == Stat.HeistBlueprintRewardAlwaysUnique)
                        filter = r => r.Category is "Replica Unique" or "Curio Replacement";
                    else if (st.Id == Stat.HeistBlueprintRewardAlwaysExperimented)
                        filter = r => r.Category.StartsWith("Experimented Base", StringComparison.OrdinalIgnoreCase);
                    else if (st.Id == Stat.HeistBlueprintRewardAlwaysEnchantedEquipment)
                        filter = r => r.Category == "Enchant";
                    else if (st.Id == Stat.HeistBlueprintRewardAlwaysCurrencyOrScarab)
                        filter = r => r.Category is "Rare currency" or "Common currency stack" or "Heist exclusive currency" or "Scarab (stack of 1)";
                    else if (st.Id == Stat.HeistBlueprintRewardAlwaysTrinket)
                        filter = r => r.Category == "Trinket";
                }
            }
        }

        var rows = HeistTables.CurioRewards;
        if (filter is not null)
        {
            var filtered = rows.Where(filter).ToList();
            if (filtered.Count > 0) rows = filtered;
        }

        var offers = new List<CurioCaseOffer>(count);
        var usedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Ensure at least 1 Replica Unique or Experimented Base appears when using the default unified pool so runs feel iconic!
        if (filter is null && rows.Count > 0)
        {
            var iconicPool = rows.Where(r => r.Category is "Replica Unique" or "Experimented Base - Jewellery" or "Experimented Base - Weapon" or "Experimented Base - Shield" or "Curio Replacement" or "Heist exclusive currency").ToList();
            if (iconicPool.Count > 0 && TryBuildCurioOffer(PickWeighted(iconicPool, rng), catalog, rolls, uniques, level, rng) is { } iconic)
            {
                offers.Add(iconic);
                usedLabels.Add(iconic.Label);
            }
        }

        int totalWeight = rows.Sum(r => Math.Max(1, r.Seen));
        for (int tries = 0; offers.Count < count && tries < 60 && rows.Count > 0; tries++)
        {
            var row = PickWeighted(rows, rng, totalWeight);
            if (TryBuildCurioOffer(row, catalog, rolls, uniques, level, rng) is not { } offer) continue;
            if (!usedLabels.Add(offer.Label) && tries < 40) continue;
            offers.Add(offer);
        }

        // Fallback if world.db curio table wasn't loaded (e.g. minimal unit test): guarantee valid Replica/Trinket/Currency offers.
        while (offers.Count < count)
        {
            if (HeistItems.BuildTrinket(catalog, rolls, level, rng) is { } tr && catalog.ByHash(tr.TypeHash) is { } tType)
                offers.Add(new($"Thief's Trinket #{offers.Count + 1}", "Trinket", tr, tType));
            else break;
        }

        if (GameEvents.HeistCurioRoll.Any)
        {
            var mutable = offers.Select(o => new HeistCurioEntry(o.Label, o.Category, o.Item, o.BaseType)).ToList();
            GameEvents.RunHeistCurioRoll(new(player, blueprintItem, level, rng, mutable));
            return [.. mutable.Select(e => new CurioCaseOffer(e.Label, e.Category, e.Item, e.Type))];
        }

        return offers;
    }

    static GameDataStore.HeistCurioRewardRow PickWeighted(IReadOnlyList<GameDataStore.HeistCurioRewardRow> rows, Random rng, int? knownTotal = null)
    {
        int total = knownTotal ?? rows.Sum(r => Math.Max(1, r.Seen));
        int draw = rng.Next(Math.Max(1, total));
        foreach (var r in rows)
            if ((draw -= Math.Max(1, r.Seen)) < 0) return r;
        return rows[^1];
    }

    static CurioCaseOffer? TryBuildCurioOffer(
        GameDataStore.HeistCurioRewardRow row,
        ItemCatalog catalog,
        ItemRolls rolls,
        UniqueCatalog uniques,
        int level,
        Random rng)
    {
        switch (row.Category)
        {
            case "Replica Unique":
            {
                string fullName = row.Name.StartsWith("Replica ", StringComparison.OrdinalIgnoreCase) ? row.Name : "Replica " + row.Name;
                if (uniques.Create(fullName, rng) is { } uq && catalog.ByHash(uq.TypeHash) is { Supported: true } type)
                    return new(fullName, "Replica Unique", uq with { ItemLevel = (byte)level, Identified = true }, type);
                return null;
            }
            case "Curio Replacement":
            {
                if (uniques.Create(row.Name, rng) is { } uq && catalog.ByHash(uq.TypeHash) is { Supported: true } type)
                    return new(row.Name, "Heist Unique", uq with { ItemLevel = (byte)level, Identified = true }, type);
                return null;
            }
            case "Experimented Base - Jewellery":
            case "Experimented Base - Shield":
            case "Experimented Base - Weapon":
            {
                var type = catalog.All.FirstOrDefault(t => t.Supported && t.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
                if (type is null) return null;
                var item = ItemCatalog.Create(type) with { ItemLevel = (byte)level };
                item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = true };
                return new($"{type.Name} (Experimented Base)", row.Category, item, type);
            }
            case "Trinket":
            {
                if (HeistItems.BuildTrinket(catalog, rolls, level, rng) is { } tr && catalog.ByHash(tr.TypeHash) is { } type)
                    return new("Thief's Trinket", "Trinket", tr, type);
                return null;
            }
            case "Enchant":
            {
                bool isWeapon = row.Name.Contains("Weapon", StringComparison.OrdinalIgnoreCase);
                bool multi = row.Name.Contains("Multimod", StringComparison.OrdinalIgnoreCase);
                var bases = catalog.All.Where(t => t.Supported && t.DropLevel >= 60 && t.DropLevel <= level
                    && (isWeapon
                        ? t.Class is "One Hand Sword" or "Two Hand Sword" or "One Hand Axe" or "Two Hand Axe" or "Bow" or "Wand" or "Staff" or "Sceptre" or "Claw" or "Rune Dagger"
                        : t.Class == "Body Armour")).ToArray();
                if (bases.Length == 0) return null;
                var type = bases[rng.Next(bases.Length)];
                var item = ItemCatalog.Create(type) with { ItemLevel = (byte)level };
                item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = true };
                string modPrefix = isWeapon ? "WeaponEnchantmentHeist" : "ArmourEnchantmentHeist";
                var enchPool = catalog.Mods.All.Where(m => m.Id.StartsWith(modPrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (enchPool.Length > 0)
                {
                    int enchCount = multi ? 2 : 1;
                    var mods = item.Mods.ToList();
                    for (int e = 0; e < enchCount; e++)
                        mods.Add(enchPool[rng.Next(enchPool.Length)].Roll(ModSection.Enchant, rng));
                    item = item with { Mods = mods };
                }
                return new($"Enchanted {type.Name}", "Enchanted Equipment", item, type);
            }
            case "Scarab (stack of 1)":
            {
                var scarabs = catalog.All.Where(t => t.Supported && t.Id.Contains("Scarab", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (scarabs.Length == 0) return null;
                var type = scarabs[rng.Next(scarabs.Length)];
                return new(type.Name, "Scarab", ItemCatalog.Create(type), type);
            }
            default:
            {
                if (CurioCurrencyByName.TryGetValue(row.Name, out var spec)
                    && catalog.Find(spec.Id) is { Supported: true } type)
                {
                    int stack = rng.Next(spec.Min, spec.Max + 1);
                    var item = ItemCatalog.Create(type) with { StackSize = (ushort)Math.Clamp(stack, 1, Math.Max(1, (int)type.MaxStack)) };
                    return new(stack > 1 ? $"{stack}x {type.Name}" : type.Name, row.Category, item, type);
                }
                return null;
            }
        }
    }
}
