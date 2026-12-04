using GameServer.Core;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Modules.Heist;

/// <summary>
/// Factories for Heist Contracts, Blueprints, Rogue Equipment, Thief's Trinkets, and Heist Objectives,
/// plus Contraband tagging and Objective Marker value calculation.
/// </summary>
public static class HeistItems
{
    public const string ContrabandKey = "heist_contraband";
    public const string CompletedWingsKey = "heist_wings_done";

    static readonly string[] BlueprintRewardImplicits =
    [
        "HeistBlueprintRewardAlwaysUnique",
        "HeistBlueprintRewardAlwaysExperimented",
        "HeistBlueprintRewardAlwaysEnchanted",
        "HeistBlueprintRewardAlwaysCurrencyScarab",
        "HeistBlueprintRewardAlwaysTrinket",
    ];

    static readonly string[] EquipmentClasses =
    [
        "HeistEquipmentWeapon",
        "HeistEquipmentTool",
        "HeistEquipmentUtility",
        "HeistEquipmentReward",
    ];

    public static bool IsContraband(Item item) =>
        item.ContentData is not null && item.ContentData.TryGetValue(ContrabandKey, out var v) && v == "1";

    public static Item MarkContraband(Item item)
    {
        var data = item.ContentData is { Count: > 0 } existing
            ? new Dictionary<string, string>(existing, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        data[ContrabandKey] = "1";
        return item with { ContentData = data };
    }

    public static Item ClearContraband(Item item)
    {
        if (!IsContraband(item)) return item;
        var data = new Dictionary<string, string>(item.ContentData!, StringComparer.Ordinal);
        data.Remove(ContrabandKey);
        return item with { ContentData = data.Count > 0 ? data : null };
    }

    public static HashSet<int> CompletedWings(Item blueprint)
    {
        var set = new HashSet<int>();
        if (blueprint.ContentData is not null && blueprint.ContentData.TryGetValue(CompletedWingsKey, out var raw))
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part, out int idx)) set.Add(idx);
        return set;
    }

    public static Item MarkWingCompleted(Item blueprint, int wingIndex)
    {
        var done = CompletedWings(blueprint);
        done.Add(wingIndex);
        var data = blueprint.ContentData is { Count: > 0 } existing
            ? new Dictionary<string, string>(existing, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        data[CompletedWingsKey] = string.Join(",", done.OrderBy(i => i));
        return blueprint with { ContentData = data };
    }

    /// <summary>Creates a wire-valid Heist Contract with proper biome job, level, and objective.</summary>
    public static Item? BuildContract(ItemCatalog catalog, ItemRolls rolls, int areaLevel, Random rng,
        ItemCatalog.BaseType? explicitType = null, bool rollRarity = true, byte? forcedJobRow = null)
    {
        int level = Math.Clamp(areaLevel, 45, 83);
        ItemCatalog.BaseType? type = explicitType;
        HeistTables.BiomeInfo? biome = null;

        if (type is not null)
        {
            HeistTables.BiomeByContractBaseRow.TryGetValue(type.Row, out biome);
        }
        else
        {
            var candidates = HeistTables.Biomes
                .Select(b => (Biome: b, Type: catalog.Row(b.ContractBaseRow)))
                .Where(x => x.Type is { Supported: true } && x.Type.DropLevel <= Math.Max(level, 60))
                .ToArray();
            if (candidates.Length == 0) return null;
            var picked = candidates[rng.Next(candidates.Length)];
            biome = picked.Biome;
            type = picked.Type!;
        }

        byte[] allowedJobs = biome is { AllowedJobs.Length: > 0 } ? biome.AllowedJobs : [0];
        byte jobRow = forcedJobRow is byte fj && allowedJobs.Contains(fj)
            ? fj
            : allowedJobs[rng.Next(allowedJobs.Length)];
        int maxJobLevel = Math.Clamp((level - 43) / 9 + 1, 1, 5);
        byte jobLevel = (byte)Math.Clamp(rng.Next(1, maxJobLevel + 1), 1, 5);

        byte objectiveRow = HeistTables.Objectives.Length > 0
            ? HeistTables.Objectives[rng.Next(HeistTables.Objectives.Length)].Row
            : (byte)0;
        uint seed = (uint)rng.NextInt64(1, (long)uint.MaxValue + 1);

        var item = ItemCatalog.Create(type) with
        {
            ItemLevel = (byte)level,
            HeistContract = new HeistContractState(seed, (byte)level, objectiveRow, [new HeistJob(jobRow, jobLevel)]),
        };

        if (rollRarity)
        {
            int r = rng.Next(100);
            if (r < 12) item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = true };
            else if (r < 40) item = rolls.Roll(item, ItemRarity.Magic, rng) with { Identified = true };
        }
        return item;
    }

    /// <summary>Populates a Quest Contract (or repairs a legacy level-1 Quest Contract) using <c>HeistQuestContracts</c> and <c>BaseItemTypes.DropLevel</c>.</summary>
    public static Item PopulateQuestContract(Item item, ItemCatalog.BaseType type, Random rng)
    {
        if (HeistTables.QuestContractByBaseRow.TryGetValue(type.Row, out var qc))
        {
            uint seed = item.HeistContract?.Seed is uint s and > 1
                ? s
                : (uint)rng.NextInt64(1, (long)uint.MaxValue + 1);
            return item with
            {
                ItemLevel = qc.AreaLevel,
                HeistContract = new HeistContractState(seed, qc.AreaLevel, qc.ObjectiveRow, [new HeistJob(qc.JobRow, qc.JobLevel)]),
            };
        }
        byte fallbackLevel = (byte)Math.Clamp(Math.Max((int)type.DropLevel, 45), 45, 83);
        if (item.ItemLevel >= fallbackLevel && item.HeistContract is { AreaLevel: >= 45 })
            return item;
        uint fallbackSeed = item.HeistContract?.Seed is uint fs and > 1
            ? fs
            : (uint)rng.NextInt64(1, (long)uint.MaxValue + 1);
        byte jobRow = HeistTables.BiomeByContractBaseRow.TryGetValue(type.Row, out var b) && b.AllowedJobs.Length > 0
            ? b.AllowedJobs[0]
            : (byte)0;
        byte objRow = item.HeistContract?.ObjectiveRow ?? (HeistTables.Objectives.Length > 0 ? HeistTables.Objectives[0].Row : (byte)0);
        return item with
        {
            ItemLevel = fallbackLevel,
            HeistContract = new HeistContractState(fallbackSeed, fallbackLevel, objRow,
                item.HeistContract is { Jobs.Count: > 0 } existing ? existing.Jobs : [new HeistJob(jobRow, 1)]),
        };
    }

    /// <summary>True when a Quest Contract (or any HeistContract item) has a stale level-1 or missing <see cref="HeistContractState"/>.</summary>
    public static bool NeedsContractRepair(Item item, ItemCatalog.BaseType type)
    {
        if (HeistTables.QuestContractByBaseRow.TryGetValue(type.Row, out var qc))
            return item.ItemLevel < qc.AreaLevel || item.HeistContract is null || item.HeistContract.AreaLevel < qc.AreaLevel;
        if (HeistTables.IsAnyContract(type))
            return item.ItemLevel < 45 || item.HeistContract is null || item.HeistContract.AreaLevel < 45;
        return false;
    }

    /// <summary>Creates a wire-valid Grand Heist Blueprint with 3–4 wings, jobs, reward rooms, and escape routes.</summary>
    public static Item? BuildBlueprint(ItemCatalog catalog, ItemRolls rolls, int areaLevel, bool hardMode, Random rng,
        ItemCatalog.BaseType? explicitType = null, bool fullyRevealed = false, bool bonusSpecialImplicit = false, bool rollRarity = true)
    {
        int level = Math.Clamp(areaLevel, 50, 83);
        ItemCatalog.BaseType? type = explicitType;
        HeistTables.BiomeInfo? biome = null;

        if (type is not null)
        {
            HeistTables.BiomeByBlueprintBaseRow.TryGetValue(type.Row, out biome);
        }
        else
        {
            var candidates = HeistTables.Biomes
                .Select(b => (Biome: b, Type: catalog.Row(b.BlueprintBaseRow)))
                .Where(x => x.Type is { Supported: true })
                .ToArray();
            if (candidates.Length == 0) return null;
            var picked = candidates[rng.Next(candidates.Length)];
            biome = picked.Biome;
            type = picked.Type!;
        }

        if (biome is null || biome.AllowedJobs.Length == 0 || HeistTables.EscapeRoomRow == 0xff) return null;
        var rewardPool = HeistTables.RewardTypes
            .Where(r => r.Row != HeistTables.EscapeRoomRow && r.Row < 128 && r.Weight > 0
                && r.MinLevel <= level && r.MaxLevel >= level
                && (hardMode || !r.Id.StartsWith("HardMode", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (rewardPool.Length == 0) return null;

        int maxJobLevel = Math.Clamp((level - 40) / 10 + 1, 1, 5);
        int wingCount = rng.Next(3, 5);
        var wings = new List<HeistWing>(wingCount);
        for (int w = 0; w < wingCount; w++)
        {
            bool wingRevealed = fullyRevealed || w == 0;
            int jobCount = Math.Min(biome.AllowedJobs.Length, rng.Next(2, 4));
            var pickedJobs = biome.AllowedJobs.OrderBy(_ => rng.Next()).Take(jobCount).ToArray();
            var allowed = rewardPool.Where(r => r.Jobs.Any(j => pickedJobs.Contains(j))).ToArray();
            if (allowed.Length == 0) allowed = rewardPool;

            int totalWeight = allowed.Sum(r => r.Weight);
            int roomCount = rng.Next(3, 7);
            var wingRooms = new List<HeistRoom>(roomCount + 2);
            for (int r = 0; r < roomCount; r++)
            {
                int draw = rng.Next(totalWeight);
                var chosen = allowed[^1];
                foreach (var c in allowed)
                    if ((draw -= c.Weight) < 0) { chosen = c; break; }
                bool roomRevealed = fullyRevealed || (wingRevealed && r < 2);
                wingRooms.Add(new(chosen.Row, roomRevealed));
            }
            wingRooms.Add(new(HeistTables.EscapeRoomRow, fullyRevealed || wingRevealed));
            wingRooms.Add(new(HeistTables.EscapeRoomRow, fullyRevealed));

            wings.Add(new(
                wingRevealed,
                [.. pickedJobs.Select(j => new HeistJob(j, (byte)rng.Next(1, maxJobLevel + 1)))],
                [.. Enumerable.Repeat(InstanceHeist.EmptyRogueSlot, jobCount)],
                wingRooms));
        }

        uint seed = (uint)rng.NextInt64(1, (long)uint.MaxValue + 1);
        var item = ItemCatalog.Create(type) with
        {
            ItemLevel = (byte)level,
            HeistBlueprint = new HeistBlueprintState(seed, (byte)level, 1, false, wings),
        };
        if (rollRarity)
        {
            int r = rng.Next(100);
            if (r < 12) item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = true };
            else if (r < 35) item = rolls.Roll(item, ItemRarity.Magic, rng) with { Identified = true };
        }
        if (bonusSpecialImplicit)
        {
            var implicits = BlueprintRewardImplicits.Select(catalog.Mods.ById).OfType<ModCatalog.Mod>().ToArray();
            if (implicits.Length > 0)
                item = item with { Mods = [.. item.Mods, implicits[rng.Next(implicits.Length)].Roll(ModSection.Implicit, rng)] };
        }
        return item;
    }

    /// <summary>Creates a real Rogue Equipment piece (Weapon, Tool, Cloak, or Brooch) with Domain-23 mods.</summary>
    public static Item? BuildRogueEquipment(ItemCatalog catalog, ItemRolls rolls, int areaLevel, Random rng, string? slotClass = null)
    {
        int level = Math.Clamp(areaLevel, 45, 85);
        var pool = catalog.All
            .Where(t => t.Supported
                && (slotClass is not null ? t.Class == slotClass : EquipmentClasses.Contains(t.Class))
                && !t.Id.Contains("Test", StringComparison.OrdinalIgnoreCase)
                && t.DropLevel <= level + 10)
            .ToArray();
        if (pool.Length == 0) return null;
        var type = pool[rng.Next(pool.Length)];
        var item = ItemCatalog.Create(type) with { ItemLevel = (byte)level };
        var rarity = rng.Next(100) < 40 ? ItemRarity.Rare : ItemRarity.Magic;
        return rolls.Roll(item, rarity, rng) with { Identified = true };
    }

    /// <summary>Creates a corrupted Rare Thief's Trinket with 2–4 real Domain-24 mods.</summary>
    public static Item? BuildTrinket(ItemCatalog catalog, ItemRolls rolls, int areaLevel, Random rng)
    {
        if (catalog.Find(HeistTables.TrinketPath) is not { Supported: true } type) return null;
        int level = Math.Clamp(areaLevel, 68, 85);
        var item = ItemCatalog.Create(type) with { ItemLevel = (byte)level };
        item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = true, Corrupted = true };
        return item;
    }

    /// <summary>Creates a Heist Objective item (e.g. Urn of Farud) for a Contract target.</summary>
    public static Item? BuildObjective(ItemCatalog catalog, byte objectiveRow, int areaLevel, int jobLevel, int bonusValuePct = 0)
    {
        var objInfo = objectiveRow < HeistTables.Objectives.Length
            ? HeistTables.Objectives[objectiveRow]
            : HeistTables.Objectives.FirstOrDefault();
        if (objInfo is null) return null;
        var type = catalog.Row(objInfo.BaseItemTypeRow);
        if (type is not { Supported: true }) return null;
        int level = Math.Clamp(areaLevel, 45, 84);
        short bonus = (short)Math.Clamp(bonusValuePct, -100, 5000);
        return ItemCatalog.Create(type) with
        {
            ItemLevel = (byte)level,
            HeistObjective = new HeistObjectiveState((byte)level, bonus),
            ContentData = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["heist_job_level"] = Math.Clamp(jobLevel, 1, 5).ToString(),
            },
        };
    }

    /// <summary>Calculates the Rogue's Marker payout when fencing a Heist Objective item to Faustus.</summary>
    public static int MarkerSellValue(ItemCatalog catalog, Item item)
    {
        if (catalog.ByHash(item.TypeHash) is not { Class: "HeistObjective" } type) return 0;
        float mult = HeistTables.ObjectiveByBaseRow.TryGetValue(type.Row, out var info) ? info.ValueMulti : 1f;
        int level = item.HeistObjective?.AreaLevel ?? Math.Max((byte)45, item.ItemLevel);
        int bonusPct = item.HeistObjective?.ValueBonus ?? 0;
        int jobLevel = 1;
        if (item.ContentData is not null && item.ContentData.TryGetValue("heist_job_level", out var jl) && int.TryParse(jl, out int parsed))
            jobLevel = Math.Clamp(parsed, 1, 5);

        // Retail scaling: ~400 Markers at lvl 50 up to ~1,800–3,500+ at lvl 83 depending on ValueMulti, job level & Brooch bonus.
        double baseVal = level >= 68
            ? 850.0 + (level - 68) * 75.0
            : 250.0 + Math.Max(0, level - 45) * 26.0;
        double scaled = baseVal * Math.Max(0.5, mult) * (1.0 + HeistTables.ObjectivePricePerJobLevel * (jobLevel - 1));
        scaled *= Math.Max(0.25, (100.0 + bonusPct) / 100.0);
        return Math.Clamp((int)Math.Round(scaled), 100, 25000);
    }

    /// <summary>Travel Marker cost for starting a Contract.</summary>
    public static int ContractTravelCost(int areaLevel, int jobLevel, int costDeltaPct = 0)
    {
        double baseCost = 100 + Math.Max(0, areaLevel - 45) * 14 + jobLevel * 45;
        double scaled = baseCost * Math.Max(0.15, (100.0 + costDeltaPct) / 100.0);
        return Math.Clamp((int)Math.Round(scaled), 25, 3000);
    }
}
