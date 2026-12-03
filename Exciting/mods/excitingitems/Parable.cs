using GameServer.Core.Protocol.Instance;

// Gemcutter's Parable (content/craftorbs.json; settings: craftOrbs): corrupts a level 20 active skill gem and gives it
// one more gem tag, so supports for that tag apply to it. The tag is kept in the gem's note ("Parable: Projectile");
// the server asks for it through LocalHooks.SkillTypes (a hook of the local build), and the cost through SkillStats.
public sealed partial class ExcitingItemsMod
{
    const string ParableId = "Metadata/Items/Currency/LocalExileGemcuttersParable";

    // A tag the gem shows and the skill types (ActiveSkillType Ids) that open that tag's supports.
    static readonly string[] DefaultParableTags =
    [
        "Projectile: Projectile, ProjectilesFromUser, ProjectileNumber, ProjectileSpeed",
        "AoE: Area",
        "Duration: Duration",
        "Chaining: Chains",
        "Melee: Melee, Multistrikeable",
        "Trap: Trappable",
        "Mine: Mineable",
        "Totem: Totemable",
        "Trigger: Triggerable",
        "Multicast: Multicastable",
        "Cascade: Cascadable",
        
        "Minion: Minion",
        "Physical: Physical", "Fire: Fire", "Cold: Cold", "Lightning: Lightning", "Chaos: Chaos",
    ];

    static readonly System.Text.RegularExpressions.Regex ParableNote = new(@"Parable: ([^\n(]+?) \(");
    Dictionary<string, int>? _skillTypeRows;
    bool _parableHooked;

    Dictionary<string, int[]> ParableTags()
    {
        _skillTypeRows ??= GameServer.Core.ClientTables.TableOrNull("ActiveSkillType") is { } table
            ? table.Select((r, i) => (Id: r.Text("Id") ?? "", i)).Where(p => p.Id.Length > 0).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().i, StringComparer.OrdinalIgnoreCase) : [];
        var result = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in (_choices.CraftOrbs ?? new()).ParableTags is { Length: > 0 } own ? own : DefaultParableTags)
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            int[] rows = [.. line[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => _skillTypeRows.TryGetValue(id, out int row) ? row : -1).Where(row => row >= 0)];
            if (rows.Length > 0) result[line[..colon].Trim()] = rows;
        }
        return result;
    }

    /// <summary>Subscribes to GameHooks (or legacy LocalHooks) by name; false when the server has no skill-types hook.</summary>
    bool HookParable(string id)
    {
        var hooks = typeof(Game).Assembly.GetType("GameHooks") ?? typeof(Game).Assembly.GetType("LocalHooks");
        if (hooks?.GetField("SkillTypes")?.GetValue(null) is not GameEvent<Func<Player, Item, IEnumerable<int>?>> types) return _parableHooked = false;
        types.Add(id, (_, gem) => gem.Note is { Length: > 0 } note && ParableNote.Match(note) is { Success: true } m
            && ParableTags().TryGetValue(m.Groups[1].Value.Trim(), out int[]? rows) ? rows : null);
        if (hooks.GetField("SkillStats")?.GetValue(null) is GameEvent<Action<Player, ushort, int, int, int, Item, Item, Dictionary<uint, int>>> stats)
            stats.Add(id, (_, _, _, _, _, gem, _, own) =>
            {
                if (gem.Note is not { Length: > 0 } note || !ParableNote.IsMatch(note)) return;
                double factor = 1 + Math.Max(0, (_choices.CraftOrbs ?? new()).ParableCostPercent) / 100.0;
                foreach (uint stat in new[] { Stat.ManaCost, Stat.BaseManaCost, Stat.LifeCost, Stat.BaseLifeCost, Stat.EsCost, Stat.BaseEsCost,
                    Stat.ManaCostPerMinute, Stat.BaseManaCostPerMinute })
                    if (own.TryGetValue(stat, out int cost) && cost > 0) own[stat] = (int)Math.Ceiling(cost * factor);
            });
        return _parableHooked = true;
    }

    Item ParableUse(Player player, Item target, Random random, CraftOrbChoices c)
    {
        const string name = "Gemcutter's Parable";
        if (!_parableHooked) { Tell(player, $"{name}: this server has no hook for gem tags yet (update the server, then start again); nothing was spent."); return target; }
        var catalog = Game.ItemsFor(player);
        if (catalog.ByHash(target.TypeHash) is not { } type || catalog.Gem(type) is not { IsSupport: false } gem || !target.Components.Contains("SkillGem"))
        { Tell(player, $"{name}: use it on an active skill gem."); return target; }
        if (target.Corrupted) { Tell(player, $"{name}: not on a corrupted gem."); return target; }
        int level = catalog.GemLevel(target);
        if (level < Math.Max(1, c.ParableLevel)) { Tell(player, $"{name}: the gem must be level {c.ParableLevel} (it is {level})."); return target; }
        // The skill's own types: a tag it already has (every type of it) is not offered.
        int effect = gem.Variants.Count > 0 ? gem.Variants[Math.Clamp((int)target.GemVariant, 0, gem.Variants.Count - 1)].Effect : -1;
        var has = Game.Supports.Of(effect)?.Types.ToHashSet() ?? [];
        var open = ParableTags().Where(t => !t.Value.All(has.Contains)).Select(t => t.Key).ToList();
        if (open.Count == 0) { Tell(player, $"{name}: that gem has every tag the Parable can give."); return target; }
        string tag = open[random.Next(open.Count)];
        string line = $"Parable: {tag} (supports for {tag} skills apply; costs {c.ParableCostPercent}% more)";
        Tell(player, $"{name}: the gem is corrupted and now counts as a {tag} skill for supports; its cost is {c.ParableCostPercent}% higher.");
        return target with
        {
            Corrupted = true, Quality = c.ParableKeepsQuality ? target.Quality : (byte)0,
            Note = string.IsNullOrEmpty(target.Note) ? line : target.Note + "\n" + line,
        };
    }
}
