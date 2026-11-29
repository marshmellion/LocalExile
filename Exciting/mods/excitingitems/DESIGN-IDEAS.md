# Exciting Items: ideas to build

What the owner asked for, sorted from easiest to hardest. "Rarity" is the owner's figure against a Divine Orb
(about 1 in 148,000 normal monsters with Loot Rework's defaults). Every one gets settings.

## Done (1.18.0, 1.19.0)

| Orb | What it does | Rarity |
|---|---|---|
| Flawless Prism | Quality of an item or gem becomes 20-40% | 3 Divines |
| Prefix / Suffix Tuning Orb | Rerolls the tier of one random prefix / suffix (only modifiers that come in tiers) | 4 Divines each |
| Shard of Entropy | Rerolls the tier of every modifier, then corrupts | 10 Divines |
| Orb of Culling | An Annulment that removes the lowest-tier modifier | 30 Divines |
| Orb of Enshrinement | A random prefix or suffix becomes an implicit | about a Hinekora's Lock (100 Divines) |

| Orb of Transposition | A prefix becomes a suffix of its kind and a suffix a prefix of its kind (same tag where there is one, same distance from its best tier) | 5 Divines (mine) |
| Orb of Crystallization | A random modifier leaves a rare for a corrupted jewel; the item shatters under 4 modifiers | 45 Divines |
| Sculptor's Chisel of Delirium | Rare Cluster Jewel: +1 notable (Large up to 4), +3 small passives | 20 Divines (mine) |
| Crucible's Ash | Base type becomes the next one up of its kind | 50 Divines |
| Eldritch Overclock | Eldritch implicits +2 tiers, a curse implicit, one modifier at 200% negative | 30 Divines |

To check in game: a Large Cluster Jewel with 4 notables on the tree; how the client shows a jewel holding a gear
modifier, and negative values. `/exciting orbs [n]` gives n (100) of every orb; a new orb joins it by being in
`CraftOrbNames` (or `OwnOrbIds`).

Also done: this mod's currencies now default to 2-10 times rarer than a Divine.

## Done in 1.20.0 (the medium group)

Orb of Usurpation, Mote of Convergence, Tincture of Severance, Orb of the Twin-Soul, Vial of Symbiosis, Vaal
Resonator, and boss drops (Usurpation and Twin-Soul from endgame bosses, Eldritch Overclock from Eldritch bosses).
Where they differ from the idea as written:

- Vial of Symbiosis: "sealed" is the socket removed. The socket is the last empty one, or the one `/exciting vial n` named.
- Vaal Resonator: an orb, not a socketed Resonator (the server has no fossil crafting to plug into). It spends
  two different Fossils from the inventory and applies their tag weights from the game's own fossil table itself.
- Mote of Convergence: "not build-defining" is a rule, not a hand-made list: only modifiers made of stats that
  ordinary prefixes and suffixes roll too. A block list and an "any modifier" switch are in settings.
- Cartographer's Pendulum's drop sources wait for the Pendulum itself.

## 1. Needs a server change first

- **Gemcutter's Parable** (1 in 25 Divines; the owner wants this one to work no matter what). Corrupts a level
  20 active skill gem and adds a random supportable tag; quality to 0%, mana cost multiplier +130%. Which
  supports apply to a skill is decided inside the server from the skill's own types, with no place for a mod to
  add a type to one gem. Plan: a small server branch that lets a mod add skill types per gem (read from the gem's
  note), then the orb itself is easy. A support that applies only matters where the server's skill uses its stats.

## 2. Hard: new systems

- **Scribe's Chisel** (1 in 60 Divines). A tag lock: the next currency used on the item must roll or touch a
  modifier sharing the tag. Needs a stored lock on the item and a hook into every server currency's pool.
- **Cartographer's Pendulum** (1 in 3 Divines). A rare map's modifiers become extreme downsides and the map
  gets 75-150% more effect of Atlas notables. Needs per-map scaling of Atlas passive effects.
- **Cartographer's Compass of Heresy** (1 in 10-12 Divines). Inverts an allocated Atlas keystone's downside for
  10 maps; monsters are 100% more likely Possessed. One inversion written by hand per keystone.
- **Ink of the Ancestors**. On a tattooed passive: merges the tattoo with the node's +10 attribute, adds a
  random 2% mastery bonus and locks the node for the league. Needs per-node stored bonuses on the passive tree.
- **Blueprint of the Forged** (the owner wants this one even if it takes work). In a Grand Heist Curio Display,
  a non-corrupted unique becomes a player-forged Replica: same base and art, modifiers scrambled into opposite
  or element-shifted equivalents. Needs a table of modifier opposites and the Curio Display interaction.
- **Volatile ("Cursed") ground drops**. Identified 7 or 8 modifier items in corrupted maps (all tier 5 or better
  in T16), a beam and a countdown; 3 minutes to pick up, craft and stabilise with a Divine Orb or it vanishes;
  stabilised items cannot be modified. Needs items over six modifiers, timers that follow the item and a beam.
- **Symbiotic paired drops**. A boss or strongbox drops two linked rares (4 fractured modifiers each) with a
  Resonance bonus while both are worn. Needs a stored link between two items and a worn-together check.

## Also noted

- "Make exciting items even more exciting": open; say which parts (implicits, empowered modifiers, jackpots).
- Radiant Orb still drops at 1 in 400 by default; it was left alone as the mod's main orb.
