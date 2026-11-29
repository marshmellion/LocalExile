using GameServer.Core.Protocol.Instance;

public sealed partial class ExcitingItemsMod
{
    const string PrismId = "Metadata/Items/Currency/LocalExileFlawlessPrism";
    const string PrefixTuningId = "Metadata/Items/Currency/LocalExilePrefixTuningOrb";
    const string SuffixTuningId = "Metadata/Items/Currency/LocalExileSuffixTuningOrb";
    const string EntropyId = "Metadata/Items/Currency/LocalExileEntropyShard";
    const string CullingId = "Metadata/Items/Currency/LocalExileCullingOrb";
    const string EnshrinementId = "Metadata/Items/Currency/LocalExileEnshrinementOrb";

    // The crafting orbs (content/craftorbs.json). Each drop chance is 1 in N normal monsters (magic 3 times as likely,
    // rare 6, unique 10; 0: never). A Divine Orb is about 1 in 148,000 with Loot Rework's defaults.
    //   Flawless Prism: quality of an item or a gem becomes PrismMin..PrismMax.
    //   Prefix / Suffix Tuning Orb: one random prefix (suffix) that comes in tiers gets another tier.
    //   Shard of Entropy: every modifier that comes in tiers gets a random tier, then the item is corrupted.
    //   Orb of Culling: removes the modifier of the lowest tier.
    //   Orb of Enshrinement: one random prefix or suffix becomes an implicit.
    sealed record CraftOrbChoices(bool Enabled = true, bool AnyItem = false,
        int PrismDrop = 450000, int PrismMin = 20, int PrismMax = 40, bool PrismNeverLowers = true,
        int PrefixTuningDrop = 600000, int SuffixTuningDrop = 600000, bool TuningItemLevel = true, bool TuningByWeight = false,
        int EntropyDrop = 1500000, bool EntropyCorrupts = true,
        int CullingDrop = 4500000,
        int EnshrinementDrop = 15000000, int EnshrinementMostImplicits = 4);

    static readonly (string Id, string Name, string[] Words)[] CraftOrbNames =
    [
        (PrismId, "Flawless Prism", ["prism", "flawless", "quality"]),
        (PrefixTuningId, "Prefix Tuning Orb", ["prefix", "prefixtuning"]),
        (SuffixTuningId, "Suffix Tuning Orb", ["suffix", "suffixtuning"]),
        (EntropyId, "Shard of Entropy", ["entropy", "shard"]),
        (CullingId, "Orb of Culling", ["culling", "cull"]),
        (EnshrinementId, "Orb of Enshrinement", ["enshrine", "enshrinement"]),
    ];

    /// <summary>The orb id for a command word ("/exciting orb prism"), or null.</summary>
    static string? CraftOrbByWord(string word) => CraftOrbNames.FirstOrDefault(o => o.Words.Contains(word)).Id;

    void CraftOrbDrops(DropRoll d, double weight)
    {
        var c = _choices.CraftOrbs ?? new();
        if (!c.Enabled) return;
        void Roll(string id, int chance, string name)
        {
            if (chance <= 0 || Random.Shared.NextDouble() * chance >= weight) return;
            if (Game.ItemsFor(d.Player).Find(id) is not { Supported: true }) return;
            d.Stacks.Add((id, 1));
            if (_choices.Announce) Tell(d.Player, $"* A {name} dropped.");
        }
        Roll(PrismId, c.PrismDrop, "Flawless Prism");
        Roll(PrefixTuningId, c.PrefixTuningDrop, "Prefix Tuning Orb");
        Roll(SuffixTuningId, c.SuffixTuningDrop, "Suffix Tuning Orb");
        Roll(EntropyId, c.EntropyDrop, "Shard of Entropy");
        Roll(CullingId, c.CullingDrop, "Orb of Culling");
        Roll(EnshrinementId, c.EnshrinementDrop, "Orb of Enshrinement");
    }

    Item? CraftOrbUse(Player player, Item target, string id, Random random)
    {
        var c = _choices.CraftOrbs ?? new();
        string name = CraftOrbNames.First(o => o.Id == id).Name;
        if (!c.Enabled) { Tell(player, $"{name}: turned off in Exciting Items' settings."); return target; }
        if (target.Foreseeing) return target;
        if (!c.AnyItem && (target.Corrupted || target.Mirrored)) { Tell(player, $"{name}: not on a corrupted or mirrored item."); return target; }
        return id switch
        {
            PrismId => PrismUse(player, target, random, c),
            PrefixTuningId => TuningUse(player, target, random, c, ItemRolls.Prefix, name),
            SuffixTuningId => TuningUse(player, target, random, c, ItemRolls.Suffix, name),
            EntropyId => EntropyUse(player, target, random, c),
            CullingId => CullingUse(player, target, random),
            _ => EnshrinementUse(player, target, random, c),
        };
    }

    Item PrismUse(Player player, Item target, Random random, CraftOrbChoices c)
    {
        if (!target.Components.Contains("Quality") || target.AlternateQualityType is not null)
        { Tell(player, "Flawless Prism: use it on an item or a gem that has ordinary quality."); return target; }
        int low = Math.Clamp(Math.Min(c.PrismMin, c.PrismMax), 0, 255), high = Math.Clamp(Math.Max(c.PrismMin, c.PrismMax), 0, 255);
        int rolled = random.Next(low, high + 1);
        if (c.PrismNeverLowers && target.Quality >= high) { Tell(player, $"Flawless Prism: that already has {target.Quality}% quality."); return target; }
        if (c.PrismNeverLowers && rolled <= target.Quality) rolled = random.Next(target.Quality + 1, high + 1);
        Tell(player, $"Flawless Prism: quality is now {rolled}%.");
        return target with { Quality = (byte)rolled };
    }

    /// <summary>Every tier of a modifier, itself included, the best first; empty for one that has no tiers (essence,
    /// crafted and other special modifiers).</summary>
    static List<ModCatalog.Mod> TiersOf(ModCatalog mods, ModCatalog.Mod def)
    {
        if (def.Stats.Count == 0 || MostWeight(def) == 0 || def.EssenceOnly) return [];
        uint stat = def.Stats[0].Id;
        var all = mods.All.Where(m => m.ModType == def.ModType && m.GenerationType == def.GenerationType && m.Domain == def.Domain
            && m.Stats.Count > 0 && m.Stats[0].Id == stat && m.Families.SequenceEqual(def.Families) && MostWeight(m) > 0 && !m.EssenceOnly)
            .OrderByDescending(m => m.Level).ToList();
        return all.Count > 1 ? all : [];
    }

    /// <summary>The explicit modifiers of an item that come in tiers and are not fractured: its place, definition and tiers.</summary>
    static List<(int At, ModCatalog.Mod Def, List<ModCatalog.Mod> Tiers)> Tiered(ModCatalog mods, Item item)
    {
        var fractured = item.FracturedIndexes();
        var found = new List<(int, ModCatalog.Mod, List<ModCatalog.Mod>)>();
        for (int i = 0; i < item.Mods.Count; i++)
        {
            if (item.Mods[i].Section != ModSection.Explicit || fractured.Contains(i) || mods.ByHash(item.Mods[i].Hash) is not { } def) continue;
            if (TiersOf(mods, def) is { Count: > 1 } tiers) found.Add((i, def, tiers));
        }
        return found;
    }

    static ModCatalog.Mod PickTier(List<ModCatalog.Mod> from, Random random, bool byWeight)
    {
        if (!byWeight) return from[random.Next(from.Count)];
        long total = from.Sum(m => (long)MostWeight(m)), at = random.NextInt64(Math.Max(1, total));
        foreach (var m in from) { at -= MostWeight(m); if (at < 0) return m; }
        return from[^1];
    }

    Item TuningUse(Player player, Item target, Random random, CraftOrbChoices c, int side, string name)
    {
        string what = side == ItemRolls.Prefix ? "prefix" : "suffix";
        if (target.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) { Tell(player, $"{name}: use it on a magic or rare item."); return target; }
        var mods = Game.ItemsFor(player).Mods;
        var open = Tiered(mods, target).Where(t => t.Def.GenerationType == side)
            .Select(t => (t.At, t.Def, Others: t.Tiers.Where(m => m.Hash != t.Def.Hash && (!c.TuningItemLevel || m.Level <= target.ItemLevel)).ToList()))
            .Where(t => t.Others.Count > 0).ToList();
        if (open.Count == 0) { Tell(player, $"{name}: the item has no {what} with another tier it could have."); return target; }
        var (at, def, others) = open[random.Next(open.Count)];
        var picked = PickTier(others, random, c.TuningByWeight);
        var list = target.Mods.ToList();
        list[at] = picked.Roll(ModSection.Explicit, random);
        Tell(player, $"{name}: {def.Name} went {(picked.Level > def.Level ? "up" : "down")} to {picked.Name}.");
        return target with { Mods = list, RequiredLevel = null };
    }

    Item EntropyUse(Player player, Item target, Random random, CraftOrbChoices c)
    {
        if (target.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) { Tell(player, "Shard of Entropy: use it on a magic or rare item."); return target; }
        var mods = Game.ItemsFor(player).Mods;
        var tiered = Tiered(mods, target);
        if (tiered.Count == 0) { Tell(player, "Shard of Entropy: the item has no modifier that comes in tiers."); return target; }
        var list = target.Mods.ToList();
        int up = 0, down = 0;
        foreach (var (at, def, tiers) in tiered)
        {
            var allowed = tiers.Where(m => m.Level <= target.ItemLevel || m.Hash == def.Hash).ToList();
            var picked = allowed[random.Next(allowed.Count)];
            if (picked.Level > def.Level) up++; else if (picked.Level < def.Level) down++;
            list[at] = picked.Roll(ModSection.Explicit, random);
        }
        Tell(player, $"Shard of Entropy: {up} modifier(s) went up, {down} went down{(c.EntropyCorrupts ? "; the item is corrupted" : "")}.");
        return target with { Mods = list, RequiredLevel = null, Corrupted = target.Corrupted || c.EntropyCorrupts };
    }

    Item CullingUse(Player player, Item target, Random random)
    {
        if (target.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) { Tell(player, "Orb of Culling: use it on a magic or rare item."); return target; }
        var mods = Game.ItemsFor(player).Mods;
        var fractured = target.FracturedIndexes();
        // How far below its best tier each modifier is; one without tiers counts as its best.
        var ranked = target.Mods.Select((m, i) => (m, i)).Where(p => p.m.Section == ModSection.Explicit && !fractured.Contains(p.i))
            .Select(p => (p.i, Def: mods.ByHash(p.m.Hash)))
            .Where(p => p.Def is { GenerationType: ItemRolls.Prefix or ItemRolls.Suffix })
            .Select(p => (p.i, Def: p.Def!, Below: TiersOf(mods, p.Def!).Count(t => t.Level > p.Def!.Level))).ToList();
        if (ranked.Count == 0) { Tell(player, "Orb of Culling: the item has no modifier to remove."); return target; }
        int worst = ranked.Max(r => r.Below);
        var lowest = ranked.Where(r => r.Below == worst).ToList();
        var (at, def, _) = lowest[random.Next(lowest.Count)];
        var list = target.Mods.ToList();
        list.RemoveAt(at);
        Tell(player, $"Orb of Culling: removed {def.Name} ({(worst == 0 ? "every modifier was at its best tier" : $"{worst} tier(s) below its best")}).");
        return target with { Mods = list, RequiredLevel = null };
    }

    Item EnshrinementUse(Player player, Item target, Random random, CraftOrbChoices c)
    {
        if (target.Rarity != ItemRarity.Rare) { Tell(player, "Orb of Enshrinement: use it on a rare item."); return target; }
        var mods = Game.ItemsFor(player).Mods;
        int implicits = target.Mods.Count(m => m.Section == ModSection.Implicit);
        if (implicits >= Math.Max(1, c.EnshrinementMostImplicits))
        { Tell(player, $"Orb of Enshrinement: the item already has {implicits} implicit modifiers."); return target; }
        var fractured = target.FracturedIndexes();
        var open = target.Mods.Select((m, i) => (m, i)).Where(p => p.m.Section == ModSection.Explicit && !fractured.Contains(p.i)
            && mods.ByHash(p.m.Hash) is { GenerationType: ItemRolls.Prefix or ItemRolls.Suffix }).ToList();
        if (open.Count == 0) { Tell(player, "Orb of Enshrinement: the item has no prefix or suffix to enshrine."); return target; }
        var (mod, at) = open[random.Next(open.Count)];
        var list = target.Mods.ToList();
        list.RemoveAt(at);
        // After the implicits the item has, before everything else.
        int place = list.FindLastIndex(m => m.Section == ModSection.Implicit) + 1;
        list.Insert(place, mod with { Section = ModSection.Implicit });
        Tell(player, $"Orb of Enshrinement: {mods.ByHash(mod.Hash)!.Name} is now an implicit; its prefix or suffix place is free.");
        return target with { Mods = list };
    }
}
