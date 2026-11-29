# Exciting Items: ideas to build

What the owner asked for, sorted from easiest to hardest. "Rarity" is the owner's figure against a Divine Orb
(about 1 in 148,000 normal monsters with Loot Rework's defaults). Every one gets settings.

## Done (1.18.0)

| Orb | What it does | Rarity |
|---|---|---|
| Flawless Prism | Quality of an item or gem becomes 20-40% | 3 Divines |
| Prefix / Suffix Tuning Orb | Rerolls the tier of one random prefix / suffix (only modifiers that come in tiers) | 4 Divines each |
| Shard of Entropy | Rerolls the tier of every modifier, then corrupts | 10 Divines |
| Orb of Culling | An Annulment that removes the lowest-tier modifier | 30 Divines |
| Orb of Enshrinement | A random prefix or suffix becomes an implicit | about a Hinekora's Lock (100 Divines) |

Also done: this mod's currencies now default to 2-10 times rarer than a Divine.

## 1. Easy: server only, a copied currency row and a use function

- **Orb of Transposition** (the prefix/suffix swap). Picks one prefix and one suffix on a rare and swaps their
  slots. Open question: a modifier's side is part of its definition, so "swap" needs a rule. Plan: each takes the
  other's place in the count (a 3-prefix 2-suffix item stays that way) and is replaced by a modifier of the other
  side from the same tag group at a matching tier.
- **Orb of Crystallization** (1 in 45 Divines). Removes a random modifier from a rare with at least 4 modifiers
  (setting) and makes a corrupted Crimson, Viridian or Cobalt Jewel carrying only that modifier; the item is
  destroyed if fewer than four remain. Needs: placing the jewel in the inventory or at the player's feet.
- **Sculptor's Chisel of Delirium**. A rare Cluster Jewel gains +1 notable (Large up to 4) and +3 small passives.
  Needs a check that the client draws a 4-notable Large Cluster.
- **Crucible's Ash** (1 in 50 Divines). A Normal, Magic or Rare item's base becomes the next base up in its class,
  keeping modifiers, sockets and links; not on influenced, synthesised or fractured items. Needs a base ladder
  per class (same attribute type, next drop level).
- **Eldritch Overclock** (1 in 30 Divines, or 1 in 300 Eldritch bosses). Both Eldritch implicits go up 2 tiers,
  the item gains a curse implicit that cannot be removed, and one modifier flips to 200% negative. The implicit
  tiers are easy; the negative modifier needs values outside a modifier's range to display properly.

## 2. Medium: two items, or a new drop source

- **Orb of Usurpation** (1 in 12 Divines, or 1 in 100 endgame bosses: Shaper, Elder, Sirus). A donor rare is
  destroyed and one of its modifiers lands on a target rare of the same class; on a full item it replaces one and
  the stolen modifier goes up a tier (tier 1 can become Elevated). Two-item use: the Recombinator's way of
  picking a second item can be reused.
- **Mote of Convergence** (about 20 Divines). Destroy a unique to take one of its non-build-defining modifiers
  and put it, fractured, on a rare of the same base class with an open affix. Needs a hand-picked list of
  allowed unique modifiers.
- **Tincture of Severance**. Splits a double-influenced rare: one influence's modifiers move to a blank base of
  the same class in the inventory.
- **Orb of the Twin-Soul** (1 in 200 Divines, or 1 in 1,000 endgame bosses). A mirrored copy of a rare; the
  modifiers are split 3/3 between the two, the remaining values doubled, both corrupted. Doubled values need
  the same out-of-range work as Eldritch Overclock.
- **Vial of Symbiosis** (about 10 Divines). Seals a chosen socket and gives an implicit by its colour (Red +4%
  maximum Life or +15% Armour; Green +4% Spell Suppression or +3% Movement Speed; Blue +4% maximum Energy Shield
  or +10% Mana Regeneration; White +5% all Elemental Resistances). Needs a way to pick the socket (a command or
  the first empty one) and a "sealed" socket the client accepts.
- **Vaal Resonator**. Two fossil sockets, usable on corrupted rares: rerolls by the fossils' rules, then 50% a
  new Vaal implicit, 50% destroyed. Needs the server's Resonator path to accept a new Resonator base.
- **Gemcutter's Parable** (1 in 25 Divines; the owner wants this one to work no matter what). Corrupts a level
  20 active skill gem and adds a random supportable tag; quality to 0%, mana cost multiplier +130%. The server
  decides which supports apply, so the tag itself is doable; showing the new tag on the gem needs a client-side
  text or a note line.
- **Boss drop sources** for the orbs above ("1 in N endgame bosses"), and **Cartographer's Pendulum** dropping
  only in T16, nightmare maps and the Hall of Grandmasters.

## 3. Hard: new systems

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
