using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;

/// <summary>Loot Rework: rolls a killed monster's ordinary drops the way the real game does (3.29 rules by default, the
/// 3.30 rules as a setting): how many items, each item's rarity first, then the kind of item from the game's drop pool
/// shares, then the item. The server's own ordinary roll is switched off for the kill (its four kinds get weight 0);
/// boss tables, map drops, gold, league rewards and other mods' drops are separate and stay. The items are added in the
/// kill's last step, after passing through every mod's changes, so mods that alter drops treat them as the server's.</summary>
public sealed class LootReworkMod : IMod
{
    sealed record RarityChoices(double Unique = 0.04, double Rare = 1.2, double Magic = 8);
    sealed record PlayerChoices(double QuantityScale = 4.5, double QuantityPower = 0.25, double RarityScale = 3, double RarityPower = 0.3333);
    sealed record MonsterChoices(int MagicQuantity = 600, int RareQuantity = 1400, int UniqueQuantity = 2850,
        int MagicRarity = 200, int RareRarity = 1000, int UniqueRarity = 1000, bool OwnStats = true);
    sealed record CutChoices(double MagicMonsters = 50, double RareMonsters = 80);
    sealed record NewRules(int RareQuantity = 1700, double CurrencyFactor = 2, string[]? RareCurrency = null);
    sealed record Choices(bool Enabled = true, string Rules = "3.29", double DropChance = 8, RarityChoices? Rarity = null,
        PlayerChoices? Player = null, MonsterChoices? Monsters = null, CutChoices? NonRarity = null, NewRules? Rules330 = null,
        bool DropPenalty = true, string HeistPattern = "E\\d+$", string[]? NeverBases = null,
        Dictionary<string, double>? Pools = null, Dictionary<string, double>? Currency = null,
        Dictionary<string, double>? QualityCurrency = null, Dictionary<string, double>? WeaponClasses = null);

    // The game's drop pool (about 3.19, total 8,000,259) with the 3.28 change: equipment 6% less, that share to currency.
    static readonly Dictionary<string, double> StockPools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Weapons"] = 2655842, ["BodyArmours"] = 1055581, ["Helmets"] = 528280, ["Shields"] = 469060, ["Boots"] = 410780,
        ["Gloves"] = 353651, ["Rings"] = 117500, ["Belts"] = 117500, ["Quivers"] = 117500, ["Amulets"] = 58280,
        ["ScrollOfWisdom"] = 600000, ["ScrollOfPortal"] = 260000, ["Currency"] = 698650, ["QualityCurrency"] = 141538,
        ["Flasks"] = 210000, ["UtilityFlasks"] = 10000, ["SkillGems"] = 55919, ["SupportGems"] = 19081, ["Jewels"] = 20000,
        ["HeistEquipment"] = 62000,
    };

    // The 2013-14 weight table (Alteration 8,000) with the later patch notes applied as estimates.
    static readonly Dictionary<string, double> StockCurrency = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Orb of Transmutation"] = 30256, ["Orb of Augmentation"] = 15000, ["Orb of Alteration"] = 8000, ["Orb of Chance"] = 8000,
        ["Jeweller's Orb"] = 8000, ["Chromatic Orb"] = 5000, ["Orb of Fusing"] = 5000, ["Orb of Alchemy"] = 4000,
        ["Chaos Orb"] = 2400, ["Orb of Scouring"] = 2000, ["Vaal Orb"] = 1000, ["Orb of Regret"] = 600, ["Orb of Unmaking"] = 600,
        ["Regal Orb"] = 900, ["Exalted Orb"] = 1200, ["Orb of Binding"] = 500, ["Blessed Orb"] = 400, ["Instilling Orb"] = 400,
        ["Enkindling Orb"] = 400, ["Stacked Deck"] = 120, ["Orb of Annulment"] = 60, ["Ancient Orb"] = 60, ["Divine Orb"] = 50,
        ["Sacred Orb"] = 15, ["Fracturing Orb"] = 5, ["Mirror of Kalandra"] = 0.05, ["Hinekora's Lock"] = 0.05,
    };

    static readonly Dictionary<string, double> StockQuality = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Armourer's Scrap"] = 30250, ["Blacksmith's Whetstone"] = 16115, ["Glassblower's Bauble"] = 990, ["Gemcutter's Prism"] = 400,
    };

    static readonly Dictionary<string, double> StockWeapons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["One Hand Sword"] = 2, ["Thrusting One Hand Sword"] = 1.5, ["One Hand Axe"] = 2, ["One Hand Mace"] = 2, ["Sceptre"] = 2,
        ["Dagger"] = 2, ["Rune Dagger"] = 1, ["Claw"] = 2, ["Wand"] = 2, ["Two Hand Sword"] = 2, ["Two Hand Axe"] = 2,
        ["Two Hand Mace"] = 2, ["Staff"] = 2, ["Warstaff"] = 1, ["Bow"] = 3,
    };

    // 3.30: these may only drop on a "rare" rarity roll; every other orb and the quality currency on a "magic" one.
    static readonly string[] StockRareCurrency =
    [
        "Orb of Alchemy", "Chaos Orb", "Divine Orb", "Mirror of Kalandra", "Orb of Fusing", "Orb of Scouring", "Vaal Orb",
        "Orb of Regret", "Orb of Unmaking", "Regal Orb", "Exalted Orb", "Orb of Binding", "Blessed Orb", "Instilling Orb",
        "Enkindling Orb", "Stacked Deck", "Orb of Annulment", "Ancient Orb", "Sacred Orb", "Fracturing Orb", "Hinekora's Lock",
    ];

    static readonly string[] StockNever = ["(Ring|Amulet|Belt)(B|K|R)\\d", "Victor", "BeltAbyss", "Demigods"];

    static readonly Dictionary<string, string[]> PoolClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BodyArmours"] = ["Body Armour"], ["Helmets"] = ["Helmet"], ["Shields"] = ["Shield"], ["Boots"] = ["Boots"],
        ["Gloves"] = ["Gloves"], ["Rings"] = ["Ring"], ["Belts"] = ["Belt"], ["Quivers"] = ["Quiver"], ["Amulets"] = ["Amulet"],
        ["Jewels"] = ["Jewel"], ["Flasks"] = ["LifeFlask", "ManaFlask", "HybridFlask"],
        ["UtilityFlasks"] = ["UtilityFlask", "UtilityFlaskCritical"],
    };

    static readonly HashSet<string> NoRarityPools = new(StringComparer.OrdinalIgnoreCase)
        { "ScrollOfWisdom", "ScrollOfPortal", "Currency", "QualityCurrency", "SkillGems", "SupportGems" };

    enum Roll : byte { Normal, Magic, Rare, Unique }

    /// <summary>One kill's numbers, as /loot why shows them.</summary>
    sealed record Kill(int Level, MonsterRarity Monster, double Expected, double RarityFactor, double Penalty, bool New,
        double PlayerQuantity, double PlayerRarity, int MonsterRarityPct, int AreaRarityPct, double OtherQuantity);

    sealed class Tally
    {
        public long Kills, Items;
        public readonly Dictionary<string, long> Counts = new(StringComparer.OrdinalIgnoreCase);
        public void Add(string key) { Counts[key] = Counts.GetValueOrDefault(key) + 1; }
    }

    sealed class Bases(ItemCatalog catalog, Regex? heist, Regex[] never)
    {
        readonly ConcurrentDictionary<(string Class, int Level, bool Heist), ItemCatalog.BaseType[]> _lists = new();
        readonly ConcurrentDictionary<(string Name, int Level), ItemCatalog.BaseType?> _named = new();

        public ItemCatalog.BaseType[] Of(string cls, int level, bool heistOnly = false) => _lists.GetOrAdd((cls, level, heistOnly), key =>
            [.. catalog.All.Where(t => t.DropLevel <= key.Level && ItemDrops.Droppable(t)
                && (key.Heist ? ItemDrops.EquipmentClasses.Contains(t.Class) : t.Class == key.Class)
                && IsHeist(t) == key.Heist && !never.Any(n => n.IsMatch(t.Id)))]);

        bool IsHeist(ItemCatalog.BaseType t) => heist is not null && ItemDrops.EquipmentClasses.Contains(t.Class) && heist.IsMatch(t.Id);

        public ItemCatalog.BaseType? Named(string name, int level) => _named.GetOrAdd((name, level), key =>
            catalog.Find(key.Name) is { Supported: true } t && t.DropLevel <= key.Level ? t : null);
    }

    Choices _c = new();
    Action<string> _log = _ => { };
    volatile bool _off;
    (string Name, double Weight, bool NoRarity)[] _pools = [];
    (string Name, double Weight, bool Rare)[] _currency = [], _quality = [];
    (string Class, double Weight)[] _weapons = [];
    Regex? _heist;
    Regex[] _never = [];
    readonly ConcurrentDictionary<object, Bases> _bases = new();
    readonly ConcurrentDictionary<(object, long, int), (UniqueCatalog.Definition[] Definitions, double[] Sums)> _uniques = new();
    readonly ConcurrentDictionary<string, Tally> _stats = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, Kill> _last = new(StringComparer.OrdinalIgnoreCase);

    RarityChoices R => _c.Rarity ?? new();
    PlayerChoices P => _c.Player ?? new();
    MonsterChoices M => _c.Monsters ?? new();
    CutChoices Cut => _c.NonRarity ?? new();
    NewRules N => _c.Rules330 ?? new();
    bool NewRulesOn => _c.Rules.Trim() is "3.30" or "330";

    public void Load(IModContext mod)
    {
        string id = mod.Manifest.Id;
        _c = mod.Settings<Choices>();
        _log = mod.Log;
        var rare = new HashSet<string>(N.RareCurrency is { Length: > 0 } list ? list : StockRareCurrency, StringComparer.OrdinalIgnoreCase);
        _pools = [.. Filled(_c.Pools, StockPools).Where(p => p.Value > 0 && StockPools.ContainsKey(p.Key))
            .Select(p => (p.Key, p.Value, NoRarityPools.Contains(p.Key)))];
        _currency = [.. Filled(_c.Currency, StockCurrency).Where(p => p.Value > 0).Select(p => (p.Key, p.Value, rare.Contains(p.Key)))];
        _quality = [.. Filled(_c.QualityCurrency, StockQuality).Where(p => p.Value > 0).Select(p => (p.Key, p.Value, rare.Contains(p.Key)))];
        _weapons = [.. Filled(_c.WeaponClasses, StockWeapons).Where(p => p.Value > 0).Select(p => (p.Key, p.Value))];
        _heist = Pattern(_c.HeistPattern);
        _never = [.. (_c.NeverBases ?? StockNever).Select(Pattern).OfType<Regex>()];
        GameEvents.Drops.Add(id, OnDrops);
        GameEvents.Command(id, "loot", "/loot on | off | sim <kills> [normal|magic|rare|unique] [level] | stats | reset | why", Command);
        mod.Log($"{(_c.Enabled ? "on" : "off (setting enabled)")}, rules {(NewRulesOn ? "3.30" : "3.29")}, {_pools.Length} pools, {_currency.Length} orbs");
    }

    static Dictionary<string, double> Filled(Dictionary<string, double>? given, Dictionary<string, double> stock) =>
        given is { Count: > 0 } ? new(given, StringComparer.OrdinalIgnoreCase) : stock;

    static Regex? Pattern(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return new Regex(text, RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50)); }
        catch (ArgumentException) { return null; }
    }

    // ---- the kill ----

    void OnDrops(DropRoll d)
    {
        if (!_c.Enabled || _off) return;
        // The server's ordinary roll picks among these four kinds; with none it rolls nothing. Its map card and scarab
        // extras, boss tables, maps and gold are other code and stay.
        d.Weights.Currency = d.Weights.Gems = d.Weights.Flasks = d.Weights.Equipment = 0;
        d.AddTransform(drops =>
        {
            var player = d.Player;
            var monster = Spawned(player, d.Monster.ObjectId);
            var kill = Numbers(player, d.Monster.Level, d.Monster.Rarity, monster, Math.Max(0, d.Quantity), Math.Max(0, d.Rarity));
            string who = player.Character.Name ?? "";
            _last[who] = kill;
            var tally = _stats.GetOrAdd(who, _ => new Tally());
            List<ItemDrops.Drop> mine;
            lock (tally) mine = RollKill(player, kill, Random.Shared, tally);
            if (mine.Count > 0) drops.AddRange(d.Changed(mine, Random.Shared));
        });
    }

    static SpawnedMonster? Spawned(Player player, uint id)
    {
        if (id == 0) return null;
        try { return player.Area.Monsters.TryGetValue(id, out var m) ? m : null; }
        catch (InvalidOperationException) { return null; }
    }

    double PlayerFactor(int raw, double scale, double power) =>
        raw <= 0 ? Math.Max(0, 1 + raw / 100.0) : Math.Pow(1 + scale * raw / 100.0, power);

    Kill Numbers(Player player, int level, MonsterRarity rarity, SpawnedMonster? monster, double otherQuantity, double otherRarity, bool simulated = false)
    {
        var stats = Game.PlayerStatValues(player);
        int Get(uint key) => stats.GetValueOrDefault(key);
        bool newRules = NewRulesOn;
        var m = M;

        // Quantity: the server's own factor (the kill's bonuses, the monster's quantity above its rarity's usual, the map)
        // with its player part swapped for this mod's formula.
        int rawQuantity = Get(Stat.BaseItemFoundQuantityPlusPct) + Get(Stat.ItemFoundQuantityPlusPct)
            + (rarity == MonsterRarity.Normal ? Get(Stat.NormalMonsterDroppedItemQuantityPlusPct) : 0);
        double theirs = Math.Max(0, 1 + ItemDrops.EffectivePlayerIiq(rawQuantity));
        double playerQuantity = PlayerFactor(rawQuantity, P.QuantityScale, P.QuantityPower);
        double rest = theirs > 0 ? Game.ItemQuantityFactor(player, monster) / theirs : 0;
        int usual = rarity switch
        {
            MonsterRarity.Magic => m.MagicQuantity,
            MonsterRarity.Rare => newRules ? N.RareQuantity : m.RareQuantity,
            MonsterRarity.Unique => m.UniqueQuantity,
            _ => 0,
        };
        double league = Program.LeagueFor(player).Rules.ItemDropMultiplier;
        double expected = _c.DropChance / 100.0 * (1 + usual / 100.0) * rest * playerQuantity * otherQuantity * league;

        // Rarity: monster, player and area multiply.
        int rawRarity = Get(Stat.BaseItemFoundRarityPlusPct) + Get(Stat.ItemFoundRarityPlusPct)
            + (rarity == MonsterRarity.Magic ? Get(Stat.MagicMonsterDroppedItemRarityPlusPct) : 0)
            + Math.Max(0, monster?.KilledWithItemRarityPct ?? 0);
        double playerRarity = PlayerFactor(rawRarity, P.RarityScale, P.RarityPower);
        (int stock, int set) = rarity switch
        {
            MonsterRarity.Magic => (200, m.MagicRarity),
            MonsterRarity.Rare => (1000, m.RareRarity),
            MonsterRarity.Unique => (1000, m.UniqueRarity),
            _ => (0, 0),
        };
        int monsterRarity = set;
        if (m.OwnStats && monster is not null && monster.Effects[Stat.MonsterDroppedItemRarityPlusPct] is var own && (own != 0 || rarity == MonsterRarity.Normal))
            monsterRarity = own + (set - stock);
        int area = Game.MapModsOf(player)?.Rarity ?? 0;
        double factor = Math.Max(0, 1 + monsterRarity / 100.0) * playerRarity * Math.Max(0, 1 + area / 100.0) * otherRarity
            * Program.LeagueFor(player).Rules.EquipmentRarityMultiplier;

        // A simulated kill is in an area of the level asked for.
        int areaLevel = !simulated && ServerLevels.AreaLevel(player.Layout.Id) is > 0 and var al ? al : level;
        double penalty = _c.DropPenalty ? ItemDrops.DropPenaltyMultiplier(player.Pools.Level, areaLevel) : 1;
        return new(level, rarity, expected, factor, penalty, newRules, playerQuantity, playerRarity, monsterRarity, area, otherQuantity);
    }

    List<ItemDrops.Drop> RollKill(Player player, Kill kill, Random rng, Tally tally)
    {
        tally.Kills++;
        List<ItemDrops.Drop> drops = [];
        if (!(kill.Expected > 0)) return drops;
        int count = (int)Math.Min(Math.Floor(kill.Expected), 5000);
        if (rng.NextDouble() < kill.Expected - Math.Floor(kill.Expected)) count++;
        for (int i = 0; i < count; i++)
            if (RollItem(player, kill, rng, tally) is { } drop) { drops.Add(drop); tally.Items++; }
        return drops;
    }

    ItemDrops.Drop? RollItem(Player player, Kill kill, Random rng, Tally tally)
    {
        // Rarity first: unique, then rare, then magic, else normal.
        var r = R;
        var rolled = rng.NextDouble() < r.Unique / 100.0 * kill.RarityFactor ? Roll.Unique
            : rng.NextDouble() < r.Rare / 100.0 * kill.RarityFactor ? Roll.Rare
            : rng.NextDouble() < r.Magic / 100.0 * kill.RarityFactor ? Roll.Magic : Roll.Normal;
        int itemLevel = kill.Level + ItemDrops.ItemLevelBonus(kill.Monster);
        if (rolled == Roll.Unique)
        {
            if (Unique(player, kill.Level, itemLevel, rng) is { } unique) { tally.Add("rarity: unique"); tally.Add("unique: " + unique.Type.Name); return unique; }
            rolled = Roll.Rare;
        }

        double cut = kill.New ? 1 : kill.Monster switch
        {
            MonsterRarity.Magic => 1 - Math.Clamp(Cut.MagicMonsters, 0, 100) / 100.0,
            MonsterRarity.Rare or MonsterRarity.Unique => 1 - Math.Clamp(Cut.RareMonsters, 0, 100) / 100.0,
            _ => 1,
        };
        Span<double> weights = stackalloc double[_pools.Length];
        for (int attempt = 0; attempt < 4; attempt++)
        {
            double total = 0;
            for (int i = 0; i < _pools.Length; i++)
            {
                var pool = _pools[i];
                double w = attempt == 0 || weights[i] > 0 ? pool.Weight : 0;
                if (w > 0 && pool.NoRarity) w *= cut;
                if (w > 0 && kill.New) w *= NewRuleFactor(pool.Name, rolled);
                total += weights[i] = w;
            }
            if (total <= 0) return null;
            double pick = rng.NextDouble() * total;
            int chosen = 0;
            for (; chosen < _pools.Length - 1; chosen++)
            {
                if (pick < weights[chosen]) break;
                pick -= weights[chosen];
            }
            string name = _pools[chosen].Name;
            if (FromPool(player, name, kill, rolled, itemLevel, rng, tally) is { } drop)
            {
                tally.Add("kind: " + name);
                return drop;
            }
            if (Emptied(name)) return null;   // a currency or scroll the drop penalty or drop level took away: nothing drops
            weights[chosen] = 0;              // nothing of that kind can drop at this level: pick another
        }
        return null;
    }

    static bool Emptied(string pool) => pool is "Currency" or "QualityCurrency" or "ScrollOfWisdom" or "ScrollOfPortal";

    // 3.30: the rarity roll decides which pools may be picked.
    double NewRuleFactor(string pool, Roll rolled) => pool switch
    {
        "ScrollOfWisdom" or "ScrollOfPortal" => rolled == Roll.Normal ? 1 : 0,
        "Currency" => rolled is Roll.Magic or Roll.Rare ? Math.Max(0, N.CurrencyFactor) : 0,
        "QualityCurrency" => rolled == Roll.Magic ? Math.Max(0, N.CurrencyFactor) : 0,
        _ => 1,
    };

    ItemDrops.Drop? FromPool(Player player, string pool, Kill kill, Roll rolled, int itemLevel, Random rng, Tally tally)
    {
        var catalog = Game.ItemsFor(player);
        var bases = _bases.GetOrAdd(catalog.All, _ => { if (_bases.Count > 6) _bases.Clear(); return new Bases(catalog, _heist, _never); });
        switch (pool)
        {
            case "ScrollOfWisdom": return Stack(bases.Named("Scroll of Wisdom", kill.Level), kill, rng, tally);
            case "ScrollOfPortal": return Stack(bases.Named("Portal Scroll", kill.Level), kill, rng, tally);
            case "Currency": return Stack(Orb(bases, _currency, kill, rolled, rng), kill, rng, tally);
            case "QualityCurrency": return Stack(Orb(bases, _quality, kill, rolled, rng), kill, rng, tally);
            case "SkillGems": return Game.DropsFor(player).GemDrop(kill.Level, rng);
            case "SupportGems": return Game.DropsFor(player).GemDrop(kill.Level, rng, supportsOnly: true);
            case "Weapons":
            {
                double total = 0;
                foreach (var (cls, weight) in _weapons) if (bases.Of(cls, kill.Level).Length > 0) total += weight;
                if (total <= 0) return null;
                double pick = rng.NextDouble() * total;
                foreach (var (cls, weight) in _weapons)
                {
                    var list = bases.Of(cls, kill.Level);
                    if (list.Length == 0) continue;
                    if (pick < weight) return Made(player, ItemDrops.PickLevelWeighted(list, kill.Level, rng), rolled, itemLevel, rng, tally);
                    pick -= weight;
                }
                return null;
            }
            case "HeistEquipment":
            {
                var list = bases.Of("", kill.Level, heistOnly: true);
                return list.Length == 0 ? null : Made(player, list[rng.Next(list.Length)], rolled, itemLevel, rng, tally);
            }
            default:
            {
                if (!PoolClasses.TryGetValue(pool, out var classes)) return null;
                ItemCatalog.BaseType[] list = classes.Length == 1 ? bases.Of(classes[0], kill.Level) : [.. classes.SelectMany(c => bases.Of(c, kill.Level))];
                return list.Length == 0 ? null : Made(player, ItemDrops.PickLevelWeighted(list, kill.Level, rng), rolled, itemLevel, rng, tally);
            }
        }
    }

    ItemCatalog.BaseType? Orb(Bases bases, (string Name, double Weight, bool Rare)[] table, Kill kill, Roll rolled, Random rng)
    {
        double total = 0;
        foreach (var (name, weight, rare) in table)
            if (Allowed(rare) && bases.Named(name, kill.Level) is not null) total += weight;
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        foreach (var (name, weight, rare) in table)
        {
            if (!Allowed(rare) || bases.Named(name, kill.Level) is not { } type) continue;
            if (pick < weight) return type;
            pick -= weight;
        }
        return null;

        bool Allowed(bool rare) => !kill.New || rare == (rolled == Roll.Rare);
    }

    ItemDrops.Drop? Stack(ItemCatalog.BaseType? type, Kill kill, Random rng, Tally tally)
    {
        if (type is null) return null;
        // The penalty for out-levelling the area: currency (and cards), not scrolls' own pools apart.
        if (kill.Penalty < 1 && rng.NextDouble() >= kill.Penalty) return null;
        tally.Add("orb: " + type.Name);
        return new(ItemCatalog.Create(type) with { StackSize = 1, ItemLevel = (byte)Math.Clamp(kill.Level, 1, 100) }, type);
    }

    static bool IsFlask(ItemCatalog.BaseType type) => type.Class is "LifeFlask" or "ManaFlask" or "HybridFlask" or "UtilityFlask" or "UtilityFlaskCritical";

    ItemDrops.Drop Made(Player player, ItemCatalog.BaseType type, Roll rolled, int itemLevel, Random rng, Tally tally)
    {
        var catalog = Game.ItemsFor(player);
        var (sockets, links) = catalog.DropSockets(type, itemLevel, rng);
        byte quality = 0;
        if (type.Components.Contains("Quality") && rng.NextDouble() < SystemSettings.Default.DropNaturalQualityChancePct / 100.0)
            quality = (byte)Math.Clamp(1 + (int)(Math.Pow(rng.NextDouble(), 1.5) * 20), 1, 20);
        var item = ItemCatalog.Create(type, sockets, links, random: rng) with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100), Quality = quality };
        // A flask is magic at most; a jewel is magic at least.
        var rarity = IsFlask(type) ? (rolled >= Roll.Magic ? Roll.Magic : Roll.Normal)
            : type.Class is "Jewel" or "AbyssJewel" ? (rolled >= Roll.Rare ? Roll.Rare : Roll.Magic) : rolled;
        var rolls = Game.RollsFor(player);
        if (rarity == Roll.Rare) item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = false };
        else if (rarity == Roll.Magic) item = rolls.Roll(item, ItemRarity.Magic, rng) with { Identified = false };
        tally.Add(rarity switch { Roll.Rare => "rarity: rare", Roll.Magic => "rarity: magic", _ => "rarity: normal" });
        return new(item, type);
    }

    // A unique roll picks among every unique the level allows, by the server's own weights (the client's disenchant values).
    ItemDrops.Drop? Unique(Player player, int level, int itemLevel, Random rng)
    {
        var uniques = Game.UniquesFor(player);
        var catalog = Game.ItemsFor(player);
        var drops = Game.DropsFor(player);
        var (definitions, sums) = _uniques.GetOrAdd((uniques, uniques.Revision, level), _ =>
        {
            if (_uniques.Count > 300) _uniques.Clear();
            List<UniqueCatalog.Definition> list = [];
            List<double> running = [];
            double total = 0;
            foreach (var definition in uniques.All)
            {
                if (catalog.Find(definition.BaseTypeId) is not { Supported: true } type) continue;
                if (!(ItemDrops.EquipmentClasses.Contains(type.Class) || IsFlask(type))) continue;
                if (!drops.IsDropEligibleUnique(definition, level)) continue;
                double weight = drops.UniqueWeight(definition.Name);
                if (!(weight > 0)) continue;
                list.Add(definition);
                running.Add(total += weight);
            }
            return ([.. list], [.. running]);
        });
        if (definitions.Length == 0) return null;
        double pick = rng.NextDouble() * sums[^1];
        int at = Array.BinarySearch(sums, pick);
        if (at < 0) at = ~at;
        var chosen = definitions[Math.Min(at, definitions.Length - 1)];
        if (uniques.Create(chosen, rng) is not { } made) return null;
        made = made with { Identified = false, ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100) };
        return catalog.ByHash(made.TypeHash) is { } type ? new(made, type) : null;
    }

    // ---- /loot ----

    async Task Command(Player player, string[] args)
    {
        string who = player.Character.Name ?? "";
        string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (verb)
        {
            case "on" or "off":
                _off = verb == "off";
                await player.Commands!.Reply(_off ? "Loot Rework: off. The server's own loot rolls again (until the server restarts or /loot on)."
                    : _c.Enabled ? $"Loot Rework: on, {(NewRulesOn ? "3.30" : "3.29")} rules." : "Loot Rework: the setting \"enabled\" is off; turn it on in the mod's settings.");
                return;
            case "reset":
                _stats.TryRemove(who, out _);
                await player.Commands!.Reply("Loot Rework: your drop counts are cleared.");
                return;
            case "stats":
                if (!_stats.TryGetValue(who, out var seen) || seen.Kills == 0) { await player.Commands!.Reply("Loot Rework: nothing counted yet. Kill something, then /loot stats."); return; }
                string[] lines;
                lock (seen) lines = Report(seen, "since the last reset");
                foreach (string line in lines) await player.Commands!.Reply(line);
                return;
            case "why":
                if (!_last.TryGetValue(who, out var k)) { await player.Commands!.Reply("Loot Rework: no kill yet."); return; }
                await player.Commands!.Reply($"Loot Rework, last kill: level {k.Level} {k.Monster}, {(k.New ? "3.30" : "3.29")} rules. Items expected {k.Expected:0.###} "
                    + $"(your quantity x{k.PlayerQuantity:0.##}, other mods x{k.OtherQuantity:0.##}). Rarity x{k.RarityFactor:0.##} (monster +{k.MonsterRarityPct}%, yours x{k.PlayerRarity:0.##}, area +{k.AreaRarityPct}%): "
                    + $"unique {Math.Min(100, R.Unique * k.RarityFactor):0.###}%, rare {Math.Min(100, R.Rare * k.RarityFactor):0.##}%, magic {Math.Min(100, R.Magic * k.RarityFactor):0.##}%. Currency penalty x{k.Penalty:0.##}.");
                return;
            case "sim":
            {
                int kills = args.Length > 1 && int.TryParse(args[1], out int n) ? Math.Clamp(n, 1, 200000) : 10000;
                var rarity = (args.Length > 2 ? args[2].ToLowerInvariant() : "normal") switch
                {
                    "magic" => MonsterRarity.Magic, "rare" => MonsterRarity.Rare, "unique" or "boss" => MonsterRarity.Unique, _ => MonsterRarity.Normal,
                };
                int level = args.Length > 3 && int.TryParse(args[3], out int l) ? Math.Clamp(l, 1, 100)
                    : ServerLevels.AreaLevel(player.Layout.Id) is > 0 and var al ? al : player.Pools.Level;
                var kill = Numbers(player, level, rarity, null, 1, 1, simulated: true);
                var tally = new Tally();
                var rng = new Random();
                await Task.Run(() => { for (int i = 0; i < kills; i++) RollKill(player, kill, rng, tally); });
                foreach (string line in Report(tally, $"simulated: {kills} {rarity.ToString().ToLowerInvariant()} monsters, level {level}, {(kill.New ? "3.30" : "3.29")} rules, your gear and this area's bonuses"))
                    await player.Commands!.Reply(line);
                return;
            }
            default:
                await player.Commands!.Reply($"Loot Rework ({(_c.Enabled && !_off ? "on" : "off")}, {(NewRulesOn ? "3.30" : "3.29")} rules): /loot on | off, /loot sim <kills> [normal|magic|rare|unique] [level] (rolls without dropping), /loot stats | reset (what has dropped), /loot why (the last kill's numbers).");
                return;
        }
    }

    static string[] Report(Tally t, string title)
    {
        string Part(string prefix, int most) => string.Join(", ", t.Counts.Where(c => c.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderByDescending(c => c.Value).Take(most).Select(c => $"{c.Key[prefix.Length..]} {c.Value}"));
        List<string> lines = [$"Loot Rework, {title}: {t.Kills} kills, {t.Items} items ({(t.Kills > 0 ? (double)t.Items / t.Kills : 0):0.###} per kill)."];
        if (Part("rarity: ", 4) is { Length: > 0 } rarity) lines.Add("Gear by rarity: " + rarity + ".");
        if (Part("kind: ", 20) is { Length: > 0 } kinds) lines.Add("By kind: " + kinds + ".");
        if (Part("orb: ", 30) is { Length: > 0 } orbs) lines.Add("Currency: " + orbs + ".");
        if (Part("unique: ", 12) is { Length: > 0 } uniques) lines.Add("Unique bases: " + uniques + ".");
        return [.. lines];
    }
}
