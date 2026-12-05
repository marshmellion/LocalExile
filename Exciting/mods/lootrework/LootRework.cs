using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;

/// <summary>Loot Rework v0.4.0 (PR #1857 Basis): adopts LocalExile PR #1857's full PoE 3.29 parity loot system as the
/// default engine — 8% normal drop chance, per-monster-rarity base rarity chances, 40/4/8/48 kind split with non-rarity
/// cuts (50% magic / 80% rare &amp; unique), 4-bucket modifier isolation (Player DR + skill kill IIQ/IIR, Area linear +
/// Meticulous Appraiser + Zana final IIQ, Monster excess + per-affix Rare scaling, Party +23%/+53% listed items only +
/// +100% currency + +50% unique within 220 cells), Scarabs ignoring Player IIQ &amp; Party, T17/Faridun/Atlas category
/// multipliers, 0.35 map drop rate with 55/25/11/5/4 geometric spread and elevated-quadrant Map Drop Equity → Gold
/// conversion, 104 restored endgame bases, calibrated T0–T5 unique pools &amp; 665 encounter locks, 22 PR #1857 calibrated
/// chase cards + 352 stacked-deck weights, and container party rules — while retaining targeted fixes over PR #1857
/// (Crystal Belt 40x rarer, No-Nightmare-in-T17 guard, Rogue Exiles full gear set, and common orb stack batching).</summary>
public sealed class LootReworkMod : IMod
{
    sealed record RarityChoices(double Unique = 0.04, double Rare = 1.2, double Magic = 8, bool UniqueTaper = true);
    sealed record PlayerChoices(double QuantityScale = 4.5, double QuantityPower = 0.25, double RarityScale = 3, double RarityPower = 0.3333);
    sealed record MonsterChoices(int MagicQuantity = 600, int RareQuantity = 1400, int UniqueQuantity = 2850,
        int MagicRarity = 200, int RareRarity = 1000, int UniqueRarity = 1000, bool OwnStats = true,
        int RareAffixQuantity = 15, int RareAffixRarity = 30);
    sealed record CutChoices(double MagicMonsters = 50, double RareMonsters = 80);
    sealed record NewRules(int RareQuantity = 1700, double CurrencyFactor = 2, string[]? RareCurrency = null);
    sealed record UniqueChoices(bool UseParityData = true, bool NaturalDropSockets = true, bool CategoryDensityNormalize = true);
    sealed record GlobalRareChoices(bool Enabled = true);
    sealed record RogueExileChoices(bool Enabled = true, bool IncludeBelt = true);
    sealed record CardChoices(bool Enabled = true);
    sealed record ChestChoices(bool Enabled = true, int Rarity = 0, int RichRarity = 700, string RichPattern = "Large|Silver|Golden|Epic",
        int StrongboxRarity = 1000, string GeneralStrongboxes = "StrongBoxes/(Strongbox|Large|Ornate)", bool StrongboxOrbs = true);
    sealed record PartyChoices(double ItemQuantityPerPlayer = 23, double RuthlessItemQuantityPerPlayer = 53,
        double CurrencyQuantityPerPlayer = 100, double UniqueChancePerPlayer = 50, double? QuantityPerPlayer = null);
    sealed record StackChoices(bool Enabled = true, string[]? Orbs = null, Dictionary<string, double>? SizeFromLevel = null);
    sealed record RewardChoices(double Chance = 0, Dictionary<string, double>? Kinds = null, int MaxQuality = 30);
    sealed record Choices(bool Enabled = true, string Rules = "pr1857", double DropChance = 8, RarityChoices? Rarity = null,
        PlayerChoices? Player = null, MonsterChoices? Monsters = null, CutChoices? NonRarity = null, NewRules? Rules330 = null,
        UniqueChoices? Uniques = null, GlobalRareChoices? GlobalRares = null, RogueExileChoices? RogueExiles = null,
        bool DropPenalty = true, string HeistPattern = "E\\d+$", int HeistBasesOutsideHeist = 0, string[]? NeverBases = null,
        Dictionary<string, double>? Pools = null, Dictionary<string, double>? Currency = null,
        Dictionary<string, double>? QualityCurrency = null, Dictionary<string, double>? WeaponClasses = null,
        CardChoices? Cards = null, ChestChoices? Chests = null, PartyChoices? Party = null, StackChoices? Stacks = null,
        RewardChoices? Rewards = null, MapChoices? Maps = null);

    /// <summary>Map drops (the server decides when a map drops; this decides which). Lower: weights for 0, 1, 2 ... tiers
    /// below the dropped tier. Up: the chance (%) of one tier higher by the monster's rarity, and of two for a unique
    /// (bosses). Then a share become unique maps, Originator-influenced (tier 16) or Nightmare (tier 17) maps, with
    /// PR #1857's 0.35 rate, 55/25/11/5/4 geometric spread, Map Drop Equity → Gold conversion, and Voidstone Nightmare DR.</summary>
    sealed record MapChoices(bool Enabled = true, double DropRate = 35, bool HighTierTaper = false, double[]? Lower = null, double MagicUp = 10, double RareUp = 20, double UniqueUp = 35,
        double UniqueUpTwo = 10, double UniqueMapChance = 1.5, double OriginatorChance = 10, int OriginatorAreaTier = 16,
        double NightmareChance = 0, bool NoNightmareInNightmare = true, bool MapEquity = true, bool ElevatedSubT16ToGold = true,
        bool NightmareDiminishingReturns = true, bool ExcludeNonCoreUniqueMaps = true, double ExtraNormal = 0, double ExtraMagic = 0,
        double ExtraRare = 0, double ExtraUnique = 0, bool LogMaps = true);

    // The game's drop pool (3.19 + 3.28 equipment-to-currency shift + 3.25+ Tinctures).
    static readonly Dictionary<string, double> StockPools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Weapons"] = 2655842, ["BodyArmours"] = 1055581, ["Helmets"] = 528280, ["Shields"] = 469060, ["Boots"] = 410780,
        ["Gloves"] = 353651, ["Rings"] = 117500, ["Belts"] = 117500, ["Quivers"] = 117500, ["Amulets"] = 58280,
        ["ScrollOfWisdom"] = 600000, ["ScrollOfPortal"] = 260000, ["Currency"] = 698650, ["QualityCurrency"] = 141538,
        ["Flasks"] = 210000, ["UtilityFlasks"] = 10000, ["Tinctures"] = 22000,
        ["SkillGems"] = 55919, ["SupportGems"] = 19081, ["Jewels"] = 20000, ["HeistEquipment"] = 62000,
    };

    // Recalibrated PoE 3.28/3.29 currency weights (Alteration > Augmentation, 3.29 Chromatic nerf, Chaos:Divine ~50:1,
    // Exalted ~3.3x Divine, Cartographer's Chisel with IgnoreQuantBonus, Hinekora's Lock, Mirror).
    static readonly Dictionary<string, double> StockCurrency = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Orb of Transmutation"] = 360, ["Orb of Alteration"] = 320, ["Orb of Augmentation"] = 240, ["Jeweller's Orb"] = 140,
        ["Orb of Chance"] = 95, ["Orb of Alchemy"] = 80, ["Orb of Fusing"] = 50, ["Chaos Orb"] = 42, ["Chromatic Orb"] = 38,
        ["Orb of Scouring"] = 22, ["Regal Orb"] = 20, ["Vaal Orb"] = 18, ["Blessed Orb"] = 15, ["Orb of Binding"] = 14,
        ["Orb of Regret"] = 12, ["Cartographer's Chisel"] = 12, ["Instilling Orb"] = 9, ["Orb of Unmaking"] = 4.5,
        ["Enkindling Orb"] = 4, ["Exalted Orb"] = 2.8, ["Divine Orb"] = 0.85, ["Stacked Deck"] = 0.45,
        ["Orb of Annulment"] = 0.42, ["Ancient Orb"] = 0.40, ["Sacred Orb"] = 0.28, ["Fracturing Orb"] = 0.06,
        ["Hinekora's Lock"] = 0.005, ["Mirror of Kalandra"] = 0.001,
    };

    static readonly Dictionary<string, double> StockQuality = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Armourer's Scrap"] = 220, ["Blacksmith's Whetstone"] = 180, ["Glassblower's Bauble"] = 9, ["Gemcutter's Prism"] = 7.5,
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
        "Enkindling Orb", "Cartographer's Chisel", "Stacked Deck", "Orb of Annulment", "Ancient Orb", "Sacred Orb",
        "Fracturing Orb", "Hinekora's Lock",
    ];

    // Common orbs wait and drop as one stack: the same number of orbs, in fewer piles (size by monster level).
    static readonly string[] StockStacked =
    [
        "Scroll of Wisdom", "Portal Scroll", "Orb of Transmutation", "Orb of Augmentation", "Orb of Alteration", "Orb of Chance",
        "Jeweller's Orb", "Chromatic Orb", "Armourer's Scrap", "Blacksmith's Whetstone",
    ];
    static readonly Dictionary<string, double> StockStackSizes = new() { ["45"] = 2, ["68"] = 3, ["78"] = 4 };

    // A rare monster's hidden reward modifier: what all its ordinary drops become.
    static readonly Dictionary<string, double> StockRewards = new(StringComparer.OrdinalIgnoreCase)
    {
        ["currency"] = 30, ["cards"] = 8, ["maps"] = 2, ["scarabs"] = 8, ["gems"] = 6, ["jewels"] = 6, ["rings"] = 8,
        ["amulets"] = 6, ["utilityFlasks"] = 5, ["rarityUp"] = 8, ["duplicated"] = 3, ["quality"] = 6,
    };

    static readonly string[] StockNever = ["(Ring|Amulet|Belt)(B|K|R)\\d", "Victor", "BeltAbyss", "Demigods"];

    // Basic Crimson/Viridian/Cobalt Jewels and endgame Divine/Eternal/Hallowed recovery flasks carry the not_for_sale
    // vendor tag in BaseItemTypes yet belong in the core PoE 3.29 drop table.
    static readonly HashSet<string> DroppableNotForSaleBases = new(StringComparer.Ordinal)
    {
        "Metadata/Items/Jewels/JewelStr",
        "Metadata/Items/Jewels/JewelDex",
        "Metadata/Items/Jewels/JewelInt",
        "Metadata/Items/Flasks/FlaskLife11",
        "Metadata/Items/Flasks/FlaskLife12",
        "Metadata/Items/Flasks/FlaskMana11",
        "Metadata/Items/Flasks/FlaskMana12",
        "Metadata/Items/Flasks/FlaskHybrid6",
    };

    static readonly string[] NotDroppedBases =
    [
        "Royale", "Demigod", "Talisman", "Breach", "Synthesis", "Fishing", "Test", "Unarmed", "Atlas",
        "Expedition", "Heist", "Relic", "Basilisk", "Crusader", "Eyrie", "Elder", "Shaper", "Necropolis",
        "Sanctum", "Ultimatum", "Legion",
    ];

    // Non-core unique maps (Synthesis, Delve Ahuatotli, 4-Agnerod recipe, Grand Heist Replicas, Vaal-corruption-only, etc.).
    static readonly HashSet<string> ExcludedCoreUniqueMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cortex", "Altered Distant Memory", "Augmented Distant Memory", "Twisted Distant Memory", "Rewritten Distant Memory",
        "Doryani's Machinarium", "The Vinktar Square", "Replica Cortex", "Replica Pillars of Arun", "Replica Poorjoy's Asylum",
        "Vaal Temple", "Untainted Paradise", "The Perandus Manor", "The Beachhead", "Infused Beachhead", "The Tower of Ordeals",
    };

    static readonly Dictionary<string, string[]> PoolClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BodyArmours"] = ["Body Armour"], ["Helmets"] = ["Helmet"], ["Shields"] = ["Shield"], ["Boots"] = ["Boots"],
        ["Gloves"] = ["Gloves"], ["Rings"] = ["Ring"], ["Belts"] = ["Belt"], ["Quivers"] = ["Quiver"], ["Amulets"] = ["Amulet"],
        ["Jewels"] = ["Jewel"], ["Flasks"] = ["LifeFlask", "ManaFlask", "HybridFlask"],
        ["UtilityFlasks"] = ["UtilityFlask", "UtilityFlaskCritical"], ["Tinctures"] = ["Tincture"],
    };

    static readonly HashSet<string> NoRarityPools = new(StringComparer.OrdinalIgnoreCase)
        { "ScrollOfWisdom", "ScrollOfPortal", "Currency", "QualityCurrency", "SkillGems", "SupportGems" };

    // BaseItemTypes rows with IgnoreQuantBonus = true (Cartographer's Chisel, Orb of Horizons, Atlas Idols).
    static readonly Lazy<HashSet<string>> IgnoreQuantIds = new(() =>
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Metadata/Items/Currency/CurrencyMapQuality",
            "Metadata/Items/Currency/CurrencyRerollMapType",
        };
        if (GameServer.Core.ClientTables.TableOrNull("BaseItemTypes") is { } table)
        {
            foreach (var row in table)
            {
                if (row.Text("Id") is not { Length: > 0 } id) continue;
                bool ignore = false;
                try { ignore = row.BoolOrNull("IgnoreQuantBonus") == true || row.LongOrNull("IgnoreQuantBonus") is long v && v != 0; }
                catch { /* column may not exist in older schemas */ }
                if (ignore || id.Contains("/AtlasIdols/", StringComparison.OrdinalIgnoreCase))
                    ids.Add(id);
            }
        }
        return ids;
    });

    enum Roll : byte { Normal, Magic, Rare, Unique }
    enum UniqueCategory : byte { Equipment, RecoveryFlask, UtilityFlask, Tincture, Jewel }

    sealed record UniqueParity(string Tier, int DropLevel, double Weight, double RuthlessWeight);
    sealed record CurrencyParity(string Id, double Weight, int DropLevel);
    sealed record GlobalRareEntry(string Id, string Name, double Chance, int DropLevel);

    sealed record UniquePoolEntry(UniqueCatalog.Definition Definition, ItemCatalog.BaseType BaseType, int DropLevel,
        bool IsAtlas, double Weight, string Tier, UniqueCategory Category);

    sealed record UniquePools(
        UniquePoolEntry[] Equipment,
        UniquePoolEntry[] RecoveryFlasks,
        UniquePoolEntry[] UtilityFlasks,
        UniquePoolEntry[] Tinctures,
        UniquePoolEntry[] Jewels);

    /// <summary>One kill's numbers, as /loot why shows them.</summary>
    sealed record Kill(int Level, MonsterRarity Monster, double Expected, double RarityFactor, double Penalty, bool New,
        double PlayerQuantity, double PlayerRarity, int MonsterRarityPct, int AreaRarityPct, double OtherQuantity)
    {
        public CardPool? Cards { get; init; }
        public double CardFactor { get; init; } = 1;
        public int MapTier { get; init; }
        public bool InMap => MapTier > 0;
        public int Party { get; init; }
        public bool HardMode { get; init; }
        public bool Chest { get; init; }
        public int RareExtraAffixes { get; init; }
        public double AreaQuantity { get; init; } = 1;
        public double MonsterQuantity { get; init; } = 1;
        public double PartyItemMultiplier { get; init; } = 1;
        public double PartyCurrencyRatio { get; init; } = 1;
        public double PartyUniqueMultiplier { get; init; } = 1;
        public double NonInnateQuantityScale { get; init; } = 1;
        public double NonInnateSoloQuantityScale { get; init; } = 1;
        public double InnateQuantity { get; init; } = 1;
        public double CurrencyMore { get; init; } = 1;
        public double CardMore { get; init; } = 1;
        public double CardIncreased { get; init; } = 1;
        public bool IsRogueExile { get; init; }
        public bool Pr1857 { get; init; }
    }

    /// <summary>The cards an area drops, with their weights on the drop pool's scale.</summary>
    sealed record CardPool(string Area, ItemCatalog.BaseType[] Types, double[] Sums)
    {
        public double Total => Sums.Length > 0 ? Sums[^1] : 0;
    }

    sealed class Tally
    {
        public long Kills, Items;
        /// <summary>True for real kills: common orbs wait here until a stack's worth has dropped.</summary>
        public bool Real;
        public readonly Dictionary<string, int> Waiting = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, long> Counts = new(StringComparer.OrdinalIgnoreCase);
        public void Add(string key) { Counts[key] = Counts.GetValueOrDefault(key) + 1; }
    }

    sealed class Bases(ItemCatalog catalog, Regex? heist, Regex[] never)
    {
        readonly ConcurrentDictionary<(string Class, int Level, bool Heist, bool InMap), ItemCatalog.BaseType[]> _lists = new();
        readonly ConcurrentDictionary<(string Name, int Level, int MinDl), ItemCatalog.BaseType?> _named = new();

        public static bool Droppable329(ItemCatalog.BaseType t, bool allowExperimental = false) =>
            t.Supported && t.DropLevel >= 1 && !string.IsNullOrEmpty(t.Name)
            && (allowExperimental || !t.Tags.Contains("experimental_base"))
            && (!t.Tags.Contains("not_for_sale")
                || t.Tags.Contains("atlas_base_type")
                || t.Tags.Contains("top_tier_base_item_type")
                || t.Tags.Contains("maraketh")
                || DroppableNotForSaleBases.Contains(t.Id))
            && !NotDroppedBases.Any(n => t.Id.Contains(n, StringComparison.Ordinal) && !(n == "Atlas" && t.Tags.Contains("atlas_base_type")));

        public ItemCatalog.BaseType[] Of(string cls, int level, bool inMap = false, bool heistOnly = false) =>
            _lists.GetOrAdd((cls, level, heistOnly, inMap), key =>
            [.. catalog.All.Where(t => t.DropLevel <= key.Level
                && Droppable329(t, allowExperimental: key.Heist)
                && (key.InMap || !t.Tags.Contains("atlas_base_type"))
                && (key.Heist ? ItemDrops.EquipmentClasses.Contains(t.Class) : t.Class == key.Class)
                && IsHeist(t) == key.Heist
                && !never.Any(n => n.IsMatch(t.Id)))]);

        bool IsHeist(ItemCatalog.BaseType t) =>
            ItemDrops.EquipmentClasses.Contains(t.Class)
            && (t.Tags.Contains("experimental_base") || heist is not null && heist.IsMatch(t.Id));

        public ItemCatalog.BaseType? Named(string name, int level, int minDropLevel = 1) =>
            _named.GetOrAdd((name, level, minDropLevel), key =>
                catalog.Find(key.Name) is { Supported: true } t && Math.Max(t.DropLevel, key.MinDl) <= key.Level ? t : null);
    }

    Choices _c = new();
    Action<string> _log = _ => { };
    volatile bool _off;
    (string Name, double Weight, bool NoRarity)[] _pools = [];
    (string Name, double Weight, bool Rare, int MinDropLevel)[] _currency = [], _quality = [];
    (string Name, double Weight, bool Rare, int MinDropLevel)[] _ruthlessCurrency = [], _ruthlessQuality = [];
    (string Name, double Weight, int MinDropLevel)[] _pr1857Currency = [], _pr1857RuthlessCurrency = [];
    (string Class, double Weight)[] _weapons = [];

    // PR #1857 ItemDrops.Slots exact equipment slot weights.
    static readonly (string Class, double Weight)[] Pr1857Slots =
    [
        ("Body Armour", 10), ("Helmet", 10), ("Gloves", 10), ("Boots", 10), ("Shield", 6),
        ("One Hand Sword", 2), ("Thrusting One Hand Sword", 1.5), ("One Hand Axe", 2), ("One Hand Mace", 2), ("Sceptre", 2),
        ("Dagger", 2), ("Rune Dagger", 1), ("Claw", 2), ("Wand", 2),
        ("Two Hand Sword", 2), ("Two Hand Axe", 2), ("Two Hand Mace", 2), ("Staff", 2), ("Warstaff", 1), ("Bow", 3), ("Quiver", 2.5),
        ("Ring", 3), ("Amulet", 1.5), ("Belt", 2.5), ("Jewel", 1.5),
    ];
    Regex? _heist, _richChest, _generalBox;
    Regex[] _never = [];
    Dictionary<string, double> _cardWeights = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, string[]> _cardAreas = new(StringComparer.OrdinalIgnoreCase);

    // Loaded from parity.json (calibrated PR #1857 / PoE 3.29 data).
    HashSet<string> _encounterOnlyUniques = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, UniqueParity> _uniqueParity = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, CurrencyParity> _currency329Parity = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, CurrencyParity> _ruthlessCurrencyParity = new(StringComparer.OrdinalIgnoreCase);
    GlobalRareEntry[] _globalRares = [];
    HashSet<string> _retiredCards = new(StringComparer.OrdinalIgnoreCase);

    static readonly HashSet<string> OneHandWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "One Hand Sword", "Thrusting One Hand Sword", "One Hand Axe", "One Hand Mace", "Sceptre",
        "Dagger", "Rune Dagger", "Claw", "Wand",
    };

    static readonly HashSet<string> TwoHandWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Two Hand Sword", "Two Hand Axe", "Two Hand Mace", "Staff", "Warstaff", "Bow",
    };

    static readonly Lazy<HashSet<string>> RogueExileVarietyIds = new(() =>
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var varieties = GameServer.Core.ClientTables.TableOrNull("MonsterVarieties");
        if (varieties is null) return ids;
        void AddRow(int? row)
        {
            if (row is int r && r >= 0 && r < varieties.Count && varieties.Row(r)?.Text("Id") is { Length: > 0 } id)
                ids.Add(id);
        }
        foreach (var e in GameServer.Core.ClientTables.TableOrEmpty("RogueExiles"))
            AddRow(e.IntOrNull("MonsterVarietiesKey"));
        foreach (var g in GameServer.Core.ClientTables.TableOrEmpty("RogueExileGiants"))
            AddRow(g.IntOrNull("Id"));
        return ids;
    });

    static readonly Lazy<Dictionary<string, string>> AreaNames = new(() =>
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (GameServer.Core.ClientTables.TableOrNull("WorldAreas") is { } table)
            foreach (var row in table)
                if (row.Text("Id") is { Length: > 0 } id && row.Text("Name") is { Length: > 0 } name) names[id] = name;
        return names;
    });

    HashSet<string> _stacked = new(StringComparer.OrdinalIgnoreCase);
    (int Level, int Size)[] _stackSizes = [];
    (string Kind, double Weight)[] _rewards = [];
    readonly ConcurrentDictionary<(object, string, int, int), CardPool?> _cardPools = new();
    const double Hidden = 1e-9;   // the server's own card chance is scaled by this, so other mods' factors on it can be read back
    readonly ConcurrentDictionary<object, Bases> _bases = new();
    readonly ConcurrentDictionary<(object, long, bool), UniquePools> _uniquePools = new();
    readonly ConcurrentDictionary<string, Tally> _stats = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, Kill> _last = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, double> _mapEquity = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<object, int> _nightmarePerArea = new();

    RarityChoices R => _c.Rarity ?? new();
    PlayerChoices P => _c.Player ?? new();
    MonsterChoices M => _c.Monsters ?? new();
    CutChoices Cut => _c.NonRarity ?? new();
    NewRules N => _c.Rules330 ?? new();
    UniqueChoices Uq => _c.Uniques ?? new();
    GlobalRareChoices Gr => _c.GlobalRares ?? new();
    RogueExileChoices Re => _c.RogueExiles ?? new();
    CardChoices Cd => _c.Cards ?? new();
    ChestChoices Ch => _c.Chests ?? new();
    PartyChoices Pa => _c.Party ?? new();
    StackChoices St => _c.Stacks ?? new();
    RewardChoices Rw => _c.Rewards ?? new();
    MapChoices Mp => _c.Maps ?? new();
    bool Pr1857On => string.IsNullOrWhiteSpace(_c.Rules) || _c.Rules.Trim().Equals("pr1857", StringComparison.OrdinalIgnoreCase);
    bool NewRulesOn => _c.Rules.Trim() is "3.30" or "330";
    string RulesLabel => Pr1857On ? "PR #1857" : NewRulesOn ? "3.30" : "3.29";

    const string PortalGemId = "Metadata/Items/Gems/SkillGemPortal";
    const string UncarvedGemstoneId = "Metadata/Items/Currency/CurrencySkillGemToken";
    const double ExceptionalGemChance = 0.0015;
    const double RareDropOnlyGemChance = 0.0005;
    const double EquityTargetT16 = 14_348_907.0; // 3^15
    const double PartyLootProximitySq = 220.0 * 220.0;

    public void Load(IModContext mod)
    {
        string id = mod.Manifest.Id;
        _c = mod.Settings<Choices>();
        _log = mod.Log;
        LoadParity(Path.Combine(mod.Folder, "parity.json"));
        var rare = new HashSet<string>(N.RareCurrency is { Length: > 0 } list ? list : StockRareCurrency, StringComparer.OrdinalIgnoreCase);
        _pools = [.. Filled(_c.Pools, StockPools).Where(p => p.Value > 0 && StockPools.ContainsKey(p.Key))
            .Select(p => (p.Key, p.Value, NoRarityPools.Contains(p.Key)))];
        int MinCurrencyLevel(string name) => _currency329Parity.TryGetValue(name, out var cp) ? Math.Max(1, cp.DropLevel) : 1;
        _currency = [.. Filled(_c.Currency, StockCurrency).Where(p => p.Value > 0)
            .Select(p => (p.Key, p.Value, rare.Contains(p.Key), MinCurrencyLevel(p.Key)))];
        _quality = [.. Filled(_c.QualityCurrency, StockQuality).Where(p => p.Value > 0)
            .Select(p => (p.Key, p.Value, rare.Contains(p.Key), MinCurrencyLevel(p.Key)))];
        if (_ruthlessCurrencyParity.Count > 0)
        {
            _ruthlessCurrency = [.. _ruthlessCurrencyParity
                .Where(p => p.Value.Weight > 0 && p.Key is not ("Scroll of Wisdom" or "Portal Scroll") && !StockQuality.ContainsKey(p.Key))
                .Select(p => (p.Key, p.Value.Weight, rare.Contains(p.Key), Math.Max(1, Math.Max(p.Value.DropLevel, MinCurrencyLevel(p.Key)))))];
            _ruthlessQuality = [.. _ruthlessCurrencyParity
                .Where(p => p.Value.Weight > 0 && StockQuality.ContainsKey(p.Key))
                .Select(p => (p.Key, p.Value.Weight, rare.Contains(p.Key), Math.Max(1, Math.Max(p.Value.DropLevel, MinCurrencyLevel(p.Key)))))];
            _pr1857RuthlessCurrency = [.. _ruthlessCurrencyParity
                .Where(p => p.Value.Weight > 0)
                .Select(p => (p.Key, p.Value.Weight, Math.Max(1, Math.Max(p.Value.DropLevel, MinCurrencyLevel(p.Key)))))];
        }
        if (_currency329Parity.Count > 0)
        {
            _pr1857Currency = [.. _currency329Parity
                .Where(p => p.Value.Weight > 0)
                .Select(p => (p.Key, p.Value.Weight, Math.Max(1, p.Value.DropLevel)))];
        }
        else
        {
            _pr1857Currency = [.. new (string Name, double Weight, int MinDropLevel)[] { ("Scroll of Wisdom", 950, 1), ("Portal Scroll", 380, 2) }
                .Concat(_currency.Select(c => (c.Name, c.Weight, c.MinDropLevel)))
                .Concat(_quality.Select(q => (q.Name, q.Weight, q.MinDropLevel)))];
        }
        _weapons = [.. Filled(_c.WeaponClasses, StockWeapons).Where(p => p.Value > 0).Select(p => (p.Key, p.Value))];
        _heist = Pattern(_c.HeistPattern);
        _never = [.. (_c.NeverBases ?? StockNever).Select(Pattern).OfType<Regex>()];
        _richChest = Pattern(Ch.RichPattern);
        _generalBox = Pattern(Ch.GeneralStrongboxes);
        _stacked = new(St.Orbs ?? StockStacked, StringComparer.OrdinalIgnoreCase);
        _stackSizes = [.. (St.SizeFromLevel is { Count: > 0 } sizes ? sizes : StockStackSizes)
            .Select(p => (Level: int.TryParse(p.Key, out int from) ? from : 0, Size: (int)Math.Clamp(p.Value, 1, 1000))).OrderBy(p => p.Level)];
        _rewards = [.. Filled(Rw.Kinds, StockRewards).Where(p => p.Value > 0 && StockRewards.ContainsKey(p.Key)).Select(p => (p.Key, p.Value))];
        _cardWeights = LoadCards(Path.Combine(mod.Folder, "cards.json"));

        if (typeof(GameEvents).GetField("ChestDrops")?.GetValue(null) is GameEvent<Action<Player, string, string, List<ItemDrops.Drop>>> chests)
            chests.Add(id, OnChest);
        else mod.Log("this LocalExile has no GameEvents.ChestDrops: chests and strongboxes keep the server's loot");
        GameEvents.Drops.Add(id, OnDrops);
        if (typeof(GameEvents).GetField("GroundItemPreparing")?.GetValue(null) is GameEvent<Func<Player, Item, Item>> preparing)
            preparing.Add(id, HeistBasesInHeist);
        else mod.Log("this LocalExile has no GameEvents.GroundItemPreparing: Heist bases can drop anywhere the server drops them");
        GameEvents.Command(id, "loot", "/loot on | off | sim <kills> [normal|magic|rare|unique] [level] | stats | reset | why", Command);
        mod.Log($"v0.4.0 (PR #1857 basis): {(_c.Enabled ? "on" : "off")}, rules {RulesLabel}, dropChance {_c.DropChance}%, "
            + $"{_pr1857Currency.Length} unified orbs, {_cardWeights.Count} cards (-{_retiredCards.Count} retired), "
            + $"{_uniqueParity.Count} unique tiers, {_encounterOnlyUniques.Count} locked uniques, {_globalRares.Length} global rares");
    }

    void LoadParity(string file)
    {
        if (!File.Exists(file))
        {
            _log("parity.json not found: falling back to server unique weights and defaults");
            return;
        }
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in root["encounterOnly"]?.AsArray() ?? [])
                if (node?.GetValue<string>() is { Length: > 0 } name) locked.Add(UniqueCatalog.NameKey(name));
            _encounterOnlyUniques = locked;

            var uq = new Dictionary<string, UniqueParity>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, node) in root["uniques"]?.AsObject() ?? [])
            {
                if (node is not System.Text.Json.Nodes.JsonObject obj) continue;
                string tier = obj["tier"]?.GetValue<string>() ?? "T5";
                int dl = obj["dl"]?.GetValue<int>() ?? 1;
                double w = obj["w"]?.GetValue<double>() ?? 0;
                double rw = obj["rw"]?.GetValue<double>() ?? w;
                uq[UniqueCatalog.NameKey(name)] = new(tier, dl, w, rw);
            }
            _uniqueParity = uq;

            var c329 = new Dictionary<string, CurrencyParity>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, node) in root["currency329"]?.AsObject() ?? [])
            {
                if (node is not System.Text.Json.Nodes.JsonObject obj) continue;
                c329[name] = new(obj["id"]?.GetValue<string>() ?? "", obj["w"]?.GetValue<double>() ?? 0, obj["dl"]?.GetValue<int>() ?? 1);
            }
            _currency329Parity = c329;

            var rc = new Dictionary<string, CurrencyParity>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, node) in root["ruthlessCurrency"]?.AsObject() ?? [])
            {
                if (node is not System.Text.Json.Nodes.JsonObject obj) continue;
                rc[name] = new(obj["id"]?.GetValue<string>() ?? "", obj["w"]?.GetValue<double>() ?? 0, obj["dl"]?.GetValue<int>() ?? 1);
            }
            _ruthlessCurrencyParity = rc;

            List<GlobalRareEntry> grs = [];
            foreach (var node in root["globalRare"]?.AsArray() ?? [])
            {
                if (node is not System.Text.Json.Nodes.JsonObject obj) continue;
                string gid = obj["id"]?.GetValue<string>() ?? "";
                string gname = obj["name"]?.GetValue<string>() ?? gid;
                double chance = obj["w"]?.GetValue<double>() ?? 0;
                int dl = obj["dl"]?.GetValue<int>() ?? 1;
                if (gid.Length > 0 && chance > 0) grs.Add(new(gid, gname, chance, dl));
            }
            _globalRares = [.. grs];

            var retired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in root["retiredCards"]?.AsArray() ?? [])
                if (node?.GetValue<string>() is { Length: > 0 } cname) retired.Add(cname);
            _retiredCards = retired;
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or NullReferenceException or InvalidOperationException or FormatException)
        {
            _log($"parity.json could not be read ({e.Message}): falling back to defaults");
        }
    }

    /// <summary>Heist's experimented bases drop only in Heist in the real game. Outside a Heist one that drops becomes
    /// an ordinary base of its kind, with its rarity and modifiers, unless the setting's chance keeps it. Uniques are
    /// left alone.</summary>
    Item HeistBasesInHeist(Player player, Item item)
    {
        try
        {
            if (_c.HeistBasesOutsideHeist >= 100 || item.Rarity == ItemRarity.Unique) return item;
            var catalog = Game.ItemsFor(player);
            if (catalog.ByHash(item.TypeHash) is not { } type || !ItemDrops.EquipmentClasses.Contains(type.Class)) return item;
            bool isHeist = type.Tags.Contains("experimental_base") || _heist is not null && _heist.IsMatch(type.Id);
            if (!isHeist) return item;
            if ((Program.PlayerOf(player).AreaId ?? "").StartsWith("Heist", StringComparison.OrdinalIgnoreCase)) return item;
            if (_c.HeistBasesOutsideHeist > 0 && Random.Shared.Next(100) < _c.HeistBasesOutsideHeist) return item;
            bool inMap = (Game.MapRunOf(player)?.Area.Tier ?? 0) > 0;
            var bases = _bases.GetOrAdd(catalog.All, _ => new Bases(catalog, _heist, _never));
            var others = bases.Of(type.Class, Math.Max(1, (int)item.ItemLevel), inMap: inMap);
            if (others.Length == 0) return item;
            var fresh = ItemCatalog.Create(PickBaseWeighted(others, item.ItemLevel, Random.Shared));
            return item with
            {
                TypeHash = fresh.TypeHash,
                Mods = [.. fresh.Mods.Where(m => m.Section == ModSection.Implicit), .. item.Mods.Where(m => m.Section != ModSection.Implicit)],
            };
        }
        catch (Exception e) { _log($"a Heist base was left as it was: {e.Message}"); return item; }
    }

    static Dictionary<string, double> Filled(Dictionary<string, double>? given, Dictionary<string, double> stock) =>
        given is { Count: > 0 } ? new(given, StringComparer.OrdinalIgnoreCase) : stock;

    Dictionary<string, double> LoadCards(string file)
    {
        var cards = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (var (name, weight) in root["weights"]!.AsObject())
                if (weight is not null && weight.GetValue<double>() > 0 && !_retiredCards.Contains(name))
                    cards[name] = weight.GetValue<double>();
            var areas = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var (area, list) in root["areas"]?.AsObject() ?? [])
                if (list is not null)
                {
                    string[] active = [.. list.AsArray().Select(c => c!.GetValue<string>()).Where(c => !_retiredCards.Contains(c))];
                    areas[area] = active;
                    string ascii = NormalizeAreaKey(area);
                    if (!ascii.Equals(area, StringComparison.OrdinalIgnoreCase)) areas.TryAdd(ascii, active);
                }
            _cardAreas = areas;
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or NullReferenceException or InvalidOperationException or FormatException)
        {
            _log($"cards.json could not be read ({e.Message}): no divination cards from this mod");
        }
        return cards;
    }

    static string NormalizeAreaKey(string s) => s.Replace("ö", "o").Replace("Ö", "O");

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
        // The server's ordinary roll picks among these four kinds; with none it rolls nothing. Its map scarab
        // extras, boss tables, maps and gold are other code and stay.
        d.Weights.Currency = d.Weights.Gems = d.Weights.Flasks = d.Weights.Equipment = 0;
        var player = d.Player;
        var monster = Spawned(player, d.Monster.ObjectId);
        var mapMods = Game.MapModsOf(player);
        var league = Program.LeagueFor(player);
        bool inMap = player.Layout.Id.StartsWith("Map", StringComparison.Ordinal);
        bool pr1857 = Pr1857On;
        if (Mp.Enabled && inMap)
        {
            double rate = Math.Clamp(Mp.DropRate, 0, 1000) / 100.0;
            if (Mp.HighTierTaper)
            {
                int areaTier = Math.Clamp(AreaLevelOf(player) - 67, 0, 17);
                rate *= areaTier >= 14 ? 0.68 : areaTier >= 11 ? 0.78 : areaTier >= 6 ? 0.88 : 1.0;
            }
            if (pr1857)
            {
                // PR #1857: Player IIQ NEVER affects map drops (server RollMapDropForKill multiplies by ItemQuantityFactor(player)).
                // Divide out Player IIQ so only Area IIQ and map/Atlas stats scale maps; Ruthless also applies 0.35x * (1 + 2 * mapModIiq).
                double playerIiq = PlayerQuantityFactorFor(player, d.Monster.Rarity, monster);
                if (playerIiq > 0) rate /= playerIiq;
                if (league.HardMode)
                {
                    rate *= 0.35;
                    if (mapMods is not null)
                        rate *= Math.Max(0, 100 + 2 * mapMods.Get(Stat.MapItemDropQuantityPlusPct)) / 100.0;
                }
            }
            d.MapRelated *= rate;
        }
        if (pr1857 && inMap)
        {
            // PR #1857 (ac07a84b0 + 58345b82d + MapModApply.CategoryMultipliersFor): scarabs ignore Player IIQ & Party,
            // scale by NoRarityDropShare (1 / 0.5 / 0.2) and Atlas/T17/Faridun scarab multipliers.
            double noRarity = NoRarityShareOf(d.Monster.Rarity);
            double playerIiq = PlayerQuantityFactorFor(player, d.Monster.Rarity, monster);
            double scarabMore = ScarabMoreFor(d.Monster.Rarity, monster, mapMods);
            if (playerIiq > 0) d.Weights.Scarabs *= noRarity * scarabMore / playerIiq;
        }
        bool cards = Cd.Enabled && _cardWeights.Count > 0;
        if (cards) d.Weights.Cards *= Hidden;   // this mod drops the cards; what other mods multiply the chance by is kept
        d.AddTransform(drops =>
        {
            var kill = Numbers(player, d.Monster.Level, d.Monster.Rarity, monster, Math.Max(0, d.Quantity), Math.Max(0, d.Rarity), killAt: (d.Monster.X, d.Monster.Y));
            if (IsRogueExileMonster(d.Monster.VarietyId, monster)) kill = kill with { IsRogueExile = true };
            if (cards) kill = kill with { CardFactor = Math.Clamp(d.Weights.Cards / Hidden, 0, 1000) };
            string who = player.Character.Name ?? "";
            _last[who] = kill;
            var tally = _stats.GetOrAdd(who, _ => new Tally { Real = true });
            List<ItemDrops.Drop> mine;
            lock (tally) mine = RollKill(player, kill, Random.Shared, tally);
            if (mine.Count > 0) drops.AddRange(d.Changed(mine, Random.Shared));
            if (ExtraMap(player, d.Monster.Rarity, d.Monster.Level, Random.Shared) is { } extra)
                drops.AddRange(d.Changed([extra], Random.Shared));
            for (int i = 0; i < drops.Count; i++)
                if (drops[i].Type.Class is "Map" or "MapKey" && drops[i].Item.Rarity != ItemRarity.Unique)
                    drops[i] = MapDrop(player, drops[i], d.Monster.Rarity, Random.Shared);
        });
    }

    // ---- maps ----

    const string NightmareMap = "Metadata/Items/Maps/MapKeyNightmareBoss";
    static readonly Regex MapTier = new(@"/MapKeyTier(\d+)$", RegexOptions.Compiled);
    // PR #1857 geometric PoE tier spread: ~55% current tier, ~25% tier-1, ~11% tier-2, ~5% tier-3, ~4% tier-4+.
    static readonly double[] StockLower = [55, 25, 11, 5, 4];
    HashSet<string>? _noDropUniqueMaps;

    static int AreaLevelOf(Player player)
    {
        if (Game.MapRunOf(player)?.Area.Tier is int tier and > 0) return 67 + Math.Min(tier, 17);
        return ServerLevels.AreaLevel(player.Layout.Id);
    }

    ItemDrops.Drop MapDrop(Player player, ItemDrops.Drop drop, MonsterRarity rarity, Random rng)
    {
        var mp = Mp;
        if (!mp.Enabled) return drop;
        var made = MapPick(player, drop, rarity, rng, mp);
        if (mp.LogMaps) _log($"map: {drop.Type.Name} from a {rarity} monster in {player.Layout.Id} -> {made.Type.Name}{(made.Item.Rarity == ItemRarity.Unique ? " (unique)" : "")}");
        return made;
    }

    ItemDrops.Drop? ExtraMap(Player player, MonsterRarity rarity, int level, Random rng)
    {
        var mp = Mp;
        if (!mp.Enabled || !player.Layout.Id.StartsWith("Map", StringComparison.Ordinal)) return null;
        int areaLevel = AreaLevelOf(player) is > 0 and var al ? al : level;
        int areaTier = Math.Clamp(areaLevel - 67, 0, 16);
        if (areaTier < 1) return null;
        double chance = rarity switch { MonsterRarity.Magic => mp.ExtraMagic, MonsterRarity.Rare => mp.ExtraRare, MonsterRarity.Unique => mp.ExtraUnique, _ => mp.ExtraNormal };
        if (rng.NextDouble() * 100 >= chance) return null;
        if (Game.ItemsFor(player).Find($"Metadata/Items/Maps/MapKeyTier{areaTier}") is not { Supported: true } type) return null;
        return new(ItemCatalog.Create(type) with { ItemLevel = (byte)Math.Clamp(areaLevel, 1, 100) }, type);
    }

    bool TryDepositAndPromoteMapEquity(string who, int tier)
    {
        if (!Mp.MapEquity || tier is < 1 or >= 16) return false;
        double deposit = Math.Pow(3.0, tier - 1);
        double updated = _mapEquity.AddOrUpdate(who, deposit, (_, cur) => cur + deposit);
        if (updated < EquityTargetT16) return false;
        _mapEquity.AddOrUpdate(who, 0, (_, cur) => Math.Max(0, cur - EquityTargetT16));
        return true;
    }

    ItemDrops.Drop MapPick(Player player, ItemDrops.Drop drop, MonsterRarity rarity, Random rng, MapChoices mp)
    {
        try
        {
            var catalog = Game.ItemsFor(player);
            int areaLevel = AreaLevelOf(player) is > 0 and var al ? al : drop.Item.ItemLevel;
            int areaTier = Math.Clamp(areaLevel - 67, 0, 17);
            string who = player.Character.Name ?? "";

            ItemDrops.Drop Generic(int tier, ItemDrops.Drop from) =>
                catalog.Find($"Metadata/Items/Maps/MapKeyTier{Math.Clamp(tier, 1, 16)}") is { Supported: true } type
                    ? new(from.Item with { TypeHash = ItemCatalog.Create(type).TypeHash }, type) : from;

            // A Nightmare Map does not drop inside one (fixes PR #1857's T17-in-T17 leak).
            if (drop.Type.Id == NightmareMap)
            {
                if (mp.NoNightmareInNightmare && areaTier >= 17) return Generic(16, drop);
                if (mp.NightmareDiminishingReturns)
                {
                    if (_nightmarePerArea.Count > 512) _nightmarePerArea.Clear();
                    int prior = _nightmarePerArea.GetValueOrDefault(player.Instance);
                    if (prior > 0 && rng.NextDouble() >= 1.0 / (1.0 + prior))
                        return Generic(16, drop);
                    _nightmarePerArea.AddOrUpdate(player.Instance, 1, (_, c) => c + 1);
                }
                return drop;
            }
            if (MapTier.Match(drop.Type.Id) is not { Success: true } m) return drop;
            int tier = int.Parse(m.Groups[1].Value);
            var lower = mp.Lower is { Length: > 0 } given ? given : StockLower;
            double total = lower.Sum(w => Math.Max(0, w)), pick = rng.NextDouble() * total;
            for (int down = 0; down < lower.Length; down++)
            {
                if ((pick -= Math.Max(0, lower[down])) < 0) { tier -= down; break; }
            }
            double up = rarity switch { MonsterRarity.Magic => mp.MagicUp, MonsterRarity.Rare => mp.RareUp, MonsterRarity.Unique => mp.UniqueUp, _ => 0 };
            if (rarity == MonsterRarity.Unique && rng.NextDouble() * 100 < mp.UniqueUpTwo) tier += 2;
            else if (rng.NextDouble() * 100 < up) tier += 1;
            tier = Math.Clamp(tier, 1, 16);

            // Official 3.29 / PR #1857 Voidstone quadrant rule: sub-T16 drops in elevated quadrants bank Map Drop Equity
            // (3^(tier-1) toward T16) and otherwise convert to Gold scaled by Area IIQ/IIR.
            bool elevated = Game.MapModsOf(player)?.ContentFlags.Contains("Atlas.VoidstoneQuadrant") == true;
            if (tier < 16 && elevated)
            {
                if (TryDepositAndPromoteMapEquity(who, tier))
                    tier = 16;
                else if (mp.ElevatedSubT16ToGold)
                {
                    var (areaIiqPct, areaIirPct) = AreaQuantityRarityPct(Game.MapModsOf(player));
                    double areaQty = Math.Max(0, 100 + areaIiqPct) / 100.0;
                    var league = Program.LeagueFor(player);
                    if (Game.DropsFor(player).Gold(Math.Clamp(areaLevel, 1, 100), rarity, rng,
                        league.Rules.GoldMultiplier * SystemSettings.Default.GoldDropMultiplier,
                        increasedRarity: areaIirPct, quantityFactor: areaQty) is { } gold)
                        return gold;
                }
            }

            if (rng.NextDouble() * 100 < mp.UniqueMapChance && UniqueMap(catalog, tier, rng, mp.ExcludeNonCoreUniqueMaps) is { } unique)
                return new(unique.Item with { ItemLevel = drop.Item.ItemLevel, Identified = false }, unique.Type);

            if (tier == 16 && areaTier is >= 16 and < 17 && mp.NightmareChance > 0)
            {
                int prior = mp.NightmareDiminishingReturns ? _nightmarePerArea.GetValueOrDefault(player.Instance) : 0;
                double effectiveChance = mp.NightmareChance / (1.0 + prior);
                if (rng.NextDouble() * 100 < effectiveChance && catalog.Find(NightmareMap) is { Supported: true } nightmare)
                {
                    if (mp.NightmareDiminishingReturns)
                    {
                        if (_nightmarePerArea.Count > 512) _nightmarePerArea.Clear();
                        _nightmarePerArea.AddOrUpdate(player.Instance, 1, (_, c) => c + 1);
                    }
                    return new(ItemCatalog.Create(nightmare) with { ItemLevel = (byte)Math.Max(84, (int)drop.Item.ItemLevel) }, nightmare);
                }
            }

            var made = Generic(tier, drop);
            if (tier == 16 && areaTier >= mp.OriginatorAreaTier && rng.NextDouble() * 100 < mp.OriginatorChance
                && catalog.Mods.ById("MapZanaInfluenced") is { } originator
                && !made.Item.Mods.Any(x => x.Hash == originator.Hash))
                made = made with { Item = made.Item with { Mods = [.. made.Item.Mods, originator.With(ModSection.Implicit, [1, 5], rng)] } };
            return made;
        }
        catch (Exception e) { _log($"a map was left as the server dropped it: {e.Message}"); return drop; }
    }

    /// <summary>A unique map of the tier or lower, excluding drop-disabled and non-core unique maps (Synthesis, Delve,
    /// vendor-recipe, Grand Heist Replicas, Vaal Temple), weighted by parity weights when available.</summary>
    NessaMapStock.Entry? UniqueMap(ItemCatalog catalog, int tier, Random rng, bool excludeNonCore)
    {
        if (_noDropUniqueMaps is null)
        {
            var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (GameServer.Core.ClientTables.TableOrNull("UniqueMaps") is { } table)
                foreach (var row in table)
                    if (row.LongOrNull("IsDropDisabled") is long v && v != 0 && row.Text("Name") is { } name) off.Add(name);
            _noDropUniqueMaps = off;
        }
        var pool = catalog.MapStock.Where(e => e.Item.Rarity == ItemRarity.Unique && e.Tier <= tier
            && !_noDropUniqueMaps.Contains(e.Name)
            && (!excludeNonCore || !ExcludedCoreUniqueMaps.Contains(e.Name))).ToArray();
        if (pool.Length == 0) return null;
        if (_uniqueParity.Count == 0) return pool[rng.Next(pool.Length)];
        double total = 0;
        for (int i = 0; i < pool.Length; i++)
            total += _uniqueParity.TryGetValue(UniqueCatalog.NameKey(pool[i].Name), out var up) && up.Weight > 0 ? up.Weight : 0.10;
        if (total <= 0) return pool[rng.Next(pool.Length)];
        double pick = rng.NextDouble() * total;
        for (int i = 0; i < pool.Length; i++)
        {
            double w = _uniqueParity.TryGetValue(UniqueCatalog.NameKey(pool[i].Name), out var up) && up.Weight > 0 ? up.Weight : 0.10;
            if (pick < w) return pool[i];
            pick -= w;
        }
        return pool[^1];
    }

    static SpawnedMonster? Spawned(Player player, uint id)
    {
        if (id == 0) return null;
        try { return player.Area.Monsters.TryGetValue(id, out var m) ? m : null; }
        catch (InvalidOperationException) { return null; }
    }

    double PlayerFactor(int raw, double scale, double power) =>
        raw <= 0 ? Math.Max(0, 1 + raw / 100.0) : Math.Pow(1 + scale * raw / 100.0, power);

    double PlayerQuantityFactorFor(Player player, MonsterRarity rarity, SpawnedMonster? monster)
    {
        var stats = Game.PlayerStatValues(player);
        int Get(uint key) => stats.GetValueOrDefault(key);
        bool frozen = monster is not null && (monster.Ailments.Shattered || monster.FrozenAtDeath == true);
        int rawPlayerIiq = Get(Stat.BaseItemFoundQuantityPlusPct) + Get(Stat.ItemFoundQuantityPlusPct)
            + (rarity == MonsterRarity.Normal ? Get(Stat.NormalMonsterDroppedItemQuantityPlusPct) : 0)
            + (frozen ? Get(Stat.KilledMonsterDroppedItemQuantityPlusPctWhenFrozen) : 0)
            + Math.Max(0, monster?.KilledWithItemQuantityPct ?? 0);
        return PlayerFactor(rawPlayerIiq, P.QuantityScale, P.QuantityPower);
    }

    /// <summary>PR #1857 Area quantity &amp; rarity rule: map mods, Meticulous Appraiser (converts map IIQ to 3x IIR),
    /// and Zana influence final IIQ.</summary>
    static (int Iiq, int Iir) AreaQuantityRarityPct(MapMods? mods)
    {
        if (mods is null) return (0, 0);
        bool appraiser = mods.Get(Stat.MapItemDropQuantityInsteadAppliesToMapItemDropRarityAt3TimesValue) != 0;
        int areaIiq = appraiser ? 0 : mods.Quantity;
        int areaIir = mods.Rarity + (appraiser ? 3 * mods.Quantity : 0);
        int zanaFinalIiq = mods.Get(Stat.MapItemDropQuantityPlusPctFinalFromZanaInfluence);
        if (zanaFinalIiq != 0)
            areaIiq = (int)Math.Round(((100.0 + areaIiq) * Math.Max(0, 100 + zanaFinalIiq) / 100.0) - 100.0);
        return (areaIiq, areaIir);
    }

    static double ScarabMoreFor(MonsterRarity rarity, SpawnedMonster? monster, MapMods? mods)
    {
        if (mods is null) return 1.0;
        int scarabUber = mods.Get(Stat.MapScarabDropChancePlusPctFinalFromUberMod)
            + mods.Get(Stat.MapUnscaledScarabDropChancePlusPctFinalFromUberMod);
        double scarabMonsterInc = 1.0;
        if (rarity == MonsterRarity.Unique)
            scarabMonsterInc += Math.Max(0, mods.Get(Stat.MapUniqueMonsterScarabDropsPlusPct)) / 100.0;
        else if (rarity == MonsterRarity.Rare && monster is not null)
            scarabMonsterInc += Math.Max(0, mods.Get(Stat.MapRareMonsterScarabDropsPlusPctPerModifier)) * monster.Mods.Affixes.Count() / 100.0;
        return Math.Max(0, 100 + scarabUber) / 100.0
            * Math.Max(0, 100 + mods.Get(Stat.MapScarabDropChancePlusPctFinalFromFaridunWish)) / 100.0
            * scarabMonsterInc;
    }

    double NoRarityShareOf(MonsterRarity rarity) => rarity switch
    {
        MonsterRarity.Magic => 1.0 - Math.Clamp(Cut.MagicMonsters, 0, 100) / 100.0,
        MonsterRarity.Rare or MonsterRarity.Unique => 1.0 - Math.Clamp(Cut.RareMonsters, 0, 100) / 100.0,
        _ => 1.0,
    };

    /// <summary>PR #1857 PartyBonus.IsPartyScaled: Armour, Shield, Quiver, Jewellery, Gems and Unique Items (ClientStrings
    /// PartyModifierInfoHoverLootNoArgs). Weapons, flasks, jewels, cards, scarabs and IgnoreQuantBonus items stay solo.</summary>
    static bool IsPartyScaled(ItemDrops.Drop drop) =>
        drop.Item.Rarity == ItemRarity.Unique
        || drop.Type.Class is "StackableCurrency" or "Body Armour" or "Helmet" or "Gloves" or "Boots" or "Shield" or "Quiver"
            or "Ring" or "Amulet" or "Belt" or "Active Skill Gem" or "Support Skill Gem";

    static readonly System.Reflection.FieldInfo? PartyIdField = typeof(Player).GetField("PartyId");
    static readonly System.Reflection.PropertyInfo? PartyIdProp = typeof(Player).GetProperty("PartyId");

    static uint PartyIdOf(Player player) =>
        PartyIdField?.GetValue(player) is uint f ? f : PartyIdProp?.GetValue(player) is uint p ? p : 0u;

    /// <summary>PR #1857 PartyBonus.EffectiveExtraPartyPlayers: counts only living party members in the same instance
    /// within 220 cells (AFK hideout / dead members count for nothing).</summary>
    static int EffectiveExtraPartyPlayers(Player player, (int X, int Y)? at = null)
    {
        int declaredExtra = player.PartySize - 1;
        if (declaredExtra <= 0) return 0;
        var inst = player.Instance;
        if (inst is null) return declaredExtra;
        uint party = PartyIdOf(player);
        double now = at is not null ? Game.AreaTime(player) : 0;
        int nearbyLiving = 0;
        foreach (var peer in inst.PlayersExcept(player.Id))
        {
            if (peer.Closed || peer.LeavingArea || peer.PlayerLife == 0 || !peer.HasClient) continue;
            if (party != 0 && PartyIdOf(peer) != party) continue;
            if (at is { } p)
            {
                var pos = peer.Walk.Position(now);
                double dx = pos.X - p.X, dy = pos.Y - p.Y;
                if (dx * dx + dy * dy > PartyLootProximitySq) continue;
            }
            nearbyLiving++;
        }
        return Math.Min(declaredExtra, nearbyLiving);
    }

    static (double Unique, double Rare, double Magic) Pr1857RarityChances(MonsterRarity rarity) => rarity switch
    {
        MonsterRarity.Magic => (0.0020, 0.06, 0.32),
        MonsterRarity.Rare => (0.0080, 0.22, 0.42),
        MonsterRarity.Unique => (0.0250, 0.45, 0.35),
        _ => (0.0006, 0.02, 0.18),
    };

    (double Unique, double Rare, double Magic) EffectiveRarityChances(Kill kill)
    {
        if (kill.Pr1857)
        {
            var baseC = Pr1857RarityChances(kill.Monster);
            double uniqueMult = SystemSettings.Default.DropUniqueChanceMultiplier
                * SystemSettings.Default.DropMultiplier("unique_rarity")
                * kill.PartyUniqueMultiplier;
            double u = EffectiveUniqueChance(baseC.Unique * kill.RarityFactor * uniqueMult);
            return (Math.Min(1.0, u), Math.Min(1.0, baseC.Rare * kill.RarityFactor), Math.Min(1.0, baseC.Magic * kill.RarityFactor));
        }
        var r = R;
        double uClassic = EffectiveUniqueChance(r.Unique / 100.0 * kill.RarityFactor * kill.PartyUniqueMultiplier);
        return (Math.Min(1.0, uClassic), Math.Min(1.0, r.Rare / 100.0 * kill.RarityFactor), Math.Min(1.0, r.Magic / 100.0 * kill.RarityFactor));
    }

    static int RollExpectedCount(double expected, Random rng)
    {
        if (!double.IsFinite(expected) || expected <= 0) return 0;
        double jittered = expected * (0.85 + 0.30 * rng.NextDouble());
        int floor = (int)Math.Min(Math.Floor(jittered), 5000);
        return floor + (rng.NextDouble() < jittered - Math.Floor(jittered) ? 1 : 0);
    }

    static int RollExactCount(double expected, Random rng)
    {
        if (!double.IsFinite(expected) || expected <= 0) return 0;
        int whole = (int)Math.Min(Math.Floor(expected), 100);
        double rem = expected - whole;
        return whole + (rem > 0 && rng.NextDouble() < rem ? 1 : 0);
    }

    static int BaselineMonsterIiq(MonsterRarity rarity) => rarity switch
    {
        MonsterRarity.Magic => 600,
        MonsterRarity.Rare => 1400,
        MonsterRarity.Unique => 2850,
        _ => 0,
    };

    static int BaselineMonsterIir(MonsterRarity rarity) => rarity switch
    {
        MonsterRarity.Magic => 200,
        MonsterRarity.Rare => 1000,
        MonsterRarity.Unique => 1000,
        _ => 0,
    };

    double EffectiveUniqueChance(double rawFraction)
    {
        double u = Math.Max(0, rawFraction);
        if (!R.UniqueTaper) return Math.Min(1.0, u);
        return u > 0.15 ? 0.15 + 0.35 * (u - 0.15) / (u + 0.20) : u;
    }

    /// <summary>PR #1857 4-bucket modifier isolation (Player DR with kill-skill IIQ/IIR folded before DR, Area linear
    /// with Meticulous Appraiser &amp; Zana final IIQ, Monster excess + per-affix Rare bonus, and Party category split
    /// +23%/+100%/+50% for living members within 220 cells).</summary>
    Kill Numbers(Player player, int level, MonsterRarity rarity, SpawnedMonster? monster, double otherQuantity, double otherRarity, bool simulated = false, (int X, int Y)? killAt = null)
    {
        var stats = Game.PlayerStatValues(player);
        int Get(uint key) => stats.GetValueOrDefault(key);
        bool pr1857 = Pr1857On;
        bool newRules = !pr1857 && NewRulesOn;
        var m = M;
        var league = Program.LeagueFor(player);
        bool hardMode = league.HardMode;

        // 1. Player bucket (diminishing returns; skill kill IIQ/IIR like Item Quantity/Rarity Support folded BEFORE DR).
        bool frozen = monster is not null && (monster.Ailments.Shattered || monster.FrozenAtDeath == true);
        bool shocked = monster is not null && monster.ShockedAtDeath == true;
        int rawPlayerIiq = Get(Stat.BaseItemFoundQuantityPlusPct) + Get(Stat.ItemFoundQuantityPlusPct)
            + (rarity == MonsterRarity.Normal ? Get(Stat.NormalMonsterDroppedItemQuantityPlusPct) : 0)
            + (frozen ? Get(Stat.KilledMonsterDroppedItemQuantityPlusPctWhenFrozen) : 0)
            + Math.Max(0, monster?.KilledWithItemQuantityPct ?? 0);
        double playerQuantity = PlayerFactor(rawPlayerIiq, P.QuantityScale, P.QuantityPower);

        int rawPlayerIir = Get(Stat.BaseItemFoundRarityPlusPct) + Get(Stat.ItemFoundRarityPlusPct)
            + (rarity == MonsterRarity.Magic ? Get(Stat.MagicMonsterDroppedItemRarityPlusPct) : 0)
            + (rarity == MonsterRarity.Unique ? Get(Stat.UniqueMonsterDroppedItemRarityPlusPct) : 0)
            + (rarity is MonsterRarity.Rare or MonsterRarity.Unique ? Get(Stat.RareOrUniqueMonsterDroppedItemRarityPlusPct) : 0)
            + (shocked ? Get(Stat.KilledMonsterDroppedItemRarityPlusPctWhenShocked) : 0)
            + (frozen ? Get(Stat.KilledMonsterDroppedItemRarityPlusPctWhenFrozen) : 0)
            + (monster?.Ailments.Shattered == true ? Get(Stat.KilledMonsterDroppedItemRarityPlusPctWhenShattered) : 0)
            + (shocked || frozen ? Get(Stat.KilledMonsterDroppedItemRarityPlusPctWhenFrozenOrShocked) : 0)
            + Math.Max(0, monster?.KilledWithItemRarityPct ?? 0);
        double playerRarity = PlayerFactor(rawPlayerIir, P.RarityScale, P.RarityPower);

        // 2. Area bucket (linear; includes Meticulous Appraiser and Zana Influence final IIQ).
        var mapMods = Game.MapModsOf(player);
        var (areaIiqPct, areaRarity) = AreaQuantityRarityPct(mapMods);
        double areaQuantity = Math.Max(0, 100 + areaIiqPct) / 100.0;

        // 3. Monster bucket (innate rarity + excess monster IIQ/IIR + Rare per-affix bonus past 2 affixes).
        int extraAffixes = rarity == MonsterRarity.Rare && monster is not null
            ? Math.Max(0, monster.Mods.Affixes.Count() - 2)
            : 0;
        int usualIiq = rarity switch
        {
            MonsterRarity.Magic => m.MagicQuantity,
            MonsterRarity.Rare => newRules ? N.RareQuantity : m.RareQuantity,
            MonsterRarity.Unique => m.UniqueQuantity,
            _ => 0,
        };
        double innateQuantity = 1.0 + usualIiq / 100.0;
        double monsterExcessIiq = 1.0;
        if (monster is not null)
        {
            int rawMonsterIiq = monster.Effects[Stat.MonsterDroppedItemQuantityPlusPct];
            int baselineIiq = BaselineMonsterIiq(rarity);
            if (rawMonsterIiq > baselineIiq)
                monsterExcessIiq = (100.0 + rawMonsterIiq) / (100.0 + baselineIiq);
            else if (rawMonsterIiq < 0)
                monsterExcessIiq = Math.Max(0, 100.0 + rawMonsterIiq) / 100.0;
            double extraMonIiq = monster.Effects[Stat.BaseItemFoundQuantityPlusPct]
                + monster.Effects[MapSulphite.EnragedQuantity] / 100.0;
            monsterExcessIiq *= Math.Max(0, 1.0 + extraMonIiq / 100.0);
        }
        double rareAffixIiqFactor = 1.0 + extraAffixes * Math.Max(0, m.RareAffixQuantity) / 100.0;
        double monsterQuantity = monsterExcessIiq * rareAffixIiqFactor;

        int stockIir = BaselineMonsterIir(rarity);
        int setIir = pr1857 ? 0 : rarity switch
        {
            MonsterRarity.Magic => m.MagicRarity,
            MonsterRarity.Rare => m.RareRarity,
            MonsterRarity.Unique => m.UniqueRarity,
            _ => 0,
        };
        int monsterRarityPct = setIir;
        double monsterRarityFactor = Math.Max(0, 1.0 + setIir / 100.0);
        if (m.OwnStats && monster is not null)
        {
            int ownIir = monster.Effects[Stat.MonsterDroppedItemRarityPlusPct];
            if (ownIir > stockIir)
            {
                // Soft diminishing returns on massive boss IIR above baseline (e.g. Act/Map bosses +10,000-15,000%)
                double extraPct = ((100.0 + ownIir) / (100.0 + stockIir) - 1.0) * 100.0;
                double effectiveBossPct = extraPct / (1.0 + extraPct / 450.0);
                monsterRarityFactor *= 1.0 + effectiveBossPct / 100.0;
                monsterRarityPct = (int)Math.Round((monsterRarityFactor - 1.0) * 100.0);
            }
            else if (ownIir < 0)
            {
                monsterRarityFactor = Math.Max(0, 100.0 + ownIir) / 100.0;
                monsterRarityPct = ownIir;
            }
            double extraMonIir = monster.Effects[Stat.BaseItemFoundRarityPlusPct]
                + monster.Effects[Stat.FromLeagueItemRarityPlusPctPermyriad] / 100.0;
            if (extraMonIir != 0)
            {
                monsterRarityFactor *= Math.Max(0, 1.0 + extraMonIir / 100.0);
                monsterRarityPct = (int)Math.Round((monsterRarityFactor - 1.0) * 100.0);
            }
        }
        if (extraAffixes > 0 && m.RareAffixRarity > 0)
        {
            monsterRarityFactor *= 1.0 + extraAffixes * m.RareAffixRarity / 100.0;
            monsterRarityPct = (int)Math.Round((monsterRarityFactor - 1.0) * 100.0);
        }

        // 4. Party bucket (PR #1857: living party members within 220 cells; +23% listed items / +53% Ruthless,
        // +100% currency, +50% unique chance in total -> partyUnique / partyItemMult on top of count scaling).
        int party = simulated ? Math.Max(0, player.PartySize - 1) : EffectiveExtraPartyPlayers(player, killAt);
        var pa = Pa;
        double itemPerPlayer = hardMode ? pa.RuthlessItemQuantityPerPlayer
            : pa.QuantityPerPlayer is double legacy && Math.Abs(pa.ItemQuantityPerPlayer - 23) < 1e-6 ? legacy : pa.ItemQuantityPerPlayer;
        double partyItemMult = 1.0 + party * Math.Max(0, itemPerPlayer) / 100.0;
        double partyCurrencyMult = 1.0 + party * Math.Max(0, pa.CurrencyQuantityPerPlayer) / 100.0;
        double partyCurrencyRatio = partyItemMult > 0 ? partyCurrencyMult / partyItemMult : 1.0;
        double partyUniqueTotal = 1.0 + party * Math.Max(0, pa.UniqueChancePerPlayer) / 100.0;
        double partyUniqueMult = partyItemMult > 0 ? partyUniqueTotal / partyItemMult : 1.0;

        // Category multipliers (PR #1857 MapModApply.CategoryMultipliersFor: T17 More Currency/Cards, Chisel, Faridun).
        double currencyMore = 1.0, cardInc = 1.0, cardMore = 1.0;
        if (mapMods is not null)
        {
            int curUber = mapMods.Get(Stat.MapCurrencyDropChancePlusPctFinalFromUberMod)
                + mapMods.Get(Stat.MapUnscaledCurrencyDropChancePlusPctFinalFromUberMod);
            currencyMore = Math.Max(0, 100 + curUber) / 100.0
                * Math.Max(0, 100 + mapMods.Get(Stat.MapCurrencyDropChancePlusPctFinalFromFaridunWish)) / 100.0;
            cardInc = Math.Max(0, 100 + mapMods.Get(Stat.MapDivinationCardDropChancePlusPct)) / 100.0;
            cardMore = Math.Max(0, 100 + mapMods.Get(Stat.MapDivinationCardDropChancePlusPctFinalFromQuality)) / 100.0
                * Math.Max(0, 100 + mapMods.Get(Stat.MapDivinationCardDropChancePlusPctFinalFromFaridunWish)) / 100.0;
        }

        double leagueQuant = league.Rules.ItemDropMultiplier;
        double nonInnateSoloQuantity = playerQuantity * areaQuantity * monsterQuantity * otherQuantity * leagueQuant;
        double nonInnateQuantity = nonInnateSoloQuantity * partyItemMult;
        double expected = _c.DropChance / 100.0 * innateQuantity * nonInnateQuantity;

        double rarityFactor = monsterRarityFactor * playerRarity * Math.Max(0, 1.0 + areaRarity / 100.0) * otherRarity
            * league.Rules.EquipmentRarityMultiplier;

        int areaLevel = !simulated && AreaLevelOf(player) is > 0 and var al ? al : level;
        double penalty = _c.DropPenalty ? ItemDrops.DropPenaltyMultiplier(player.Pools.Level, areaLevel) : 1;
        var run = Game.MapRunOf(player);
        int tier = run?.Area.Tier ?? 0;

        return new(level, rarity, expected, rarityFactor, penalty, newRules, playerQuantity, playerRarity, monsterRarityPct, areaRarity, otherQuantity)
        {
            Cards = Cd.Enabled ? CardsOf(player, run?.Area.DivinationCardArea ?? player.Layout.Id, tier, level) : null,
            MapTier = tier,
            Party = party,
            HardMode = hardMode,
            RareExtraAffixes = extraAffixes,
            AreaQuantity = areaQuantity,
            MonsterQuantity = monsterQuantity,
            PartyItemMultiplier = partyItemMult,
            PartyCurrencyRatio = partyCurrencyRatio,
            PartyUniqueMultiplier = partyUniqueMult,
            NonInnateQuantityScale = nonInnateQuantity,
            NonInnateSoloQuantityScale = nonInnateSoloQuantity,
            InnateQuantity = innateQuantity,
            CurrencyMore = currencyMore,
            CardMore = cardMore,
            CardIncreased = cardInc,
            Pr1857 = pr1857,
        };
    }

    List<ItemDrops.Drop> RollKill(Player player, Kill kill, Random rng, Tally tally)
    {
        tally.Kills++;
        List<ItemDrops.Drop> drops = [];
        double partyExcludedKeep = kill.PartyItemMultiplier > 1.0 ? 1.0 / kill.PartyItemMultiplier : 1.0;
        double totalCurrencyScale = kill.CurrencyMore * kill.PartyCurrencyRatio;
        if (kill.Expected > 0)
        {
            int count;
            if (kill.Pr1857)
            {
                double basePerKill = _c.DropChance / 100.0 * kill.InnateQuantity;
                int baseRolls = kill.Monster == MonsterRarity.Normal
                    ? (rng.NextDouble() < basePerKill ? 1 : 0)
                    : RollExpectedCount(basePerKill, rng);
                double q = Math.Max(0, kill.NonInnateQuantityScale);
                int whole = (int)Math.Min(Math.Floor(q), 5000);
                double part = q < 1 ? q : q - Math.Floor(q);
                count = 0;
                for (int b = 0; b < baseRolls; b++)
                    count += whole + ((q < 1 || part > 0) && rng.NextDouble() < part ? 1 : 0);
            }
            else
            {
                count = (int)Math.Min(Math.Floor(kill.Expected), 5000);
                if (rng.NextDouble() < kill.Expected - Math.Floor(kill.Expected)) count++;
            }
            string? reward = kill.Monster == MonsterRarity.Rare && !kill.Chest && count > 0 && Rw.Chance > 0 && rng.NextDouble() < Rw.Chance / 100.0 ? Reward(rng) : null;
            if (reward is not null) tally.Add("reward: " + reward);
            for (int i = 0; i < count; i++)
            {
                ItemDrops.Drop? drop = kill.Pr1857 && reward is null
                    ? RollPr1857Item(player, kill, rng, tally)
                    : RollItem(player, kill, rng, tally, reward);
                if (drop is null) continue;
                if (reward == "quality" && drop.Type.Components.Contains("Quality") && drop.Type.Class != "StackableCurrency")
                    drop = drop with { Item = drop.Item with { Quality = (byte)Math.Max(drop.Item.Quality, 1 + rng.Next(Math.Clamp(Rw.MaxQuality, 1, 30))) } };

                if (drop.Type.Class == "StackableCurrency" && !kill.Chest && totalCurrencyScale != 1.0)
                {
                    if (totalCurrencyScale < 1.0)
                    {
                        if (rng.NextDouble() < totalCurrencyScale) { drops.Add(drop); tally.Items++; }
                    }
                    else
                    {
                        drops.Add(drop); tally.Items++;
                        // PR #1857: More-currency extras attenuate IgnoreQuantBonus normally; party currency extras never yield IgnoreQuantBonus types.
                        double moreExtra = Math.Max(0.0, kill.CurrencyMore - 1.0);
                        double partyExtra = Math.Max(0.0, totalCurrencyScale - 1.0 - moreExtra);
                        int moreRolls = (int)Math.Floor(moreExtra) + (rng.NextDouble() < moreExtra - Math.Floor(moreExtra) ? 1 : 0);
                        for (int ex = 0; ex < moreRolls; ex++)
                            if (ExtraCurrencyDrop(player, kill, rng, tally, skipIgnoreQuantBonus: false) is { } exDrop)
                            { drops.Add(exDrop); tally.Items++; }
                        int partyRolls = partyExtra > 0 ? (int)Math.Floor(partyExtra) + (rng.NextDouble() < partyExtra - Math.Floor(partyExtra) ? 1 : 0) : 0;
                        for (int ex = 0; ex < partyRolls; ex++)
                            if (ExtraCurrencyDrop(player, kill, rng, tally, skipIgnoreQuantBonus: true) is { } exDrop)
                            { drops.Add(exDrop); tally.Items++; }
                    }
                }
                else if (partyExcludedKeep >= 1.0 || IsPartyScaled(drop) || rng.NextDouble() < partyExcludedKeep)
                {
                    drops.Add(drop); tally.Items++;
                    if (reward == "duplicated") { drops.Add(drop with { Item = drop.Item }); tally.Items++; }
                }
            }
        }

        double noRarityCut = kill.New ? 1.0 : NoRarityShareOf(kill.Monster);
        // PR #1857: cards and global rare drops roll at the solo rate (never party-scaled), scaled by InnateQuantity * NoRarityDropShare.
        double noRaritySoloScale = kill.InnateQuantity * noRarityCut * kill.NonInnateSoloQuantityScale;
        if (kill.Pr1857 && !kill.Chest && Cd.Enabled && kill.Cards is { Total: > 0 } && noRaritySoloScale > 0)
        {
            double cardBase = kill.InMap
                ? Math.Clamp(SystemSettings.Default.Get("drop_card_chance_pct"), 0, 100) / 100.0
                : SystemSettings.Default.DropCampaignCardChancePct / 100.0;
            double cardExpected = cardBase * noRaritySoloScale * kill.Penalty * kill.CardIncreased * kill.CardMore * kill.CardFactor;
            int cardCount = RollExactCount(cardExpected, rng);
            for (int c = 0; c < cardCount; c++)
                if (Card(kill, rng, tally) is { } card)
                { drops.Add(card); tally.Items++; }
        }

        // 5 active Global Rare per-kill drops (Valdo's Puzzle Box, Voidborn Reliquary Key, Reflecting Mist, Forbidden Tome, Scrying Orb).
        if (!kill.Chest && Gr.Enabled && _globalRares.Length > 0 && noRaritySoloScale > 0)
        {
            var catalog = Game.ItemsFor(player);
            for (int i = 0; i < _globalRares.Length; i++)
            {
                var gr = _globalRares[i];
                if (kill.Level < gr.DropLevel || gr.Chance <= 0) continue;
                double chance = Math.Min(1.0, gr.Chance * noRaritySoloScale);
                if (chance > 0 && rng.NextDouble() < chance && catalog.Find(gr.Id) is { Supported: true } type)
                {
                    drops.Add(new(ItemCatalog.Create(type) with { ItemLevel = (byte)Math.Clamp(kill.Level, 1, 100) }, type));
                    tally.Items++;
                    tally.Add("globalRare: " + gr.Name);
                }
            }
        }

        // Rogue Exiles always drop at least one full set of equipped gear: weapon, offhand (shield for 1H weapon or
        // quiver for bow), helmet, boots, gloves, 2 rings, amulet, body armour (and belt when enabled).
        if (!kill.Chest && kill.IsRogueExile && Re.Enabled)
            EnsureRogueExileGearSet(player, kill, drops, rng, tally);

        return drops;
    }

    static bool IsRogueExileMonster(string? varietyId, SpawnedMonster? monster)
    {
        if (monster is not null && monster.Effects[Stat.IsRogueExile] > 0) return true;
        if (string.IsNullOrEmpty(varietyId)) return false;
        return RogueExileVarietyIds.Value.Contains(varietyId)
            || varietyId.Contains("/Exiles/", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsWeaponClass(string cls) => OneHandWeaponClasses.Contains(cls) || TwoHandWeaponClasses.Contains(cls);

    void EnsureRogueExileGearSet(Player player, Kill kill, List<ItemDrops.Drop> drops, Random rng, Tally tally)
    {
        int itemLevel = Math.Clamp(kill.Level + ItemDrops.ItemLevelBonus(kill.Monster), 1, 100);
        int weapons = 0, shields = 0, quivers = 0, helmets = 0, boots = 0, gloves = 0, rings = 0, amulets = 0, chests = 0, belts = 0;
        bool hasOneHand = false, hasBow = false;

        foreach (var d in drops)
        {
            string cls = d.Type.Class;
            if (IsWeaponClass(cls))
            {
                weapons++;
                if (cls.Equals("Bow", StringComparison.OrdinalIgnoreCase)) hasBow = true;
                else if (OneHandWeaponClasses.Contains(cls)) hasOneHand = true;
            }
            else if (cls == "Shield") shields++;
            else if (cls == "Quiver") quivers++;
            else if (cls == "Helmet") helmets++;
            else if (cls == "Boots") boots++;
            else if (cls == "Gloves") gloves++;
            else if (cls == "Ring") rings++;
            else if (cls == "Amulet") amulets++;
            else if (cls == "Body Armour") chests++;
            else if (cls == "Belt") belts++;
        }

        void AddSlot(string poolName)
        {
            if (RollSlotEquipment(player, poolName, kill, itemLevel, rng, tally) is not { } item) return;
            drops.Add(item);
            tally.Items++;
            tally.Add("kind: " + poolName);
            if (poolName == "Weapons")
            {
                if (item.Type.Class.Equals("Bow", StringComparison.OrdinalIgnoreCase)) hasBow = true;
                else if (OneHandWeaponClasses.Contains(item.Type.Class)) hasOneHand = true;
            }
        }

        if (weapons == 0) AddSlot("Weapons");
        if (hasBow && quivers == 0) AddSlot("Quivers");
        else if (hasOneHand && shields == 0) AddSlot("Shields");
        if (helmets == 0) AddSlot("Helmets");
        if (boots == 0) AddSlot("Boots");
        if (gloves == 0) AddSlot("Gloves");
        while (rings < 2) { AddSlot("Rings"); rings++; }
        if (amulets == 0) AddSlot("Amulets");
        if (chests == 0) AddSlot("BodyArmours");
        if (Re.IncludeBelt && belts == 0) AddSlot("Belts");
    }

    ItemDrops.Drop? RollSlotEquipment(Player player, string poolName, Kill kill, int itemLevel, Random rng, Tally tally)
    {
        var (uniqueChance, rareChance, magicChance) = EffectiveRarityChances(kill);
        var rolled = rng.NextDouble() < uniqueChance ? Roll.Unique
            : rng.NextDouble() < rareChance ? Roll.Rare
            : rng.NextDouble() < magicChance ? Roll.Magic : Roll.Normal;
        if (rolled == Roll.Unique)
        {
            Func<ItemCatalog.BaseType, bool> matchSlot = poolName == "Weapons"
                ? t => IsWeaponClass(t.Class)
                : PoolClasses.TryGetValue(poolName, out var classes)
                    ? t => classes.Contains(t.Class, StringComparer.OrdinalIgnoreCase)
                    : _ => false;
            if (UniqueMatching(player, kill, itemLevel, matchSlot, rng, tally) is { } unique)
            {
                tally.Add("rarity: unique");
                tally.Add("unique: " + unique.Type.Name);
                return unique;
            }
            rolled = Roll.Rare;
        }
        return FromPool(player, poolName, kill, rolled, itemLevel, rng, tally);
    }

    ItemDrops.Drop? UniqueMatching(Player player, Kill kill, int itemLevel, Func<ItemCatalog.BaseType, bool> accepts, Random rng, Tally tally)
    {
        var uniques = Game.UniquesFor(player);
        var catalog = Game.ItemsFor(player);
        var drops = Game.DropsFor(player);
        var pools = _uniquePools.GetOrAdd((uniques, uniques.Revision, kill.HardMode), _ =>
        {
            if (_uniquePools.Count > 64) _uniquePools.Clear();
            return BuildUniquePools(player, uniques, catalog, drops, kill.HardMode);
        });
        var pool = pools.Equipment;
        double total = 0;
        for (int i = 0; i < pool.Length; i++)
        {
            var e = pool[i];
            if (e.DropLevel > kill.Level || (!kill.InMap && e.IsAtlas) || !accepts(e.BaseType)) continue;
            total += e.Weight;
        }
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        UniquePoolEntry? chosen = null;
        for (int i = 0; i < pool.Length; i++)
        {
            var e = pool[i];
            if (e.DropLevel > kill.Level || (!kill.InMap && e.IsAtlas) || !accepts(e.BaseType)) continue;
            chosen = e;
            if (pick < e.Weight) break;
            pick -= e.Weight;
        }
        if (chosen is null) return null;
        if (uniques.Create(chosen.Definition with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100) }, rng) is not { } made)
            return null;
        var outType = catalog.ByHash(made.TypeHash) ?? chosen.BaseType;
        made = ApplyNaturalDropSockets(made, outType, catalog, itemLevel, rng);
        byte quality = RollNaturalQuality(outType, rng);
        made = made with
        {
            Identified = false,
            ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100),
            Quality = Math.Max(made.Quality, quality),
        };
        tally.Add("utier: " + chosen.Tier);
        return new(made, outType);
    }

    ItemDrops.Drop? ExtraCurrencyDrop(Player player, Kill kill, Random rng, Tally tally, bool skipIgnoreQuantBonus)
    {
        var catalog = Game.ItemsFor(player);
        var bases = _bases.GetOrAdd(catalog.All, _ => new Bases(catalog, _heist, _never));
        ItemCatalog.BaseType? picked = kill.Pr1857
            ? PickPr1857Currency(bases, kill.HardMode && _pr1857RuthlessCurrency.Length > 0 ? _pr1857RuthlessCurrency : _pr1857Currency, kill.Level, rng)
            : Orb(bases, kill.HardMode && _ruthlessCurrency.Length > 0 ? _ruthlessCurrency : _currency, kill with { New = false }, Roll.Normal, rng);
        if (picked is null) return null;
        if (skipIgnoreQuantBonus && IgnoreQuantIds.Value.Contains(picked.Id)) return null;
        return Stack(picked, kill, rng, tally, mapMods: Game.MapModsOf(player));
    }

    static ItemCatalog.BaseType? PickPr1857Currency(Bases bases, (string Name, double Weight, int MinDropLevel)[] table, int level, Random rng)
    {
        double total = 0;
        for (int i = 0; i < table.Length; i++)
            if (bases.Named(table[i].Name, level, table[i].MinDropLevel) is not null) total += table[i].Weight;
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        for (int i = 0; i < table.Length; i++)
        {
            if (bases.Named(table[i].Name, level, table[i].MinDropLevel) is not { } type) continue;
            if (pick < table[i].Weight) return type;
            pick -= table[i].Weight;
        }
        return null;
    }

    /// <summary>PR #1857 ItemDrops.RollOne: 40% Currency, 4% Gems, 8% Flasks (55/35/10 Recovery/Utility/Tincture),
    /// 48% Equipment (ItemDrops.Slots), with NoRarityDropShare returning null on cut currency/gems and per-category
    /// Unique selection.</summary>
    ItemDrops.Drop? RollPr1857Item(Player player, Kill kill, Random rng, Tally tally)
    {
        var settings = SystemSettings.Default;
        double currencyW = settings.DropWeightCurrency * settings.DropMultiplier("currency");
        double gemW = settings.DropWeightGems * settings.DropMultiplier("gems");
        double flaskW = settings.DropWeightFlasks * settings.DropMultiplier("flasks");
        double equipW = settings.DropWeightEquipment * settings.DropMultiplier("equipment");
        double totalW = currencyW + gemW + flaskW + equipW;
        if (totalW <= 0) return null;

        int itemLevel = kill.Chest ? kill.Level : kill.Level + ItemDrops.ItemLevelBonus(kill.Monster);
        double noRarityShare = kill.Chest ? 1.0 : NoRarityShareOf(kill.Monster);
        var catalog = Game.ItemsFor(player);
        var bases = _bases.GetOrAdd(catalog.All, _ => { if (_bases.Count > 6) _bases.Clear(); return new Bases(catalog, _heist, _never); });
        var mapMods = Game.MapModsOf(player);
        double kind = rng.NextDouble() * totalW;

        if (kind < currencyW)
        {
            double keep = kill.Penalty * noRarityShare;
            if (keep < 1.0 && rng.NextDouble() >= keep) return null;
            var table = kill.HardMode && _pr1857RuthlessCurrency.Length > 0 ? _pr1857RuthlessCurrency : _pr1857Currency;
            var picked = PickPr1857Currency(bases, table, kill.Level, rng);
            if (Stack(picked, kill with { Penalty = 1 }, rng, tally, mapMods) is { } cur)
            {
                tally.Add("kind: Currency");
                return cur;
            }
            return null;
        }
        if (kind < currencyW + gemW)
        {
            if (noRarityShare < 1.0 && rng.NextDouble() >= noRarityShare) return null;
            if (DropGem(player, kill.Level, supportsOnly: false, kill.HardMode, rng) is { } gem)
            {
                tally.Add("kind: Gems");
                return gem;
            }
            return null;
        }

        ItemCatalog.BaseType? chosenType = null;
        string kindTag = "Equipment";
        if (kind < currencyW + gemW + flaskW)
        {
            var rec = bases.Of("LifeFlask", kill.Level, kill.InMap)
                .Concat(bases.Of("ManaFlask", kill.Level, kill.InMap))
                .Concat(bases.Of("HybridFlask", kill.Level, kill.InMap)).ToArray();
            var util = bases.Of("UtilityFlask", kill.Level, kill.InMap)
                .Concat(bases.Of("UtilityFlaskCritical", kill.Level, kill.InMap)).ToArray();
            var tinc = bases.Of("Tincture", kill.Level, kill.InMap);
            double wRec = rec.Length > 0 ? 55.0 : 0;
            double wUtil = util.Length > 0 ? 35.0 : 0;
            double wTinc = tinc.Length > 0 ? 10.0 : 0;
            double fTotal = wRec + wUtil + wTinc;
            if (fTotal <= 0) return null;
            double fp = rng.NextDouble() * fTotal;
            if (fp < wRec) { chosenType = PickBaseWeighted(rec, kill.Level, rng); kindTag = "Flasks"; }
            else if (fp < wRec + wUtil) { chosenType = util[rng.Next(util.Length)]; kindTag = "UtilityFlasks"; }
            else { chosenType = tinc[rng.Next(tinc.Length)]; kindTag = "Tinctures"; }
        }
        else
        {
            double slotTotal = 0;
            for (int i = 0; i < Pr1857Slots.Length; i++)
                if (bases.Of(Pr1857Slots[i].Class, kill.Level, kill.InMap).Length > 0) slotTotal += Pr1857Slots[i].Weight;
            if (slotTotal <= 0) return null;
            double sp = rng.NextDouble() * slotTotal;
            for (int i = 0; i < Pr1857Slots.Length; i++)
            {
                var list = bases.Of(Pr1857Slots[i].Class, kill.Level, kill.InMap);
                if (list.Length == 0) continue;
                if (sp < Pr1857Slots[i].Weight)
                {
                    chosenType = PickBaseWeighted(list, kill.Level, rng);
                    kindTag = Pr1857Slots[i].Class;
                    break;
                }
                sp -= Pr1857Slots[i].Weight;
            }
        }
        if (chosenType is null) return null;

        var (uniqueChance, rareChance, magicChance) = EffectiveRarityChances(kill);
        bool rolledUnique = rng.NextDouble() < uniqueChance;
        if (rolledUnique && UniqueForCategory(player, chosenType, kill, itemLevel, rng, tally) is { } uniqueDrop)
        {
            tally.Add("rarity: unique");
            tally.Add("unique: " + uniqueDrop.Type.Name);
            tally.Add("kind: " + kindTag);
            return uniqueDrop;
        }
        Roll rolled = rolledUnique ? Roll.Rare
            : rng.NextDouble() < rareChance ? Roll.Rare
            : rng.NextDouble() < magicChance ? Roll.Magic : Roll.Normal;
        var made = Made(player, chosenType, rolled, itemLevel, rng, tally, mapMods);
        tally.Add("kind: " + kindTag);
        return made;
    }

    ItemDrops.Drop? UniqueForCategory(Player player, ItemCatalog.BaseType rolledType, Kill kill, int itemLevel, Random rng, Tally tally)
    {
        var uniques = Game.UniquesFor(player);
        var catalog = Game.ItemsFor(player);
        var drops = Game.DropsFor(player);
        var pools = _uniquePools.GetOrAdd((uniques, uniques.Revision, kill.HardMode), _ =>
        {
            if (_uniquePools.Count > 64) _uniquePools.Clear();
            return BuildUniquePools(player, uniques, catalog, drops, kill.HardMode);
        });
        bool norm = Uq.CategoryDensityNormalize;
        (UniquePoolEntry[] pool, double density) = IsRecoveryFlask(rolledType) ? (pools.RecoveryFlasks, norm ? 0.12 : 1.0)
            : IsUtilityFlask(rolledType) ? (pools.UtilityFlasks, norm ? 0.28 : 1.0)
            : rolledType.Class == "Tincture" ? (pools.Tinctures, norm ? 0.12 : 1.0)
            : rolledType.Class is "Jewel" or "AbyssJewel" ? (pools.Jewels, 1.0)
            : (pools.Equipment, 1.0);
        if (density < 1.0 && rng.NextDouble() >= density) return null;
        var chosen = PickUniqueFromPool(pool, kill.Level, kill.InMap, rng);
        if (chosen is null) return null;
        if (uniques.Create(chosen.Definition with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100) }, rng) is not { } made)
            return null;
        var outType = catalog.ByHash(made.TypeHash) ?? chosen.BaseType;
        made = ApplyNaturalDropSockets(made, outType, catalog, itemLevel, rng);
        byte quality = RollNaturalQuality(outType, rng);
        made = made with
        {
            Identified = false,
            ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100),
            Quality = Math.Max(made.Quality, quality),
        };
        tally.Add("utier: " + chosen.Tier);
        return new(made, outType);
    }

    string? Reward(Random rng)
    {
        double total = 0;
        foreach (var (_, weight) in _rewards) total += weight;
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        foreach (var (kind, weight) in _rewards)
        {
            if (pick < weight) return kind;
            pick -= weight;
        }
        return null;
    }

    ItemDrops.Drop? Converted(Player player, string reward, Kill kill, Roll rolled, int itemLevel, Random rng, Tally tally)
    {
        var drops = Game.DropsFor(player);
        switch (reward)
        {
            case "currency":
            {
                var catalog = Game.ItemsFor(player);
                var bases = _bases.GetOrAdd(catalog.All, _ => new Bases(catalog, _heist, _never));
                var table = kill.HardMode && _ruthlessCurrency.Length > 0 ? _ruthlessCurrency : _currency;
                bool valuable = rolled >= Roll.Rare;
                double total = 0;
                foreach (var (name, weight, rare, minDl) in table)
                    if (rare == valuable && bases.Named(name, kill.Level, minDl) is not null) total += weight;
                if (total <= 0) return null;
                double pick = rng.NextDouble() * total;
                foreach (var (name, weight, rare, minDl) in table)
                {
                    if (rare != valuable || bases.Named(name, kill.Level, minDl) is not { } type) continue;
                    if (pick < weight) return Stack(type, kill with { Penalty = 1 }, rng, tally);
                    pick -= weight;
                }
                return null;
            }
            case "cards": return Card(kill, rng, tally);
            case "maps": return kill.MapTier > 0 ? drops.Map(kill.Level, MonsterRarity.Rare, kill.MapTier, rng, chanceFactor: 1e9) : null;
            case "scarabs": return kill.MapTier > 0 ? drops.Scarab(rng, kill.Level) : null;
            case "gems": return DropGem(player, kill.Level, supportsOnly: false, kill.HardMode, rng);
            case "jewels": return FromPool(player, "Jewels", kill, rolled, itemLevel, rng, tally);
            case "rings": return FromPool(player, "Rings", kill, rolled, itemLevel, rng, tally);
            case "amulets": return FromPool(player, "Amulets", kill, rolled, itemLevel, rng, tally);
            case "utilityFlasks": return FromPool(player, "UtilityFlasks", kill, rolled, itemLevel, rng, tally);
            default: return null;
        }
    }

    ItemDrops.Drop? Card(Kill kill, Random rng, Tally tally)
    {
        if (kill.Cards is not { Total: > 0 } cards) return null;
        int at = Array.BinarySearch(cards.Sums, rng.NextDouble() * cards.Total);
        if (at < 0) at = ~at;
        var type = cards.Types[Math.Min(at, cards.Types.Length - 1)];
        tally.Add("card: " + type.Name);
        return new(ItemCatalog.Create(type) with { StackSize = 1 }, type);
    }

    static List<(string AreaId, string AreaName, string CardId, int MinTier)> CardRows()
    {
        List<(string, string, string, int)> rows = [];
        object snapshot = DropDataProvider.Default.Current;
        if (snapshot.GetType().GetProperty("CardAreas")?.GetValue(snapshot) is not System.Collections.IDictionary table) return rows;
        foreach (object? row in table.Values)
        {
            if (row is null) continue;
            var t = row.GetType();
            if (t.GetProperty("AreaId")?.GetValue(row) is string areaId && t.GetProperty("CardId")?.GetValue(row) is string cardId)
                rows.Add((areaId, t.GetProperty("AreaName")?.GetValue(row) as string ?? "", cardId, t.GetProperty("MinMapTier")?.GetValue(row) is int tier ? tier : 0));
        }
        return rows;
    }

    CardPool? CardsOf(Player player, string? area, int tier, int level)
    {
        if (string.IsNullOrEmpty(area) || _cardWeights.Count == 0) return null;
        var catalog = Game.ItemsFor(player);
        return _cardPools.GetOrAdd((catalog.All, area, tier, level), key =>
        {
            if (_cardPools.Count > 2000) _cardPools.Clear();
            static string Bare(string text) => text.EndsWith(" Map", StringComparison.OrdinalIgnoreCase) ? text[..^4] : text;
            string name = key.Item2, bare = Bare(name);
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name, bare, NormalizeAreaKey(name), NormalizeAreaKey(bare) };
            if (AreaNames.Value.TryGetValue(name, out string? shown))
            {
                known.Add(shown); known.Add(Bare(shown));
                known.Add(NormalizeAreaKey(shown)); known.Add(NormalizeAreaKey(Bare(shown)));
                bare = Bare(shown);
            }
            bool Here(string? id) => id is not null && (known.Contains(id) || known.Contains(NormalizeAreaKey(id)));
            List<ItemCatalog.BaseType> types = [];
            List<double> sums = [];
            double total = 0;
            foreach (string areaKey in known)
                foreach (string card in _cardAreas.GetValueOrDefault(areaKey) ?? [])
                    if (!_retiredCards.Contains(card)
                        && catalog.Find(card) is { Supported: true } type && type.DropLevel <= key.Item4 && !types.Contains(type)
                        && !_retiredCards.Contains(type.Name)
                        && _cardWeights.TryGetValue(type.Name, out double weight))
                    {
                        types.Add(type);
                        sums.Add(total += weight);
                    }
            foreach (var (areaId, areaName, cardId, minTier) in CardRows())
            {
                if (!(Here(areaId) || Here(areaName)) || minTier > Math.Max(0, key.Item3)) continue;
                if (catalog.Find(cardId) is not { Supported: true } type || type.DropLevel > key.Item4 || types.Contains(type)) continue;
                if (_retiredCards.Contains(type.Name) || !_cardWeights.TryGetValue(type.Name, out double weight)) continue;
                types.Add(type);
                sums.Add(total += weight);
            }
            return types.Count == 0 ? null : new CardPool(bare, [.. types], [.. sums]);
        });
    }

    ItemDrops.Drop? RollItem(Player player, Kill kill, Random rng, Tally tally, string? reward = null)
    {
        // Rarity first: unique (with Party unique bonus + soft concave taper above 15%), then rare, then magic, else normal.
        var r = R;
        double uniqueChance = EffectiveUniqueChance(r.Unique / 100.0 * kill.RarityFactor * kill.PartyUniqueMultiplier);
        var rolled = rng.NextDouble() < uniqueChance ? Roll.Unique
            : rng.NextDouble() < r.Rare / 100.0 * kill.RarityFactor ? Roll.Rare
            : rng.NextDouble() < r.Magic / 100.0 * kill.RarityFactor ? Roll.Magic : Roll.Normal;
        if (reward == "rarityUp" && rolled < Roll.Unique) rolled++;
        int itemLevel = kill.Chest ? kill.Level : kill.Level + ItemDrops.ItemLevelBonus(kill.Monster);
        if (reward is not null && Converted(player, reward, kill, rolled, itemLevel, rng, tally) is { } converted) return converted;
        if (rolled == Roll.Unique)
        {
            if (Unique(player, kill, itemLevel, rng, tally) is { } unique)
            {
                tally.Add("rarity: unique");
                tally.Add("unique: " + unique.Type.Name);
                return unique;
            }
            rolled = Roll.Rare;
        }

        double cut = kill.New ? 1 : kill.Monster switch
        {
            MonsterRarity.Magic => 1 - Math.Clamp(Cut.MagicMonsters, 0, 100) / 100.0,
            MonsterRarity.Rare or MonsterRarity.Unique => 1 - Math.Clamp(Cut.RareMonsters, 0, 100) / 100.0,
            _ => 1,
        };
        // Proper reweighted 3.29 non-rarity cut inside the pool sum (never deletes drops like PR #1857's return null!).
        double cardWeight = (kill.Cards?.Total ?? 0) * kill.CardFactor * cut;
        Span<double> weights = stackalloc double[_pools.Length];
        for (int attempt = 0; attempt < 4; attempt++)
        {
            double total = cardWeight;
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
            if (pick < cardWeight) return kill.Penalty < 1 && rng.NextDouble() >= kill.Penalty ? null : Card(kill, rng, tally);
            pick -= cardWeight;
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
            if (Emptied(name)) return null;   // a currency or scroll the drop penalty, IgnoreQuantBonus or drop level took away
            weights[chosen] = 0;              // nothing of that kind can drop at this level: pick another
        }
        return null;
    }

    static bool Emptied(string pool) => pool is "Currency" or "QualityCurrency" or "ScrollOfWisdom" or "ScrollOfPortal";

    double NewRuleFactor(string pool, Roll rolled) => pool switch
    {
        "ScrollOfWisdom" or "ScrollOfPortal" => rolled == Roll.Normal ? 1 : 0,
        "Currency" => rolled is Roll.Magic or Roll.Rare ? Math.Max(0, N.CurrencyFactor) : 0,
        "QualityCurrency" => rolled == Roll.Magic ? Math.Max(0, N.CurrencyFactor) : 0,
        _ => 1,
    };

    ItemDrops.Drop? DropGem(Player player, int level, bool supportsOnly, bool hardMode, Random rng)
    {
        var catalog = Game.ItemsFor(player);
        // Ultra-rare Portal gem (0.05% tier in Standard on non-support gem rolls at L10+).
        if (!supportsOnly && !hardMode && level >= 10 && rng.NextDouble() < RareDropOnlyGemChance
            && catalog.Find(PortalGemId) is { Supported: true } portal)
        {
            byte pq = RollNaturalQuality(portal, rng);
            return new(ItemCatalog.Create(portal) with { ItemLevel = 1, Quality = pq }, portal);
        }
        // Ruthless: active gem drops convert to Uncarved Gemstone (35%) or support gems.
        if (hardMode && !supportsOnly)
        {
            if (rng.NextDouble() < 0.35 && catalog.Find(UncarvedGemstoneId) is { Supported: true } token)
                return new(ItemCatalog.Create(token) with { ItemLevel = (byte)Math.Clamp(level, 1, 100) }, token);
            supportsOnly = true;
        }
        var drop = Game.DropsFor(player).GemDrop(level, rng, supportsOnly: supportsOnly);
        if (drop is null) return null;
        if (drop.Type.Id == PortalGemId)
        {
            // Keep Portal strictly in its 0.05% tier rather than uniform regular gem drops.
            var retry = Game.DropsFor(player).GemDrop(level, rng, supportsOnly: supportsOnly);
            if (retry is not null && retry.Type.Id != PortalGemId) drop = retry;
        }
        if (drop.Item.Quality == 0 && drop.Type.Components.Contains("Quality"))
        {
            byte q = RollNaturalQuality(drop.Type, rng);
            if (q > 0) drop = drop with { Item = drop.Item with { Quality = q } };
        }
        return drop;
    }

    static byte RollNaturalQuality(ItemCatalog.BaseType type, Random rng)
    {
        if (!type.Components.Contains("Quality")) return 0;
        double chance = SystemSettings.Default.DropNaturalQualityChancePct / 100.0;
        if (chance <= 0 || rng.NextDouble() >= chance) return 0;
        return (byte)Math.Clamp(1 + (int)(Math.Pow(rng.NextDouble(), 1.5) * 20), 1, 20);
    }

    ItemDrops.Drop? FromPool(Player player, string pool, Kill kill, Roll rolled, int itemLevel, Random rng, Tally tally)
    {
        var catalog = Game.ItemsFor(player);
        var bases = _bases.GetOrAdd(catalog.All, _ => { if (_bases.Count > 6) _bases.Clear(); return new Bases(catalog, _heist, _never); });
        switch (pool)
        {
            case "ScrollOfWisdom": return Stack(bases.Named("Scroll of Wisdom", kill.Level), kill, rng, tally);
            case "ScrollOfPortal": return Stack(bases.Named("Portal Scroll", kill.Level, 2), kill, rng, tally);
            case "Currency":
                return Stack(Orb(bases, kill.HardMode && _ruthlessCurrency.Length > 0 ? _ruthlessCurrency : _currency, kill, rolled, rng), kill, rng, tally);
            case "QualityCurrency":
                return Stack(Orb(bases, kill.HardMode && _ruthlessQuality.Length > 0 ? _ruthlessQuality : _quality, kill, rolled, rng), kill, rng, tally);
            case "SkillGems": return DropGem(player, kill.Level, supportsOnly: false, kill.HardMode, rng);
            case "SupportGems": return DropGem(player, kill.Level, supportsOnly: true, kill.HardMode, rng);
            case "Weapons":
            {
                double total = 0;
                foreach (var (cls, weight) in _weapons) if (bases.Of(cls, kill.Level, inMap: kill.InMap).Length > 0) total += weight;
                if (total <= 0) return null;
                double pick = rng.NextDouble() * total;
                foreach (var (cls, weight) in _weapons)
                {
                    var list = bases.Of(cls, kill.Level, inMap: kill.InMap);
                    if (list.Length == 0) continue;
                    if (pick < weight) return Made(player, PickBaseWeighted(list, kill.Level, rng), rolled, itemLevel, rng, tally);
                    pick -= weight;
                }
                return null;
            }
            case "HeistEquipment":
            {
                var list = bases.Of("", kill.Level, inMap: kill.InMap, heistOnly: true);
                return list.Length == 0 ? null : Made(player, list[rng.Next(list.Length)], rolled, itemLevel, rng, tally);
            }
            default:
            {
                if (!PoolClasses.TryGetValue(pool, out var classes)) return null;
                ItemCatalog.BaseType[] list = classes.Length == 1
                    ? bases.Of(classes[0], kill.Level, inMap: kill.InMap)
                    : [.. classes.SelectMany(c => bases.Of(c, kill.Level, inMap: kill.InMap))];
                if (list.Length == 0) return null;
                var picked = pool is "UtilityFlasks" or "Tinctures"
                    ? list[rng.Next(list.Length)]
                    : PickBaseWeighted(list, kill.Level, rng);
                return Made(player, picked, rolled, itemLevel, rng, tally);
            }
        }
    }

    // Per-base drop weight overrides applied on top of level-weighted base tiering.
    // Crystal Belt (DropLevel 73) previously dominated map belt drops (~48.5% of all belts at lv 73+);
    // 0.013 brings its map belt share down to ~1.21% (~40x rarer).
    static double BaseWeightMultiplier(ItemCatalog.BaseType t) =>
        t.Id == "Metadata/Items/Belts/BeltAtlas2" ? 0.013 : 1.0;

    static double BaseLevelWeight(int baseDropLevel, int monsterLevel, int maxDropLevel)
    {
        int effectiveCap = Math.Min(monsterLevel, maxDropLevel);
        int gap = Math.Max(0, effectiveCap - baseDropLevel);
        if (gap <= 8) return 1.0;
        if (gap <= 16) return 0.55;
        if (gap <= 24) return 0.20;
        if (gap <= 35) return 0.05;
        return 0.01;
    }

    static ItemCatalog.BaseType PickBaseWeighted(IReadOnlyList<ItemCatalog.BaseType> bases, int monsterLevel, Random rng)
    {
        if (bases.Count == 1) return bases[0];
        int maxDropLevel = 0;
        for (int i = 0; i < bases.Count; i++)
            if (bases[i].DropLevel > maxDropLevel) maxDropLevel = bases[i].DropLevel;
        double total = 0;
        for (int i = 0; i < bases.Count; i++)
            total += BaseLevelWeight(bases[i].DropLevel, monsterLevel, maxDropLevel) * BaseWeightMultiplier(bases[i]);
        if (total <= 0) return bases[rng.Next(bases.Count)];
        double pick = rng.NextDouble() * total;
        for (int i = 0; i < bases.Count; i++)
        {
            double w = BaseLevelWeight(bases[i].DropLevel, monsterLevel, maxDropLevel) * BaseWeightMultiplier(bases[i]);
            if (pick < w) return bases[i];
            pick -= w;
        }
        return bases[^1];
    }

    ItemCatalog.BaseType? Orb(Bases bases, (string Name, double Weight, bool Rare, int MinDropLevel)[] table, Kill kill, Roll rolled, Random rng)
    {
        double total = 0;
        foreach (var (name, weight, rare, minDl) in table)
            if (Allowed(rare) && bases.Named(name, kill.Level, minDl) is not null) total += weight;
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        foreach (var (name, weight, rare, minDl) in table)
        {
            if (!Allowed(rare) || bases.Named(name, kill.Level, minDl) is not { } type) continue;
            if (pick < weight) return type;
            pick -= weight;
        }
        return null;

        bool Allowed(bool rare) => !kill.New || rare == (rolled == Roll.Rare);
    }

    ItemDrops.Drop? Stack(ItemCatalog.BaseType? type, Kill kill, Random rng, Tally tally, MapMods? mapMods = null)
    {
        if (type is null) return null;
        // Over-level currency penalty.
        if (kill.Penalty < 1 && rng.NextDouble() >= kill.Penalty) return null;
        // BaseItemTypes.IgnoreQuantBonus (Cartographer's Chisel, Orb of Horizons, Atlas Idols): ignore positive IIQ scaling.
        if (!kill.Chest && IgnoreQuantIds.Value.Contains(type.Id) && kill.NonInnateQuantityScale > 1.0
            && rng.NextDouble() >= 1.0 / kill.NonInnateQuantityScale)
            return null;
        tally.Add("orb: " + type.Name);
        int stack = 1;
        if (mapMods is not null && type.MaxStack > 1
            && mapMods.Get(Stat.MapCurrencyDropsFullStackPermillageChance) is int fullPerm and > 0
            && rng.Next(1000) < fullPerm)
        {
            stack = Math.Min((int)type.MaxStack, ushort.MaxValue);
            return new(ItemCatalog.Create(type) with { StackSize = (ushort)stack, ItemLevel = (byte)Math.Clamp(kill.Level, 1, 100) }, type);
        }
        if (tally.Real && St.Enabled && _stacked.Contains(type.Name) && StackSize(kill.Level, type) is > 1 and var size)
        {
            int waiting = tally.Waiting.GetValueOrDefault(type.Name) + 1;
            if (waiting < size) { tally.Waiting[type.Name] = waiting; return null; }
            tally.Waiting.Remove(type.Name);
            stack = waiting;
        }
        return new(ItemCatalog.Create(type) with { StackSize = (ushort)stack, ItemLevel = (byte)Math.Clamp(kill.Level, 1, 100) }, type);
    }

    int StackSize(int level, ItemCatalog.BaseType type)
    {
        int size = 1;
        foreach (var (from, to) in _stackSizes) if (level >= from) size = to;
        return Math.Clamp(size, 1, Math.Max(1, (int)type.MaxStack));
    }

    static bool IsRecoveryFlask(ItemCatalog.BaseType type) => type.Class is "LifeFlask" or "ManaFlask" or "HybridFlask";
    static bool IsUtilityFlask(ItemCatalog.BaseType type) => type.Class is "UtilityFlask" or "UtilityFlaskCritical";
    static bool IsFlask(ItemCatalog.BaseType type) => IsRecoveryFlask(type) || IsUtilityFlask(type);

    ItemDrops.Drop Made(Player player, ItemCatalog.BaseType type, Roll rolled, int itemLevel, Random rng, Tally tally, MapMods? mapMods = null)
    {
        var catalog = Game.ItemsFor(player);
        var (sockets, links) = catalog.DropSockets(type, itemLevel, rng);
        byte quality = RollNaturalQuality(type, rng);
        if (mapMods is not null && quality < 20)
        {
            if (IsFlask(type) && mapMods.Get(Stat.MapFlasksDropWithMaxQualityChancePct) is int fPct and > 0 && rng.Next(100) < fPct)
                quality = 20;
            else if (type.Components.Contains("Weapon") && mapMods.Get(Stat.MapWeaponsDrop20PctQualityPctChance) is int wPct and > 0 && rng.Next(100) < wPct)
                quality = 20;
        }
        var item = ItemCatalog.Create(type, sockets, links, random: rng) with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100), Quality = quality };
        // Flasks are magic at most; Tinctures are magic-only; Jewels are magic at least.
        var rarity = IsFlask(type) ? (rolled >= Roll.Magic ? Roll.Magic : Roll.Normal)
            : type.Class == "Tincture" ? Roll.Magic
            : type.Class is "Jewel" or "AbyssJewel" ? (rolled >= Roll.Rare ? Roll.Rare : Roll.Magic)
            : rolled;
        var rolls = Game.RollsFor(player);
        if (rarity == Roll.Rare) item = rolls.Roll(item, ItemRarity.Rare, rng) with { Identified = false };
        else if (rarity == Roll.Magic) item = rolls.Roll(item, ItemRarity.Magic, rng) with { Identified = false };
        tally.Add(rarity switch { Roll.Rare => "rarity: rare", Roll.Magic => "rarity: magic", _ => "rarity: normal" });
        return new(item, type);
    }

    // Category-first Unique selection with parity.json T0–T5 weights, 665 encounter locks, min drop levels (T0 >= 75),
    // Corrupted exclusion, category density normalization (Equipment / RecoveryFlask x0.12 / UtilityFlask x0.28 /
    // Tincture x0.12 / Jewel x1.0), Ruthless weights in HardMode, and natural 1–6 drop sockets.
    UniquePools BuildUniquePools(Player player, UniqueCatalog uniques, ItemCatalog catalog, ItemDrops drops, bool hardMode)
    {
        List<UniquePoolEntry> equip = [], recFlask = [], utilFlask = [], tincture = [], jewel = [];
        bool useParity = Uq.UseParityData && _uniqueParity.Count > 0;
        foreach (var def in uniques.All)
        {
            if (def.EncounterOnly || def.Corrupted) continue;
            string nameKey = UniqueCatalog.NameKey(def.Name);
            double? overlayW = uniques.OverlayWeight(def.Name, hardMode);
            if (useParity && overlayW is null && _encounterOnlyUniques.Contains(nameKey)) continue;
            if (catalog.Find(def.BaseTypeId) is not { Supported: true } type) continue;

            UniqueCategory cat;
            if (IsRecoveryFlask(type)) cat = UniqueCategory.RecoveryFlask;
            else if (IsUtilityFlask(type)) cat = UniqueCategory.UtilityFlask;
            else if (type.Class == "Tincture") cat = UniqueCategory.Tincture;
            else if (type.Class is "Jewel" or "AbyssJewel") cat = UniqueCategory.Jewel;
            else if (ItemDrops.EquipmentClasses.Contains(type.Class)) cat = UniqueCategory.Equipment;
            else continue;

            double weight;
            int minDl = Math.Max(type.DropLevel, def.MinDropLevel ?? 1);
            string tier;

            if (overlayW is > 0 and double ow)
            {
                weight = ow;
                tier = TierFromWeight(ow);
            }
            else if (useParity && _uniqueParity.TryGetValue(nameKey, out var parity))
            {
                if (parity.Tier.Equals("boss", StringComparison.OrdinalIgnoreCase)) continue;
                weight = hardMode ? parity.RuthlessWeight : parity.Weight;
                if (!(weight > 0)) continue;
                minDl = Math.Max(minDl, parity.DropLevel);
                tier = parity.Tier;
                if (tier.Equals("T0", StringComparison.OrdinalIgnoreCase)) minDl = Math.Max(minDl, 75);
            }
            else
            {
                if (!drops.IsDropEligibleUnique(def, 100)) continue;
                weight = drops.UniqueWeight(def.Name);
                if (!(weight > 0)) continue;
                tier = TierFromWeight(weight);
                if (weight <= 0.002) minDl = Math.Max(minDl, 75);
            }

            var entry = new UniquePoolEntry(def, type, minDl, type.Tags.Contains("atlas_base_type"), weight, tier, cat);
            switch (cat)
            {
                case UniqueCategory.RecoveryFlask: recFlask.Add(entry); break;
                case UniqueCategory.UtilityFlask: utilFlask.Add(entry); break;
                case UniqueCategory.Tincture: tincture.Add(entry); break;
                case UniqueCategory.Jewel: jewel.Add(entry); break;
                default: equip.Add(entry); break;
            }
        }
        return new([.. equip], [.. recFlask], [.. utilFlask], [.. tincture], [.. jewel]);
    }

    static string TierFromWeight(double w) =>
        w <= 0.002 ? "T0" : w <= 0.006 ? "T1" : w <= 0.025 ? "T2" : w <= 0.12 ? "T3" : w <= 0.36 ? "T4" : "T5";

    ItemDrops.Drop? Unique(Player player, Kill kill, int itemLevel, Random rng, Tally tally)
    {
        var uniques = Game.UniquesFor(player);
        var catalog = Game.ItemsFor(player);
        var drops = Game.DropsFor(player);
        var pools = _uniquePools.GetOrAdd((uniques, uniques.Revision, kill.HardMode), _ =>
        {
            if (_uniquePools.Count > 64) _uniquePools.Clear();
            return BuildUniquePools(player, uniques, catalog, drops, kill.HardMode);
        });

        // Category weights mirror real pool share with PR #1857 density normalization so Flasks/Tinctures sit at ~2–3%
        // of total uniques and Unique Jewels/Tinctures can drop.
        bool norm = Uq.CategoryDensityNormalize;
        double wEquip = pools.Equipment.Length > 0 ? 588.0 : 0;
        double wRec = pools.RecoveryFlasks.Length > 0 ? 21.0 * (norm ? 0.12 : 1.0) : 0;
        double wUtil = pools.UtilityFlasks.Length > 0 ? 10.0 * (norm ? 0.28 : 1.0) : 0;
        double wTinc = pools.Tinctures.Length > 0 ? 2.2 * (norm ? 0.12 : 1.0) : 0;
        double wJewel = pools.Jewels.Length > 0 ? 16.0 : 0;
        double catTotal = wEquip + wRec + wUtil + wTinc + wJewel;
        if (catTotal <= 0) return null;

        double catRoll = rng.NextDouble() * catTotal;
        UniquePoolEntry[] selectedPool = catRoll < wEquip ? pools.Equipment
            : (catRoll -= wEquip) < wRec ? pools.RecoveryFlasks
            : (catRoll -= wRec) < wUtil ? pools.UtilityFlasks
            : (catRoll -= wUtil) < wTinc ? pools.Tinctures
            : pools.Jewels;

        var chosen = PickUniqueFromPool(selectedPool, kill.Level, kill.InMap, rng)
            ?? (ReferenceEquals(selectedPool, pools.Equipment) ? null : PickUniqueFromPool(pools.Equipment, kill.Level, kill.InMap, rng));
        if (chosen is null) return null;

        if (uniques.Create(chosen.Definition with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100) }, rng) is not { } made)
            return null;
        var outType = catalog.ByHash(made.TypeHash) ?? chosen.BaseType;
        made = ApplyNaturalDropSockets(made, outType, catalog, itemLevel, rng);
        byte quality = RollNaturalQuality(outType, rng);
        made = made with
        {
            Identified = false,
            ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100),
            Quality = Math.Max(made.Quality, quality),
        };
        tally.Add("utier: " + chosen.Tier);
        return new(made, outType);
    }

    static UniquePoolEntry? PickUniqueFromPool(UniquePoolEntry[] pool, int level, bool inMap, Random rng)
    {
        if (pool.Length == 0) return null;
        double total = 0;
        for (int i = 0; i < pool.Length; i++)
        {
            var e = pool[i];
            if (e.DropLevel > level || (!inMap && e.IsAtlas)) continue;
            total += e.Weight;
        }
        if (total <= 0) return null;
        double pick = rng.NextDouble() * total;
        UniquePoolEntry? last = null;
        for (int i = 0; i < pool.Length; i++)
        {
            var e = pool[i];
            if (e.DropLevel > level || (!inMap && e.IsAtlas)) continue;
            last = e;
            if (pick < e.Weight) return e;
            pick -= e.Weight;
        }
        return last;
    }

    /// <summary>Applies retail 1–6 natural drop sockets to dropped uniques while leaving special socketed uniques
    /// (Tabula Rasa, Kaom's Heart, 6-link uniques, Abyssal uniques, Voidfletcher, Stygian Vise, etc.) untouched.</summary>
    Item ApplyNaturalDropSockets(Item item, ItemCatalog.BaseType type, ItemCatalog catalog, int itemLevel, Random rng)
    {
        if (!Uq.NaturalDropSockets || !type.Components.Contains("Sockets")) return item;
        if (type.Id == "Metadata/Items/Armours/BodyArmours/BodyInt1" && !item.Mods.Any(m => m.Section == ModSection.Explicit))
            return item; // Tabula Rasa (6W)
        if (type.Id == AbyssJewels.StygianVise || type.HasOneSocket) return item;
        var local = ItemModStats.Local(item, catalog.Mods);
        if (local.ContainsKey(Stat.LocalHasNoSockets)
            || local.ContainsKey(Stat.LocalSixLinkedRandomSockets)
            || local.ContainsKey(Stat.LocalHasXSockets)
            || local.ContainsKey(Stat.LocalAllSocketsAreWhite)
            || local.ContainsKey(Stat.LocalHasXAbyssSockets)
            || local.ContainsKey(Stat.LocalCannotHaveNonAbyssalSockets))
            return item;
        var (sockets, links) = catalog.DropSockets(type, itemLevel, rng);
        return item with { Sockets = sockets, Links = links };
    }

    // ---- chests and strongboxes ----

    void OnChest(Player player, string kind, string id, List<ItemDrops.Drop> drops)
    {
        if (!_c.Enabled || _off || !Ch.Enabled || drops.Count == 0) return;
        bool box = kind == "strongbox";
        if (!box && kind != "chest") return;   // a corrupted strongbox's contents are corrupted already: left alone
        bool general = !box || _generalBox?.IsMatch(id) == true;
        if (!general && !Ch.StrongboxOrbs) return;
        var catalog = Game.ItemsFor(player);
        int level = 0;
        foreach (var d in drops) level = Math.Max(level, d.Item.ItemLevel);
        if (level <= 0) level = AreaLevelOf(player) is > 0 and var al ? al : player.Pools.Level;
        int rarity = box ? Ch.StrongboxRarity : _richChest?.IsMatch(id) == true ? Ch.RichRarity : Ch.Rarity;
        var mapMods = Game.MapModsOf(player);
        var (_, area) = AreaQuantityRarityPct(mapMods);
        int areaLevel = AreaLevelOf(player) is > 0 and var l ? l : level;
        var run = Game.MapRunOf(player);
        bool hardMode = Program.LeagueFor(player).HardMode;
        bool pr1857 = Pr1857On;
        bool partyOff = (mapMods?.Get(Stat.MapDisableChestDropScaling) ?? 0) != 0;
        int party = partyOff ? 0 : EffectiveExtraPartyPlayers(player);
        var pa = Pa;
        double itemPerPlayer = hardMode ? pa.RuthlessItemQuantityPerPlayer : pa.ItemQuantityPerPlayer;
        double partyItemMult = 1.0 + party * Math.Max(0, itemPerPlayer) / 100.0;
        double partyCurMult = 1.0 + party * Math.Max(0, pa.CurrencyQuantityPerPlayer) / 100.0;
        double partyUniqueMult = partyItemMult > 0 ? (1.0 + party * Math.Max(0, pa.UniqueChancePerPlayer) / 100.0) / partyItemMult : 1.0;
        // Containers NEVER use Player IIQ/IIR: only container rarity + Area IIR (incl. Meticulous Appraiser) + Party unique/currency.
        var kill = new Kill(level, rarity >= 1000 ? MonsterRarity.Rare : rarity >= 200 ? MonsterRarity.Magic : MonsterRarity.Normal, 0,
            Math.Max(0, 1 + rarity / 100.0) * Math.Max(0, 1 + area / 100.0), _c.DropPenalty ? ItemDrops.DropPenaltyMultiplier(player.Pools.Level, areaLevel) : 1,
            !pr1857 && NewRulesOn, 1, 1, rarity, area, 1)
        {
            Chest = true,
            HardMode = hardMode,
            Pr1857 = pr1857,
            Party = party,
            PartyItemMultiplier = partyItemMult,
            PartyCurrencyRatio = partyItemMult > 0 ? partyCurMult / partyItemMult : 1.0,
            PartyUniqueMultiplier = partyUniqueMult,
            MapTier = run?.Area.Tier ?? 0,
            Cards = general && Cd.Enabled ? CardsOf(player, run?.Area.DivinationCardArea ?? player.Layout.Id, run?.Area.Tier ?? 0, level) : null,
        };
        var tally = _stats.GetOrAdd(player.Character.Name ?? "", _ => new Tally { Real = true });
        lock (tally)
        {
            var bases = _bases.GetOrAdd(catalog.All, _ => new Bases(catalog, _heist, _never));
            var curTable = hardMode && _ruthlessCurrency.Length > 0 ? _ruthlessCurrency : _currency;
            var qualTable = hardMode && _ruthlessQuality.Length > 0 ? _ruthlessQuality : _quality;
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                var d = drops[i];
                bool orb = d.Type.Class == "StackableCurrency" && (StockCurrency.ContainsKey(d.Type.Name) || StockQuality.ContainsKey(d.Type.Name)
                    || _currency.Any(c => c.Name.Equals(d.Type.Name, StringComparison.OrdinalIgnoreCase)) || d.Type.Name is "Scroll of Wisdom" or "Portal Scroll");
                if (general)
                {
                    bool ordinary = orb || d.Item.Rarity != ItemRarity.Unique && (ItemDrops.EquipmentClasses.Contains(d.Type.Class) || IsFlask(d.Type)
                        || d.Type.Class is "Jewel" or "Tincture" || catalog.Gem(d.Type) is not null);
                    if (!ordinary) continue;
                    ItemDrops.Drop? mine = pr1857 ? RollPr1857Item(player, kill, Random.Shared, tally) : RollItem(player, kill, Random.Shared, tally);
                    if (mine is not null) { drops[i] = mine; tally.Items++; }
                    else drops.RemoveAt(i);
                }
                else if (orb && d.Type.Name is not ("Scroll of Wisdom" or "Portal Scroll"))
                {
                    bool quality = StockQuality.ContainsKey(d.Type.Name);
                    if (Orb(bases, quality ? qualTable : curTable, kill with { New = false }, Roll.Normal, Random.Shared) is { } type)
                        drops[i] = new(ItemCatalog.Create(type) with { StackSize = Math.Max((ushort)1, Math.Min(d.Item.StackSize, type.MaxStack)), ItemLevel = d.Item.ItemLevel }, type);
                }
            }
        }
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
                    : _c.Enabled ? $"Loot Rework v0.4.0 (PR #1857 basis): on, {RulesLabel} rules." : "Loot Rework: the setting \"enabled\" is off; turn it on in the mod's settings.");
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
                var (effUqFrac, effRareFrac, effMagicFrac) = EffectiveRarityChances(k);
                double effUq = effUqFrac * 100.0;
                double equityPct = _mapEquity.GetValueOrDefault(who) / EquityTargetT16 * 100.0;
                string modeTag = k.Pr1857 ? "PR #1857" : k.New ? "3.30" : "3.29";
                await player.Commands!.Reply($"Loot Rework v0.4.0, last kill: L{k.Level} {k.Monster}{(k.RareExtraAffixes > 0 ? $" (+{k.RareExtraAffixes} extra affixes)" : "")}, {modeTag}{(k.HardMode ? " Ruthless" : "")}. "
                    + $"Expected {k.Expected:0.###} (player IIQ x{k.PlayerQuantity:0.##}, area x{k.AreaQuantity:0.##}, monster x{k.MonsterQuantity:0.##}, party items x{k.PartyItemMultiplier:0.##} / cur x{k.PartyItemMultiplier * k.PartyCurrencyRatio:0.##}, mods x{k.OtherQuantity:0.##}). "
                    + $"Rarity x{k.RarityFactor:0.##} (monster +{k.MonsterRarityPct}%, player x{k.PlayerRarity:0.##}, area +{k.AreaRarityPct}%): "
                    + $"unique {effUq:0.###}%, rare {effRareFrac * 100.0:0.##}%, magic {effMagicFrac * 100.0:0.##}%. "
                    + $"Penalty x{k.Penalty:0.##}. Party +{k.Party}. Map equity {equityPct:0.##}%. "
                    + (k.Cards is { } pool ? $"Cards ({pool.Area}): {pool.Types.Length}." : "No area cards."));
                return;
            case "sim":
            {
                int kills = args.Length > 1 && int.TryParse(args[1], out int n) ? Math.Clamp(n, 1, 200000) : 10000;
                var rarity = (args.Length > 2 ? args[2].ToLowerInvariant() : "normal") switch
                {
                    "magic" => MonsterRarity.Magic, "rare" => MonsterRarity.Rare, "unique" or "boss" => MonsterRarity.Unique, _ => MonsterRarity.Normal,
                };
                int level = args.Length > 3 && int.TryParse(args[3], out int l) ? Math.Clamp(l, 1, 100)
                    : AreaLevelOf(player) is > 0 and var al ? al : player.Pools.Level;
                var kill = Numbers(player, level, rarity, null, 1, 1, simulated: true);
                var tally = new Tally();
                var rng = new Random();
                await Task.Run(() => { for (int i = 0; i < kills; i++) RollKill(player, kill, rng, tally); });
                foreach (string line in Report(tally, $"simulated: {kills} {rarity.ToString().ToLowerInvariant()} monsters, level {level}, {RulesLabel} rules, your gear and this area's bonuses"))
                    await player.Commands!.Reply(line);
                return;
            }
            default:
                await player.Commands!.Reply($"Loot Rework v0.4.0 ({(_c.Enabled && !_off ? "on" : "off")}, {RulesLabel} rules): /loot on | off, /loot sim <kills> [normal|magic|rare|unique] [level], /loot stats | reset, /loot why.");
                return;
        }
    }

    static string[] Report(Tally t, string title)
    {
        string Part(string prefix, int most) => string.Join(", ", t.Counts.Where(c => c.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderByDescending(c => c.Value).Take(most).Select(c => $"{c.Key[prefix.Length..]} {c.Value}"));
        List<string> lines = [$"Loot Rework v0.4.0, {title}: {t.Kills} kills, {t.Items} items ({(t.Kills > 0 ? (double)t.Items / t.Kills : 0):0.###} per kill)."];
        if (Part("rarity: ", 4) is { Length: > 0 } rarity) lines.Add("Gear by rarity: " + rarity + ".");
        if (Part("utier: ", 8) is { Length: > 0 } utiers) lines.Add("Unique tiers: " + utiers + ".");
        if (Part("kind: ", 22) is { Length: > 0 } kinds) lines.Add("By kind: " + kinds + ".");
        if (Part("orb: ", 30) is { Length: > 0 } orbs) lines.Add("Currency: " + orbs + ".");
        if (Part("globalRare: ", 8) is { Length: > 0 } grs) lines.Add("Global rares: " + grs + ".");
        if (Part("unique: ", 12) is { Length: > 0 } uniques) lines.Add("Unique bases: " + uniques + ".");
        if (Part("card: ", 16) is { Length: > 0 } cards) lines.Add("Cards: " + cards + ".");
        if (Part("reward: ", 12) is { Length: > 0 } rewards) lines.Add("Rare monsters with a reward modifier: " + rewards + ".");
        return [.. lines];
    }
}
