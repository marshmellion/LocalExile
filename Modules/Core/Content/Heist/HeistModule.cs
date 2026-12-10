using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using GameServer.Modding;

namespace GameServer.Modules.Heist;

/// <summary>
/// Heist module: hideout Heist Locker, Rogue Harbour native screens (<c>0x34</c>–<c>0x37</c>),
/// blueprint reveal/crew/confirm &amp; contract signing handlers (<c>0x279</c>, <c>0x27d</c>–<c>0x27f</c>), S→C <c>0x27c</c>
/// rogue state, and alert/lockdown mission controller (<c>0x164</c>, <c>0x163</c> type 8).
/// </summary>
public sealed partial class HeistModule : IModule
{
    const string LockerType = "Metadata/MiscellaneousObjects/Heist/HeistStash_Hideout";
    const string HubLockerType = "Metadata/MiscellaneousObjects/Heist/HeistStash";
    const string HubLockerModel = "Metadata/Terrain/Doodads/Leagues/Heist/HeistStash.ao";
    static readonly (int X, int Y, float Rotation) HubLockerFallback = (275, 354, 0f);
    static readonly uint HubLockerTypeHash = InstanceEntities.ObjectTypeHash(HubLockerType);
    const string HeistCoinId = "Metadata/Items/Heist/HeistCoin";
    const string NpcPrefix = "Metadata/NPC/League/Heist/";

    // The scripts of the Rogue Harbour's dialogue rows (client.db NPCTalk):
    //   Adiyah, "Prepare Heist":        FinishNPCChat(); SendOpenScreen( HeistMission )
    //   Adiyah, "Prepare Grand Heist":  SendOpenScreen( HeistBlueprint, 3, -1 )
    //   each rogue, "Show Inventory":   FinishNPCChat(); SendOpenScreen( HeistNPCInventory, n ), n = 0..8
    // The arguments are the message's first two u32 (a negative one as the client writes it).
    [GeneratedRegex(@"SendOpenScreen\(\s*(\w+)\s*(?:,\s*(-?\d+)\s*)?(?:,\s*(-?\d+)\s*)?\)")]
    private static partial Regex OpenScreen();

    sealed class State
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public uint Locker;
        public (int X, int Y)? LockerAt;
        public int LockerReach;
    }
    sealed class Cleanup(Action clean) : IDisposable { public void Dispose() => clean(); }

    // Key by GameArea (plus HideoutEditor / Rogue Harbour object fallback) so re-entering, guest visits, and module reloads resolve the locker.
    readonly ConditionalWeakTable<GameArea, State> _states = new();
    readonly HeistMissionController _missions = new();
    readonly HeistEncounter _encounter;

    public HeistModule() => _encounter = new(_missions);

    uint? LockerOf(Player player)
    {
        if (_states.TryGetValue(player.Area, out var state) && state.Locker != 0)
            return state.Locker;
        if (HeistTables.IsRogueHarbour(player.Layout.Id))
        {
            var existing = player.Area.Objects.SnapshotCreates().FirstOrDefault(o => o.TypeHash == HubLockerTypeHash);
            if (existing.Id != 0)
            {
                var (x, y, _, _, _) = HubLockerPlacement(player);
                var s = _states.GetOrCreateValue(player.Area);
                s.Locker = existing.Id;
                s.LockerAt = (x, y);
                s.LockerReach = (QuestObjectTypes.Find(HubLockerType)?.Size ?? 4) + 2;
                return existing.Id;
            }
            return null;
        }
        foreach (var (id, entry) in player.HideoutEditor.All())
        {
            if (entry.Key == "heist-locker")
            {
                _states.GetOrCreateValue(player.Area).Locker = id;
                return id;
            }
        }
        return null;
    }

    static (int X, int Y, float Rotation, float? Z, string Model) HubLockerPlacement(Player player)
    {
        var obj = player.Layout.Level?.RoomObjects.FirstOrDefault(o => o.Type == HubLockerType);
        return obj is not null
            ? (obj.X, obj.Y, obj.Rotation, obj.Z, string.IsNullOrEmpty(obj.Model) ? HubLockerModel : obj.Model)
            : (HubLockerFallback.X, HubLockerFallback.Y, HubLockerFallback.Rotation, null, HubLockerModel);
    }

    async Task SpawnRogueHarbourLocker(Player player)
    {
        var state = _states.GetOrCreateValue(player.Area);
        await state.Gate.WaitAsync();
        try
        {
            if (state.Locker != 0 && player.Area.Objects.Has(state.Locker)) return;
            var (x, y, rot, z, model) = HubLockerPlacement(player);
            var info = QuestObjectTypes.Find(HubLockerType);
            int reach = Math.Max(1, info?.Size ?? 4) + 2;
            var existing = player.Area.Objects.SnapshotCreates().FirstOrDefault(o => o.TypeHash == HubLockerTypeHash);
            if (existing.Id != 0)
            {
                state.Locker = existing.Id;
                state.LockerAt = (x, y);
                state.LockerReach = reach;
                if (info?.Blocking == true) player.SetObjectBlocker(existing.Id, x, y, Math.Max(1, info.Size), info.ActorOrChest);
                return;
            }
            var typeRow = ObjectTypes.All().FirstOrDefault(t => t.Type == HubLockerType);
            if (info is null || typeRow.Type is null || !QuestObject.CanSerialize(info.Components, true)) return;
            var states = ObjectTypes.StateMachine(typeRow.Row, ObjectTypes.SharedStates());
            if (states is null) return;
            uint lockerId = player.TakeObjectId();
            var obj = new QuestObject(x, y, info.Components, rot, z, model == info.AnimatedModel ? null : model)
            {
                // HeistStash.ot: interactable = 0 enables targetable; interactable = 1 disables targetable.
                StateMachine = states.Set("interactable", 0),
            };
            byte[] packet = InstanceEntities.CreateObject(lockerId, HubLockerTypeHash, obj.Blob());
            if (!await SendWorldCreate(player, lockerId, () => packet,
                $"0x02bb Rogue Harbour Heist Locker 0x{lockerId:x} at ({x}, {y})", wake: true, awaitBirth: false))
                return;
            if (info.Blocking) player.SetObjectBlocker(lockerId, x, y, Math.Max(1, info.Size), info.ActorOrChest);
            state.Locker = lockerId;
            state.LockerAt = (x, y);
            state.LockerReach = reach;
        }
        finally { state.Gate.Release(); }
    }

    public static void LoadData() => HeistTables.LoadGameData();

    /// <inheritdoc/>
    public void Load(IModuleContext module)
    {
        LoadData();
        string id = module.Manifest.Id;
        GameEvents.ItemCurrencyEffect.Add(id, HeistEnchantments.Effect);
        VendorStock.Provide(id, WhakanoStock.NpcId, WhakanoStock.Open);
        module.Lifetime.Own(new Cleanup(() =>
        {
            _states.Clear();
            _missions.Clear();
            _encounter.Clear();
        }));

        GameEvents.NpcUsesLeagueFlags.Add(id, (_, npc) => npc.Id.StartsWith(NpcPrefix, StringComparison.Ordinal));
        // Kurai in Act 6 Lioneye's Watch (part2_beach_town.arm L157).
        GameEvents.ExtraTownNpcs.Add(id, player => player.Layout.Hash == StashCatalog.LioneyesWatchAct6
            ? TownNpcs.PlacementsFor(player, new TownNpcs.Line("Metadata/NPC/League/Heist/TheBossLioneyes", 240, 378, -0.853181f, Z: -310.462f))
            : []);

        GameEvents.Packet(InstanceWaypoints.VisitHeistHubId).Add(id, async (player, _) =>
        {
            await VisitRogueHarbour(player, "World panel Rogue Harbour pin");
            return true;
        });
        GameEvents.Packet(InstanceItems.CommandId).Add(id, async (player, bytes) =>
        {
            if (InstanceItems.ReadCommand(bytes).Id != InstanceItems.WarpToHeistHubCommand) return false;
            await VisitRogueHarbour(player, "/heist");
            return true;
        });
        GameEvents.ItemUse.Add(id, (player, row, item, type) => UseHeistCoin(module, player, row, item, type));

        GameEvents.HideoutReady.Add(id, async player =>
        {
            if (!player.Character.LeagueQuestFlags.Contains(Quests.League.HeistFoundCoin)
                && !player.Character.LeagueQuestFlags.Contains(Quests.League.HeistVisitedHub))
                return;
            if (await WorldOf(PlayerOf(player)).SpawnHideoutStation(HideoutSlot.Small, LockerType, "heist-locker", "Heist Locker") is { } lockerId)
                _states.GetOrCreateValue(player.Area).Locker = lockerId;
        });

        GameEvents.ObjectUse.Add(id, async (player, use, at) =>
        {
            if (await _encounter.OnObjectUse(player, use, at))
                return true;

            bool isLocker = LockerOf(player) is uint locker && use.TargetId == locker;
            if (!isLocker)
            {
                lock (player.HideoutDoodads)
                    isLocker = player.HideoutDoodads.TryGetValue(use.TargetId, out var doodad)
                        && (doodad.Type == LockerType || doodad.Type == "Metadata/MiscellaneousObjects/Heist/HeistStash");
            }
            if (!isLocker) return false;
            var world = WorldOf(player);
            bool reached = _states.TryGetValue(player.Area, out var state) && state.LockerAt is { } pos
                ? await world.WalkUpTo(pos.X, pos.Y, state.LockerReach, at)
                : await world.WalkUpToStation(use.TargetId, at);
            if (reached)
                await world.OpenWindow(HeistLocker.LockerWindow, InstanceWaypoints.HeistLockerUi, "0x007b open native Heist Locker (HeistStashOpen)");
            return true;
        });

        GameEvents.PlayerEntered.Add(id, async player =>
        {
            if (HeistTables.IsRogueHarbour(player.Layout.Id))
            {
                await SpawnRogueHarbourLocker(player);
                await RepairLegacyQuestContracts(player);
                await HeistProgress.EnsureRogueUnlocks(player);
                await HeistProgress.SendState(player, reason: "entered Rogue Harbour");
            }
            await _encounter.OnPlayerEntered(module, player);
        });

        // Populate authentic AreaLevel, Biome, Objective, and Job on Quest Contracts offered by Rogue Harbour NPCs.
        GameEvents.RewardItem.Add(id, (player, _, item, type) =>
            HeistTables.IsAnyContract(type) ? HeistItems.PopulateQuestContract(item, type, Random.Shared) : item);

        GameEvents.AreaTick.Add(id, start =>
            HeistTables.IsMissionInstance(start) ? _missions.OnTick : null);

        GameEvents.MonsterKilled.Add(id, _encounter.OnMonsterKilled);
        GameEvents.PlayerDied.Add(id, (player, _) => _encounter.OnPlayerDied(player));
        GameEvents.Stats.Add(id, (Action<StatSheet>)(sheet =>
        {
            if (_encounter.ActiveRun(sheet.Player) is not { } run) return;
            var mods = run.Modifiers ?? HeistModifiers.Compute(sheet.Player, run.Crew, run.MissionItem);
            bool escaping = _missions.For(sheet.Player).LockdownActive || _missions.For(sheet.Player).LockdownFinished;
            mods.ApplyPlayerCombatStats(sheet, escaping);
        }));

        // Faustus / vendor fencing: selling any Heist Target Objective pays out its full Rogue's Marker value.
        GameEvents.VendorRecipe.Add(id, ctx =>
        {
            var coinBase = ctx.Catalog.ById(HeistTables.HeistCoinPath);
            if (coinBase is null) return;
            int totalMarkers = 0;
            int fenced = 0;
            foreach (var entry in ctx.Offered)
            {
                if (ctx.Remaining(entry.Id) <= 0) continue;
                var type = ctx.Catalog.ByHash(entry.Item.TypeHash);
                if (type?.Class != "HeistObjective" && entry.Item.HeistObjective is null) continue;
                if (!ctx.TryConsume(entry.Id, 1)) continue;
                totalMarkers += HeistItems.MarkerSellValue(ctx.Catalog, entry.Item);
                fenced++;
            }
            if (totalMarkers <= 0) return;
            int maxStack = Math.Max(1, (int)coinBase.MaxStack);
            int remaining = totalMarkers;
            var stacks = new List<Item>();
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, maxStack);
                stacks.Add(ItemCatalog.Create(coinBase) with { StackSize = (ushort)chunk });
                remaining -= chunk;
            }
            ctx.AddRewards(stacks, $"Fence {fenced} Heist Target(s) for {totalMarkers} Rogue's Markers");
        });

        GameEvents.InventoryRefusal.Add(id, HeistPlanning.Refusal);
        GameEvents.InventoryPlace.Add(id, (player, place) => Task.FromResult(HeistLocker.RefusedPlace(module, player, place)));
        GameEvents.LockerAffinityStore.Add(id, HeistLocker.StoreFromAffinityAsync);

        GameEvents.MessagesHandled.Add(id, async (player, ids) =>
        {
            if (!HeistTables.IsRogueHarbour(player.Layout.Id)) return;
            if (ids.Contains(InstanceItems.PlaceItemId) || ids.Contains(InstanceItems.PickUpItemId)
                || ids.Contains(InstanceItems.MissionSlotMoveId) || ids.Contains(InstanceHeist.LockerMoveId))
                await HeistProgress.SendState(player, reason: "inventory updated in Rogue Harbour");
        });

        GameEvents.NpcOption.Add(id, async talk =>
        {
            if (talk.Category is "BuyItems" or "EndlessHeistContracts")
            {
                SpawnedNpc? npc;
                uint npcObject = talk.Player.TalkingTo;
                lock (talk.Player.Npcs) npc = talk.Player.Npcs.GetValueOrDefault(npcObject);
                if (talk.Category == "EndlessHeistContracts"
                    || (npc is not null && string.Equals(npc.Npc.Id, HeistTables.WhakanoNpcId, StringComparison.OrdinalIgnoreCase)))
                {
                    if (npc is not null)
                        await OpenWhakanoContractShop(module, talk.Player, npcObject, npc, forceRefresh: false);
                    else
                    {
                        await WorldOf(talk.Player).NpcClose("0x0084 close NPC dialogue for Contract Shop");
                        await BuyContractFromWhakano(module, talk.Player, null);
                    }
                    return true;
                }
            }

            if (talk.Category == "OpenHeistNPCBlueprint")
            {
                SpawnedNpc? npc;
                lock (talk.Player.Npcs) npc = talk.Player.Npcs.GetValueOrDefault(talk.Player.TalkingTo);
                byte revealerRow = npc is not null && HeistTables.RevealerByNpcRow.TryGetValue(npc.Npc.Row, out byte rev) ? rev : (byte)0;
                await WorldOf(talk.Player).NpcClose("0x0084 close NPC dialogue for Heist screen");
                await HeistProgress.SendState(talk.Player, reason: "open reveal blueprint screen");
                await talk.ModPlayer.Send(
                    InstanceWaypoints.OpenUi(HeistPlanning.BlueprintUi, revealerRow, unchecked((uint)-1)),
                    $"0x007b open HeistBlueprint reveal ({talk.Npc}: revealer {revealerRow}, NPCTalk {talk.Row})");
                return true;
            }

            if (OpenScreen().Match(talk.Script) is not { Success: true } call) return false;
            string screen = call.Groups[1].Value;
            byte ui = screen switch
            {
                "HeistMission" => HeistPlanning.MissionUi,
                "HeistBlueprint" => HeistPlanning.BlueprintUi,
                "HeistNPCInventory" => HeistPlanning.NpcInventoryUi,
                _ => 0,
            };
            if (ui == 0) return false;
            await WorldOf(talk.Player).NpcClose("0x0084 close NPC dialogue for Heist screen");
            await HeistProgress.SendState(talk.Player, reason: $"open {screen}");
            await talk.ModPlayer.Send(InstanceWaypoints.OpenUi(ui, Argument(call.Groups[2]), Argument(call.Groups[3])),
                $"0x007b open {screen} ({talk.Npc}: \"{talk.Option}\", NPCTalk {talk.Row})");
            return true;
        });

        GameEvents.Packet(InstanceHeist.LockerMoveId).Add(id, (player, bytes) =>
            HeistLocker.HandleLockerMove(module, player, bytes));
        GameEvents.Packet(InstanceHeist.SignContractId).Add(id, (player, bytes) =>
            HeistPlanning.HandleSignContract(module, player, bytes, _encounter));
        GameEvents.Packet(InstanceHeist.RevealBlueprintId).Add(id, (player, bytes) =>
            HeistPlanning.HandleRevealBlueprint(module, player, bytes));
        GameEvents.Packet(InstanceHeist.ConfirmBlueprintId).Add(id, (player, _) =>
            HeistPlanning.HandleConfirmBlueprint(module, player, _encounter));
        GameEvents.Packet(InstanceHeist.SetBlueprintCrewId).Add(id, (player, bytes) =>
            HeistPlanning.HandleSetBlueprintCrew(module, player, bytes));

        GameEvents.Command(id, "heist",
            "/heist <status|sell|shop [refresh|lvl]|wing [1-4]|take <1-5>|give contract|blueprint|trinket|gear|markers [lvl]>",
            (player, args) => HandleHeistCommand(module, player, args));
    }

    /// <summary>Upgrades any previously-claimed level-1 Quest Contracts in inventory or Heist Locker to their true area level.</summary>
    static async Task RepairLegacyQuestContracts(Player player)
    {
        var items = ItemsOf(player);
        var catalog = ItemsFor(player);
        byte[] rows = [PlayerInventories.MainInventory, PlayerInventories.ExpandedInventory, HeistTables.ContractMissionRow, HeistTables.HeistLockerRow];
        foreach (byte row in rows)
        {
            var removed = new List<uint>();
            var added = new List<InventoryItem>();
            Saves.Atomically(() =>
            {
                foreach (var entry in items.Items(row).ToArray())
                {
                    var type = catalog.ByHash(entry.Item.TypeHash);
                    if (type is null || !HeistItems.NeedsContractRepair(entry.Item, type)) continue;
                    var fixedItem = HeistItems.PopulateQuestContract(entry.Item, type, Random.Shared);
                    if (items.Remove(row, entry.Id) is null) continue;
                    removed.Add(entry.Id);
                    if (items.Add(row, entry.X, entry.Y, fixedItem) is { } placed)
                        added.Add(placed);
                }
            });
            if (removed.Count > 0)
                await PlayerOf(player).Send(
                    InstanceItems.InventoryChange(PlayerInventories.InventoryId(row), items.NextRevision(row), removed, added),
                    $"0x00bf repair {removed.Count} legacy level-1 Heist quest contract(s) in row {row}");
        }
    }

    /// <summary>Opens Whakano, the Barber's native Contracts Shop window (S→C 0x00c0 + 0x008c) with persistent per-character
    /// stock that refreshes on level-up, when sold out, or via <c>/heist shop refresh</c>.</summary>
    async Task OpenWhakanoContractShop(IModuleContext module, Player player, uint npcObject, SpawnedNpc npc, bool forceRefresh)
    {
        var catalog = ItemsFor(player);
        var rolls = RollsFor(player);
        var items = ItemsOf(player);
        string charName = CharacterName(player);
        string league = player.Character.League ?? "Standard";
        int level = Math.Max(1, player.Pools.Level);
        string stockKey = VendorStock.Key(HeistTables.WhakanoNpcId, league);

        var chanceOrb = catalog.Find("Orb of Chance") ?? catalog.Find("Scroll of Wisdom");
        var alchOrb = catalog.Find("Orb of Alchemy") ?? chanceOrb;

        const int starterSlots = 14;
        int endgameSlots = level >= 68 ? 12 : 0;
        int totalSlots = starterSlots + endgameSlots;

        Item? GenerateContract(int slot)
        {
            bool endgame = slot >= starterSlots;
            int areaLevel = endgame
                ? Math.Clamp(level - (slot % 3), 68, 83)
                : Math.Clamp(level, 45, 67);
            var biome = HeistTables.Biomes.Length > 0
                ? HeistTables.Biomes[slot % HeistTables.Biomes.Length]
                : null;
            var explicitType = biome is not null ? catalog.Row(biome.ContractBaseRow) : null;
            byte? forcedJob = biome is { AllowedJobs.Length: > 0 }
                ? biome.AllowedJobs[(slot / Math.Max(1, HeistTables.Biomes.Length)) % biome.AllowedJobs.Length]
                : null;
            var built = HeistItems.BuildContract(catalog, rolls, areaLevel, Random.Shared,
                explicitType: explicitType is { Supported: true } ? explicitType : null,
                rollRarity: endgame,
                forcedJobRow: forcedJob);
            if (built is null) return null;
            var currency = endgame ? alchOrb : chanceOrb;
            return currency is null ? built : built with { Price = [(currency.Hash, 1u)] };
        }

        var state = Saves.Atomically(() =>
        {
            var json = CharacterSaves.ModuleData(charName, stockKey);
            var old = json is null ? null : JsonSerializer.Deserialize<VendorStock.State>(json);
            bool soldOut = old is not null && old.Entries.Count > 0 && old.Entries.All(e => e.Sold);
            bool levelledUp = old is not null && level > old.Level;
            bool needRebuild = forceRefresh || old is null || levelledUp || soldOut || old.Entries.Count < totalSlots;
            var entries = needRebuild ? new List<VendorStock.Entry>() : new List<VendorStock.Entry>(old!.Entries);
            bool changed = needRebuild;
            if (needRebuild)
            {
                for (int i = 0; i < totalSlots; i++)
                {
                    if (GenerateContract(i) is not { } contract) continue;
                    entries.Add(new VendorStock.Entry(
                        Guid.NewGuid(),
                        level + 1,
                        CharacterSaves.ToSaved(contract, catalog.Mods),
                        Price: [.. contract.Price.Select(p => new VendorStock.Cost(p.TypeHash, p.Amount))]));
                }
            }
            var current = new VendorStock.State(level, entries, level >= 68 ? 1 : 0);
            if (changed)
                CharacterSaves.ChangeModuleData(charName, stockKey, _ => JsonSerializer.Serialize(current));
            return current;
        });

        var starterOffers = new List<(Item Item, Guid Token)>();
        var endgameOffers = new List<(Item Item, Guid Token)>();
        for (int i = 0; i < state.Entries.Count; i++)
        {
            var entry = state.Entries[i];
            if (entry.Sold) continue;
            var restored = CharacterSaves.FromSaved(entry.Item, catalog) with
            {
                Price = entry.Price is null ? [] : [.. entry.Price.Select(p => (p.Currency, p.Amount))],
            };
            if (i < starterSlots) starterOffers.Add((restored, entry.Token));
            else endgameOffers.Add((restored, entry.Token));
        }

        var tabs = new List<NpcShops.ShopTab>();
        var finite = new Dictionary<uint, Guid>();

        void AddContractTab(string tabName, List<(Item Item, Guid Token)> offers)
        {
            var page = new List<InventoryItem>();
            byte x = 0, y = 0;
            foreach (var (item, token) in offers)
            {
                uint id = items.NewItemId();
                page.Add(new InventoryItem(id, x, y, item));
                finite[id] = token;
                if (++x >= 12) { x = 0; y++; }
                if (y >= 11) break;
            }
            tabs.Add(new NpcShops.ShopTab(tabName, page));
        }

        AddContractTab("Contracts", starterOffers);
        if (endgameOffers.Count > 0)
            AddContractTab("Endgame Contracts", endgameOffers);

        player.BenchOpen = false;
        player.ModuleWindow = null;
        var ids = tabs.Select((_, i) => NpcShops.FirstTabId + (uint)i).ToList();
        lock (player.Npcs)
            player.Shop = new OpenShop(npc, tabs.SelectMany((t, i) => t.Items.Select(item => (Tab: ids[i], Item: item))).ToDictionary(p => p.Item.Id))
            {
                StockKey = stockKey,
                Finite = finite,
            };

        for (int i = 0; i < tabs.Count; i++)
            await PlayerOf(player).Send(
                InstanceInventories.AddInventory(ids[i], NpcShops.Tab, NpcShops.Manager, tabs[i].Items),
                $"0x00c0 Whakano shop tab {ids[i]} \"{tabs[i].Name}\": {tabs[i].Items.Count} contract(s)");
        player.InNpcTalk = false;
        await PlayerOf(player).Send(
            InstanceNpcs.Dialogue(npcObject, 0, false, ids,
                [.. tabs.Select(t => new InstanceNpcs.Choice(unchecked((int)t.TabColour), t.Name))]),
            $"0x008c open Whakano Contracts Shop ({tabs.Sum(t => t.Items.Count)} contracts)");
        module.Log($"{charName}: opened Whakano Contracts Shop ({tabs.Sum(t => t.Items.Count)} contracts, refresh={forceRefresh})");
    }

    async Task BuyContractFromWhakano(IModuleContext module, Player player, int? explicitLevel)
    {
        var items = ItemsOf(player);
        var catalog = ItemsFor(player);
        uint coinHash = InstanceEntities.ObjectTypeHash(HeistTables.HeistCoinPath);
        int level = explicitLevel is int lv ? Math.Clamp(lv, 45, 83) : Math.Clamp(player.Pools.Level, 45, 83);
        int cost = 100;

        int mainMarkers = items.Count(PlayerInventories.MainInventory, coinHash);
        int lockerMarkers = items.Count(HeistTables.HeistLockerRow, coinHash);
        bool hasAnyContract = items.Items(PlayerInventories.MainInventory)
            .Concat(items.Items(HeistTables.HeistLockerRow))
            .Any(e => catalog.ByHash(e.Item.TypeHash)?.Class == "HeistContract");
        if (mainMarkers + lockerMarkers < cost)
        {
            if (hasAnyContract)
            {
                await PlayerOf(player).Tell($"Whakano's Contract costs {cost} Rogue's Markers (you have {mainMarkers + lockerMarkers}).");
                return;
            }
            cost = 0; // Free starter Contract if player is out of both Markers and Contracts!
        }

        var built = HeistItems.BuildContract(catalog, RollsFor(player), level, Random.Shared);
        var builtType = built is not null ? catalog.ByHash(built.TypeHash) : null;
        if (built is null || builtType is null)
        {
            await PlayerOf(player).Tell("No Heist Contract base found in catalog.");
            return;
        }

        PlayerInventories.Payment? mainPay = null, lockerPay = null;
        InventoryItem? placed = null;
        string? err = null;
        Saves.Atomically(() =>
        {
            var shape = ShapeOf(built);
            var slot = shape is not null ? items.FindEmptySlot([PlayerInventories.MainInventory], shape.Value, ShapeOf) : null;
            if (slot is null) { err = "No room in your inventory for a Heist Contract."; return; }
            if (cost > 0)
            {
                int fromMain = Math.Min(items.Count(PlayerInventories.MainInventory, coinHash), cost);
                int fromLocker = cost - fromMain;
                if (fromMain > 0) mainPay = items.Pay(PlayerInventories.MainInventory, coinHash, fromMain);
                if (fromLocker > 0) lockerPay = items.Pay(HeistTables.HeistLockerRow, coinHash, fromLocker);
            }
            placed = items.Add(slot.Value.Row, slot.Value.Cell.X, slot.Value.Cell.Y, built);
        });

        if (err is not null) { await PlayerOf(player).Tell(err); return; }
        if (placed is null) return;

        if (mainPay is not null)
            await PlayerOf(player).Send(
                InstanceItems.InventoryChange(PlayerInventories.InventoryId(PlayerInventories.MainInventory),
                    items.NextRevision(PlayerInventories.MainInventory), mainPay.Removed, mainPay.Changed),
                "0x00bf pay Whakano contract markers (main)");
        if (lockerPay is not null)
            await PlayerOf(player).Send(
                InstanceItems.InventoryChange(PlayerInventories.InventoryId(HeistTables.HeistLockerRow),
                    items.NextRevision(HeistTables.HeistLockerRow), lockerPay.Removed, lockerPay.Changed),
                "0x00bf pay Whakano contract markers (locker)");
        await PlayerOf(player).Send(
            InstanceItems.InventoryChange(PlayerInventories.InventoryId(PlayerInventories.MainInventory),
                items.NextRevision(PlayerInventories.MainInventory), [], [placed]),
            $"0x00bf buy contract {placed.Id}");

        string jobDesc = built.HeistContract is { Jobs.Count: > 0 } c
            ? $"{HeistTables.JobName(c.Jobs[0].Row)} Lv{c.Jobs[0].Level}"
            : "Heist";
        await PlayerOf(player).Tell(cost == 0
            ? $"[Whakano] Starter Contract granted free: {builtType.Name} (Area Lv {level}, {jobDesc}). Give it to Adiyah!"
            : $"[Whakano] Purchased {builtType.Name} (Area Lv {level}, {jobDesc}) for {cost} Rogue's Markers.");
        module.Log($"{PlayerOf(player).Character}: bought {builtType.Name} (Lv {level}) for {cost} Markers");
    }

    async Task FenceObjectivesInInventory(Player player)
    {
        var items = ItemsOf(player);
        var catalog = ItemsFor(player);
        var coinBase = catalog.ById(HeistTables.HeistCoinPath);
        if (coinBase is null) return;

        var removedIds = new List<uint>();
        var added = new List<InventoryItem>();
        int totalMarkers = 0;
        int fenced = 0;

        Saves.Atomically(() =>
        {
            foreach (var entry in items.Items(PlayerInventories.MainInventory).ToArray())
            {
                var type = catalog.ByHash(entry.Item.TypeHash);
                if (type?.Class != "HeistObjective" && entry.Item.HeistObjective is null) continue;
                if (items.Remove(PlayerInventories.MainInventory, entry.Id) is null) continue;
                removedIds.Add(entry.Id);
                totalMarkers += HeistItems.MarkerSellValue(catalog, entry.Item);
                fenced++;
            }
            if (totalMarkers <= 0) return;
            int remaining = totalMarkers;
            int maxStack = Math.Max(1, (int)coinBase.MaxStack);
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, maxStack);
                var stack = ItemCatalog.Create(coinBase) with { StackSize = (ushort)chunk };
                var shape = ShapeOf(stack);
                var slot = shape is not null ? items.FindEmptySlot([PlayerInventories.MainInventory], shape.Value, ShapeOf) : null;
                if (slot is null) break;
                if (items.Add(slot.Value.Row, slot.Value.Cell.X, slot.Value.Cell.Y, stack) is { } placed)
                    added.Add(placed);
                remaining -= chunk;
            }
        });

        if (fenced == 0)
        {
            await PlayerOf(player).Tell("[Faustus] You have no Heist Target Objectives in your inventory to fence. (You can also drag them into Faustus's Sell Items window!)");
            return;
        }
        await PlayerOf(player).Send(
            InstanceItems.InventoryChange(PlayerInventories.InventoryId(PlayerInventories.MainInventory),
                items.NextRevision(PlayerInventories.MainInventory), removedIds, added),
            $"0x00bf fence {fenced} Heist objectives for {totalMarkers} Markers");
        await PlayerOf(player).Tell($"[Faustus] Fenced {fenced} Heist Target(s) for {totalMarkers} Rogue's Markers!");
    }

    async Task HandleHeistCommand(IModuleContext module, Player player, string[] parts)
    {
        if (parts.Length == 0)
        {
            await VisitRogueHarbour(player, "/heist");
            return;
        }

        string sub = parts[0].ToLowerInvariant();
        if (sub == "status")
        {
            var progress = HeistProgress.Load(player);
            bool trinketUnlocked = ClientHasQuestFlag(player, Quests.HeistTrinketSlotUnlocked);
            var trinket = ItemsOf(player).Items(HeistTables.TrinketRow).FirstOrDefault();
            var mods = HeistModifiers.Compute(player, Enumerable.Range(0, InstanceHeist.RogueCount).Select(i => (byte)i).ToArray());
            await PlayerOf(player).Tell(
                $"[Heist] Reveals: Whakano {progress.WhakanoReveals}, Gianna {progress.GiannaReveals} (40% off), Niles {progress.NilesReveals} (10% off) | Trinket Slot: {(trinketUnlocked ? (trinket is not null ? "Unlocked (Equipped)" : "Unlocked (Empty)") : "Locked (run 1 Grand Heist wing)")}");
            var summary = new List<string>();
            for (byte r = 0; r < HeistTables.Rogues.Length && r < InstanceHeist.RogueCount; r++)
            {
                var rogue = HeistTables.Rogues[r];
                var jobs = new List<string>();
                for (int ji = 0; ji < rogue.Jobs.Length && ji < rogue.MaxJobLevels.Length; ji++)
                {
                    byte jRow = rogue.Jobs[ji];
                    string jName = HeistTables.JobName(jRow);
                    string shortName = jName[..Math.Min(4, jName.Length)];
                    jobs.Add($"{shortName}{HeistProgress.EffectiveJobLevel(player, progress, r, jRow)}/{rogue.MaxJobLevels[ji]}");
                }
                summary.Add($"{rogue.Name}({string.Join(",", jobs)})");
            }
            await PlayerOf(player).Tell($"[Heist Rogues] {string.Join(" | ", summary)}");
            await PlayerOf(player).Tell(
                $"[Heist Crew Bonuses] Alert x{mods.AlertMultiplier(fromChest: true):0.00} | Lockdown {mods.LockdownDurationSeconds():0.0}s | Currency Dup {mods.DuplicateChancePct("Currency")}% | Trinket: {(mods.HasTrinket ? "Active" : "None")}");
            return;
        }

        if (sub == "sell")
        {
            await FenceObjectivesInInventory(player);
            return;
        }

        if (sub == "shop")
        {
            bool refresh = parts.Length > 1 && parts[1].Equals("refresh", StringComparison.OrdinalIgnoreCase);
            if (HeistTables.IsRogueHarbour(player.Layout.Id) && (parts.Length == 1 || refresh))
            {
                KeyValuePair<uint, SpawnedNpc> whakano = default;
                lock (player.Npcs)
                    whakano = player.Npcs.FirstOrDefault(kv => string.Equals(kv.Value.Npc.Id, HeistTables.WhakanoNpcId, StringComparison.OrdinalIgnoreCase));
                if (whakano.Value is not null)
                {
                    await OpenWhakanoContractShop(module, player, whakano.Key, whakano.Value, forceRefresh: refresh);
                    return;
                }
            }
            int? lv = parts.Length > 1 && int.TryParse(parts[1], out int parsed) ? parsed : null;
            await BuyContractFromWhakano(module, player, lv);
            return;
        }

        if (sub == "wing")
        {
            if (!HeistTables.IsRogueHarbour(player.Layout.Id))
            {
                await PlayerOf(player).Tell("Return to Rogue Harbour to launch a Grand Heist Blueprint wing.");
                return;
            }
            var items = ItemsOf(player);
            var bpEntry = items.Items(HeistTables.BlueprintMissionRow).FirstOrDefault(e => e.Item.HeistBlueprint is { Confirmed: true })
                ?? items.Items(PlayerInventories.MainInventory).FirstOrDefault(e => e.Item.HeistBlueprint is { Confirmed: true });
            if (bpEntry is null)
            {
                await PlayerOf(player).Tell("No confirmed Blueprint found in Adiyah's Blueprint table or your inventory.");
                return;
            }
            int? wingIdx = parts.Length > 1 && int.TryParse(parts[1], out int w) ? w - 1 : null;
            await _encounter.LaunchBlueprintWingPortal(module, player, bpEntry, wingIdx);
            return;
        }

        if (sub == "take" && parts.Length > 1 && int.TryParse(parts[1], out int idx))
        {
            await _encounter.ClaimCurioCaseByIndex(player, idx);
            return;
        }

        if (sub == "give" && parts.Length > 1)
        {
            await GiveHeistTestItem(player, parts[1].ToLowerInvariant(), parts.Length > 2 && int.TryParse(parts[2], out int lv) ? lv : Math.Clamp(player.Pools.Level, 68, 83));
            return;
        }

        await PlayerOf(player).Tell("Usage: /heist <status|sell|shop [lvl]|wing [1-4]|take <1-5>|give contract|blueprint|trinket|gear|markers [lvl]>");
    }

    static async Task GiveHeistTestItem(Player player, string kind, int level)
    {
        var catalog = ItemsFor(player);
        var rolls = RollsFor(player);
        bool hardMode = player.LeagueModule?.HardMode == true;
        var rng = Random.Shared;
        Item? built = kind switch
        {
            "contract" => HeistItems.BuildContract(catalog, rolls, level, rng),
            "blueprint" or "bp" => HeistItems.BuildBlueprint(catalog, rolls, level, hardMode, rng, fullyRevealed: false),
            "blueprint_full" or "bp_full" => HeistItems.BuildBlueprint(catalog, rolls, level, hardMode, rng, fullyRevealed: true),
            "trinket" => HeistItems.BuildTrinket(catalog, rolls, level, rng),
            "gear" or "equipment" => HeistItems.BuildRogueEquipment(catalog, rolls, level, rng),
            "markers" or "coins" => catalog.ById(HeistTables.HeistCoinPath) is { } coin
                ? ItemCatalog.Create(coin) with { StackSize = (ushort)Math.Clamp(level * 100, 1000, Math.Max(1000, (int)coin.MaxStack)) }
                : null,
            _ => null,
        };
        var builtType = built is not null ? catalog.ByHash(built.TypeHash) : null;
        if (built is null || builtType is null)
        {
            await PlayerOf(player).Tell("Unknown kind. Use: contract, blueprint, blueprint_full, trinket, gear, markers.");
            return;
        }
        var items = ItemsOf(player);
        InventoryItem? placed = null;
        Saves.Atomically(() =>
        {
            var shape = ShapeOf(built);
            var slot = shape is not null ? items.FindEmptySlot([PlayerInventories.MainInventory], shape.Value, ShapeOf) : null;
            if (slot is not null)
                placed = items.Add(slot.Value.Row, slot.Value.Cell.X, slot.Value.Cell.Y, built);
        });
        if (placed is null) { await PlayerOf(player).Tell("Inventory full."); return; }
        await PlayerOf(player).Send(
            InstanceItems.InventoryChange(PlayerInventories.InventoryId(PlayerInventories.MainInventory),
                items.NextRevision(PlayerInventories.MainInventory), [], [placed]),
            $"0x00bf /heist give {kind}");
        await PlayerOf(player).Tell($"[Heist] Granted {builtType.Name} (ilvl {built.ItemLevel}).");
    }

    static uint Argument(Group g) => g.Success && int.TryParse(g.Value, out int v) ? unchecked((uint)v) : 0;

    static async Task VisitRogueHarbour(Player player, string why)
    {
        if (player.Closed || player.LeavingArea || player.PendingTransfer is not null
            || player.PlayerLife == 0 || player.Character.HardcoreDeathRecorded) return;
        if (!player.Character.LeagueQuestFlags.Contains(Quests.League.HeistVisitedHub))
        {
            await PlayerOf(player).Tell("Use a Rogue's Marker in a town or hideout (Act 6+) to unlock the Rogue Harbour.");
            return;
        }
        if (AreaTransitionCatalog.HashOf(WaypointCatalog.HeistHub) is { } harbour && player.Layout.Hash != harbour)
            await ChangeArea(player, new PendingTransfer(harbour, 0, false, AtSpawn: true)
            {
                TransitionType = InstanceTransfer.TransitionWaypoint,
            }, why);
    }

    static async Task<bool> UseHeistCoin(IModuleContext module, Player player, byte row, InventoryItem item, ItemCatalog.BaseType type)
    {
        if (!type.Id.Equals(HeistCoinId, StringComparison.Ordinal)) return false;
        if (player.Closed || player.LeavingArea || player.PendingTransfer is not null || player.PlayerLife == 0) return true;
        if (row is not (PlayerInventories.MainInventory or PlayerInventories.ExpandedInventory)) return true;

        bool inTownOrHideout = WaypointCatalog.Areas.IsTown(player.Layout.Hash)
            || HideoutCatalog.ByArea(player.Layout.Hash) is not null;
        if (!inTownOrHideout)
        {
            await PlayerOf(player).Tell("Rogue's Markers can only be used in a town or hideout.");
            return true;
        }
        if (!ClientHasQuestFlag(player, "Visited-6_town")
            && !player.Character.LeagueQuestFlags.Contains(Quests.League.HeistVisitedHub))
        {
            await PlayerOf(player).Tell("You must reach Act 6 before travelling to the Rogue Harbour.");
            return true;
        }

        var items = ItemsOf(player);
        PlayerInventories.Consumption? consumed = null;
        Saves.Atomically(() => consumed = items.ConsumeOne(row, item.Id));
        if (consumed is null) return true;

        uint invId = PlayerInventories.InventoryId(row);
        await PlayerOf(player).Send(
            InstanceItems.InventoryChange(invId, items.NextRevision(row), [item.Id],
                consumed.Left is { } left ? [left] : []),
            "0x0013 consumed 1 Rogue's Marker");

        if (!ClientHasQuestFlag(player, Quests.UsedHeistCoin))
            await SetQuestFlags(player, [Quests.UsedHeistCoin]);
        var missing = new List<int>();
        if (!player.Character.LeagueQuestFlags.Contains(Quests.League.HeistFoundCoin))
            missing.Add(Quests.League.HeistFoundCoin);
        if (!player.Character.LeagueQuestFlags.Contains(Quests.League.HeistVisitedHub))
            missing.Add(Quests.League.HeistVisitedHub);
        if (missing.Count > 0)
            await SetLeagueQuestFlags(player, missing);

        if (AreaTransitionCatalog.HashOf(WaypointCatalog.HeistHub) is { } harbour && player.Layout.Hash != harbour)
        {
            module.Log($"{PlayerOf(player).Character} used Rogue's Marker -> Rogue Harbour");
            await ChangeArea(player, new PendingTransfer(harbour, 0, false, AtSpawn: true)
            {
                TransitionType = InstanceTransfer.TransitionTownPortal,
            }, "Rogue's Marker to Rogue Harbour");
        }
        return true;
    }
}
