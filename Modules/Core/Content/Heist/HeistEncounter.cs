using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Modding;

namespace GameServer.Modules.Heist;

/// <summary>
/// Full playable Heist mission encounter controller for Contracts and Grand Heist Blueprint wings:
/// <list type="bullet">
/// <item>Launches real clickable Heist portals in Rogue Harbour targeting matching indoor biome layouts.</item>
/// <item>Places small chests, large Reward Room chests (<c>HeistChestRewardTypes</c>), Locked Job Doors
/// (opened with Rogue job timers), and Final Vault Curio Display Cases (Contract Objective or 5 Grand Heist Curios).</item>
/// <item>Drives Alert Level (<c>0x0164</c>), Lockdown countdown (<c>0x0163</c>), Contraband tagging (secured on escape,
/// lost on death during Lockdown), Rogue Job XP, both Blueprint reveal earning paths, and Trinket slot unlock.</item>
/// </list>
/// </summary>
public sealed class HeistEncounter(HeistMissionController missions)
{
    // Must match a real client Metadata/Chests/LeagueHeist/* object whose component blob matches the verified 39-byte layout.
    const string SmugglerChestPath = "Metadata/Chests/LeagueHeist/HeistSmugglersCoinCacheOutdoors";
    static readonly uint SmugglerChestHash = InstanceEntities.ObjectTypeHash(SmugglerChestPath);
    static readonly string[] LockdownGuardVarieties =
    [
        "Metadata/Monsters/LeagueHeist/Military/MilitaryMelee1EliteGuard",
        "Metadata/Monsters/LeagueHeist/Military/MilitaryCaster1EliteGuard",
        "Metadata/Monsters/LeagueHeist/Science/ScientistCasterWandGuard",
    ];
    const int ChestSize = 4;

    static readonly JsonSerializerOptions Json = new()
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    public sealed class PendingLaunch
    {
        public required bool IsBlueprint { get; init; }
        public required byte BiomeRow { get; init; }
        public required string TargetAreaId { get; init; }
        public required int AreaLevel { get; init; }
        public required byte[] Crew { get; init; }
        public required (byte RogueRow, byte JobRow, byte JobLevel)[] CrewJobs { get; init; }
        public required byte ObjectiveRow { get; init; }
        public required int WingIndex { get; init; }
        public required byte[] RevealedRoomTypes { get; init; }
        public required Item MissionItem { get; init; }
        public uint BlueprintItemId { get; init; }
        public uint PortalId { get; set; }
    }

    public sealed class ChestNode
    {
        public uint Id { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string RewardTypeId { get; set; } = "Currency";
        public string Label { get; set; } = "Currency Chest";
        public bool IsLarge { get; set; }
        public bool Opened { get; set; }
    }

    public sealed class JobDoorNode
    {
        public uint Id { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public byte JobRow { get; set; }
        public byte RogueRow { get; set; }
        public bool Opened { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public bool Working { get; set; }
    }

    public sealed class CurioCaseNode
    {
        public uint Id { get; set; }
        public int Index { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string Label { get; set; } = "";
        public string Category { get; set; } = "";
        public bool Inspected { get; set; }
        public bool Claimed { get; set; }
        public bool LockedOut { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public Item? RewardItem { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public ItemCatalog.BaseType? RewardType { get; set; }
    }

    public sealed class RunState
    {
        public bool IsBlueprint { get; set; }
        public byte BiomeRow { get; set; }
        public string BiomeName { get; set; } = "Bunker";
        public int AreaLevel { get; set; } = 68;
        public byte[] Crew { get; set; } = [];
        public byte[] JobRows { get; set; } = [];
        public byte[] JobLevels { get; set; } = [];
        public byte ObjectiveRow { get; set; }
        public int WingIndex { get; set; }
        public uint BlueprintItemId { get; set; }
        public bool Populated { get; set; }
        public bool ObjectiveClaimed { get; set; }
        public bool Escaped { get; set; }
        public bool Failed { get; set; }
        public int LockdownChestsUsed { get; set; }
        public int ReinforcementWavesSpawned { get; set; }
        public List<ChestNode> Chests { get; set; } = [];
        public List<JobDoorNode> Doors { get; set; } = [];
        public List<CurioCaseNode> Curios { get; set; } = [];

        [System.Text.Json.Serialization.JsonIgnore] public readonly SemaphoreSlim Gate = new(1, 1);
        [System.Text.Json.Serialization.JsonIgnore] public HeistModifiers? Modifiers { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public Item? MissionItem { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public object? ShownArea { get; set; }
    }

    // Pending mission launched by a player in Rogue Harbour, consumed when they step through Adiyah's portal.
    readonly ConcurrentDictionary<string, PendingLaunch> _pendingByCharacter = new(StringComparer.OrdinalIgnoreCase);
    // Most recent active run per character so returning to Rogue Harbour knows whether they escaped!
    readonly ConcurrentDictionary<string, RunState> _activeRunByCharacter = new(StringComparer.OrdinalIgnoreCase);
    readonly ConditionalWeakTable<InstanceState, RunState> _runs = new();

    public void Clear()
    {
        _pendingByCharacter.Clear();
        _activeRunByCharacter.Clear();
        _runs.Clear();
    }

    public RunState? ActiveRun(Player player) =>
        _runs.TryGetValue(player.Instance, out var run) ? run : null;

    // ---- Launch from Rogue Harbour (Contract or Grand Heist Blueprint Wing) ----------------------------------------

    public async Task<bool> LaunchContractPortal(IModuleContext module, Player player, Item contractItem, byte[] rogues)
    {
        var catalog = ItemsFor(player);
        var type = catalog.ByHash(contractItem.TypeHash);
        var biome = type is not null && HeistTables.BiomeByContractBaseRow.TryGetValue(type.Row, out var b)
            ? b
            : HeistTables.Biomes.FirstOrDefault();
        if (biome is null) return false;

        var cState = contractItem.HeistContract;
        HeistTables.QuestContractInfo? questInfo = type is not null && HeistTables.QuestContractByBaseRow.TryGetValue(type.Row, out var qi) ? qi : null;
        int areaLevel = cState?.AreaLevel is > 1 ? cState.AreaLevel
            : questInfo is not null ? questInfo.AreaLevel
            : Math.Clamp((int)contractItem.ItemLevel, 45, 83);
        byte objectiveRow = cState is not null && (cState.ObjectiveRow > 0 || questInfo is null)
            ? cState.ObjectiveRow
            : questInfo?.ObjectiveRow ?? 0;
        var jobs = cState is { Jobs.Count: > 0 }
            ? cState.Jobs
            : questInfo is not null
                ? [new HeistJob(questInfo.JobRow, questInfo.JobLevel)]
                : [new HeistJob(biome.AllowedJobs.Length > 0 ? biome.AllowedJobs[0] : (byte)0, 1)];

        var crewJobs = new List<(byte RogueRow, byte JobRow, byte JobLevel)>();
        for (int i = 0; i < rogues.Length; i++)
        {
            var job = jobs[Math.Min(i, jobs.Count - 1)];
            crewJobs.Add((rogues[i], job.Row, job.Level));
        }

        // Pick 3 biome-appropriate reward room types for Contract side rooms.
        var rng = new Random(HashCode.Combine(Environment.TickCount, player.Id, contractItem.TypeHash));
        var roomPool = HeistTables.RewardTypes
            .Where(r => r.Row != HeistTables.EscapeRoomRow && r.Weight > 0 && r.MinLevel <= areaLevel && r.MaxLevel >= areaLevel)
            .ToArray();
        var pickedRooms = new List<byte>();
        for (int i = 0; i < 3 && roomPool.Length > 0; i++)
            pickedRooms.Add(roomPool[rng.Next(roomPool.Length)].Row);

        var launch = new PendingLaunch
        {
            IsBlueprint = false,
            BiomeRow = biome.Row,
            TargetAreaId = biome.FallbackAreaId,
            AreaLevel = areaLevel,
            Crew = [.. rogues],
            CrewJobs = [.. crewJobs],
            ObjectiveRow = objectiveRow,
            WingIndex = 0,
            RevealedRoomTypes = [.. pickedRooms],
            MissionItem = contractItem,
        };

        return await SpawnHarbourPortal(module, player, launch,
            $"Contract: {biome.DisplayName} (Area Level {areaLevel}) — Crew: {string.Join(", ", rogues.Select(HeistTables.RogueName))}");
    }

    public async Task<bool> LaunchBlueprintWingPortal(IModuleContext module, Player player, InventoryItem bpEntry, int? explicitWing = null)
    {
        if (bpEntry.Item.HeistBlueprint is not { } bp) return false;
        var catalog = ItemsFor(player);
        var type = catalog.ByHash(bpEntry.Item.TypeHash);
        var biome = type is not null && HeistTables.BiomeByBlueprintBaseRow.TryGetValue(type.Row, out var b)
            ? b
            : HeistTables.Biomes.FirstOrDefault();
        if (biome is null) return false;

        var done = HeistItems.CompletedWings(bpEntry.Item);
        int wingIdx = explicitWing ?? -1;
        if (wingIdx < 0)
        {
            for (int i = 0; i < bp.Wings.Count; i++)
                if (bp.Wings[i].Revealed && !done.Contains(i)) { wingIdx = i; break; }
        }
        if (wingIdx < 0 || wingIdx >= bp.Wings.Count || !bp.Wings[wingIdx].Revealed)
        {
            await PlayerOf(player).Tell("All revealed wings on this Blueprint are complete! Reveal more wings with Whakano/Gianna/Niles or start a new Blueprint.");
            return false;
        }

        var wing = bp.Wings[wingIdx];
        var crewJobs = new List<(byte RogueRow, byte JobRow, byte JobLevel)>();
        var crew = new List<byte>();
        for (int i = 0; i < wing.Jobs.Count; i++)
        {
            byte rogue = i < wing.Crew.Count && wing.Crew[i] < InstanceHeist.RogueCount
                ? wing.Crew[i]
                : (byte)(i % InstanceHeist.RogueCount);
            crew.Add(rogue);
            crewJobs.Add((rogue, wing.Jobs[i].Row, wing.Jobs[i].Level));
        }

        var revealedRooms = wing.Rooms
            .Where(r => r.Revealed && r.Row != HeistTables.EscapeRoomRow)
            .Select(r => r.Row)
            .ToArray();
        if (revealedRooms.Length == 0)
            revealedRooms = wing.Rooms.Where(r => r.Row != HeistTables.EscapeRoomRow).Take(2).Select(r => r.Row).ToArray();

        var launch = new PendingLaunch
        {
            IsBlueprint = true,
            BiomeRow = biome.Row,
            TargetAreaId = biome.FallbackAreaId,
            AreaLevel = Math.Clamp((int)bp.AreaLevel, 50, 83),
            Crew = [.. crew],
            CrewJobs = [.. crewJobs],
            ObjectiveRow = 0,
            WingIndex = wingIdx,
            RevealedRoomTypes = revealedRooms,
            MissionItem = bpEntry.Item,
            BlueprintItemId = bpEntry.Id,
        };

        return await SpawnHarbourPortal(module, player, launch,
            $"Grand Heist: {biome.DisplayName} — Wing {wingIdx + 1}/{bp.Wings.Count} (Area Level {launch.AreaLevel}, {revealedRooms.Length} reward room(s), 5 Curio Display Cases)");
    }

    async Task<bool> SpawnHarbourPortal(IModuleContext module, Player player, PendingLaunch launch, string banner)
    {
        string charName = Program.CharacterName(player);
        var world = WorldOf(player);
        if (_pendingByCharacter.TryRemove(charName, out var old) && old.PortalId != 0)
            await world.RemovePortalAsync(old.PortalId);

        var pos = player.Walk.Position(AreaTime(player));
        var spot = player.Layout.Near((pos.X + 4, pos.Y - 4));
        uint? portalId = await world.SpawnPortalAsync(spot.X, spot.Y, launch.TargetAreaId,
            new PortalOptions(NewInstance: true, SpawnReturnPortal: true, UsesLeft: 6, Owner: charName));
        if (portalId is not uint id)
        {
            await PlayerOf(player).Tell($"Could not open Heist portal to {launch.TargetAreaId}.");
            return false;
        }
        launch.PortalId = id;
        _pendingByCharacter[charName] = launch;
        await PlayerOf(player).Tell($"[Heist] Portal opened! {banner}");
        module.Log($"{charName}: opened Heist portal 0x{id:x} -> {launch.TargetAreaId} ({(launch.IsBlueprint ? $"Blueprint wing {launch.WingIndex + 1}" : "Contract")})");
        return true;
    }

    // ---- Area Entry & Escape / Population --------------------------------------------------------------------------

    public async Task OnPlayerEntered(IModuleContext module, Player player)
    {
        string charName = Program.CharacterName(player);

        // 1. Returned to Rogue Harbour: check if the player escaped an active Heist!
        if (HeistTables.IsRogueHarbour(player.Layout.Id))
        {
            if (_activeRunByCharacter.TryGetValue(charName, out var run) && !run.Escaped && !run.Failed)
                await HandleReturnToHarbour(module, player, run);
            return;
        }

        // 2. Entering a Heist mission instance!
        RunState? state = _runs.TryGetValue(player.Instance, out var existing) ? existing : null;
        if (state is null && _pendingByCharacter.TryGetValue(charName, out var pending)
            && player.Layout.Id.Equals(pending.TargetAreaId, StringComparison.OrdinalIgnoreCase))
        {
            _pendingByCharacter.TryRemove(charName, out _);
            var biome = pending.BiomeRow < HeistTables.Biomes.Length ? HeistTables.Biomes[pending.BiomeRow] : null;
            state = new RunState
            {
                IsBlueprint = pending.IsBlueprint,
                BiomeRow = pending.BiomeRow,
                BiomeName = biome?.DisplayName ?? "Heist",
                AreaLevel = pending.AreaLevel,
                Crew = pending.Crew,
                JobRows = [.. pending.CrewJobs.Select(c => c.JobRow)],
                JobLevels = [.. pending.CrewJobs.Select(c => c.JobLevel)],
                ObjectiveRow = pending.ObjectiveRow,
                WingIndex = pending.WingIndex,
                BlueprintItemId = pending.BlueprintItemId,
                MissionItem = pending.MissionItem,
                Modifiers = HeistModifiers.Compute(player, pending.Crew, pending.MissionItem),
            };
            _runs.AddOrUpdate(player.Instance, state);
            player.Instance.ContentState[HeistTables.RunStateKey] = JsonSerializer.Serialize(state, Json);
            await PopulateMission(player, state, pending);
        }
        else if (state is null && player.Instance.ContentState.TryGetValue(HeistTables.RunStateKey, out var raw))
        {
            state = JsonSerializer.Deserialize<RunState>(raw, Json);
            if (state is not null)
            {
                state.Modifiers = HeistModifiers.Compute(player, state.Crew);
                _runs.AddOrUpdate(player.Instance, state);
            }
        }

        if (state is null) return;

        state.Modifiers ??= HeistModifiers.Compute(player, state.Crew, state.MissionItem);
        _activeRunByCharacter[charName] = state;

        await missions.OnPlayerEntered(player);
        await PresentObjects(player, state);

        string crewStr = string.Join(", ", state.Crew.Select(HeistTables.RogueName));
        string trinketNote = state.Modifiers.HasTrinket ? " | Thief's Trinket active" : "";
        await PlayerOf(player).Tell(state.IsBlueprint
            ? $"[Grand Heist] {state.BiomeName} Wing {state.WingIndex + 1} (Lv {state.AreaLevel}) — Crew: {crewStr}{trinketNote}. Open reward chests, inspect the 5 Curio Display Cases in the Vault, take ONE, and escape!"
            : $"[Heist Contract] {state.BiomeName} (Lv {state.AreaLevel}) — Crew: {crewStr}{trinketNote}. Loot chests, claim the Heist Target in the Vault, and escape before Lockdown!");
    }

    async Task PopulateMission(Player player, RunState state, PendingLaunch launch)
    {
        await state.Gate.WaitAsync();
        try
        {
            if (state.Populated) return;
            state.Populated = true;
            var layout = player.Layout;
            if (layout.Walkable is null) return;

            var rng = new Random(HashCode.Combine(player.Seed, state.AreaLevel, state.WingIndex, 0x48454953));
            var spawn = (layout.SpawnX, layout.SpawnY);
            var taken = new List<(int X, int Y)> { spawn };
            var transitions = layout.AreaTransitions.Select(t => (t.Transition.GridX, t.Transition.GridY)).ToList();

            // Sample walkable spots across the map and sort by distance from spawn so chests lead toward the Vault!
            var spots = new List<(int X, int Y, double Dist)>();
            for (int tries = 0; tries < 240 && spots.Count < 28; tries++)
            {
                if (AreaPopulation.EncounterSpot(layout.GridW, layout.GridH, layout.Walkable, spawn,
                    transitions, taken, rng, 18, featureAreas: layout.Level?.FeatureAreas) is not { } cell)
                    break;
                taken.Add(cell);
                double dx = cell.X - spawn.SpawnX, dy = cell.Y - spawn.SpawnY;
                spots.Add((cell.X, cell.Y, Math.Sqrt(dx * dx + dy * dy)));
            }
            spots.Sort((a, b) => a.Dist.CompareTo(b.Dist));

            // 1. Small path chests (4-6 chests in the first half of the dungeon).
            int smallCount = Math.Min(state.IsBlueprint ? 6 : 4, Math.Max(0, spots.Count - 4));
            for (int i = 0; i < smallCount; i++)
            {
                var sp = spots[i];
                string rId = (i % 3) switch { 0 => "Currency", 1 => "Generic", _ => "Trinkets" };
                state.Chests.Add(new ChestNode
                {
                    X = sp.X,
                    Y = sp.Y,
                    RewardTypeId = rId,
                    Label = $"Small Heist Chest ({rId})",
                    IsLarge = false,
                });
            }

            // 2. Large Reward Room chests (placed in the mid-to-deep dungeon, matching Blueprint/Contract rooms).
            int roomStart = smallCount;
            var roomTypes = launch.RevealedRoomTypes.Length > 0 ? launch.RevealedRoomTypes : [(byte)1, (byte)16, (byte)12];
            for (int i = 0; i < roomTypes.Length && roomStart + i < spots.Count - 1; i++)
            {
                var sp = spots[roomStart + i];
                var rt = HeistTables.RewardTypeByRow.GetValueOrDefault(roomTypes[i]);
                string rId = rt?.Id ?? "Currency";
                string label = rt?.RoomName ?? $"{rId} Reward Chest";
                state.Chests.Add(new ChestNode
                {
                    X = sp.X,
                    Y = sp.Y,
                    RewardTypeId = rId,
                    Label = label,
                    IsLarge = true,
                });
            }

            // 3. Target Vault (deepest spot from spawn!).
            var vaultCenter = spots.Count > 0 ? (spots[^1].X, spots[^1].Y) : layout.Near((spawn.SpawnX + 20, spawn.SpawnY + 20));

            // Place 1-2 Locked Job Doors near the approach to the Vault.
            int doorSpotIdx = Math.Max(0, spots.Count - 2);
            if (spots.Count >= 3 && state.Crew.Length > 0)
            {
                var dSpot = spots[doorSpotIdx];
                state.Doors.Add(new JobDoorNode
                {
                    X = dSpot.X,
                    Y = dSpot.Y,
                    JobRow = state.JobRows.Length > 0 ? state.JobRows[0] : (byte)0,
                    RogueRow = state.Crew[0],
                });
            }

            if (state.IsBlueprint)
            {
                // Grand Heist Vault: 5 Curio Display Cases arranged in a tight semicircle around vaultCenter!
                var offers = HeistLoot.RollCurioDisplayCases(player, state.MissionItem, state.AreaLevel, rng, count: 5);
                (int dx, int dy)[] offsets = [(0, -7), (-7, -3), (7, -3), (-5, 5), (5, 5)];
                for (int i = 0; i < offers.Count; i++)
                {
                    var off = offsets[i % offsets.Length];
                    var cell = layout.Near((vaultCenter.Item1 + off.dx, vaultCenter.Item2 + off.dy));
                    state.Curios.Add(new CurioCaseNode
                    {
                        Index = i + 1,
                        X = cell.X,
                        Y = cell.Y,
                        Label = offers[i].Label,
                        Category = offers[i].Category,
                        RewardItem = offers[i].Item,
                        RewardType = offers[i].BaseType,
                    });
                }
            }
            else
            {
                // Contract Vault: 1 Target Curio Display Case holding the Heist Objective!
                int jobLvl = state.JobLevels.Length > 0 ? state.JobLevels[0] : 1;
                int bonusVal = state.Modifiers?.PrimaryTargetValueBonusPct ?? 0;
                var objItem = HeistItems.BuildObjective(ItemsFor(player), state.ObjectiveRow, state.AreaLevel, jobLvl, bonusVal);
                var objType = objItem is not null ? ItemsFor(player).ByHash(objItem.TypeHash) : null;
                state.Curios.Add(new CurioCaseNode
                {
                    Index = 1,
                    X = vaultCenter.Item1,
                    Y = vaultCenter.Item2,
                    Label = objType?.Name ?? "Heist Target",
                    Category = "Heist Target",
                    RewardItem = objItem,
                    RewardType = objType,
                });
            }

            SaveRun(player, state);
        }
        finally { state.Gate.Release(); }
    }

    async Task PresentObjects(Player player, RunState state)
    {
        await state.Gate.WaitAsync();
        try
        {
            if (ReferenceEquals(state.ShownArea, player.Area)) return;
            var world = WorldOf(player);

            // Present small & large reward chests using the verified 39-byte Heist chest create blob.
            foreach (var c in state.Chests)
            {
                if (c.Id == 0) c.Id = world.NewObjectId();
                player.SetObjectBlocker(c.Id, c.X, c.Y, ChestSize, true);
                await SendWorldCreate(player, c.Id, () =>
                    InstanceEntities.CreateInWakeZone(c.Id, SmugglerChestHash, CreateHeistChestBody((c.X, c.Y), state.AreaLevel, c.Opened)),
                    $"Heist chest 0x{c.Id:x} ({c.Label})");
            }

            // Present Locked Job Doors.
            foreach (var d in state.Doors)
            {
                if (d.Id == 0) d.Id = world.NewObjectId();
                if (!d.Opened) player.SetObjectBlocker(d.Id, d.X, d.Y, ChestSize, true);
                await SendWorldCreate(player, d.Id, () =>
                    InstanceEntities.CreateInWakeZone(d.Id, SmugglerChestHash, CreateHeistChestBody((d.X, d.Y), state.AreaLevel, d.Opened)),
                    $"Heist job door 0x{d.Id:x} ({HeistTables.JobName(d.JobRow)})");
            }

            // Present Curio Display Cases (1 for Contract Target, 5 for Grand Heist Vault!).
            foreach (var curio in state.Curios)
            {
                if (curio.Id == 0) curio.Id = world.NewObjectId();
                bool closedVis = curio.Claimed || curio.LockedOut;
                player.SetObjectBlocker(curio.Id, curio.X, curio.Y, ChestSize, true);
                await SendWorldCreate(player, curio.Id, () =>
                    InstanceEntities.CreateInWakeZone(curio.Id, SmugglerChestHash, CreateHeistChestBody((curio.X, curio.Y), state.AreaLevel, closedVis)),
                    $"Heist Curio Case #{curio.Index} 0x{curio.Id:x} ({curio.Label})");
            }

            state.ShownArea = player.Area;
            SaveRun(player, state);
        }
        finally { state.Gate.Release(); }
    }

    static byte[] CreateHeistChestBody((int X, int Y) cell, int level, bool opened)
    {
        var w = new BlobWriter().U8(0).U8(0);
        w.I32(cell.X).I32(cell.Y).F32(0).U16(0).U8(0x01).U8(0x00);
        w.U8(0x00);
        w.U8(opened ? (byte)1 : (byte)0).U8((byte)Math.Clamp(level, 0, 255)).U8(0);
        w.U8(0x00).U32(0).U32(0x40400000).U8(0x01);
        w.U16(0x0008).U8(0x00).U8(0x00);
        w.U8(opened ? (byte)0x00 : (byte)0x01);
        w.U8(opened ? (byte)0x06 : (byte)0x00);
        return w.U8(0x00).ToArray();
    }

    // ---- Interactions: Chests, Locked Job Doors, Curio Display Cases -----------------------------------------------

    public async Task<bool> OnObjectUse(Player player, InstanceTransfer.UseSkillOnObject use, double requestedAt)
    {
        var state = ActiveRun(player);
        if (state is null) return false;
        if (player.Closed || player.LeavingArea || player.PlayerLife == 0) return true;

        var chest = state.Chests.FirstOrDefault(c => c.Id == use.TargetId && c.Id != 0);
        if (chest is not null)
        {
            if (chest.Opened) return true;
            if (!await WalkToObject(player, use, requestedAt, (chest.X, chest.Y))) return true;
            await OpenChest(player, state, chest);
            return true;
        }

        var door = state.Doors.FirstOrDefault(d => d.Id == use.TargetId && d.Id != 0);
        if (door is not null)
        {
            if (door.Opened || door.Working) return true;
            if (!await WalkToObject(player, use, requestedAt, (door.X, door.Y))) return true;
            await OpenJobDoor(player, state, door);
            return true;
        }

        var curio = state.Curios.FirstOrDefault(c => c.Id == use.TargetId && c.Id != 0);
        if (curio is not null)
        {
            if (curio.Claimed || curio.LockedOut) return true;
            if (!await WalkToObject(player, use, requestedAt, (curio.X, curio.Y))) return true;
            await InteractCurioCase(player, state, curio);
            return true;
        }

        return false;
    }

    static async Task<bool> WalkToObject(Player player, InstanceTransfer.UseSkillOnObject use, double requestedAt, (int X, int Y) cell)
    {
        if (!TryBeginObjectWalk(player, requestedAt, cell.X, cell.Y, ChestSize, out var walk)) return false;
        var (action, now, here, stop, arrive) = walk;
        if (!use.Started)
            await SendWorldRecord(player, player.Id, InstanceProtocol.ActionStarted(player.Id, here.X, here.Y, cell.X, cell.Y,
                use.SkillId, use.Sequence, use.Flags, targetObjectId: use.TargetId),
                $"0x01ab player walks to Heist object 0x{use.TargetId:x}",
                still: () => PlayerActionCurrent(player, action));
        if (arrive > now) await AreaDelay(player, arrive - now);
        try
        {
            return !player.Closed && !player.LeavingArea && player.PlayerLife > 0
                && PlayerActionCurrent(player, action)
                && PlayerWalk.InWalkUpRange(player.Walk.Position(AreaTime(player)), cell, ChestSize);
        }
        finally
        {
            await SendWorldRecord(player, player.Id, InstanceProtocol.ActionEnded(player.Id), null,
                still: () => PlayerActionCurrent(player, action));
        }
    }

    async Task OpenChest(Player player, RunState state, ChestNode chest)
    {
        var mission = missions.For(player);
        var mods = state.Modifiers ?? HeistModifiers.Compute(player, state.Crew, state.MissionItem);
        state.Modifiers = mods;

        // Check lockdown gate (Tibbs/Niles can pry open ExtraLockdownChests during lockdown!).
        if (mission.LockdownFinished)
        {
            if (state.LockdownChestsUsed >= mods.ExtraLockdownChests)
            {
                await PlayerOf(player).Tell("[Heist] Lockdown is active — this chest is sealed! Escape to the portal!");
                return;
            }
            state.LockdownChestsUsed++;
            await PlayerOf(player).Tell($"[Heist] Your rogue forces the sealed chest open during Lockdown ({state.LockdownChestsUsed}/{mods.ExtraLockdownChests})!");
        }

        await state.Gate.WaitAsync();
        try
        {
            if (chest.Opened) return;
            chest.Opened = true;
            SaveRun(player, state);
        }
        finally { state.Gate.Release(); }

        await ChestAnimations.PlayOpen(player, chest.Id, 0);

        var rng = new Random(HashCode.Combine(player.Seed, chest.X, chest.Y, Environment.TickCount));
        var drops = HeistLoot.RollChestLoot(player, chest.RewardTypeId, chest.IsLarge, state.AreaLevel, mods, rng);
        await DropItemsAt(player, (chest.X, chest.Y), drops, rng, chest.Label);

        // Raise Alert Level unless AvoidAlarmChance procs!
        int avoidPct = mods.AvoidAlarmChancePct(fromChest: true, state.IsBlueprint);
        if (avoidPct > 0 && rng.Next(100) < avoidPct)
        {
            await PlayerOf(player).Tell($"[Heist] Opened {chest.Label} — Alert avoided!");
        }
        else
        {
            float baseDelta = chest.IsLarge ? 0.22f : 0.09f;
            float delta = baseDelta * mods.AlertMultiplier(fromChest: true);
            bool lockdown = await missions.RaiseAlert(player, delta, mods.LockdownDurationSeconds());
            await PlayerOf(player).Tell($"[Heist] Opened {chest.Label} ({drops.Count} Contraband item(s)).");
            if (lockdown) await OnLockdownTriggered(player, state);
        }
    }

    async Task OpenJobDoor(Player player, RunState state, JobDoorNode door)
    {
        var mods = state.Modifiers ?? HeistModifiers.Compute(player, state.Crew, state.MissionItem);
        float duration = mods.JobDurationSeconds(2.2f, door.JobRow);
        door.Working = true;
        string rogueName = HeistTables.RogueName(door.RogueRow);
        string jobName = HeistTables.JobName(door.JobRow);
        await PlayerOf(player).Tell($"[Heist] {rogueName} begins {jobName} ({duration:0.0}s)...");
        await AreaDelay(player, duration);
        if (player.Closed || player.LeavingArea || player.PlayerLife == 0) { door.Working = false; return; }

        await state.Gate.WaitAsync();
        try
        {
            door.Opened = true;
            door.Working = false;
            SaveRun(player, state);
        }
        finally { state.Gate.Release(); }

        await ChestAnimations.PlayOpen(player, door.Id, 0);
        await PlayerOf(player).Tell($"[Heist] {rogueName} completed {jobName} — path to the Vault is open!");
    }

    async Task InteractCurioCase(Player player, RunState state, CurioCaseNode curio)
    {
        if (state.IsBlueprint && !curio.Inspected)
        {
            // First click inspects the Curio Display Case so the player can compare all 5 cases before picking ONE!
            curio.Inspected = true;
            string summary = DescribeCurioItem(player, curio);
            await PlayerOf(player).Tell($"[Curio Case #{curio.Index}/5] {summary} — Click again (or type /heist take {curio.Index}) to BREAK GLASS and claim it (locks the other 4 cases & triggers Lockdown!).");
            return;
        }

        await ClaimCurioCase(player, state, curio);
    }

    public async Task ClaimCurioCaseByIndex(Player player, int index)
    {
        var state = ActiveRun(player);
        if (state is null) { await PlayerOf(player).Tell("You are not inside a Heist."); return; }
        var curio = state.Curios.FirstOrDefault(c => c.Index == index);
        if (curio is null) { await PlayerOf(player).Tell($"No Curio Case #{index} in this Vault."); return; }
        if (curio.Claimed || curio.LockedOut) { await PlayerOf(player).Tell($"Curio Case #{index} is already claimed or sealed."); return; }
        await ClaimCurioCase(player, state, curio);
    }

    async Task ClaimCurioCase(Player player, RunState state, CurioCaseNode curio)
    {
        var mods = state.Modifiers ?? HeistModifiers.Compute(player, state.Crew, state.MissionItem);
        var rng = new Random(HashCode.Combine(player.Seed, curio.Index, Environment.TickCount));

        await state.Gate.WaitAsync();
        try
        {
            if (curio.Claimed || curio.LockedOut) return;
            curio.Claimed = true;
            state.ObjectiveClaimed = true;
            foreach (var other in state.Curios)
                if (!ReferenceEquals(other, curio)) other.LockedOut = true;
            SaveRun(player, state);
        }
        finally { state.Gate.Release(); }

        await ChestAnimations.PlayOpen(player, curio.Id, 0);
        foreach (var other in state.Curios)
            if (!ReferenceEquals(other, curio) && other.Id != 0)
                await ChestAnimations.PlayOpen(player, other.Id, 0);

        if (curio.RewardItem is { } reward && curio.RewardType is { } rType)
        {
            var contrabandReward = HeistItems.MarkContraband(reward);
            await DropItemsAt(player, (curio.X, curio.Y), [new(contrabandReward, rType)], rng, curio.Label);
        }

        await PlayerOf(player).Tell(state.IsBlueprint
            ? $"[Grand Heist] Shattered Curio Case #{curio.Index}: {curio.Label}! Other 4 cases are sealed — GRAB IT AND ESCAPE!"
            : $"[Heist Target] Claimed {curio.Label}! Fence it to Faustus in Rogue Harbour for Rogue's Markers — ESCAPE NOW!");

        bool triggered = await missions.TriggerLockdown(player, mods.LockdownDurationSeconds());
        if (triggered) await OnLockdownTriggered(player, state);
    }

    static string DescribeCurioItem(Player player, CurioCaseNode curio)
    {
        if (curio.RewardItem is not { } item) return curio.Label;
        var mods = ItemsFor(player).Mods;
        var modNames = item.Mods.Take(4)
            .Select(m => mods.ByHash(m.Hash)?.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .ToArray();
        string extra = modNames.Length > 0 ? $" [{string.Join(", ", modNames)}]" : "";
        return $"{curio.Label} ({curio.Category}, {item.Rarity}, ilvl {item.ItemLevel}){extra}";
    }

    async Task OnLockdownTriggered(Player player, RunState state)
    {
        await PlayerOf(player).Tell("[HEIST LOCKDOWN] Alarm triggered! Escape back to the Entrance Portal with your Contraband!");
        // Spawn reinforcement guards near the player / escape path!
        if (state.ReinforcementWavesSpawned >= 2) return;
        state.ReinforcementWavesSpawned++;
        var pos = player.Walk.Position(AreaTime(player));
        var world = WorldOf(player);
        for (int i = 0; i < 4; i++)
        {
            var spot = player.Layout.Near((pos.X + (i - 2) * 5, pos.Y + (i % 2 == 0 ? 6 : -6)));
            string guardId = LockdownGuardVarieties[i % LockdownGuardVarieties.Length];
            await world.SpawnMonsterAsync(guardId, spot.X, spot.Y,
                new MonsterSpawnOptions(Level: (byte)Math.Clamp(state.AreaLevel, 1, 84),
                    Rarity: i == 0 ? MonsterRarity.Rare : MonsterRarity.Magic,
                    Name: i == 0 ? "Heist Lockdown Captain" : "Heist Guard"));
        }
    }

    // ---- Combat & Death Hooks (Alert on Kill, Contraband Lost on Lockdown Death) -----------------------------------

    public async Task OnMonsterKilled(MonsterKill kill)
    {
        var state = ActiveRun(kill.Player);
        if (state is null) return;
        var mission = missions.For(kill.Player);
        if (mission.LockdownActive || mission.LockdownFinished) return;

        var mods = state.Modifiers ?? HeistModifiers.Compute(kill.Player, state.Crew, state.MissionItem);
        var rng = Random.Shared;
        if (mods.AvoidAlarmChancePct(fromChest: false, state.IsBlueprint) is int av and > 0 && rng.Next(100) < av)
            return;

        // Killing guards raises a small amount of alert (reduced by Cloak / Nenet).
        float delta = 0.012f * mods.AlertMultiplier(fromChest: false);
        bool triggered = await missions.RaiseAlert(kill.Player, delta, mods.LockdownDurationSeconds());
        if (triggered) await OnLockdownTriggered(kill.Player, state);
    }

    public async Task OnPlayerDied(Player player)
    {
        var state = ActiveRun(player);
        if (state is null) return;
        var mission = missions.For(player);
        if (!mission.LockdownActive && !mission.LockdownFinished)
        {
            await PlayerOf(player).Tell("[Heist] You died before Lockdown — your portal remains open and your Contraband is safe if you re-enter!");
            return;
        }

        // Authentic Heist rule: dying during Lockdown loses all Contraband items in inventory!
        state.Failed = true;
        SaveRun(player, state);
        int lost = await StripContrabandFromInventory(player, removeItems: true);
        await PlayerOf(player).Tell($"[Heist Failed] Died during Lockdown! Lost {lost} Contraband item(s).");
    }

    // ---- Escape Back to Rogue Harbour: Secure Contraband, Award XP & Reveals, Unlock Trinket Slot! ----------------

    async Task HandleReturnToHarbour(IModuleContext module, Player player, RunState run)
    {
        run.Escaped = true;
        int secured = await StripContrabandFromInventory(player, removeItems: false);
        if (secured > 0)
            await PlayerOf(player).Tell($"[Heist Escaped] Secured {secured} Contraband item(s)!");

        if (!run.ObjectiveClaimed) return;

        var mods = run.Modifiers ?? HeistModifiers.Compute(player, run.Crew, run.MissionItem);
        var crewJobs = new List<(byte RogueRow, byte JobRow)>();
        for (int i = 0; i < run.Crew.Length; i++)
            crewJobs.Add((run.Crew[i], i < run.JobRows.Length ? run.JobRows[i] : (byte)0));

        var (updated, notices) = HeistProgress.RecordMissionComplete(
            player,
            run.IsBlueprint,
            crewJobs,
            run.AreaLevel,
            mods.BonusXpPct,
            mods.BonusWhakanoRevealChancePct,
            Random.Shared);

        await HeistProgress.SendState(player, updated, "after Heist escape");
        foreach (string line in notices)
            await PlayerOf(player).Tell($"[Heist] {line}");

        // Unlock Thief's Trinket slot (QuestFlags 2187) on first Grand Heist wing completion!
        if (run.IsBlueprint && !ClientHasQuestFlag(player, Quests.HeistTrinketSlotUnlocked))
        {
            await SetQuestFlags(player, [Quests.HeistTrinketSlotUnlocked]);
            await PlayerOf(player).Tell("[Heist] Thief's Trinket slot UNLOCKED! You can now equip Thief's Trinkets in your inventory!");
        }

        // Update Blueprint completed wings & automatically offer the next revealed wing!
        if (run.IsBlueprint && run.BlueprintItemId != 0)
        {
            var items = ItemsOf(player);
            InventoryItem? updatedBp = null;
            uint oldId = 0;
            Saves.Atomically(() =>
            {
                var entry = items.Items(HeistTables.BlueprintMissionRow).FirstOrDefault(e => e.Id == run.BlueprintItemId)
                    ?? items.Items(PlayerInventories.MainInventory).FirstOrDefault(e => e.Id == run.BlueprintItemId);
                if (entry is null) return;
                byte row = items.Items(HeistTables.BlueprintMissionRow).Any(e => e.Id == entry.Id)
                    ? HeistTables.BlueprintMissionRow
                    : PlayerInventories.MainInventory;
                var marked = HeistItems.MarkWingCompleted(entry.Item, run.WingIndex);
                if (items.Remove(row, entry.Id) is null) return;
                oldId = entry.Id;
                updatedBp = items.Add(row, entry.X, entry.Y, marked);
            });
            if (updatedBp is not null)
            {
                byte row = items.Items(HeistTables.BlueprintMissionRow).Any(e => e.Id == updatedBp.Id)
                    ? HeistTables.BlueprintMissionRow
                    : PlayerInventories.MainInventory;
                await PlayerOf(player).Send(
                    InstanceItems.InventoryChange(PlayerInventories.InventoryId(row), items.NextRevision(row), [oldId], [updatedBp]),
                    $"0x00bf mark Blueprint wing {run.WingIndex + 1} complete");
                if (updatedBp.Item.HeistBlueprint is { } bp)
                {
                    var done = HeistItems.CompletedWings(updatedBp.Item);
                    int nextWing = -1;
                    for (int i = 0; i < bp.Wings.Count; i++)
                        if (bp.Wings[i].Revealed && !done.Contains(i)) { nextWing = i; break; }
                    if (nextWing >= 0)
                        await LaunchBlueprintWingPortal(module, player, updatedBp, nextWing);
                    else
                        await PlayerOf(player).Tell("[Grand Heist] All revealed wings on this Blueprint are complete!");
                }
            }
        }
    }

    static async Task<int> StripContrabandFromInventory(Player player, bool removeItems)
    {
        var items = ItemsOf(player);
        int count = 0;
        foreach (byte row in new[] { PlayerInventories.MainInventory, PlayerInventories.ExpandedInventory })
        {
            var removedIds = new List<uint>();
            var added = new List<InventoryItem>();
            Saves.Atomically(() =>
            {
                foreach (var entry in items.Items(row).ToArray())
                {
                    if (!HeistItems.IsContraband(entry.Item)) continue;
                    count++;
                    if (items.Remove(row, entry.Id) is null) continue;
                    removedIds.Add(entry.Id);
                    if (!removeItems)
                    {
                        var clean = HeistItems.ClearContraband(entry.Item);
                        if (items.Add(row, entry.X, entry.Y, clean) is { } rep)
                            added.Add(rep);
                    }
                }
            });
            if (removedIds.Count > 0)
                await PlayerOf(player).Send(
                    InstanceItems.InventoryChange(PlayerInventories.InventoryId(row), items.NextRevision(row), removedIds, added),
                    removeItems ? "0x00bf lose Contraband on Lockdown death" : "0x00bf secure Contraband on escape");
        }
        return count;
    }

    static async Task DropItemsAt(Player player, (int X, int Y) cell, List<ItemDrops.Drop> drops, Random rng, string sourceLabel)
    {
        foreach (var drop in ItemDrops.Stacked(drops))
        {
            var at = player.Layout.Near((cell.X + rng.Next(-4, 5), cell.Y + rng.Next(-4, 5)));
            var ground = new WorldItemObject(at.X, at.Y, drop.Item);
            uint id = player.Instance.Ground.Add(ground, player);
            await SendGroundItem(player, id, ground, $"Heist {sourceLabel} drops {drop.Type.Name}", justDropped: true);
        }
    }

    static void SaveRun(Player player, RunState state) =>
        player.Instance.ContentState[HeistTables.RunStateKey] = JsonSerializer.Serialize(state, Json);
}
