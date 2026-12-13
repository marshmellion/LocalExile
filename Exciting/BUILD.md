# This build

Written by the publish step: what `EXile-Testing-Grounds` / `EXile-Release` was made from.

Clean rebuild onto `LocalExile/main` (`e29eb3b72`, merged `2aaaee415..e29eb3b72`), incorporating upstream PRs (incl. `#2085`, `#2086`, `#2087`, `#2092`, `#2094`, plus combat/boss/league/retail parity `#2078`–`#2158`) and preserving all remaining EXile data-driven rules, compiled formulas (`99_exciting_data_driven_full.sql`), and fork features on top.

| Part | Commit |
|---|---|
| LocalExile `main` | `e29eb3b72` |
| `effect-rules-tables` (remaining `fx_*`, `fx_rules`, and compiled formulas via `99_exciting_data_driven_full.sql`) | `30ae2edc2` |
| `modding-api` | `40f31b428` |
| `private-hooks` | `2e939db68` |
| `local-hooks` (Gateway mod hooks & `apply-local-hooks.ps1`) | `6b877ac04` |
| `jewel-allocates` | `edb33c1ea` |
| `keep-auras-on-death` | `40ff1a381` |
| `spectre-spell-hits` | `288310562` |
| `profane-bloom-area` | `007eb21f0` |
| `minion-shot-height` | `3d0b39118` |
| `settlers-map-ores-switch` | `00f73920b` |
| `fix/rain-and-firestorm-visuals` | `f6dc200f2` |
| `feat/heist-full` | `a56d3cddb` |
| `fix/shield-skills-and-combat-stutter` | `1561d79ec` |
| `fix/cost-over-time-mana-reduction` | `2c3cd862b` |
| `fix/skill-toggles-energy-blade-and-bladefall-timing` | `809a6f393` |
| `exciting-kit` | `7de367ae7` |

Published 2026-12-11.

### Merge sync (`LocalExile/main` `2aaaee415` -> `e29eb3b72`)
- Merged upstream PRs `#2078`–`#2158`: Delve (`0x022d`–`0x022f`), Bestiary Blood Altar (`0x021f`/`0x00ef`), Ritual favour/reveal/sound parity, Atlas live `AreaStats`, Settlers global VillageRules & Currency Exchange, Delirium/Ultimatum/Blight/Expedition/Harvest/Sanctum/Mercenary/King in the Mists/Shaper Guardian parity, Unique FlavourText HASH16, `AddInventory` & Animated Guardian (`row 24`), `HinekoraExplosionRadius`/`HinekoraFirePercent`, LECE server support, and merged `fx_*` PRs (`#2085`/`#2086`/`#2087`/`#2092`/`#2094`).
- Preserved EXile's full data-driven catalog (`sql/updates/pending_world/99_exciting_data_driven_full.sql`, idempotent `INSERT OR IGNORE` over upstream's `sql/updates/world/` migrations), reliquary vault tables, Heist contracts/reveals/Trinket slot, explosion fixes & area scaling, `CostOverTime`, Twisted Split Personality, `NecropolisCorpse`, and `Exciting` repair/updater scripts.
- Added automatic legacy `world.db` schema reset in `SqlUpdater.cs`, `Exciting/setup.ps1`, and `Exciting/repair-update.ps1` for pre-merge installs that recorded `updates/pending_world/01_fx_tables_and_rules.sql`, and disabled redundant `curse_vulnerability_on_hit_chance` (`enabled = 0`) now handled natively in `ClassicUniquesRound5Mechanics.cs`.

### Release updates (2026-12-11)
- Fixed Imperial Gardens / Mercenary trap throw `Unknown object type serialized by server` crash (`MercenaryCompanion.cs` now uses `PlacedObjectPath` & `PlacedObjectStats`).
- Fixed Hideout login `Buffer underflow` crash when storing Filled Coffins by implementing `NecropolisCorpse` 4-byte wire serialization (`InstanceItems.cs` + `InstanceItemsTests.cs`).
- Fixed Twisted Split Personality (*Overclocked Personality*) by evaluating active socketed jewels with path-distance scaling in `RuleSources` and folding post-equipment `AttributeModifiers` (`GrantedSkillRules.cs`, `JewelPathEffects.cs`, `Progression.cs`).
- Re-enabled LECE ImGui overlay by default in `Exciting/play.cmd` & `scripts/dev/live.ps1` (set `LECE_DISABLE_OVERLAY=1` manually if Vulkan/FPS-cap GPU issues occur).
- Added `Exciting/repair-update.cmd` & `repair-update.ps1` and wired `Exciting/update-all.ps1` & `setup.ps1` to download it and direct players there on update errors.
- Fixed Twisted Split Personality (*Overclocked Personality*) standing attribute requirements for gear/gems, flask effect scaling corrupting Twisted FX selector IDs, `GainStandingStats` rebuilding `player.Pools` for all standing stats, and dynamic standing rule value refresh.
- Fixed allied mercenary collision (`6db028b9a`).
- Bundled `dynamicweather` v0.2.0 (with LECE client half) and `excitingitems` v1.27.18.
