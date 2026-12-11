# This build

Written by the publish step: what `EXile-Testing-Grounds` / `EXile-Release` was made from.

Clean rebuild onto `LocalExile/main` (`2aaaee415`), merging our upstreamed data-driven PRs (`pr1`–`pr4`, `feat/fx-bundle-rule-projection`) and restoring all remaining data-driven rules/formulas and fork features on top.

| Part | Commit |
|---|---|
| LocalExile `main` | `2aaaee415` |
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

### Release updates (2026-12-11)
- Fixed Imperial Gardens / Mercenary trap throw `Unknown object type serialized by server` crash (`MercenaryCompanion.cs` now uses `PlacedObjectPath` & `PlacedObjectStats`).
- Fixed Hideout login `Buffer underflow` crash when storing Filled Coffins by implementing `NecropolisCorpse` 4-byte wire serialization (`InstanceItems.cs` + `InstanceItemsTests.cs`).
- Fixed Twisted Split Personality (*Overclocked Personality*) by evaluating active socketed jewels with path-distance scaling in `RuleSources` and folding post-equipment `AttributeModifiers` (`GrantedSkillRules.cs`, `JewelPathEffects.cs`, `Progression.cs`).
- Defaulted `LECE_DISABLE_OVERLAY=1` in `Exciting/play.cmd` & `scripts/dev/live.ps1` for Vulkan / FPS-cap / GPU stability.
- Added `Exciting/repair-update.cmd` & `repair-update.ps1` and wired `Exciting/update-all.ps1` & `setup.ps1` to download it and direct players there on update errors.
- Bundled `dynamicweather` v0.2.0 (with LECE client half) and `excitingitems` v1.27.17.
