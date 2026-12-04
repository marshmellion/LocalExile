# Loot Rework (Fused 3.29 Parity Edition — v0.3.0)

> **Needs:** nothing extra (`parity.json` and `cards.json` are bundled alongside `LootRework.cs`).
> **Works with:** Exciting Items and other mods that change drops (its items pass through their changes).
> **Replaces:** mods that reweight the server's own roll (`lootweights`, `currencyloot`, `itemquantity`, `itemrarity`); use this mod's settings instead.

Combines the best of **Loot Rework (v0.2.8)** and **upstream PR #1857** into a single PoE 3.29 parity loot system that works immediately on `0.7.1-beta` and stays forward-compatible without calling deleted server helpers.

## What is fused in v0.3.0

### From Loot Rework (kept & upgraded)
- **Real PoE drop-pool shares** (Weapons 33.2%, Body Armours 13.2%, Helmets 6.6%, Shields 5.9%, Boots 5.1%, Gloves 4.4%, Rings/Belts/Quivers 1.5%, Amulets 0.7%, Wisdom & Portal Scrolls, Currency, Quality Currency, Recovery & Utility Flasks, Tinctures, Skill & Support Gems, Jewels, Heist Equipment).
- **Non-deleting reweighted 3.29 `NoRarity` cuts** (50% magic, 80% rare/unique applied inside the pool sum instead of discarding drops).
- **Experimental 3.30 currency-by-rarity ruleset** (`rules: "3.30"`).
- **All 12 Rare Monster hidden reward modifiers** (8% chance: currency, cards, maps, scarabs, gems, jewels, rings, amulets, utilityFlasks, rarityUp, duplicated, quality).
- **Rogue Exile full gear set guarantee:** Every Rogue Exile always drops at least 1 complete set of gear — a weapon, a shield (for 1H weapons) or quiver (for bows), helmet, boots, gloves, 2 rings, amulet, body armour (and belt, configurable) — with Anarchy scarab transforms (fully linked, fractured, corrupted, duplicated) applied to every piece.
- **Common orb & scroll pile batching** (stack size 2 at L45, 3 at L68, 4 at L78).
- **Area-weighted Divination Cards** (`cards.json`) rolled directly in the main drop pool, with the **8 retired cards** from `parity.json` excluded and `Maelström of Chaos` normalized.
- **Chests & Strongboxes** (Area IIQ/IIR only, never Player IIQ/IIR; corrupted strongboxes untouched; specialty boxes reweighted).
- **Originator-influenced T16 maps** (10% in T16+ maps) and **No-Nightmare-in-Nightmare** guard (T17 maps dropped inside T17 become T16).
- **Heist experimental base guard** (`GroundItemPreparing` converts stray Heist bases dropped outside Heist areas).

### From PR #1857 (fused via `parity.json` + `LootRework.cs`)
- **4-Bucket Modifier Isolation:**
  - **Player bucket** (diminishing returns, with skill kill IIQ/IIR folded *before* DR; never applies to chests, strongboxes, or maps).
  - **Area bucket** (linear).
  - **Monster bucket** (innate rarity + excess boss scaling with soft DR + **Rare per-affix bonus**: `+15% IIQ / +30% IIR` per explicit affix beyond 2, excluding innate rarity mods).
  - **Party bucket** (category split: `+23%` ordinary items/cards [`+53%` Ruthless], **`+100%` currency**, **`+50%` unique chance** per additional player).
- **Soft Concave Unique Taper** above 15% unique chance (asymptote 50%), preventing 100%-unique boss explosions at extreme IIR.
- **104 Restored PoE 3.29 Endgame Bases:** Unblocks `top_tier_base_item_type` (60 armours like *Royal Plate*, *Twilight Regalia*, *Necrotic Armour*), `maraketh` (39 weapons), `atlas_base_type` (in maps only), basic Jewels (`JewelStr/Dex/Int`), and endgame recovery flasks (`FlaskLife11/12`, `FlaskMana11/12`, `FlaskHybrid6`).
- **Unique T0–T5 Parity (`parity.json`):** 1,406 unique tier rows, **665 encounter/boss/league/Fated/corrupted locks**, `min_drop_level` floors (T0 >= L75), `Corrupted == false` exclusion, **category-first pools** with density normalization (Equipment, Recovery Flask ×0.12, Utility Flask ×0.28, Tincture ×0.12, Jewel ×1.0), Ruthless unique weights in `HardMode`, and **natural 1–6 drop sockets** (`catalog.DropSockets`).
- **Recalibrated 3.28/3.29 & Ruthless Currency Weights:** `Alteration > Augmentation`, 3.29 Chromatic nerf, `Chaos:Divine ~50:1`, `Exalted ~3.3× Divine`, `Cartographer's Chisel` with **`IgnoreQuantBonus`** attenuation, plus 29 Ruthless currency weights in `HardMode`.
- **5 Active Global Rare Per-Kill Drops:** *Valdo's Puzzle Box* (L83), *Voidborn Reliquary Key* (L35), *Reflecting Mist* (L68), *Forbidden Tome* (L68), and *Scrying Orb* (L78).
- **Gem Drop Parity:** Natural gem quality roll, 0.15% Exceptional support gems (L38+), 0.05% *Portal* gem tier (L10+), and Ruthless *Uncarved Gemstone* / support-only conversion.
- **Map Parity:** **Map Drop Equity** (`3^(tier-1)` per character in elevated Voidstone quadrants promoting to T16 at `3^15`), **Voidstone Nightmare DR** (`1 / (1 + droppedInArea)`), and **16 non-core unique map exclusions** (*Cortex*, *Distant Memories*, *Doryani's Machinarium*, *The Vinktar Square*, Replicas, *Vaal Temple*, *Untainted Paradise*, *Perandus Manor*, *Beachheads*, *Tower of Ordeals*) with parity-weighted unique map picks.

## Commands
- `/loot on` | `off` — toggle between Loot Rework and the server's loot until restart.
- `/loot sim <kills> [normal|magic|rare|unique] [level]` — simulate kills and report gear rarity, **unique tiers (T0–T5)**, pool breakdown, currency, **global rares**, cards, and rare rewards.
- `/loot stats` | `reset` — inspect or clear your live drop tallies.
- `/loot why` — full 4-bucket breakdown of your last kill (player/area/monster/party multipliers, rare extra affixes, tapered unique %, map drop equity %, and area card share).
