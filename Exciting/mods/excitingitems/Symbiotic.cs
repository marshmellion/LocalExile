using System.Runtime.CompilerServices;
using GameServer.Core.Protocol.Instance;

// Symbiotic pairs: a boss or a strongbox sometimes drops two linked rares (four of each one's modifiers fractured).
// Each one's note names the pair and its Resonance, a set effect of a strong unique's worth that is only there while
// both are worn: the server then carries the effect's modifiers on the first of the two (as enchantments), and takes
// them off again when either comes off.
public sealed partial class ExcitingItemsMod
{
    sealed record SymbioticChoices(bool Enabled = true, int BossChance = 60, int StrongboxChance = 150, int Fractured = 4,
        int Modifiers = 6, string[]? Classes = null, string[]? Resonances = null, bool Announce = true);

    // A Resonance: its name, then the stats (Stats.dat Ids) and values it gives.
    static readonly string[] DefaultResonances =
    [
        "Vitality: base_maximum_life 300",
        "Aegis: base_maximum_energy_shield 200",
        "Tailwind: base_movement_velocity_+% 30",
        "Unbroken: base_cannot_be_frozen 1, base_cannot_be_stunned 1, cannot_be_inflicted_by_corrupted_blood 1",
        "Tide: num_magic_utility_flasks_always_apply_rightmost 1, magic_utility_flask_effect_+% 40",
        "Ascendance: all_skill_gem_level_+ 2",
        "Bulwark: additional_maximum_all_resistances_% 4, base_resist_all_elements_% 30",
        "Tempo: attack_and_cast_speed_+% 25",
        "Precision: base_critical_strike_multiplier_+ 60",
        "Conflux: max_frenzy_charges 1, max_power_charges 1, max_endurance_charges 1",
        "Ruin: damage_+% 60",
        "Stonehide: base_additional_physical_damage_reduction_% 12",
    ];
    static readonly string[] DefaultSymbioticClasses = ["Ring", "Amulet", "Belt", "Helmet", "Gloves", "Boots", "Body Armour"];

    static readonly System.Text.RegularExpressions.Regex PairNote = new(@"Symbiotic pair #([0-9A-F]{6})-([AB])[^\n]*\nResonance \(([^)]+)\)[^\n]*");

    static (string Pair, char Half, string Resonance)? PairOf(Item item) =>
        item.Note is { Length: > 0 } n && PairNote.Match(n) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value[0], m.Groups[3].Value) : null;

    Dictionary<string, uint>? _statIds;

    /// <summary>The Resonances by name: the modifiers that carry each (one single-stat Mods.dat row per stat, with the
    /// Resonance's own value) and its text for the note.</summary>
    Dictionary<string, (List<(ModCatalog.Mod Mod, int Value)> Mods, string Text)> Resonances(ModCatalog mods)
    {
        _statIds ??= GameServer.Core.ClientTables.TableOrNull("Stats") is { } table
            ? table.Select((r, i) => (Id: r.Text("Id") ?? "", i)).Where(p => p.Id.Length > 0).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => (uint)(g.First().i + 1)) : [];
        var result = new Dictionary<string, (List<(ModCatalog.Mod, int)>, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in (_choices.Symbiotic ?? new()).Resonances is { Length: > 0 } own ? own : DefaultResonances)
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var carried = new List<(ModCatalog.Mod, int)>();
            foreach (string part in line[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] bits = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (bits.Length != 2 || !int.TryParse(bits[1], out int value) || !_statIds.TryGetValue(bits[0], out uint stat)) continue;
                if (mods.All.Where(m => m.Stats.Count == 1 && m.Stats[0].Id == stat).OrderBy(m => m.Domain == 1 ? 0 : 1).ThenBy(m => m.Row).FirstOrDefault() is { } def)
                    carried.Add((def, value));
            }
            if (carried.Count > 0) result[line[..colon].Trim()] = (carried, line[(colon + 1)..].Trim());
        }
        return result;
    }

    static readonly Dictionary<string, string> ResonanceWords = new()
    {
        ["base_maximum_life"] = "+{0} to maximum Life", ["base_maximum_energy_shield"] = "+{0} to maximum Energy Shield",
        ["base_movement_velocity_+%"] = "{0}% increased Movement Speed", ["base_cannot_be_frozen"] = "Cannot be Frozen",
        ["base_cannot_be_stunned"] = "Cannot be Stunned", ["cannot_be_inflicted_by_corrupted_blood"] = "Corrupted Blood cannot be inflicted on you",
        ["num_magic_utility_flasks_always_apply_rightmost"] = "Your {0} rightmost Magic Utility Flask(s) always apply",
        ["magic_utility_flask_effect_+%"] = "Magic Utility Flasks have {0}% increased effect", ["all_skill_gem_level_+"] = "+{0} to Level of all Skill Gems",
        ["additional_maximum_all_resistances_%"] = "+{0}% to all maximum Resistances", ["base_resist_all_elements_%"] = "+{0}% to all Elemental Resistances",
        ["attack_and_cast_speed_+%"] = "{0}% increased Attack and Cast Speed", ["base_critical_strike_multiplier_+"] = "+{0}% to Critical Strike Multiplier",
        ["max_frenzy_charges"] = "+{0} to Maximum Frenzy Charges", ["max_power_charges"] = "+{0} to Maximum Power Charges",
        ["max_endurance_charges"] = "+{0} to Maximum Endurance Charges", ["damage_+%"] = "{0}% increased Damage",
        ["base_additional_physical_damage_reduction_%"] = "{0}% additional Physical Damage Reduction",
    };

    static string ResonanceText(string stats) => string.Join("; ", stats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(p => p.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(b => b.Length == 2)
        .Select(b => ResonanceWords.TryGetValue(b[0], out string? words) ? string.Format(words, b[1]) : $"{b[0]} {b[1]}"));

    /// <summary>Two linked rares for this level, or none when the data has no bases or no Resonance.</summary>
    List<ItemDrops.Drop> MakePair(Player player, int level, Random random)
    {
        var c = _choices.Symbiotic ?? new();
        var catalog = Game.ItemsFor(player);
        var rolls = Game.RollsFor(player);
        var resonances = Resonances(catalog.Mods);
        if (resonances.Count == 0) return [];
        var classes = (c.Classes is { Length: > 0 } own ? own : DefaultSymbioticClasses).OrderBy(_ => random.Next()).ToList();
        var made = new List<(Item Item, ItemCatalog.BaseType Type)>();
        foreach (string cls in classes)
        {
            if (made.Count == 2) break;
            var bases = catalog.All.Where(t => t.Class == cls && t.Supported && t.DropLevel > 0 && t.DropLevel <= Math.Max(1, level) && !t.Id.Contains("Royale")
                && !t.Name.Contains("Playtest") && !System.Text.RegularExpressions.Regex.IsMatch(t.Id, @"E\d+$") && !t.Tags.Contains("not_for_sale"))
                .OrderByDescending(t => t.DropLevel).Take(8).ToList();
            if (bases.Count == 0) continue;
            var type = bases[random.Next(bases.Count)];
            var (sockets, links) = catalog.DropSockets(type, level, random);
            var item = ItemCatalog.Create(type, sockets, links, random: random) with { ItemLevel = (byte)Math.Clamp(level, 1, 100) };
            item = rolls.Roll(item, ItemRarity.Rare, random, (Math.Clamp(c.Modifiers, 1, 6), 3)) with { Identified = true };
            int explicits = item.Mods.Count(m => m.Section == ModSection.Explicit);
            made.Add((item with { FracturedCount = (byte)Math.Min(explicits, Math.Max(0, c.Fractured)) }, type));
        }
        if (made.Count < 2) return [];
        string pair = random.Next(0x1000000).ToString("X6");
        var (name, (_, stats)) = resonances.ElementAt(random.Next(resonances.Count));
        string Note(char half, string partner) =>
            $"Symbiotic pair #{pair}-{half}: linked to the {partner} of the same pair\nResonance ({name}) while both are worn: {ResonanceText(stats)}";
        return
        [
            new(Marked(catalog, made[0].Item with { Note = Note('A', made[1].Type.Name) }), made[0].Type),
            new(Marked(catalog, made[1].Item with { Note = Note('B', made[0].Type.Name) }), made[1].Type),
        ];
    }

    int _nextPair;

    void SymbioticDrops(DropRoll d)
    {
        var c = _choices.Symbiotic ?? new();
        bool forced = Volatile.Read(ref _nextPair) == 1;
        if (!c.Enabled && !forced) return;
        if (!forced && (d.Monster.Rarity != MonsterRarity.Unique || c.BossChance <= 0 || Random.Shared.Next(c.BossChance) != 0)) return;
        var pair = MakePair(d.Player, d.Monster.Level, Random.Shared);
        if (pair.Count != 2) return;
        Interlocked.Exchange(ref _nextPair, 0);
        d.AddTransform(drops => drops.AddRange(pair));
        if (c.Announce) Tell(d.Player, $"* A Symbiotic pair dropped: {pair[0].Type.Name} and {pair[1].Type.Name}, linked. Wear both for their Resonance.");
    }

    void SymbioticChests(Player player, string kind, string id, List<ItemDrops.Drop> drops)
    {
        var c = _choices.Symbiotic ?? new();
        if (!c.Enabled || c.StrongboxChance <= 0 || !kind.EndsWith("strongbox", StringComparison.Ordinal) || Random.Shared.Next(c.StrongboxChance) != 0) return;
        int level = drops.Count > 0 ? drops.Max(x => (int)x.Item.ItemLevel) : player.Pools.Level;
        var pair = MakePair(player, level, Random.Shared);
        if (pair.Count != 2) return;
        drops.AddRange(pair);
        if (c.Announce) Tell(player, $"* A Symbiotic pair was in the strongbox: {pair[0].Type.Name} and {pair[1].Type.Name}, linked.");
    }

    readonly ConditionalWeakTable<Player, StrongBox<long>> _pairCheck = new();

    /// <summary>Once a second: the Resonance's modifiers are on half A of a pair exactly while both halves are worn.</summary>
    async Task SymbioticTick(Player player)
    {
        if (!player.Connection.PlayerSent || player.Closed || player.LeavingArea) return;
        var next = _pairCheck.GetValue(player, _ => new StrongBox<long>(0));
        long now = Environment.TickCount64;
        if (now < next.Value) return;
        next.Value = now + 1000;
        var inventory = Game.ItemsOf(player);
        var worn = inventory.EquipmentSnapshot();
        var carried = inventory.Items(PlayerInventories.MainInventory).Select(i => (Row: PlayerInventories.MainInventory, Item: i)).ToList();
        if (!worn.Concat(carried).Any(e => PairOf(e.Item.Item) is not null)) return;
        var mods = Game.ItemsFor(player).Mods;
        var resonances = Resonances(mods);
        var wornPairs = worn.Select(e => PairOf(e.Item.Item)).Where(p => p is not null).Select(p => (p!.Value.Pair, p.Value.Half)).ToHashSet();
        bool changedWorn = false;
        foreach (var (row, held, isWorn) in worn.Select(e => (e.Row, e.Item, true)).Concat(carried.Select(e => (e.Row, e.Item, false))))
        {
            if (PairOf(held.Item) is not { } pair || !resonances.TryGetValue(pair.Resonance, out var resonance)) continue;
            var hashes = resonance.Mods.Select(m => m.Mod.Hash).ToHashSet();
            bool has = held.Item.Mods.Any(m => m.Section == ModSection.Enchant && hashes.Contains(m.Hash));
            bool should = isWorn && pair.Half == 'A' && wornPairs.Contains((pair.Pair, 'B'));
            if (has == should) continue;
            var list = held.Item.Mods.Where(m => !(m.Section == ModSection.Enchant && hashes.Contains(m.Hash))).ToList();
            if (should) list.InsertRange(0, resonance.Mods.Select(m => new ItemMod(ModSection.Enchant, m.Mod.Hash, [m.Value])));
            Swap(player, row, held, held.Item with { Mods = list }, should ? "resonance on" : "resonance off");
            changedWorn |= isWorn || should;
            Tell(player, should ? $"Resonance ({pair.Resonance}): {ResonanceText(resonance.Text)}." : $"Resonance ({pair.Resonance}) faded: its pair is no longer worn together.");
        }
        if (changedWorn)
        {
            await Task.Delay(300);
            try { await Game.SendCharacterStats(player, PlayerStatChange.Build); }
            catch (Exception e) { _log($"resonance: stats not refreshed: {e.Message}"); }
        }
    }
}
