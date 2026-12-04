namespace GameServer.Gateway.Tests;

public sealed class ManaCostReductionTests
{
    static Func<uint, int> Stats(int reduction, int flat = 0, int increase = 0) => stat =>
        stat == Stat.BaseManaCostMinusPct ? reduction
        : stat == Stat.SkillManaCostPlus ? flat
        : stat == Stat.ManaCostPlusPct ? increase
        : 0;

    // The published cost takes a floored reduction off the base: base 55 with a flat -14 publishes 16 at 47% less
    // (flooring the product would give 15) and 14 at 50% less (13).
    [Fact]
    public void Reduced_mana_cost_floors_the_reduction_amount()
    {
        Assert.Equal(16, ManaRecoveryRules.Cost(55, Stats(47, flat: -14)));
        Assert.Equal(14, ManaRecoveryRules.Cost(55, Stats(50, flat: -14)));
        Assert.Equal(10, ManaRecoveryRules.Cost(13, Stats(30)));
    }

    [Fact]
    public void Mana_cost_without_a_fractional_reduction_is_unchanged()
    {
        Assert.Equal(30, ManaRecoveryRules.Cost(60, Stats(50)));
        Assert.Equal(60, ManaRecoveryRules.Cost(60, Stats(0)));
        Assert.Equal(0, ManaRecoveryRules.Cost(60, Stats(100)));
    }

    [Fact]
    public void Cost_over_time_applies_reduced_mana_cost_efficiency_and_ignores_flat_cost()
    {
        // Reduced mana cost scales per-minute cost over time and clamps to 0 at >= 100%, without applying upfront flat -cost.
        Assert.Equal(479_316, ManaRecoveryRules.CostOverTime(3_687_040, Stats(87, flat: -14)));
        Assert.Equal(0, ManaRecoveryRules.CostOverTime(3_687_040, Stats(100, flat: -14)));
        Assert.Equal(0, ManaRecoveryRules.CostOverTime(3_687_040, Stats(105, flat: -14)));

        // Increased mana cost and mana cost efficiency also apply to cost-over-time skills.
        int WithEff(uint stat) => stat == Stat.BaseManaCostMinusPct ? 50
            : stat == ItemChargeCosts.ManaEfficiency ? 100
            : 0;
        Assert.Equal(150, ManaRecoveryRules.CostOverTime(600, WithEff));

        // Link skills also respect generic BaseManaCostMinusPct and link cost efficiency in addition to link-specific modifiers.
        Assert.Equal(300, Game.EffectiveLinkCostPerMinute(600, Stats(50), _ => 0));
        Assert.Equal(0, Game.EffectiveLinkCostPerMinute(600, Stats(100), _ => 0));
        Assert.Equal(200, Game.EffectiveLinkCostPerMinute(600,
            k => k == Stat.BaseManaCostEfficiencyPlusPctOfLinkSkills ? 50 : k == Stat.LinkSkillCostPlusPctFinal ? -50 : 0, _ => 0));
    }
}
