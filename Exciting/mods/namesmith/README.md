# Namesmith

> **Needs:** nothing extra for item names and `/rename`. Monster names need the EX-citing Build of LocalExile (github.com/marshmellion/LocalExile, branch `exciting`).  
> **Works with:** any loot filter (a name changes nothing a filter reads).

Names for things.

- **`/rename <name>`**: pick an item up onto your cursor, then type it. The item keeps that name (it is saved with the
  item and goes with it into the stash or a trade). `/rename clear` takes your name off, `/rename random` gives it a
  generated one. The game shows such a name where a rare or unique item's name is; on normal and magic items it may not
  show.
- **Rare items that drop** get a generated name in place of the game's two words: "Edge of Embers", "The Devourer's
  Sundered Eye", "Krayxis's Longblade", "Duskspike Volley". The words fit the kind of item (a bow is not called a blade).
  The name stays when the item is crafted on.
- **Rare monsters** get names too: "Balizar the Heartless", "Judge Oglor the Graveborn", "Saron Doomgnaw", with
  epithets that fit what they are (undead, beasts, demons, constructs, people).
- **`/namesmith item 10`** or **`/namesmith monster 10`** shows names it would make, to try your word lists.

## Your own words: names.json

`names.json` beside the mod holds everything: the patterns (`"{adjective} {noun} of {abstract}"`, with a weight for how
often each is picked) and the word lists. Add, change or remove words and patterns; saving the file reloads the mod.
The lists it ships with make millions of item names and a few million monster names. `tools/make_names.py` writes the
shipped file again.

Tokens for items: `{adjective}`, `{abstract}`, `{being}`, `{noun}` (from `nouns`, by the item's kind; `classes` says
which item classes are which kind), `{compound}` (a `front` word and a `back` word: "Bonewrath"), `{name}` (made of
`start`, `middle` and `end` syllables). For monsters: `{name}`, `{epithet}`, `{title}`, `{compound}`, `{being}`; a
`themes` entry gives monsters whose id holds one of its `match` words epithets of their own (`themeChance` percent of
the time).

## Settings

| Setting | Default | |
|---|---|---|
| `rename.enabled` | on | `/rename` works |
| `rename.maxLength` | 40 | the longest name |
| `rename.rarities` | all four | which items can be renamed |
| `rename.markup` | off | allow `< > { }` (the game's text markup) in a name |
| `items.enabled`, `items.chance` | on, 100% | rare drops get a generated name |
| `items.kinds` | every kind | the kinds of item that do |
| `monsters.enabled`, `monsters.chance` | on, 100% | monsters get a generated name |
| `monsters.rarities` | rare | which monsters (unique: bosses lose their own names) |
| `monsters.friendly` | off | your minions too |
| `monsters.named` | off | replace a name the game gave a monster itself |

Items named before the mod was added keep the game's names; turning the mod off leaves the names it gave.
