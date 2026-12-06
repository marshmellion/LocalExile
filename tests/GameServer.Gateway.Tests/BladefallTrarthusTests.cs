using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

public class BladefallTrarthusTests
{
    // #584: the client times Bladefall of Trarthus' volleys by the virtual bladefall_volley_frequency_ms in the skill record;
    // 0 hung it on the first use. The original server's figures at 691 maximum mana: a volley every ~625 ms and
    // mana_spent_per_minute 2073, and each volley's ground blade in the blob below (its base-data entry left out).
    [Fact]
    public void Volley_interval_mana_spent_and_ground_blade_match_the_original_server()
    {
        var skills = new SkillCatalog();
        int effect = skills.EffectRow(BladefallVolleys.EffectId);
        Assert.True(effect >= 0);
        var own = skills.EffectStats(effect, 1).ToDictionary(kv => kv.Item1, kv => kv.Item2);
        var stats = new StatCatalog();
        int Own(string name) => stats.Key(name) is uint key ? own.GetValueOrDefault(key) : 0;
        Assert.Equal(700, Own("bladefall_base_volley_frequency_ms"));
        Assert.Equal(300, Own("base_mana_cost_%_per_minute"));

        Assert.Equal(625, BladefallVolleys.FrequencyMs(Own("bladefall_base_volley_frequency_ms"),
            Own("bladefall_volley_frequency_+%_per_100_maximum_mana"), 691));
        Assert.Equal(700, BladefallVolleys.FrequencyMs(700, 2, 99));
        Assert.Equal(2073, BladefallVolleys.ManaPerMinute(Own("base_mana_cost_%_per_minute"), 691));
        var conn = new Player(new(1, "bladefall", 100, 100, 100, 100, null, []), 1, 1);
        var state = conn.BladefallTrarthus = new(1, 2, 3) { CostPerMinute = 300 };
        Assert.Equal(5, Game.BladefallManaSpent(conn, 1));
        state.ManaCostPctPerMinute = 300;
        conn.Pools = conn.Pools with { Mana = 600 };
        Assert.Equal(30, Game.BladefallManaSpent(conn, 1));
        conn.Pools = conn.Pools with { Mana = 900 };
        Assert.Equal(45, Game.BladefallManaSpent(conn, 1));
        conn.Pools = conn.Pools with { Mana = 600 };
        Assert.Equal(30, Game.BladefallManaSpent(conn, 1));
        state.PaysLife = true;
        Assert.Equal(0, Game.BladefallManaSpent(conn, 1));
        Assert.Equal(0u, Lifetap.PayOngoingLife(4, .75, ref state.LifeCostCarry, out bool exhausted));
        Assert.False(exhausted);
        Assert.Equal(1u, Lifetap.PayOngoingLife(4, .5, ref state.LifeCostCarry, out exhausted));
        Assert.Equal(.25, state.LifeCostCarry);
        Assert.Equal(2u, Lifetap.PayOngoingLife(3, 5, ref state.LifeCostCarry, out exhausted));
        Assert.True(exhausted);
        Assert.NotNull(BladefallVolleys.BuffRow(BladefallVolleys.CostBuff));
        Assert.NotNull(BladefallVolleys.BuffRow(BladefallVolleys.BladesBuff));

        var blade = new GroundBladeObject(386, 321, BitConverter.UInt32BitsToSingle(0x3f5cb72e), 7781).Blob();
        Assert.Equal(Convert.FromHexString(
            "0200" + "82010000" + "41010000" + "2EB75C3F" + "0100" + "0000"
            + "0B" + "651E0000" + "02000000" + "00000000" + "0000803F" + "01" + "01000000" + "00"), blade);
    }

    [Fact]
    public void Bladefall_of_Trarthus_per_minute_cost_respects_reduced_mana_cost_and_efficiency()
    {
        var skills = new SkillCatalog();
        int effect = skills.EffectRow(BladefallVolleys.EffectId);
        Assert.True(effect >= 0);

        var player = new Player(new(1, "bladefall-cost", 100, 100, 100, 100, null, []), 1, 1);
        player.Pools = player.Pools with { Mana = 100_000, Life = 5_000 };

        var own = new Dictionary<uint, int> { [Stat.BaseManaCostPctPerMinute] = 790 };
        var unmodified = new Dictionary<uint, int>(own);
        Assert.Equal(790_000, Game.BladefallCostPerMinute(player, effect, own, unmodified, paysLife: false));

        var reduced87 = new Dictionary<uint, int>(own) { [Stat.BaseManaCostMinusPct] = 87 };
        Assert.Equal(102_700, Game.BladefallCostPerMinute(player, effect, own, reduced87, paysLife: false));

        var reduced100 = new Dictionary<uint, int>(own) { [Stat.BaseManaCostMinusPct] = 105 };
        Assert.Equal(0, Game.BladefallCostPerMinute(player, effect, own, reduced100, paysLife: false));

        var withEfficiency = new Dictionary<uint, int>(own) { [ItemChargeCosts.ManaEfficiency] = 100 };
        Assert.Equal(395_000, Game.BladefallCostPerMinute(player, effect, own, withEfficiency, paysLife: false));
    }

    [Fact]
    public void BladefallManaSpent_recalculates_from_pool_without_dropping_reduced_mana_cost_or_supports()
    {
        var reducedFlask = new UtilityFlasks.Utility(0, 0, "flask_utility_diamond", [], 10.0, 20, 60);

        // Fallback path when no gem is equipped: pool changes preserve reduced mana cost from player stats.
        var unequipped = new Player(new(1, "bladefall-fallback", 100, 100, 100, 100, null, []), 1, 1);
        unequipped.Pools = unequipped.Pools with { Mana = 600 };
        unequipped.UtilityFlaskEffects.Start(new UtilityFlasks.Active(
            ItemId: 1, Slot: 0, Name: "Diamond Flask", Flask: reducedFlask, Buff: 1, ExtraBuff: null,
            Stats: [new("reduced mana cost", Stat.BaseManaCostMinusPct, 50)],
            Started: -1, Ends: double.PositiveInfinity));
        unequipped.BladefallTrarthus = new(1, 2, 3) { CostPerMinute = 900, ManaCostPctPerMinute = 300, ShownManaCostPerMinute = 900 };
        Assert.Equal(15, Game.BladefallManaSpent(unequipped, 1));
        unequipped.Pools = unequipped.Pools with { Mana = 1_200 };
        Assert.Equal(30, Game.BladefallManaSpent(unequipped, 1));
        Assert.Equal(1_800, unequipped.BladefallTrarthus.CostPerMinute);

        // Gem-equipped path: ongoing BladefallManaSpent preserves both support cost multipliers and player cost reductions.
        string path = Path.Combine(Path.GetTempPath(), $"bladefall-cost-{Guid.NewGuid():N}.db");
        var previous = Program.GameLogicOrNull;
        Saves.Open(path);
        Program.SetGameLogic(new GameServer.Modules.Game.GameLogic());
        var player = new Player(new(1, "BladefallCostCheck", 1000, 1000, 100, 100, null, []), 1, 1)
        {
            Character = { Name = "BladefallCostCheck", Experience = CharacterStats.ExperienceFor(100) },
            PlayerLife = 2_000,
            PlayerMana = 10_000,
            Pools = new(100, 2_000, 10_000, int.MaxValue, 0, Strength: 1000, Dexterity: 1000, Intelligence: 1000),
            LeagueModule = new(new League("test", "Standard", false, false), new HashSet<string>(["Game"])),
        };
        try
        {
            Item Gem(string name, int level)
            {
                var type = Program.Items.FindGem(name)!.Value;
                return ItemCatalog.Create(type.Type) with
                {
                    GemVariant = type.Variant.Index,
                    GemExperience = Program.Items.Gem(type.Type)!.ExperienceFor(level),
                };
            }
            var bladefallGem = Gem("Bladefall of Trarthus", 20);
            var addedLightningGem = Gem("Added Lightning Damage Support", 20);
            var sword = ItemCatalog.Create(Program.Items.Find(
                "Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/OneHandSword1")!) with
            {
                Sockets =
                [
                    new ItemSocket(SocketColour.Green, bladefallGem),
                    new ItemSocket(SocketColour.Blue, addedLightningGem),
                ],
                Links = [2],
            };
            Game.ItemsOf(player).Add(PlayerInventories.Weapon1, 0, 0, sword);
            ushort skillId = Game.GemSkillEffects(player).Single(g => Game.IsBladefallTrarthus(g.Effect)).Id;

            player.UtilityFlaskEffects.Start(new UtilityFlasks.Active(
                ItemId: 2, Slot: 0, Name: "Diamond Flask", Flask: reducedFlask, Buff: 2, ExtraBuff: null,
                Stats: [new("reduced mana cost", Stat.BaseManaCostMinusPct, 80)],
                Started: -1, Ends: double.PositiveInfinity));

            var supported = Game.SupportedSkill(player, skillId);
            Assert.Equal(120, Assert.Single(supported.Supports).CostMultiplier);
            var merged = Game.SupportedStats(player, skillId);
            int expectedInitial = Game.BladefallCostPerMinute(player, supported.Effect, supported.Stats, merged, paysLife: false);
            Assert.True(expectedInitial > 0);
            // 10_000 * 300% = 30_000/min raw; Added Lightning 120% -> 36_000/min; -80% cost -> 7_200/min (120/s).
            Assert.Equal(7_200, expectedInitial);

            var state = player.BladefallTrarthus = new(1, 2, skillId)
            {
                CostPerMinute = expectedInitial,
                ManaCostPctPerMinute = supported.Stats.GetValueOrDefault(Stat.BaseManaCostPctPerMinute),
                ShownManaCostPerMinute = expectedInitial,
            };
            Assert.Equal(expectedInitial / 60.0, Game.BladefallManaSpent(player, 1));
            Assert.Equal(expectedInitial, state.CostPerMinute);

            player.Pools = player.Pools with { Mana = 20_000 };
            Assert.Equal(expectedInitial * 2 / 60.0, Game.BladefallManaSpent(player, 1));
            Assert.Equal(expectedInitial * 2, state.CostPerMinute);
        }
        finally
        {
            PlayerInventories.Forget(player.Character.Name!);
            Program.SetGameLogic(previous!);
            TestEnvironment.ReleaseSaves(path);
        }
    }

    [Fact]
    public void Bladefall_cosmetic_variations_resolve_blades_impacts_and_landed_updates()
    {
        Assert.Equal([0], GroundBladeObject.Landed());
        Assert.Equal(
            [0x0b, 0x98, 0x0f, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x3f],
            GroundBladeObject.Landed(3992));

        Assert.Equal([7776], Game.Art.MiscAnimatedRows("bladefall_ground_blade_audio", 1));
        Assert.Equal([7775], Game.Art.MiscAnimatedRows("bladefall_ground_blade_audio", 2));
        Assert.Equal([7777, 7778, 7779, 7780], Game.Art.MiscAnimatedRows("bladefall_ground_blade_audio", 5));
        Assert.Equal([7782], Game.Art.MiscAnimatedRows("bladefall_ground_blade_audio", 6));
        Assert.Equal([7783], Game.Art.MiscAnimatedRows("bladefall_ground_blade_audio", 7));

        Assert.Equal([3992], Game.Art.MiscAnimatedRows("bladefall_ground_blade", 1));
        Assert.Equal([3993, 3994, 3995, 3996], Game.Art.MiscAnimatedRows("bladefall_ground_blade", 5));
        Assert.Contains("rain_of_blades/trarthan_impact.ao", Game.Art.Animated("bladefall_aoe", 1));
        Assert.Contains("bladefall_saw/bladefall.ao", Game.Art.Animated("bladefall", 5));
    }

    [Fact]
    public async Task Trarthus_impact_effects_start_awake_with_clip_and_cancel_on_end_or_buff_cancel()
    {
        var impactAo = Game.Art.Animated("bladefall_aoe", 0)!;
        var blob = new EffectObject(120, 240, impactAo) { Awake = true, AnimatedFlags = 9, AnimationId = 1 }.Blob();
        Assert.Equal((byte)0x02, blob[0]); // Awake bit in object flags (no delayed 0x01a9 wake needed).
        var w = new BlobWriter();
        w.U8(0x02).U8(0).Positioned(120, 240, 0);
        int animatedOffset = w.ToArray().Length;
        Assert.Equal((byte)0x09, blob[animatedOffset]); // Animated bit 0 (.ao path) + bit 3 (explicit clip).
        var expectedTail = new BlobWriter().U32(1).U32(0).F32(1).U8(0).ToArray();
        Assert.Equal(expectedTail, blob[^expectedTail.Length..]);

        // Lockstep (default) sends next sequence with flags 0x0101; Predictive with suppressPredictiveLocalEvents sends 0x0100.
        using var f = new TriggeredSummonTests.Fixture();
        var pred = f.Player;
        byte[] lockstepAction = Game.PlayerInstantAction(pred, 0x0103, (10, 20), suppressPredictiveLocalEvents: true);
        Assert.Equal("0101", Convert.ToHexString(lockstepAction[16..18]));
        pred.Connection.LockstepClient = false;
        byte[] predAction = Game.PlayerInstantAction(pred, 0x0103, (10, 20), suppressPredictiveLocalEvents: true);
        Assert.Equal("FFFF0100", Convert.ToHexString(predAction[14..18]));

        // EndBladefallTrarthus invokes & clears tracked ImpactRemovals and clears both buffs.
        ushort costRow = BladefallVolleys.BuffRow(BladefallVolleys.CostBuff)!.Value;
        ushort bladesRow = BladefallVolleys.BuffRow(BladefallVolleys.BladesBuff)!.Value;
        var state = pred.BladefallTrarthus = new(1, 2, 0x0103);
        int removedCount = 0;
        state.ImpactRemovals.Add(() => removedCount++);
        state.ImpactRemovals.Add(() => removedCount++);
        pred.Area.Buffs.Set(pred.Id, new(costRow, pred.Id, 0x0103, List: [0]));
        pred.Area.Buffs.Set(pred.Id, new(bladesRow, pred.Id, 0x0103));
        pred.Area.Buffs.Publish();

        await Game.EndBladefallTrarthus(pred, "out of mana");
        Assert.Null(pred.BladefallTrarthus);
        Assert.True(state.Ended);
        Assert.Equal(2, removedCount);
        Assert.Empty(state.ImpactRemovals);
        Assert.False(pred.Area.Buffs.Has(pred.Id, costRow, pred.Id));
        Assert.False(pred.Area.Buffs.Has(pred.Id, bladesRow, pred.Id));

        // CancelRemovableBuff on righteous_blades cancels active Bladefall of Trarthus and its impact visuals.
        Game.LoadBuffCancelData();
        Assert.True(Game.IsRemovableBuff(bladesRow));
        var cancelState = pred.BladefallTrarthus = new(3, 4, 0x0103);
        int cancelledImpacts = 0;
        cancelState.ImpactRemovals.Add(() => cancelledImpacts++);
        pred.Area.Buffs.Set(pred.Id, new(costRow, pred.Id, 0x0103, List: [0]));
        pred.Area.Buffs.Publish();
        ushort liveBladesInstance = pred.Area.Buffs.Next;
        pred.Area.Buffs.Set(pred.Id, new(bladesRow, pred.Id, 0x0103));
        pred.Area.Buffs.Publish();

        Assert.Equal(bladesRow, pred.Area.Buffs.Find(pred.Id, liveBladesInstance)?.Row);
        Assert.True(await Game.CancelRemovableBuff(pred, liveBladesInstance));
        Assert.Null(pred.BladefallTrarthus);
        Assert.True(cancelState.Ended);
        Assert.Equal(1, cancelledImpacts);
        Assert.Empty(cancelState.ImpactRemovals);
        Assert.False(pred.Area.Buffs.Has(pred.Id, bladesRow, pred.Id));
        Assert.False(pred.Area.Buffs.Has(pred.Id, costRow, pred.Id));
    }
}
