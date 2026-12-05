# Quality of Life (private)

> **Compatibility:** LocalExile `0.6.0-beta` through `0.7.1-beta`+ (on the EX-citing Build, 65,000 stacks, price popups, and currency tab additions also activate)  
> **In-Game UI:** Includes an optional **LECE client plugin** (`qol.Client.dll` -> `Client\Mods\qol`) for native in-game buttons & panels, plus an automatic fallback overlay (windowed / borderless windowed mode) and full `/qol` chat commands  
> **Works with:** Exciting Items, Expanded Currencies, and Live Economy (Faustus prices)

The all-in-one Quality of Life suite for mapping, looting, inventory/stash management, price checking, and stacking.

---

## Quick Controls & Commands (`/qol`)

| Action | Default Key | UI Button | Chat Command |
| --- | --- | --- | --- |
| Identify all filter-shown ground items in this map/area | `F4` | **ID loot** | `/qol idground` |
| Vacuum filter-shown loot & gold to your feet | `F5` | **Loot** | `/qol loot` |
| Sort your character inventory | `F6` | **Sort** | `/qol sort` |
| Identify all unidentified items in your inventory | — | **Identify** *(above Sort)* | `/qol id` |
| Smart Deposit All into stash *(stash open)* | `F7` | **Deposit All** | `/qol deposit` |
| Toggle currency pickup price popups | `F8` | **Prices** | `/qol prices [on\|off]` |
| Hide / show fallback overlay | `F9` | — | — |
| Sort the currently open stash tab | — | **Sort Tab** | `/qol sorttab` |
| Identify all unidentified items in the open stash tab | — | **ID stash** | `/qol idtab` |
| Vendor every item in the open stash tab *(press twice)* | — | **Vendor Tab** | `/qol vendor` |
| 3-to-1 upgrade maps in the open Map Tab | — | **Upgrade Maps** | `/qol maps` |
| Toggle automatic ground gold collection into stash | — | — | `/qol autogold [on\|off]` |
| Toggle automatic removal of filter-hidden ground items (except gold) | — | — | `/qol autohide [on\|off]` |
| Toggle automatic pickup & stashing of dropped currency/fragments/scarabs | — | — | `/qol autostash [on\|off]` |
| Open a portal using your PoE Portal keybind without a scroll | *(PoE Portal key)* | — | `/qol portal` |
| Unlock all Crafting Bench recipes for your current league *(aliases: `/qol crafts`, `/qol unlockrecipes`)* | — | — | `/qol recipes` |
| Show QoL mod status and active toggles | — | — | `/qol status` |

---

## Key Features

- **Smart Deposit All:** Routes items in priority order: **Special Tabs** (Currency, Expanded Currencies, Fragments, Essences, Maps, Uniques, Chart Locker...) → **Stash Affinity Tabs** → **Category-Named Tabs** (`Boots`, `Gloves`, `Weapons`, `Armour`, `Jewellery`, `Jewels`, `Flasks`, `Gems`, `Allflame`, or combined like `Boots / Gloves`) → **Current Open Tab**. Keeps Portal & Wisdom Scrolls (`deposit.keep`).
- **Unique Copies Auto-Refill:** Duplicate uniques automatically go into a `Unique Copies` quad tab; pulling the displayed copy out of your Unique Tab moves the next copy right in.
- **One-Click Mass Identify:** Identify all unidentified items in your inventory (**Identify** button above Sort / `/qol id`), in the open stash tab (**Identify Tab** / `/qol idtab`), or all filter-shown unidentified items on the ground across the current map/area (**ID loot** button / `F4` / `/qol idground`).
- **Filter-Aware Loot Vacuum:** Reads your active PoE loot filter from `Documents\My Games\Path of Exile` and only pulls items your filter shows (plus gold).
- **Auto-Collect Gold, Auto-Remove Hidden Loot, & Auto-Stash Currency (all off by default):** Optional hands-free gold collection (`loot.autoCollectGold`), automatic removal of ground items hidden by your active loot filter except gold (`loot.autoRemoveHidden` / `/qol autohide`), and automatic pickup & stashing of dropped currency, fragments, scarabs, essences, fossils, resonators, oils, catalysts, splinters, breachstones, delirium orbs, divination cards, incubators, and vault keys into matching stash tabs (`loot.autoStashCurrency` / `/qol autostash`). Plus free portals using PoE's own Use Portal Scroll keybind.
- **Unlock All Crafting Recipes:** Run `/qol recipes` to permanently unlock every Crafting Bench recipe for your current league and sync it live to the client (no relog required).
- **Live Economy Price Popups:** Displays Chaos/Divine value popups when picking up currency (powered by Live Economy / Faustus rates).
- **65,000 Stack Sizes:** Raises stackable currencies to 65,000 (preserving shard/splinter/divination card stack sizes). Applied on next server start via ContentPatch.

---

## Settings & Keybinds

- Mod settings live in Waypoint's Mods panel (`data/mods/qol.json`).
- Native LECE button positions & keybinds live in `Client\Mods\qol\settings.json`.
- Fallback overlay keybinds live in `overlay/qol-overlay-keys.json`.
