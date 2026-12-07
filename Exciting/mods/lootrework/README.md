# Loot Rework (PR #1857 3.29 Parity Basis)

> **Compatibility:** LocalExile `0.7.1-beta` or newer (standalone — bundles `parity.json` and `cards.json`)  
> **Works with:** Exciting Items and other drop-modifying mods  
> **Replaces:** Standalone reweighting mods (`lootweights`, `currencyloot`, `itemquantity`, `itemrarity`) — use Loot Rework's settings instead

A complete PoE 3.29 parity loot overhaul built directly on LocalExile PR #1857's loot engine (`8%` normal drop chance, `40/4/8/48` kind split, per-monster-rarity chances, non-rarity cuts, strict 4-bucket IIQ/IIR isolation, party listed-items-only scaling, scarab & map isolation, T0–T5 unique parity, 104 restored endgame bases, Map Drop Equity → Gold, 22 calibrated chase cards), plus targeted fixes (Crystal Belt 40× rarer, No-Nightmare-in-T17 guard, Rogue Exile full gear sets, and common orb stack batching).

---

## Highlights

- **PR #1857 Core Pipeline (default `rules = "pr1857"`):** `8%` normal monster drop chance (`7×` magic / `15×` rare / `29.5×` unique), per-rarity base chances (`0.06%/2%/18%` up to `2.5%/45%/35%`), `40%` Currency / `4%` Gems / `8%` Flasks (`55/35/10` Recovery/Utility/Tincture) / `48%` Equipment split, and `NoRarityDropShare` (`50%` magic, `80%` rare/unique cut). Classic `3.29` and experimental `3.30` rules remain selectable in settings.
- **4-Bucket IIQ/IIR & Strict Party/Scarab Isolation:** Separates Player (diminishing returns, never applies to chests/strongboxes/maps/scarabs), Area (linear + Meticulous Appraiser + Zana final IIQ), Monster (excess boss DR + Rare `+15% IIQ / +30% IIR` per extra affix), and Party (living members within 220 cells: `+23%` / `+53%` Ruthless listed items only, `+100%` currency skipping `IgnoreQuantBonus`, `+50%` total unique chance).
- **Unique T0–T5 Parity:** 1,406 unique tier rows, 665 boss/league/corrupted locks, soft concave unique taper (`15%` knee → `50%` asymptote), and natural 1–6 drop sockets.
- **104 Restored 3.29 Endgame Bases (+ Crystal Belt Fix):** Unblocks *Royal Plate*, *Twilight Regalia*, *Necrotic Armour*, Maraketh weapons, Atlas bases (in maps), basic Jewels, and endgame flasks, while keeping Crystal Belt (`BeltAtlas2`) 40× rarer than raw level-decay weight.
- **Map & Card Parity:** PR #1857's `0.35` map drop rate (ignoring Player IIQ), `55/25/11/5/4` geometric spread, Voidstone **Map Drop Equity** (`3^(tier-1)` toward T16 with unpromoted elevated sub-T16s converting to Gold), No-Nightmare-in-T17 guard, 22 hand-calibrated chase cards + 352 3.29 stacked-deck weights, and guaranteed full gear sets on Rogue Exiles.

---

## Commands (`/loot`)

| Command | Description |
| --- | --- |
| `/loot on` · `/loot off` | Toggle Loot Rework on or off until restart to compare against default server loot |
| `/loot sim <kills> [normal\|magic\|rare\|unique] [level]` | Simulate kills and print gear rarity, unique T0–T5 distribution, currency, global rares, cards, and rare rewards |
| `/loot stats` | Display your live session drop tallies |
| `/loot reset` | Reset your live session drop tallies |
| `/loot why` | Print the full 4-bucket IIQ/IIR breakdown of your last kill (player/area/monster/party multipliers, rare affixes, unique %, map equity %, card share) |

---

## Settings

Configured in Waypoint's Mods panel (`data/mods/lootrework.json`): ruleset (`pr1857` / `3.29` / `3.30`), global quantity/rarity/currency/unique/card/map multipliers, Rogue Exile full-set options, and debug logging.
