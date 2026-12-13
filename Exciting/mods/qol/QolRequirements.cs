using GameServer.Core.Protocol.Instance;

/// <summary>Item restrictions, each a switch (settings: requirements). The client checks an item's level requirement
/// against the byte the server sends with it, and its attribute requirements against virtual_*_for_requirements.
/// Gems' attribute checks use <see cref="GameEvents.RequirementAttribute"/> and hand rules use
/// <see cref="PlayerInventories.IgnoreHandRules"/> / <see cref="PlayerInventories.TwoHandedInOffHand"/>.</summary>
public sealed partial class QolMod
{
    sealed record RequirementChoices(bool NoLevel = false, bool NoStrength = false, bool NoDexterity = false,
        bool NoIntelligence = false, bool Gems = true, bool AnyHands = false, bool TwoHandedOffHand = false);

    Func<Item, int>? _ownLevel;
    Func<Item, int>? _levelWrapper;
    RequirementChoices _requirements = new();

    const int Plenty = 1_000_000;

    void LoadRequirements(IModContext mod)
    {
        string id = mod.Manifest.Id;
        _requirements = _choices.Requirements ?? new();
        var r = _requirements;
        if (r.NoLevel)
        {
            _ownLevel = Item.LevelRequirementOf;
            _levelWrapper = _ => 0;
            Item.LevelRequirementOf = _levelWrapper;
        }
        GameEvents.Stats.Add(id, sheet =>
        {
            if (_requirements.NoStrength) sheet.Add(Stat.VirtualStrengthForRequirements, Plenty);
            if (_requirements.NoDexterity) sheet.Add(Stat.VirtualDexterityForRequirements, Plenty);
            if (_requirements.NoIntelligence) sheet.Add(Stat.VirtualIntelligenceForRequirements, Plenty);
        });
        GameEvents.RequirementAttribute.Add(id, (_, attribute, _) =>
            !_requirements.Gems ? null
            : attribute == Stat.Strength && _requirements.NoStrength || attribute == Stat.Dexterity && _requirements.NoDexterity
                || attribute == Stat.Intelligence && _requirements.NoIntelligence ? Plenty : null);
        PlayerInventories.IgnoreHandRules = r.AnyHands;
        PlayerInventories.TwoHandedInOffHand = r.TwoHandedOffHand;
        _log($"requirements: level {(r.NoLevel ? "off" : "on")}, strength {(r.NoStrength ? "off" : "on")}, dexterity {(r.NoDexterity ? "off" : "on")}, " +
            $"intelligence {(r.NoIntelligence ? "off" : "on")}, any hands {(r.AnyHands ? "on" : "off")}, two-handed off hand {(r.TwoHandedOffHand ? "on" : "off")}");
    }

    /// <summary>Restores any hooked delegates and hand-rule switches cleanly on unload/dispose.</summary>
    void DisposeRequirements()
    {
        _requirements = new();
        if (_levelWrapper is not null && ReferenceEquals(Item.LevelRequirementOf, _levelWrapper))
            Item.LevelRequirementOf = _ownLevel;
        _levelWrapper = null;
        _ownLevel = null;
        PlayerInventories.IgnoreHandRules = false;
        PlayerInventories.TwoHandedInOffHand = false;
    }
}
