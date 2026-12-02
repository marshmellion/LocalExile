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

## Done in 1.21.0: Gemcutter's Parable

The orb corrupts a level 20 active skill gem, sets quality to 0% and writes its new tag into the gem's note
("Parable: Projectile ..."). The server's local hooks got one more (LocalHooks.SkillTypes, branch `local-hooks`,
and `Claude Stuff\apply-local-hooks.ps1` on the play copy): the gem's extra skill types join the skill's own when
its supports are resolved. The cost goes up 130% through the SkillStats hook. A support that now applies only does
something where the server's version of that skill uses the support's stats.

## Done in 1.22.0: Scribe's Chisel and Volatile items

- Scribe's Chisel: the lock is a line in the item's note. When a currency is used on a locked item the mod asks
  the server for that currency's own result again and again with other seeds (up to 300) and keeps the first one
  that added, removed or rerolled a modifier with the tag. It covers every currency the server handles itself, not
  this mod's own orbs. `/exciting chisel <tag>` picks the tag.
- Volatile items: 1 in 2,000 rare drops in corrupted maps (1 in 100 at first); the time is in the note; a Divine Orb stabilises
  (corrupted, every currency refused). No beam of its own: the Exciting mark gives the filter's beam and sound.
  The countdown is the note plus chat warnings at 60 and 15 seconds.

## Started in 1.23.0: Symbiotic pairs

Two linked rares from unique monsters (1 in 60) and strongboxes (1 in 150); the link and the Resonance's name are
in each item's note. Once a second the mod checks what is worn: with both halves on, half A carries the Resonance
as enchantment modifiers (real stats, so life pools and flask rules follow); with one off they are removed. Twelve
Resonances to start, each a line in settings. Still to do: a drop visual of its own, a line between the two on the
ground, and checking in play which Resonance stats the server honours (Cannot be Frozen is the doubtful one).
Volatile items now default to 1 in 2,000 rare drops.

## Done in 1.24.0: Compass of Heresy and Cartographer's Pendulum

Both go through one new local hook (LocalHooks.MapAtlas, branch `local-hooks`): an Atlas map's tree stats with
the opener's allocated nodes, before the map takes them.

- Compass: the inversion is a line per keystone in settings (the node's stats while inverted); 17 keystones to
  start, those whose downside is a stat of its own. Keystones that are one flag for both sides (Growing Hordes,
  Back to Basics, the league ones) cannot be inverted this way. State per character in
  data/moddata/excitingitems/heresy.json; a map counts once.
- Pendulum: the map carries its percent on a modifier of our own with a stat that shows nothing; the hook adds
  that share of every allocated Notable's stats again. Drops only from level 83+ monsters and the areas in settings.
- To check in play: which inverted stats the server acts on, ("nightmare maps" are the tier 17 maps: 1 in 2 from their unique monsters).

## Done in 1.25.0: Blueprint of the Forged and Ink of the Ancestors

- Blueprint: Twisted Replicas are generated, not written by hand. Each modifier's stats are renamed by the
  variant's swaps (fire to cold to lightning, life and energy shield, attack and spell, armour and evasion,
  attributes) and the game's modifier with exactly those stats takes its place; one modifier is borrowed from
  another unique of the class (flags and multi-stat modifiers, scored by shared theme words); every range is
  widened. The same unique and variant always twist the same way. Its look is a foil effect (the item's
  RelicStyle, a row of RelicItemEffectVariations). The game ships a green-to-purple gradient no foil uses
  (Art/2DArt/Lookup/Gradients/Poison.dds); content/twistedfoil.json adds a foil row for it, on trial on the owner's
  play copy only until the client is seen to accept the longer table. Without the row the Amethyst foil is used. No new name (the note
  says "Twisted Replica of ..."). It drops only inside a Heist and works anywhere.
- Ink: the inked passives are kept per character (data/moddata/excitingitems/ink.json) and their bonuses added
  through GameEvents.Stats while the passive is still allocated and tattooed. There is no hook to refuse a
  refund, so "locked for the league" is not enforced: a refunded passive simply loses the bonus until taken again.
- To check in play: that right-clicking the Ink reaches the mod, that added life and attributes move the pools,
  and how the borrowed modifiers read on real uniques.

## 1. Hard: new systems


## Also noted

- "Make exciting items even more exciting": open; say which parts (implicits, empowered modifiers, jackpots).
- Radiant Orb still drops at 1 in 400 by default; it was left alone as the mod's main orb.
