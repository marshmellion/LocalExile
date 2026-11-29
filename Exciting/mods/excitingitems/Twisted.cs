using System.Text.Json;
using GameServer.Core.Protocol.Instance;

// Two more of this mod's items (content/craftorbs.json; settings: craftOrbs):
//   Blueprint of the Forged: a unique becomes a Twisted Replica, the same unique with some of its lines twisted
//   (twistedmods.json: another element with its ailment, aura and herald, another defence, charge, weapon, support
//   gem, keystone ...; tools/make_twisted_mods.py), sometimes a build-defining modifier borrowed from another unique of
//   its class, and every roll range a quarter wider. One twist always, a second at 30%, a third at 10%, then 1% each.
//   Ink of the Ancestors: right-click; a tattooed passive gets its own bonus back beside the tattoo's, and a small
//   bonus of its own (data/moddata/excitingitems/ink.json; applied through GameEvents.Stats).
public sealed partial class ExcitingItemsMod
{
    const string BlueprintId = "Metadata/Items/Currency/LocalExileForgedBlueprint";
    const string InkId = "Metadata/Items/Currency/LocalExileAncestorInk";
    const string TwistedNote = "Twisted Replica";

    Dictionary<uint, string>? _statNames;

    string StatNameOf(uint id)
    {
        if (_statNames is null)
        {
            if (_statIds is null) HeresyRules();
            _statNames = _statIds!.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);
        }
        return _statNames.GetValueOrDefault(id, "");
    }

    /// <summary>One twist of a unique's line (twistedmods.json, tools/make_twisted_mods.py): the modifier it becomes,
    /// its name, fixed values per stat (null keeps the line's own roll) and whether the server's code names its stats.</summary>
    sealed record TwistEntry(string Mod, string Label, int?[][]? Values, bool Known);
    Dictionary<string, TwistEntry[]>? _twists;

    Dictionary<string, TwistEntry[]> Twists()
    {
        if (_twists is not null) return _twists;
        var map = new Dictionary<string, TwistEntry[]>(StringComparer.Ordinal);
        string file = Path.Combine(_folder, "twistedmods.json");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var line in doc.RootElement.EnumerateObject())
                map[line.Name] = [.. line.Value.EnumerateArray().Select(e => new TwistEntry(e[0].GetString()!, e[1].GetString()!,
                    e[2].ValueKind == JsonValueKind.Array ? [.. e[2].EnumerateArray().Select(v => new int?[] { v[0].ValueKind == JsonValueKind.Number ? v[0].GetInt32() : null, v[1].ValueKind == JsonValueKind.Number ? v[1].GetInt32() : null })] : null,
                    e.GetArrayLength() > 3 && e[3].ValueKind == JsonValueKind.Number && e[3].GetInt32() == 1))];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { _log($"twistedmods.json not read: {e.Message}"); }
        return _twists = map;
    }

    /// <summary>How many twists a Blueprint makes: the first percent always rolls, then each next one while they keep
    /// hitting; the last percent repeats ("100,30,10,1": one, 30% a second, 10% a third, 1% a fourth, 1% each after).</summary>
    static int TwistCount(string chances, Random random, int cap)
    {
        var list = chances.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(s => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 0, 100) : 0).ToList();
        if (list.Count == 0) list.Add(100);
        int n = 0;
        while (n < cap && random.NextDouble() * 100 < list[Math.Min(n, list.Count - 1)]) n++;
        return n;
    }

    static readonly string[] SynergyWords = ["fire", "cold", "lightning", "chaos", "physical", "minion", "curse", "critical", "bleed", "poison", "totem", "trap", "mine",
        "aura", "flask", "block", "life", "energy_shield", "mana", "attack", "spell", "projectile", "melee", "charge", "ailment", "ignite", "shock", "freeze", "leech", "regeneration"];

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
        var twists = Twists();
        var ids = new List<string>();
        var ranges = new List<UniqueCatalog.RollRange>();
        // "from": the unique's own modifier a twist stands in for; its ranges carry over, stat for stat, so a unique's
        // 80 to 120 cold damage becomes 80 to 120 fire damage and not the new modifier's own roll. "values": a twist's
        // fixed numbers (null: the line's own).
        void Take(ModCatalog.Mod mod, UniqueCatalog.RollRange[]? own, ModCatalog.Mod? from = null, int?[][]? values = null)
        {
            if (ids.Contains(mod.Id)) return;
            ids.Add(mod.Id);
            var source = from ?? mod;
            for (int s = 0; s < mod.Stats.Count; s++)
            {
                (int, int) range;
                if (values is not null && s < values.Length && values[s][0] is int low && values[s][1] is int high) range = (low, high);
                else
                {
                    var had = own?.FirstOrDefault(r => r.Mod == source.Id && r.Stat == s && !r.Implicit);
                    range = had is not null ? (had.Min, had.Max) : s < source.Stats.Count ? (source.Stats[s].Min, source.Stats[s].Max) : (mod.Stats[s].Min, mod.Stats[s].Max);
                }
                range = Wider(range, c.BlueprintWiderPercent);
                ranges.Add(new UniqueCatalog.RollRange(mod.Id, s, range.Item1, range.Item2));
            }
        }
        // Each of the unique's lines and the twists it can take.
        var lines = definition.Mods.Select(id => mods.ById(id)).ToList();
        var options = new Dictionary<int, List<TwistEntry>>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Stats.Count: > 0 } line) continue;
            string key = string.Join(",", line.Stats.Select(s => StatNameOf(s.Id)));
            if (!twists.TryGetValue(key, out var all)) continue;
            var usable = all.Where(e => (c.BlueprintUntested || e.Known) && mods.ById(e.Mod) is { } m && !definition.Mods.Contains(m.Id)).ToList();
            if (usable.Count > 0) options[i] = usable;
        }
        // The borrowed modifiers: from other uniques of the class, the ones that read as build-defining (a flag, or
        // several stats at once), those that share a theme with this unique first.
        var theme = lines.Where(m => m is not null).SelectMany(m => m!.Stats.Select(s => StatNameOf(s.Id)))
            .SelectMany(n => SynergyWords.Where(w => n.Contains(w, StringComparison.Ordinal))).ToHashSet();
        var families = lines.Where(m => m is not null).SelectMany(m => m!.Families).ToHashSet();
        var borrowed = uniques.All.Where(d => d.Name != definition.Name && catalog.Find(d.BaseTypeId)?.Class == type.Class).SelectMany(d => d.Mods).Distinct()
            .Select(id => mods.ById(id)).Where(m => m is { Stats.Count: > 0 } && !definition.Mods.Contains(m.Id) && !m.Families.Any(families.Contains)
                && (m.Stats.Count >= 2 || m.Stats.All(s => s.Min == s.Max))).Select(m => m!)
            .Select(m => (Mod: m, Score: m.Stats.Select(s => StatNameOf(s.Id)).SelectMany(n => SynergyWords.Where(w => n.Contains(w, StringComparison.Ordinal))).Distinct().Count(theme.Contains)))
            .OrderByDescending(p => p.Score).ThenBy(p => p.Mod.Id, StringComparer.Ordinal).Take(Math.Max(1, c.BlueprintBorrowPool)).ToList();
        // How many twists, then each one: a line turned (a line is turned once), or a modifier borrowed.
        int count = TwistCount(c.BlueprintChances, random, options.Count + borrowed.Count);
        var chosen = new Dictionary<int, TwistEntry>();
        var gained = new List<ModCatalog.Mod>();
        for (int n = 0; n < count; n++)
        {
            var open = options.Keys.Where(k => !chosen.ContainsKey(k)).ToList();
            bool borrow = open.Count == 0 || random.NextDouble() * 100 < c.BlueprintBorrowChance;
            if (borrow && borrowed.Count > 0)
            {
                var pick = borrowed[random.Next(borrowed.Count)];
                borrowed.Remove(pick);
                gained.Add(pick.Mod);
            }
            else if (open.Count > 0)
            {
                int at = open[random.Next(open.Count)];
                chosen[at] = options[at][random.Next(options[at].Count)];
            }
        }
        if (chosen.Count == 0 && gained.Count == 0) { Tell(player, $"{name}: the forge finds nothing on {definition.Name} it can twist; nothing was spent."); return target; }
        for (int i = 0; i < definition.Mods.Length; i++)
        {
            if (lines[i] is not { Stats.Count: > 0 } line) { ids.Add(definition.Mods[i]); continue; }
            if (chosen.TryGetValue(i, out var twist) && mods.ById(twist.Mod) is { } turned) Take(turned, definition.Ranges, line, twist.Values);
            else Take(line, definition.Ranges);
        }
        foreach (var mod in gained) Take(mod, null);
        var labels = chosen.OrderBy(p => p.Key).Select(p => p.Value.Label).Concat(gained.Select(m => "Borrowed")).ToList();
        Item? made;
        try { made = uniques.Create(definition with { Mods = [.. ids], Ranges = [.. ranges, .. (definition.Ranges ?? []).Where(r => r.Implicit)], Variants = null, CreationVariant = null }, random); }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException) { _log($"blueprint: {definition.Name}: {e.Message}"); made = null; }
        if (made is null) { Tell(player, $"{name}: the forge could not remake that unique; nothing was spent."); return target; }
        Tell(player, $"{name}: {definition.Name} was forged into a Twisted Replica: {string.Join(", ", labels)}; every range {c.BlueprintWiderPercent}% wider.");
        // Its look: a foil effect (the game's shimmer on relic uniques); "twisted" is the Amethyst foil. An influence's
        // name gives that influence's item background instead.
        var look = Enum.TryParse<ItemInfluence>(c.BlueprintLook, true, out var influence) ? influence : ItemInfluence.None;
        return made with
        {
            Influences = target.Influences | look,
            RelicStyle = look == ItemInfluence.None ? FoilStyle(c.BlueprintLook) ?? target.RelicStyle : target.RelicStyle,
            ItemLevel = target.ItemLevel, Quality = target.Quality, Sockets = target.Sockets, Links = target.Links, Identified = true,
            Mods = [.. made.Mods, .. target.Mods.Where(m => m.Section is ModSection.Enchant)],
            Note = WithLine(target.Note, $"{TwistedNote} of {definition.Name} ({string.Join(", ", labels)}); ranges {c.BlueprintWiderPercent}% wider"),
        };
    }

    /// <summary>The RelicItemEffectVariations row of a look: "twisted" (the Amethyst foil, green-teal into purple), a
    /// foil's name as the game shows it (Amethyst, Verdant, Ruby, Cobalt, Sunset, Aureate, Celestial Quartz ...), or null
    /// for none. Only the game's own rows: the client crashes when an item with a foil row of ours goes into a vendor's
    /// sell window, so a row a content pack added is never used.</summary>
    static byte? FoilStyle(string look)
    {
        if (GameServer.Core.ClientTables.TableOrNull("RelicItemEffectVariations") is not { } table) return null;
        int Row(Func<string, string, bool> match)
        {
            int i = 0;
            foreach (var row in table) { string id = row.Text("Id") ?? ""; if (!id.StartsWith("LocalExile", StringComparison.Ordinal) && match(id, row.Text("Description") ?? "")) return i; i++; }
            return -1;
        }
        int at = look.Equals("twisted", StringComparison.OrdinalIgnoreCase) ? Row((id, _) => id == "TealPurple")
            : Row((_, name) => name.Length > 0 && name.Equals(look, StringComparison.OrdinalIgnoreCase));
        return at is >= 0 and <= 255 ? (byte)at : null;
    }

    /// <summary>The foil rows a content pack added (Id LocalExile...): items made with one before 1.26.1 get the Amethyst
    /// foil instead (FoilKeep).</summary>
    static HashSet<byte>? _ownFoils;
    static HashSet<byte> OwnFoils()
    {
        if (_ownFoils is not null) return _ownFoils;
        var own = new HashSet<byte>();
        if (GameServer.Core.ClientTables.TableOrNull("RelicItemEffectVariations") is { } table)
        {
            int i = 0;
            foreach (var row in table) { if ((row.Text("Id") ?? "").StartsWith("LocalExile", StringComparison.Ordinal) && i <= 255) own.Add((byte)i); i++; }
        }
        return _ownFoils = own;
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, object> _foilChecked = new();

    /// <summary>Gives an item with one of our own foil rows the Amethyst foil: in the inventory and equipment once per
    /// player after loading (AreaTick), and in any inventory an item moves into (InventoryChanged).</summary>
    void FoilKeep(Player player, IEnumerable<byte>? rows = null)
    {
        try
        {
            var own = OwnFoils();
            if (own.Count == 0) return;
            if (rows is null)
            {
                if (_foilChecked.TryGetValue(player, out _)) return;
                _foilChecked.AddOrUpdate(player, new object());
            }
            byte? amethyst = FoilStyle("twisted");
            var inventory = Game.ItemsOf(player);
            var held = (rows ?? [PlayerInventories.MainInventory]).SelectMany(r => inventory.Items(r).Select(i => (Row: r, Item: i)))
                .Concat(rows is null ? inventory.EquipmentSnapshot().Select(e => (e.Row, e.Item)) : []).ToList();
            foreach (var (row, item) in held)
                if (item.Item.RelicStyle is byte style && own.Contains(style))
                    Swap(player, row, item, item.Item with { RelicStyle = amethyst }, "a foil of ours became the Amethyst foil");
        }
        catch (Exception e) { _log($"foils not checked: {e.Message}"); }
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
