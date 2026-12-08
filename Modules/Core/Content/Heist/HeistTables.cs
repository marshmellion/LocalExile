using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Storage;

namespace GameServer.Modules.Heist;

/// <summary>
/// Static Heist game-data catalog loaded from <c>data/client.db</c> and <c>data/world.db</c> at module load time.
/// </summary>
public static class HeistTables
{
    public const string HeistCoinPath = "Metadata/Items/Heist/HeistCoin";
    public const string TrinketPath = "Metadata/Items/Trinkets/Trinket1";
    public const string WhakanoNpcId = "Metadata/NPC/League/Heist/Barber";
    public const string HeistHubId = "HeistHub";
    public const string HeistHubEndlessId = "HeistHubEndless";
    public const string HeistPluginId = "HeistPlugin";
    public const string RunStateKey = "Heist.Run";

    /// <summary>Player inventory rows from <c>Inventories.dat</c> (<see cref="InstanceInventories.PlayerDefaults"/>).</summary>
    public const byte ContractMissionRow = 44;
    public const byte FirstNpcEquipmentRow = 45;
    public const byte LastNpcEquipmentRow = 53;
    public const byte TrinketRow = PlayerInventories.Trinket; // 54
    public const byte BlueprintMissionRow = 55;
    public const byte HeistLockerRow = 56;

    /// <summary>League quest flag id for visiting Rogue Harbour (<c>HeistVisitedHub</c>).</summary>
    public const int HeistVisitedHubFlag = 736;

    public sealed record RogueInfo(
        byte Row,
        int NpcRow,
        string Name,
        string AoFile,
        byte[] Jobs,
        byte[] MaxJobLevels,
        int? UnlockLeagueFlag,
        byte EquipmentInventoryRow);

    public sealed record RevealerInfo(byte Row, int NpcRow, int DiscountPct);
    public sealed record EquipmentRequirement(int BaseItemTypeRow, int? RequiredJob, int RequiredLevel);
    public sealed record BlueprintAreaInfo(int BaseRow, int[] Jobs);
    public sealed record BlueprintRewardRoomInfo(int Row, int MinLevel, int MaxLevel, int Weight, HashSet<int> Jobs, bool HardModeOnly);

    public sealed record BiomeInfo(
        byte Row,
        string Id,
        string DisplayName,
        int ContractBaseRow,
        int BlueprintBaseRow,
        byte[] AllowedJobs,
        string FallbackAreaId,
        string PathChestType);

    public sealed record ObjectiveInfo(byte Row, int BaseItemTypeRow, float ValueMulti, string Client);

    public sealed record RewardTypeInfo(
        byte Row,
        string Id,
        string DisplayName,
        string RoomName,
        int MinLevel,
        int MaxLevel,
        int Weight,
        byte[] Jobs);

    public sealed record JobInfo(byte Row, string Id, string Name);

    public sealed record QuestContractInfo(
        int BaseItemTypeRow,
        byte BiomeRow,
        byte ObjectiveRow,
        byte JobRow,
        byte JobLevel,
        byte AreaLevel,
        bool IsQuestItem);

    public static RogueInfo[] Rogues { get; private set; } = [];
    public static RevealerInfo[] Revealers { get; private set; } = [];
    public static Dictionary<(byte Job, byte Level), uint> XpThresholds { get; private set; } = [];
    public static Dictionary<int, EquipmentRequirement> EquipmentByBaseRow { get; private set; } = [];
    public static HashSet<string> MissionAreaIds { get; private set; } = new(StringComparer.Ordinal);
    public static HashSet<ushort> MissionAreaHashes { get; private set; } = [];
    public static byte EscapeRoomRow { get; private set; } = 0xff;
    public static BlueprintAreaInfo[] BlueprintAreas { get; private set; } = [];
    public static BlueprintRewardRoomInfo[] BlueprintRewardRooms { get; private set; } = [];
    public static int[] RogueUnlockFlags { get; private set; } = [];
    public static Dictionary<int, byte> RevealerByNpcRow { get; private set; } = [];

    public static BiomeInfo[] Biomes { get; private set; } = [];
    public static Dictionary<int, BiomeInfo> BiomeByContractBaseRow { get; private set; } = [];
    public static Dictionary<int, BiomeInfo> BiomeByBlueprintBaseRow { get; private set; } = [];
    public static Dictionary<int, QuestContractInfo> QuestContractByBaseRow { get; private set; } = [];
    public static ObjectiveInfo[] Objectives { get; private set; } = [];

    /// <summary>True for both regular Contracts (<c>Class == "HeistContract"</c>) and Quest Contracts (<c>Class == "QuestItem"</c> with <c>HeistContract</c> component).</summary>
    public static bool IsAnyContract(ItemCatalog.BaseType? type) =>
        type is not null && (type.Class == "HeistContract" || type.Components.Contains("HeistContract") || QuestContractByBaseRow.ContainsKey(type.Row));

    public static bool IsQuestContract(ItemCatalog.BaseType? type) =>
        type is not null && (QuestContractByBaseRow.TryGetValue(type.Row, out var q) && q.IsQuestItem
            || type.Id.Contains("/QuestContracts/", StringComparison.OrdinalIgnoreCase) && type.Class == "QuestItem");
    public static Dictionary<int, ObjectiveInfo> ObjectiveByBaseRow { get; private set; } = [];
    public static RewardTypeInfo[] RewardTypes { get; private set; } = [];
    public static Dictionary<byte, RewardTypeInfo> RewardTypeByRow { get; private set; } = [];
    public static JobInfo[] Jobs { get; private set; } = [];
    public static IReadOnlyList<GameDataStore.HeistCurioRewardRow> CurioRewards { get; private set; } = [];

    public static double XpGainBase { get; private set; } = 10.0;
    public static double XpGainGrowth { get; private set; } = 1.06;
    public static double XpGainExtraMaps { get; private set; } = 50.0;
    public static double ObjectivePricePerJobLevel { get; private set; } = 0.10;

    // Matching non-plugin indoor PoE layouts for the 9 Heist biomes (used cleanly until HeistPlugin is ported).
    static readonly (string AreaId, string DisplayName, string PathChest)[] FallbackBiomes =
    [
        ("MapWorldsSilo", "Bunker", "Metadata/Chests/LeagueHeist/MilitaryChests/HeistChestPathMilitary"),
        ("MapWorldsExcavation", "Smuggler's Den", "Metadata/Chests/LeagueHeist/BanditChests/HeistChestPathBandit"),
        ("MapWorldsLaboratory", "Laboratory", "Metadata/Chests/LeagueHeist/ScienceChests/HeistChestPathScience"),
        ("MapWorldsRelicChambers", "Repository", "Metadata/Chests/LeagueHeist/RobotChests/HeistChestPathRobot"),
        ("MapWorldsAcademy", "Prohibited Library", "Metadata/Chests/LeagueHeist/ScienceChests/HeistChestPathScience"),
        ("MapWorldsFoundry", "Tunnels", "Metadata/Chests/LeagueHeist/RobotChests/HeistChestPathRobot"),
        ("MapWorldsToxicSewer", "Underbelly", "Metadata/Chests/LeagueHeist/BanditChests/HeistChestPathBandit"),
        ("MapWorldsCourthouse", "Records Office", "Metadata/Chests/LeagueHeist/MilitaryChests/HeistChestPathMilitary"),
        ("MapWorldsVilla", "Mansion", "Metadata/Chests/LeagueHeist/MilitaryChests/HeistChestPathMilitary"),
    ];

    public static bool IsRogueHarbour(string areaId) =>
        areaId is HeistHubId or HeistHubEndlessId;

    public static bool IsMissionArea(string areaId, ushort hash) =>
        MissionAreaIds.Contains(areaId) || MissionAreaHashes.Contains(hash);

    public static bool IsMissionInstance(Player player) =>
        player.Instance.ContentState.ContainsKey(RunStateKey) || IsMissionArea(player.Layout.Id, player.Layout.Hash);

    public static void LoadGameData()
    {
        var rogues = new List<RogueInfo>(InstanceHeist.RogueCount);
        var unlockFlags = new List<int>();
        foreach (var r in ClientTables.TableOrEmpty("HeistNPCs"))
        {
            if (r.Index >= InstanceHeist.RogueCount) break;
            var jobs = r.Ints("SkillLevel_HeistJobsKeys").Select(j => (byte)Math.Clamp(j, 0, 255)).ToArray();
            var maxLevels = r.Ints("SkillLevel_Values").Select(v => (byte)Math.Clamp(v, 1, 5)).ToArray();
            int rawFlag = r.IntOrNull("__col10") ?? Quests.League.Count + 1;
            int? unlock = rawFlag is > 0 and <= Quests.League.Count ? rawFlag : null;
            if (unlock is int f) unlockFlags.Add(f);
            byte invRow = (byte)(FirstNpcEquipmentRow + r.Index);
            rogues.Add(new(
                (byte)r.Index,
                r.IntOrNull("NPCsKey") ?? -1,
                r.Text("Name") ?? $"Rogue {r.Index}",
                r.Text("AOFile") ?? "",
                jobs,
                maxLevels,
                unlock,
                invRow));
        }
        Rogues = [.. rogues];
        RogueUnlockFlags = [.. unlockFlags.Distinct()];

        var revealers = new List<RevealerInfo>();
        var revByNpc = new Dictionary<int, byte>();
        foreach (var r in ClientTables.TableOrEmpty("HeistRevealingNPCs"))
        {
            int npcRow = r.IntOrNull("NPCsKey") ?? -1;
            int discount = r.Index switch { 1 => 40, 2 => 10, _ => 0 };
            revealers.Add(new((byte)r.Index, npcRow, discount));
            if (npcRow >= 0) revByNpc[npcRow] = (byte)r.Index;
        }
        Revealers = [.. revealers];
        RevealerByNpcRow = revByNpc;

        var xp = new Dictionary<(byte, byte), uint>();
        foreach (var r in ClientTables.TableOrEmpty("HeistJobsExperiencePerLevel"))
        {
            int job = r.IntOrNull("HeistJobsKey") ?? -1;
            int tier = r.IntOrNull("Tier") ?? 0;
            int exp = r.IntOrNull("Experience") ?? 0;
            if (job is >= 0 and <= 255 && tier is >= 1 and <= 5)
                xp[((byte)job, (byte)tier)] = (uint)Math.Max(0, exp);
        }
        XpThresholds = xp;

        var equip = new Dictionary<int, EquipmentRequirement>();
        foreach (var r in ClientTables.TableOrEmpty("HeistEquipment"))
        {
            int baseRow = r.IntOrNull("BaseItemTypesKey") ?? -1;
            if (baseRow < 0) continue;
            equip[baseRow] = new(baseRow, r.IntOrNull("RequiredJob_HeistJobsKey"), r.IntOrNull("RequiredLevel") ?? 0);
        }
        EquipmentByBaseRow = equip;

        var jobsList = new List<JobInfo>();
        foreach (var r in ClientTables.TableOrEmpty("HeistJobs"))
        {
            if (r.Index > byte.MaxValue) break;
            jobsList.Add(new((byte)r.Index, r.Text("Id") ?? $"Job{r.Index}", r.Text("Name") ?? $"Job {r.Index}"));
        }
        Jobs = [.. jobsList];

        byte escape = 0xff;
        var rewardRooms = new List<BlueprintRewardRoomInfo>();
        foreach (var r in ClientTables.TableOrEmpty("HeistChestRewardTypes"))
        {
            string rid = r.Text("Id") ?? "";
            if (rid == "EscapeRoom" && r.Index <= byte.MaxValue) { escape = (byte)r.Index; continue; }
            int weight = r.IntOrNull("Weight") ?? 0;
            if (weight <= 0 || r.Index >= 128) continue;
            rewardRooms.Add(new(r.Index, r.IntOrNull("MinLevel") ?? 0, r.IntOrNull("MaxLevel") ?? 100,
                weight, r.Ints("HeistJobsKey").ToHashSet(),
                rid.StartsWith("HardMode", StringComparison.OrdinalIgnoreCase)));
        }
        EscapeRoomRow = escape;
        BlueprintRewardRooms = [.. rewardRooms];

        var rewardsList = new List<RewardTypeInfo>();
        var rewardsByRow = new Dictionary<byte, RewardTypeInfo>();
        foreach (var r in ClientTables.TableOrEmpty("HeistChestRewardTypes"))
        {
            if (r.Index > byte.MaxValue) break;
            string rid = r.Text("Id") ?? "";
            if (rid == "EscapeRoom") escape = (byte)r.Index;
            var info = new RewardTypeInfo(
                (byte)r.Index,
                rid,
                r.Text("RewardTypeName") ?? rid,
                r.Text("RewardRoomName2") ?? r.Text("RewardRoomName") ?? rid,
                r.IntOrNull("MinLevel") ?? 1,
                r.IntOrNull("MaxLevel") ?? 100,
                r.IntOrNull("Weight") ?? 0,
                [.. r.Ints("HeistJobsKey").Where(j => j is >= 0 and <= 255).Select(j => (byte)j)]);
            rewardsList.Add(info);
            rewardsByRow[info.Row] = info;
        }
        EscapeRoomRow = escape;
        RewardTypes = [.. rewardsList];
        RewardTypeByRow = rewardsByRow;

        var biomes = new List<BiomeInfo>();
        var byContract = new Dictionary<int, BiomeInfo>();
        var byBlueprint = new Dictionary<int, BiomeInfo>();
        var areaIds = new HashSet<string>(StringComparer.Ordinal);
        var areaHashes = new HashSet<ushort>();
        var bpAreas = new List<BlueprintAreaInfo>();
        var seenBpBases = new HashSet<int>();
        var worldAreas = ClientTables.TableOrEmpty("WorldAreas");
        foreach (var ha in ClientTables.TableOrEmpty("HeistAreas"))
        {
            int idx = ha.Index;
            var fallback = idx >= 0 && idx < FallbackBiomes.Length ? FallbackBiomes[idx] : FallbackBiomes[0];
            int cRow = ha.IntOrNull("Contract_BaseItemTypesKey") ?? -1;
            int bpRow = ha.IntOrNull("Blueprint_BaseItemTypesKey") ?? -1;
            var bJobs = ha.Ints("HeistJobsKeys").Where(j => j is >= 0 and <= 255).Select(j => (byte)j).ToArray();
            var biome = new BiomeInfo(
                (byte)Math.Clamp(idx, 0, 255),
                ha.Text("Id") ?? $"Biome{idx}",
                fallback.DisplayName,
                cRow,
                bpRow,
                bJobs,
                fallback.AreaId,
                fallback.PathChest);
            biomes.Add(biome);
            if (cRow >= 0) byContract[cRow] = biome;
            if (bpRow >= 0) byBlueprint[bpRow] = biome;
            var bpJobs = ha.Ints("HeistJobsKeys").Where(j => j is >= 0 and < 255).ToArray();
            if (bpRow >= 0 && bpJobs.Length > 0 && seenBpBases.Add(bpRow))
                bpAreas.Add(new(bpRow, bpJobs));
            foreach (int waRow in ha.Ints("WorldAreasKeys"))
                if (waRow >= 0 && waRow < worldAreas.Count)
                {
                    var wa = worldAreas[waRow];
                    if (wa.Text("Id") is { Length: > 0 } id) areaIds.Add(id);
                    areaHashes.Add((ushort)wa.Int("HASH16"));
                }
        }
        Biomes = [.. biomes];
        BiomeByContractBaseRow = byContract;
        BiomeByBlueprintBaseRow = byBlueprint;
        BlueprintAreas = [.. bpAreas];
        MissionAreaIds = areaIds;
        MissionAreaHashes = areaHashes;

        var objectives = new List<ObjectiveInfo>();
        var objByBase = new Dictionary<int, ObjectiveInfo>();
        foreach (var r in ClientTables.TableOrEmpty("HeistObjectives"))
        {
            if (r.Index > byte.MaxValue) break;
            int baseRow = r.IntOrNull("BaseItemType") ?? -1;
            float multi = (float)(r.RealOrNull("ValueMulti") ?? 1.0);
            var info = new ObjectiveInfo((byte)r.Index, baseRow, multi, r.Text("Client") ?? "Client");
            objectives.Add(info);
            if (baseRow >= 0) objByBase[baseRow] = info;
        }
        Objectives = [.. objectives];
        ObjectiveByBaseRow = objByBase;

        // Load HeistQuestContracts joined with HeistContracts + BaseItemTypes so every quest/repeatable contract gets
        // its authentic PoE area level, biome, job, job level, and objective instead of falling back to level 1.
        var questByBase = new Dictionary<int, QuestContractInfo>();
        var contractsTable = ClientTables.TableOrEmpty("HeistContracts");
        var baseTypesTable = ClientTables.TableOrEmpty("BaseItemTypes");
        var itemClassesTable = ClientTables.TableOrEmpty("ItemClasses");
        foreach (var qc in ClientTables.TableOrEmpty("HeistQuestContracts"))
        {
            int hcRow = qc.IntOrNull("HeistContractsKey") ?? -1;
            if (hcRow < 0 || hcRow >= contractsTable.Count) continue;
            var hc = contractsTable[hcRow];
            int baseRow = hc.IntOrNull("BaseItemTypesKey") ?? -1;
            if (baseRow < 0 || baseRow >= baseTypesTable.Count) continue;
            var bt = baseTypesTable[baseRow];
            int dropLevel = bt.IntOrNull("DropLevel") ?? 45;
            int explicitAreaLevel = hc.IntOrNull("AreaLevel") ?? 0;
            byte areaLevel = (byte)Math.Clamp(Math.Max(dropLevel, explicitAreaLevel), 45, 83);
            byte biomeRow = (byte)Math.Clamp(hc.IntOrNull("HeistAreasKey") ?? 0, 0, Math.Max(0, Biomes.Length - 1));
            byte objRow = (byte)Math.Clamp(qc.IntOrNull("HeistObjectivesKey") ?? 0, 0, byte.MaxValue);
            byte jobRow = (byte)Math.Clamp(qc.IntOrNull("HeistJobsKey") ?? 0, 0, byte.MaxValue);
            byte jobLvl = (byte)Math.Clamp(qc.IntOrNull("JobLevel") ?? 1, 1, 5);
            int clsRow = bt.IntOrNull("ItemClassesKey") ?? -1;
            string clsId = clsRow >= 0 && clsRow < itemClassesTable.Count ? (itemClassesTable[clsRow].Text("Id") ?? "") : "";
            bool isQuestItem = string.Equals(clsId, "QuestItem", StringComparison.OrdinalIgnoreCase);
            questByBase[baseRow] = new(baseRow, biomeRow, objRow, jobRow, jobLvl, areaLevel, isQuestItem);
            if (biomeRow < Biomes.Length && !byContract.ContainsKey(baseRow))
                byContract[baseRow] = Biomes[biomeRow];
        }
        QuestContractByBaseRow = questByBase;
        BiomeByContractBaseRow = byContract;

        foreach (var r in ClientTables.TableOrEmpty("HeistConstants"))
        {
            string cid = r.Text("Id") ?? "";
            double val = r.RealOrNull("Value") ?? 0;
            switch (cid)
            {
                case "NPCExperienceGainBase": if (val > 0) XpGainBase = val; break;
                case "NPCExperienceGainGrowth": if (val > 0) XpGainGrowth = val; break;
                case "NPCExperienceGainExtraGrowthMaps": if (val > 0) XpGainExtraMaps = val; break;
                case "ObjectiveAdditionalSellPricePerJobLevel": if (val > 0) ObjectivePricePerJobLevel = val; break;
            }
        }

        CurioRewards = GameData.Store?.LoadHeistCurioRewards() ?? [];
        HeistLocker.LoadGameData();
    }

    public static byte JobLevelFromXp(byte jobRow, uint xp, byte maxLevel)
    {
        byte level = 1;
        for (byte tier = 2; tier <= maxLevel; tier++)
            if (XpThresholds.TryGetValue((jobRow, tier), out uint needed) && xp >= needed)
                level = tier;
        return level;
    }

    public static bool TryFindRogueJobSlot(byte rogueRow, byte jobRow, out int slotIndex, out byte maxLevel)
    {
        slotIndex = -1;
        maxLevel = 0;
        if (rogueRow >= Rogues.Length) return false;
        var rogue = Rogues[rogueRow];
        for (int i = 0; i < rogue.Jobs.Length && i < InstanceHeist.JobSlotsPerRogue; i++)
            if (rogue.Jobs[i] == jobRow)
            {
                slotIndex = i;
                maxLevel = i < rogue.MaxJobLevels.Length ? rogue.MaxJobLevels[i] : (byte)5;
                return true;
            }
        return false;
    }

    public static string JobName(byte jobRow) =>
        jobRow < Jobs.Length ? Jobs[jobRow].Name : $"Job {jobRow}";

    public static string RogueName(byte rogueRow) =>
        rogueRow < Rogues.Length ? Rogues[rogueRow].Name : $"Rogue {rogueRow}";

    public static uint MissionJobXpGain(int areaLevel, bool isBlueprint, int bonusPct = 0)
    {
        double lvl = Math.Clamp(areaLevel, 1, 84);
        double xp = XpGainBase * Math.Pow(XpGainGrowth, Math.Max(0, lvl - 45));
        if (lvl >= 68) xp += XpGainExtraMaps * (lvl - 67) * 0.4;
        if (isBlueprint) xp *= 1.35;
        xp *= Math.Max(0.1, (100.0 + bonusPct) / 100.0);
        return (uint)Math.Clamp(Math.Round(xp), 15, 25000);
    }
}
