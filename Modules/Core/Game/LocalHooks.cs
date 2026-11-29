using GameServer.Core.Protocol.Instance;

/// <summary>
/// Hand-overs this local copy adds for private mods (not part of LocalExile). Each call site is one line, so an update
/// of main merges around them: SupportedSkillAt (GemSupports.Rules.cs), Resolve (GemSupports.cs), MapAreaStats and LoadMapAtlas (MapAreaStats.cs), UseItemOn and CurrencyResult (Items.cs), and
/// the Imprint item component in GameServer.Core (InstanceItems.cs: its Supported list and its Payload case).
/// </summary>
public static class LocalHooks
{
    /// <summary>The supports that apply to a socketed skill, before their stats are laid over it: the item the gem is
    /// in and the resolved supports; the answer replaces them (same order, same count).</summary>
    public static readonly GameEvent<Func<Player, Item, IReadOnlyList<GemSupports.Applied>, IReadOnlyList<GemSupports.Applied>>> Supports = new();

    /// <summary>A socketed skill's own stats, after its supports: the skill id, its GrantedEffects row, level and
    /// quality, the gem, the item it is in, and the stats by key, to change in place.</summary>
    public static readonly GameEvent<Action<Player, ushort, int, int, int, Item, Item, Dictionary<uint, int>>> SkillStats = new();

    /// <summary>A currency used on an item, before the server's own currencies: the target, the currency's type hash,
    /// the currency item itself when the use came from UseItemOn (null for a preview), and the random to roll with.
    /// The answer is the changed item, or null to leave it to the server.</summary>
    public static readonly GameEvent<Func<Player, Item, uint, Item?, Random, Item?>> CurrencyItemUse = new();

    /// <summary>Skill types (ActiveSkillType rows) a socketed gem has beyond its skill's own, for deciding which
    /// supports apply to it: the gem; null or empty for none.</summary>
    public static readonly GameEvent<Func<Player, Item, IEnumerable<int>?>> SkillTypes = new();

    /// <summary>The extra types of the skill SupportedSkillAt is about to resolve supports for, taken by the resolver
    /// on the same thread (no await lies between them): the skill's GrantedEffects row and the types.</summary>
    [ThreadStatic] static (int Effect, int[] Types)? _pendingTypes;

    public static void OfferTypes(Player player, int effect, Item gem)
    {
        _pendingTypes = null;
        if (!SkillTypes.Any) return;
        var all = new List<int>();
        foreach (var (owner, run) in SkillTypes.Subscribers(player))
            GameEventOwners.Guard(owner, "local skill types", () => { if (run(player, gem) is { } more) all.AddRange(more); });
        if (all.Count > 0) _pendingTypes = (effect, [.. all]);
    }

    public static void TakeTypes(int effect, HashSet<int> types)
    {
        var pending = _pendingTypes;
        _pendingTypes = null;
        if (pending is { } p && p.Effect == effect) types.UnionWith(p.Types);
    }

    /// <summary>An Atlas map's tree stats as the map takes them, to change in place before the map's area stats are
    /// composed: the league, the map being opened, the opener's allocated Atlas nodes and the composed stats.</summary>
    public static readonly GameEvent<Action<string?, MapDevice.Run, IReadOnlyList<AtlasPassives.Node>, Dictionary<uint, int>>> MapAtlas = new();

    /// <summary>The nodes LoadMapAtlas just composed, for the RunMapAtlas call that follows on the same thread.</summary>
    [ThreadStatic] public static IReadOnlyList<AtlasPassives.Node>? MapAtlasNodes;

    public static void RunMapAtlas(string? league, MapDevice.Run map, Dictionary<uint, int> atlas)
    {
        var nodes = MapAtlasNodes ?? [];
        MapAtlasNodes = null;
        if (!MapAtlas.Any) return;
        foreach (var (owner, run) in MapAtlas.Subscribers(ServerLeagues.Resolve(null, league, GameServer.Core.Accounts.LeagueCatalog.Startup)))
            GameEventOwners.Guard(owner, "local map atlas", () => run(league, map, nodes, atlas));
    }

    /// <summary>The currency item UseItemOn is applying, for the CurrencyResult call that follows on the same thread
    /// (no await lies between them). Read once, then cleared.</summary>
    [ThreadStatic] public static Item? UsedItem;

    public static IReadOnlyList<GemSupports.Applied> WithSupports(Player player, Item host, IReadOnlyList<GemSupports.Applied> supports)
    {
        if (!Supports.Any) return supports;
        foreach (var (owner, run) in Supports.Subscribers(player))
            GameEventOwners.Guard(owner, "local supports", () => supports = run(player, host, supports));
        return supports;
    }

    public static void RunSkillStats(Player player, ushort skill, int effect, int level, int quality, Item gem, Item host, Dictionary<uint, int> own)
    {
        if (!SkillStats.Any) return;
        foreach (var (owner, run) in SkillStats.Subscribers(player))
            GameEventOwners.Guard(owner, "local skill stats", () => run(player, skill, effect, level, quality, gem, host, own));
    }

    public static Item? RunCurrencyUse(Player player, Item target, uint currency, Random random)
    {
        var used = UsedItem;
        UsedItem = null;
        if (!CurrencyItemUse.Any) return null;
        if (used is not null && used.TypeHash != currency) used = null;
        Item? result = null;
        foreach (var (owner, run) in CurrencyItemUse.Subscribers(player))
        {
            GameEventOwners.Guard(owner, "local currency use", () => result = run(player, target, currency, used, random));
            if (result is not null) return result;
        }
        return null;
    }
}
