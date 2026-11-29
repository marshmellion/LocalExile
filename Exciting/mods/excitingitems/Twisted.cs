using System.Text.Json;
using GameServer.Core.Protocol.Instance;

// Two more of this mod's items (content/craftorbs.json; settings: craftOrbs):
//   Blueprint of the Forged: a unique becomes a Twisted Replica, the same unique with its modifiers turned into
//   their counterparts (another element, another defence, another attribute), a build-defining modifier borrowed
//   from another unique of its class, and every roll range a quarter wider. Four variants per unique.
//   Ink of the Ancestors: right-click; a tattooed passive gets its own bonus back beside the tattoo's, and a small
//   bonus of its own (data/moddata/excitingitems/ink.json; applied through GameEvents.Stats).
public sealed partial class ExcitingItemsMod
{
    const string BlueprintId = "Metadata/Items/Currency/LocalExileForgedBlueprint";
    const string InkId = "Metadata/Items/Currency/LocalExileAncestorInk";
    const string TwistedNote = "Twisted Replica";

    Dictionary<uint, string>? _statNames;
    Dictionary<string, List<ModCatalog.Mod>>? _modsByStats;

    string StatNameOf(uint id)
    {
        if (_statNames is null)
        {
            if (_statIds is null) HeresyRules();
            _statNames = _statIds!.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);
        }
        return _statNames.GetValueOrDefault(id, "");
    }

    // A variant's swaps on stat names, each a ring: a word becomes the next one (the last becomes the first).
    static readonly string[][][] TwistRings =
    [
        [["fire", "cold", "lightning"], ["ignite", "freeze", "shock"], ["burning", "chilled", "shocked"]],
        [["lightning", "cold", "fire"], ["shock", "freeze", "ignite"], ["shocked", "chilled", "burning"]],
        [["life", "energy_shield"], ["attack", "spell"], ["armour", "evasion"], ["strength", "dexterity", "intelligence"], ["physical", "chaos"]],
        [["mana", "life"], ["melee", "projectile"], ["evasion", "energy_shield"], ["dexterity", "intelligence", "strength"], ["critical_strike_chance", "critical_strike_multiplier"]],
    ];
    static readonly string[] TwistNames = ["Elements turned", "Elements reversed", "Body for mind", "Form reshaped"];
    static readonly string[] SynergyWords = ["fire", "cold", "lightning", "chaos", "physical", "minion", "curse", "critical", "bleed", "poison", "totem", "trap", "mine",
        "aura", "flask", "block", "life", "energy_shield", "mana", "attack", "spell", "projectile", "melee", "charge", "ailment", "ignite", "shock", "freeze", "leech", "regeneration"];

    static string Twist(string stat, string[][] rings)
    {
        var parts = stat.Split('_');
        // Two-word names (energy_shield, critical_strike_chance) are matched as written; then single words.
        foreach (var ring in rings.Where(r => r.Any(w => w.Contains('_'))))
            for (int i = 0; i < ring.Length; i++)
                if (stat.Contains(ring[i], StringComparison.Ordinal)) return stat.Replace(ring[i], ring[(i + 1) % ring.Length]);
        bool changed = false;
        for (int p = 0; p < parts.Length; p++)
            foreach (var ring in rings)
            {
                int at = Array.IndexOf(ring, parts[p]);
                if (at < 0) continue;
                parts[p] = ring[(at + 1) % ring.Length];
                changed = true;
                break;
            }
        return changed ? string.Join('_', parts) : stat;
    }

    static (int Min, int Max) Wider((int Min, int Max) range, int percent)
    {
        if (Math.Abs(range.Min) <= 1 && Math.Abs(range.Max) <= 1) return range;   // a flag
        int low = Math.Min(range.Min, range.Max), high = Math.Max(range.Min, range.Max);
        return ((int)Math.Floor(low - Math.Abs(low) * percent / 100.0), (int)Math.Ceiling(high + Math.Abs(high) * percent / 100.0));
    }

    Item BlueprintUse(Player player, Item target, Random random, CraftOrbChoices c)
    {
        const string name = "Blueprint of the Forged";
        if (target.Rarity != ItemRarity.Unique || target.Corrupted || target.Mirrored) { Tell(player, $"{name}: use it on a unique that is not corrupted or mirrored."); return target; }
        if (target.Note?.Contains(TwistedNote, StringComparison.Ordinal) == true) { Tell(player, $"{name}: that is a Twisted Replica already."); return target; }
        var catalog = Game.ItemsFor(player);
        var mods = catalog.Mods;
        var uniques = Game.UniquesFor(player);
        if (catalog.ByHash(target.TypeHash) is not { } type) return target;
        // Which unique it is: the definition on this base whose modifiers the item carries.
        var carried = target.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => m.Hash).ToHashSet();
        var definition = uniques.All.Where(d => catalog.Find(d.BaseTypeId)?.Hash == target.TypeHash)
            .OrderByDescending(d => d.Mods.Count(id => mods.ById(id) is { } m && carried.Contains(m.Hash))).ThenBy(d => Math.Abs(d.Mods.Length - carried.Count)).FirstOrDefault();
        if (definition is null || definition.Mods.Length == 0) { Tell(player, $"{name}: the forge does not know that unique."); return target; }
        _modsByStats ??= mods.All.Where(m => m.Stats.Count > 0 && m.Domain == 1).GroupBy(m => string.Join(",", m.Stats.Select(s => s.Id)))
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.GenerationType == 3 ? 0 : 1).ThenBy(m => m.Row).ToList());
        int variants = Math.Clamp(c.BlueprintVariants, 1, TwistRings.Length);
        int variant = random.Next(variants);
        // The same unique and variant always twist the same way; only the rolls differ.
        var seeded = new Random(unchecked((int)(StableHash(definition.Name) * 31 + variant)));
        var rings = TwistRings[variant];
        var ids = new List<string>();
        var ranges = new List<UniqueCatalog.RollRange>();
        int turned = 0;
        // "from": the unique's own modifier a counterpart stands in for; its ranges carry over, stat for stat, so a
        // unique's 80 to 120 fire damage becomes 80 to 120 cold damage and not the counterpart's own small roll.
        void Take(ModCatalog.Mod mod, UniqueCatalog.RollRange[]? own, ModCatalog.Mod? from = null)
        {
            if (ids.Contains(mod.Id)) return;
            ids.Add(mod.Id);
            var source = from ?? mod;
            for (int s = 0; s < mod.Stats.Count; s++)
            {
                var had = own?.FirstOrDefault(r => r.Mod == source.Id && r.Stat == s && !r.Implicit);
                var plain = s < source.Stats.Count ? (source.Stats[s].Min, source.Stats[s].Max) : (mod.Stats[s].Min, mod.Stats[s].Max);
                var range = Wider(had is not null ? (had.Min, had.Max) : plain, c.BlueprintWiderPercent);
                ranges.Add(new UniqueCatalog.RollRange(mod.Id, s, range.Min, range.Max));
            }
        }
        foreach (string id in definition.Mods)
        {
            if (mods.ById(id) is not { Stats.Count: > 0 } mod) { ids.Add(id); continue; }
            var names = mod.Stats.Select(s => StatNameOf(s.Id)).ToList();
            var twisted = names.Select(n => Twist(n, rings)).ToList();
            ModCatalog.Mod? counterpart = null;
            if (!twisted.SequenceEqual(names) && twisted.All(n => _statIds!.ContainsKey(n)))
                counterpart = _modsByStats.GetValueOrDefault(string.Join(",", twisted.Select(n => _statIds![n])))?.FirstOrDefault(m => !definition.Mods.Contains(m.Id));
            if (counterpart is not null) { turned++; Take(counterpart, definition.Ranges, mod); }
            else Take(mod, definition.Ranges);
        }
        // The borrowed modifiers: from other uniques of the class, the ones that read as build-defining (a flag, or
        // several stats at once), those that share a theme with this unique first.
        var theme = ids.Select(id => mods.ById(id)).Where(m => m is not null).SelectMany(m => m!.Stats.Select(s => StatNameOf(s.Id)))
            .SelectMany(n => SynergyWords.Where(w => n.Contains(w, StringComparison.Ordinal))).ToHashSet();
        var families = ids.Select(id => mods.ById(id)).Where(m => m is not null).SelectMany(m => m!.Families).ToHashSet();
        var borrowed = uniques.All.Where(d => d.Name != definition.Name && catalog.Find(d.BaseTypeId)?.Class == type.Class).SelectMany(d => d.Mods).Distinct()
            .Select(id => mods.ById(id)).Where(m => m is { Stats.Count: > 0 } && !ids.Contains(m.Id) && !m.Families.Any(families.Contains)
                && (m.Stats.Count >= 2 || m.Stats.All(s => s.Min == s.Max))).Select(m => m!)
            .Select(m => (Mod: m, Score: m.Stats.Select(s => StatNameOf(s.Id)).SelectMany(n => SynergyWords.Where(w => n.Contains(w, StringComparison.Ordinal))).Distinct().Count(theme.Contains)))
            .OrderByDescending(p => p.Score).ThenBy(p => p.Mod.Id, StringComparer.Ordinal).Take(Math.Max(1, c.BlueprintBorrowPool)).ToList();
        var gained = new List<string>();
        for (int n = 0; n < Math.Max(0, c.BlueprintBorrowed + (turned == 0 ? 1 : 0)) && borrowed.Count > 0; n++)
        {
            var pick = borrowed[seeded.Next(borrowed.Count)];
            borrowed.Remove(pick);
            Take(pick.Mod, null);
            gained.Add(pick.Mod.Id);
        }
        Item? made;
        try { made = uniques.Create(definition with { Mods = [.. ids], Ranges = [.. ranges, .. (definition.Ranges ?? []).Where(r => r.Implicit)], Variants = null, CreationVariant = null }, random); }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException) { _log($"blueprint: {definition.Name}: {e.Message}"); made = null; }
        if (made is null) { Tell(player, $"{name}: the forge could not remake that unique; nothing was spent."); return target; }
        Tell(player, $"{name}: {definition.Name} was forged into a Twisted Replica ({TwistNames[variant]}): {turned} modifier(s) turned, {gained.Count} borrowed, every range {c.BlueprintWiderPercent}% wider.");
        // Its look: a foil effect (the game's shimmer on relic uniques). "twisted" is a foil of our own, the game's
        // unused green-to-purple gradient (content/twistedfoil.json); without that row, the Amethyst foil. An influence's
        // name gives that influence's item background instead.
        var look = Enum.TryParse<ItemInfluence>(c.BlueprintLook, true, out var influence) ? influence : ItemInfluence.None;
        return made with
        {
            Influences = target.Influences | look,
            RelicStyle = look == ItemInfluence.None ? FoilStyle(c.BlueprintLook) ?? target.RelicStyle : target.RelicStyle,
            ItemLevel = target.ItemLevel, Quality = target.Quality, Sockets = target.Sockets, Links = target.Links, Identified = true,
            Mods = [.. made.Mods, .. target.Mods.Where(m => m.Section is ModSection.Enchant)],
            Note = WithLine(target.Note, $"{TwistedNote} of {definition.Name} ({TwistNames[variant]}, variant {variant + 1} of {variants}); ranges {c.BlueprintWiderPercent}% wider"),
        };
    }

    /// <summary>The RelicItemEffectVariations row of a look: "twisted" (ours, else Amethyst), a foil's name as the
    /// game shows it (Amethyst, Verdant, Ruby, Cobalt, Sunset, Aureate, Celestial Quartz ...), or null for none.</summary>
    static byte? FoilStyle(string look)
    {
        if (GameServer.Core.ClientTables.TableOrNull("RelicItemEffectVariations") is not { } table) return null;
        int Row(Func<string, string, bool> match)
        {
            int i = 0;
            foreach (var row in table) { if (match(row.Text("Id") ?? "", row.Text("Description") ?? "")) return i; i++; }
            return -1;
        }
        int at = look.Equals("twisted", StringComparison.OrdinalIgnoreCase)
            ? Row((id, _) => id == "LocalExileTwisted") is var own and >= 0 ? own : Row((id, _) => id == "TealPurple")
            : Row((_, name) => name.Length > 0 && name.Equals(look, StringComparison.OrdinalIgnoreCase));
        return at is >= 0 and <= 255 ? (byte)at : null;
    }

    /// <summary>The Blueprint drops only inside a Heist (not in the Rogue Harbour).</summary>
    void BlueprintDrops(DropRoll d, CraftOrbChoices c, double weight)
    {
        if (c.BlueprintDrop <= 0 || Random.Shared.NextDouble() * c.BlueprintDrop >= weight) return;
        string area = Program.PlayerOf(d.Player).AreaId ?? "";
        if (!area.StartsWith("Heist", StringComparison.OrdinalIgnoreCase) || area.StartsWith("HeistHub", StringComparison.OrdinalIgnoreCase)) return;
        if (Game.ItemsFor(d.Player).Find(BlueprintId) is not { Supported: true }) return;
        d.Stacks.Add((BlueprintId, 1));
        if (_choices.Announce) Tell(d.Player, "* A Blueprint of the Forged dropped.");
    }

    static uint StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (char ch in text) hash = (hash ^ ch) * 16777619;
        return hash;
    }

    // ---- Ink of the Ancestors ----

    sealed class Inked { public ushort Node { get; set; } public string Bonus { get; set; } = ""; public int Value { get; set; } }
    Dictionary<string, List<Inked>>? _inked;
    readonly object _inkLock = new();
    static string InkFile => Path.GetFullPath(Path.Combine("data", "moddata", "excitingitems", "ink.json"));
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, System.Runtime.CompilerServices.StrongBox<int>> _inkChoice = new();
    static readonly string[] DefaultInkBonuses =
    [
        "maximum_life_+% 2", "maximum_energy_shield_+% 2", "maximum_mana_+% 2", "base_resist_all_elements_% 2", "attack_and_cast_speed_+% 2",
        "base_movement_velocity_+% 2", "damage_+% 2", "base_additional_physical_damage_reduction_% 2", "base_spell_suppression_chance_% 2",
        "life_regeneration_rate_per_minute_% 12",
    ];

    Dictionary<string, List<Inked>> InkedNodes()
    {
        if (_inked is not null) return _inked;
        try { _inked = File.Exists(InkFile) ? JsonSerializer.Deserialize<Dictionary<string, List<Inked>>>(File.ReadAllText(InkFile)) : null; }
        catch (Exception e) when (e is IOException or JsonException) { _log($"ink.json not read: {e.Message}"); }
        return _inked ??= new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The tattooed, allocated passives of the player that are not inked yet.</summary>
    List<PassiveTree.Node> Inkable(Player player)
    {
        var tree = Game.PassivesFor(player);
        HashSet<ushort> done;
        lock (_inkLock) done = [.. InkedNodes().GetValueOrDefault(Program.CharacterName(player), []).Select(i => i.Node)];
        return [.. player.Character.Tattoos.Keys.Where(n => player.Character.Passives.Contains(n) && !done.Contains(n))
            .Select(n => tree.Find(n)).OfType<PassiveTree.Node>().OrderBy(n => n.Name).ThenBy(n => n.GraphId)];
    }

    /// <summary>"/exciting ink [n]": the tattooed passives an Ink can take, or which one the next Ink takes.</summary>
    void InkCommand(Player player, string choice)
    {
        var open = Inkable(player);
        lock (_inkLock)
            if (InkedNodes().GetValueOrDefault(Program.CharacterName(player)) is { Count: > 0 } done)
                Tell(player, "Inked passives: " + string.Join("; ", done.Select(i => $"{Game.PassivesFor(player).Find(i.Node)?.Name ?? i.Node.ToString()} (+{i.Value} {i.Bonus})")));
        if (open.Count == 0) { Tell(player, "Ink of the Ancestors: you have no tattooed passive it could take."); return; }
        if (int.TryParse(choice, out int n) && n >= 1 && n <= open.Count)
        {
            _inkChoice.AddOrUpdate(player, new(open[n - 1].GraphId));
            Tell(player, $"Ink of the Ancestors: the next Ink takes {open[n - 1].Name} ({player.Character.Tattoos[open[n - 1].GraphId]}). Right-click an Ink to use it.");
            return;
        }
        Tell(player, "Tattooed passives an Ink can take: " + string.Join("; ", open.Select((node, i) => $"{i + 1}: {node.Name}")) + ". /exciting ink <number> chooses one.");
    }

    /// <summary>GameEvents.ItemUse: an Ink of the Ancestors right-clicked.</summary>
    async Task<bool> InkUse(Player player, byte row, InventoryItem used, ItemCatalog.BaseType type)
    {
        if (type.Id != InkId) return false;
        var c = _choices.CraftOrbs ?? new();
        var open = Inkable(player);
        if (!c.Enabled || open.Count == 0) { Tell(player, "Ink of the Ancestors: you have no tattooed passive it could take."); return true; }
        var node = _inkChoice.TryGetValue(player, out var chosen) ? open.FirstOrDefault(n => n.GraphId == chosen.Value) : null;
        if (node is null && open.Count == 1) node = open[0];
        if (node is null) { Tell(player, $"Ink of the Ancestors: choose the passive first with /exciting ink ({open.Count} to choose from)."); return true; }
        if (_statIds is null) HeresyRules();
        var bonuses = (c.InkBonuses is { Length: > 0 } own ? own : DefaultInkBonuses).Select(b => b.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(b => b.Length == 2 && int.TryParse(b[1], out _) && _statIds!.ContainsKey(b[0])).ToList();
        if (bonuses.Count == 0) return true;
        var bonus = bonuses[Random.Shared.Next(bonuses.Count)];
        lock (_inkLock)
        {
            var all = InkedNodes();
            string who = Program.CharacterName(player);
            if (!all.TryGetValue(who, out var mine)) all[who] = mine = [];
            mine.Add(new Inked { Node = node.GraphId, Bonus = bonus[0], Value = int.Parse(bonus[1]) });
            try { Directory.CreateDirectory(Path.GetDirectoryName(InkFile)!); File.WriteAllText(InkFile, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log($"ink.json not written: {e.Message}"); }
        }
        _inkChoice.Remove(player);
        if (used.Item.StackSize > 1) Swap(player, row, used, used.Item with { StackSize = (ushort)(used.Item.StackSize - 1) }, "an Ink of the Ancestors spent");
        else Destroy(player, row, used.Id, "ink");
        Tell(player, $"Ink of the Ancestors: {node.Name} keeps its tattoo and has its own bonus back, with {bonus[1]} {bonus[0]} besides.");
        await Task.Delay(300);
        try { await Game.SendCharacterStats(player, PlayerStatChange.Build); } catch (Exception e) { _log($"ink: stats not refreshed: {e.Message}"); }
        return true;
    }

    /// <summary>GameEvents.Stats: every inked passive that is still allocated and still tattooed gives the node's own
    /// stats (the tattoo replaced them) and its Ink's bonus.</summary>
    void InkStats(StatSheet sheet)
    {
        var player = sheet.Player;
        List<Inked>? mine;
        lock (_inkLock) mine = InkedNodes().GetValueOrDefault(Program.CharacterName(player))?.ToList();
        if (mine is null || mine.Count == 0) return;
        if (_statIds is null) HeresyRules();
        var tree = Game.PassivesFor(player);
        foreach (var ink in mine)
        {
            if (!player.Character.Tattoos.ContainsKey(ink.Node) || !player.Character.Passives.Contains(ink.Node) || tree.Find(ink.Node) is not { } node) continue;
            foreach (var (key, value) in node.Stats) sheet.Add(key, value);
            if (_statIds!.TryGetValue(ink.Bonus, out uint bonus)) sheet.Add(bonus, ink.Value);
        }
    }
}
