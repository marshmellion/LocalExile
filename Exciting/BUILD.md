# This build

Written by the publish step: what `EXile-Testing-Grounds` / `EXile-Release` was made from.

Clean rebuild onto `LocalExile/main` (`f03612f89`, rebuilt from `backup/play-2026-12-13` `d8f48e012`), incorporating upstream commits through `f03612f89` plus rebased effect-rules PRs (`#2232`, `#2233`, `#2234`) and preserving all EXile data-driven rules, compiled formulas (`99_exciting_data_driven_full.sql`), Reliquary Vaults (`99zg`, `99zj`), mod hooks, and fork features/fixes on top while dropping superseded legacy custom files (`feat/heist-full` and removed duplicate combat effect files).

| Part | Commit |
|---|---|
| LocalExile `main` | `f03612f89` |
| PR #2234 (`feat/fx-wired-map-proxy-and-unique-combat`) | `c03b8be5a` |
| PR #2233 (`feat/fx-wired-notables-masteries-and-uniques`) | `913f226fa` |
| PR #2232 (`feat/fx-wired-content-and-combat-formulas`, merge `d734fb1bd`) | `9851f5e17` |
| Previous `play` backup | `d8f48e012` (`backup/play-2026-12-13`) |
| Rebuilt `play` fork base (`Exciting/`, SQL, standalone files, patched hooks, & compatibility fixes) | `c0f5b9ec8` (plus `226e1d75c` legacy `heist_contract` save migration) |

Published 2026-12-13.

### Clean rebuild sync (`LocalExile/main` `e29eb3b72` -> `f03612f89`, 2026-12-13)
- Rebased `play` cleanly onto `origin/main` (`f03612f89`) and merged PRs [#2234](https://github.com/LocalExile/LocalExile/pull/2234), [#2233](https://github.com/LocalExile/LocalExile/pull/2233), and [#2232](https://github.com/LocalExile/LocalExile/pull/2232).
- Dropped superseded legacy fork files that were replaced upstream or by the PRs (`ItemHeistContract.cs`, `MasteryAndEldritchEffects.cs`, `MasteryAndLifeEffects.cs`, `PassiveAndAtlasFormulas.cs`, `UniqueTriggerAndAuraEffects.cs`, and old `feat/heist-full` overrides where upstream Heist contracts/blueprints/caches replaced them).
- Preserved all EXile SQL migrations (`99_exciting_data_driven_full.sql`, `99b_exciting_fork_settings.sql`, `99zg_reliquary_vaults.sql`, `99zj_reliquary_weights_and_rates.sql`), `SqlUpdater` legacy schema reset, `ModScaling` & `GameEvents` mod hooks (incl. `RegisterLeagueModOverride` / `IsLeagueModAllowed`), `JewelAllocatedPassives` & Twisted *Overclocked Personality* (`StandingAttributeInputs` / attribute requirements / path-distance jewels), `PhreciaNodeStats`, `SocketCountItemStats`, `TwoHandedInOffHand` / `IgnoreHandRules`, `KeepAurasOnDeath`, `EnergyBladeRemembered`, `NecropolisCorpse`, `ProfaneBloomScales` / `KillExplosions` enhancements, `ShieldShatteredActive` / `ShieldCharge`, `Temporal Rift` / `AuraCatalog` / `BuffRows` art, and `Exciting` kit + `ContentPatch`.
- Migrated legacy EXile `heist_contract` item data (`items.heist_contract` SQLite column and JSON `"HeistContract"` payloads) seamlessly into `ContentData["HeistContract"]` on load (`CharacterSaves.cs` & `SaveRows.cs`, `226e1d75c`).
- Added mod binary/source compatibility bridges (`PlayerMinions.Output` 19-parameter overload for `phreciaascendancies`, public `EffectRules.Enabled` compatibility property for `eventwatch`) so all 38 installed mods in `Mods/Binaries/` and `Mods/Source/endlessstrand` compile and resolve against the rebuilt server.

### Previous merge sync & release notes (2026-12-11, carried forward where applicable)
- Preserved EXile fixes from the prior sync: Imperial Gardens / Mercenary `PlacedObjectPath` crash fix, Hideout `NecropolisCorpse` 4-byte wire fix, Overclocked Personality / standing attribute requirements, `repair-update.ps1`, `dynamicweather` & `excitingitems` support, and LECE overlay toggle in `play.cmd` & `live.ps1`.
