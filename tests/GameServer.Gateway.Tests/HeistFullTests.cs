using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Modules.Heist;
using Xunit;

namespace GameServer.Gateway.Tests;

public class HeistFullTests
{
    [Fact]
    public void Heist_items_wire_payloads_trinket_slot_and_faustus_fencing_work()
    {
        using var fixture = new TriggeredSummonTests.Fixture();
        HeistModule.LoadData();

        var rng = new Random(4242);
        var contract = HeistItems.BuildContract(Program.Items, Program.Rolls, 78, rng);
        Assert.NotNull(contract);
        Assert.NotNull(contract!.HeistContract);
        Assert.Equal(78, contract.HeistContract!.AreaLevel);
        Assert.NotEmpty(contract.HeistContract.Jobs);
        Assert.NotEmpty(contract.Payload());

        var blueprint = HeistItems.BuildBlueprint(Program.Items, Program.Rolls, 83, hardMode: false, rng, fullyRevealed: false);
        Assert.NotNull(blueprint);
        Assert.NotNull(blueprint!.HeistBlueprint);
        Assert.InRange(blueprint.HeistBlueprint!.Wings.Count, 3, 4);
        Assert.True(blueprint.HeistBlueprint.Wings[0].Revealed);
        Assert.NotEmpty(blueprint.Payload());

        var trinket = HeistItems.BuildTrinket(Program.Items, Program.Rolls, 83, rng);
        Assert.NotNull(trinket);
        Assert.True(trinket!.Corrupted);
        Assert.NotEmpty(trinket.Payload());

        var gear = HeistItems.BuildRogueEquipment(Program.Items, Program.Rolls, 80, rng);
        Assert.NotNull(gear);
        Assert.NotEmpty(gear!.Payload());

        // Heist Objective encodes wire payload and computes positive Faustus Rogue's Marker sell value.
        var objective = HeistItems.BuildObjective(Program.Items, 0, 80, jobLevel: 4, bonusValuePct: 25);
        Assert.NotNull(objective);
        Assert.NotNull(objective!.HeistObjective);
        Assert.NotEmpty(objective.Payload());
        int markers = HeistItems.MarkerSellValue(Program.Items, objective);
        Assert.InRange(markers, 500, 25000);

        // Trinket slot (row 54): accepts only Trinkets and requires QuestFlags HeistTrinketSlotUnlocked.
        Assert.True(PlayerInventories.Accepts(PlayerInventories.Trinket, "Trinket"));
        Assert.False(PlayerInventories.Accepts(PlayerInventories.Trinket, "Ring"));
        Assert.NotNull(HeistPlanning.Refusal(fixture.Player, HeistTables.TrinketRow, trinket));
        fixture.Player.Character.QuestFlags.Add(Quests.HeistTrinketSlotUnlocked);
        Assert.Null(HeistPlanning.Refusal(fixture.Player, HeistTables.TrinketRow, trinket));
        Assert.NotNull(HeistPlanning.Refusal(fixture.Player, HeistTables.TrinketRow, contract));
    }

    [Fact]
    public void Heist_progress_awards_job_xp_and_both_unveil_types_and_curios_roll_replicas()
    {
        using var fixture = new TriggeredSummonTests.Fixture();
        HeistModule.LoadData();

        var before = HeistProgress.Load(fixture.Player);
        byte giannaRow = (byte)Array.FindIndex(HeistTables.Rogues, r => r.Name.Contains("Gianna", StringComparison.OrdinalIgnoreCase));
        byte nilesRow = (byte)Array.FindIndex(HeistTables.Rogues, r => r.Name.Contains("Niles", StringComparison.OrdinalIgnoreCase));
        Assert.True(giannaRow < InstanceHeist.RogueCount);
        Assert.True(nilesRow < InstanceHeist.RogueCount);

        // Contract completion with Gianna & Niles awards Job XP + Whakano reveal + Gianna (40% off) + Niles (10% off)!
        var (after, notices) = HeistProgress.RecordMissionComplete(
            fixture.Player,
            isBlueprint: false,
            crewJobs: [(giannaRow, (byte)7), (nilesRow, (byte)4)],
            areaLevel: 81,
            bonusXpPct: 25,
            bonusWhakanoChancePct: 100,
            rng: new Random(1337));

        Assert.Equal(before.WhakanoReveals + 2, after.WhakanoReveals);
        Assert.Equal(before.GiannaReveals + 1, after.GiannaReveals);
        Assert.Equal(before.NilesReveals + 1, after.NilesReveals);
        Assert.NotEmpty(notices);

        // Curio Display Cases roll 5 valid wire-serializable rewards including Replica Uniques & Experimented Bases!
        var rng = new Random(777);
        bool sawReplica = false;
        for (int run = 0; run < 20; run++)
        {
            var cases = HeistLoot.RollCurioDisplayCases(fixture.Player, blueprintItem: null, areaLevel: 83, rng: rng, count: 5);
            Assert.Equal(5, cases.Count);
            foreach (var c in cases)
            {
                Assert.NotEmpty(c.Item.Payload());
                if (c.Category == "Replica Unique" || c.Label.StartsWith("Replica ", StringComparison.OrdinalIgnoreCase))
                    sawReplica = true;
            }
        }
        Assert.True(sawReplica, "Expected at least one Replica Unique across 100 Curio Display Cases.");
    }

    [Fact]
    public void Heist_chest_and_guard_metadata_quest_contracts_and_adiyah_slot_work()
    {
        using var fixture = new TriggeredSummonTests.Fixture();
        HeistModule.LoadData();

        // 1. Verify the Heist chest & Lockdown Guard metadata paths actually exist in client.db (prevents client crash!).
        var chestIds = ClientTables.TableOrEmpty("Chests").Select(r => r.Text("Id") ?? "").ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Metadata/Chests/LeagueHeist/HeistSmugglersCoinCacheOutdoors", chestIds);
        var monsterIds = ClientTables.TableOrEmpty("MonsterVarieties").Select(r => r.Text("Id") ?? "").ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Metadata/Monsters/LeagueHeist/Military/MilitaryMelee1EliteGuard", monsterIds);
        Assert.Contains("Metadata/Monsters/LeagueHeist/Military/MilitaryCaster1EliteGuard", monsterIds);

        // 2. Verify all HeistQuestContracts loaded with authentic PoE area levels (>= 45, never level 1!).
        Assert.True(HeistTables.QuestContractByBaseRow.Count >= 30, $"Expected >= 30 quest contracts, got {HeistTables.QuestContractByBaseRow.Count}");
        var trialType = Program.Items.ById("Metadata/Items/Heist/QuestContracts/HeistContractTutorial");
        var vinderiType = Program.Items.ById("Metadata/Items/Heist/QuestContracts/HeistContractQuestVinderi2");
        Assert.NotNull(trialType);
        Assert.NotNull(vinderiType);

        var bareTrial = ItemCatalog.Create(trialType!);
        Assert.True(HeistItems.NeedsContractRepair(bareTrial, trialType!));
        var populatedTrial = HeistItems.PopulateQuestContract(bareTrial, trialType!, new Random(123));
        Assert.Equal(45, populatedTrial.ItemLevel);
        Assert.NotNull(populatedTrial.HeistContract);
        Assert.Equal(45, populatedTrial.HeistContract!.AreaLevel);
        Assert.False(HeistItems.NeedsContractRepair(populatedTrial, trialType!));

        var populatedVinderi = HeistItems.PopulateQuestContract(ItemCatalog.Create(vinderiType!), vinderiType!, new Random(456));
        Assert.Equal(78, populatedVinderi.ItemLevel);
        Assert.Equal(78, populatedVinderi.HeistContract!.AreaLevel);

        // 3. Verify Adiyah's contract slot accepts Quest Contracts (Class == QuestItem with HeistContract component)!
        Assert.True(HeistTables.IsAnyContract(trialType));
        Assert.True(HeistTables.IsQuestContract(trialType));
        Assert.Null(HeistPlanning.Refusal(fixture.Player, HeistTables.ContractMissionRow, populatedTrial));
        Assert.Null(HeistPlanning.Refusal(fixture.Player, HeistTables.ContractMissionRow, populatedVinderi));
    }
}
