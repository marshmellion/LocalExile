# LocalExile: the EX-citing Build

This is [LocalExile](https://github.com/LocalExile/LocalExile) (a local server for the Path of Exile 3.29.3 client) with
the parts that are not in LocalExile's main yet, so that **Exciting Items** and our other mods work completely:

- **The effect rules engine**: item, flask and unique lines that do something through table rows (the custom implicits,
  legacy uniques and many unique lines need it).
- **Modding hooks**: currency used on items, chest drops, level requirements, cosmetics, minion kills, gem stats...
- **Content in the client**: new currency with its own art (Defiled Vaal Orb, Krangle Orb, Limit Break Orb, Radiant
  Orb, Sealed Cosmetic, Cosmetic Cache), new implicit texts, larger stacks, pickup popups, a sun beside exciting items.
  Each start puts it into your copy of the client (`Client\`): our own bundle beside the game's files and an updated
  file index (the original is kept and comes back with `restore`). Your own install is never touched.
- **The mods**: Exciting Items, Cosmetic Drops, Body Auras, Namesmith, Quality of Life (with its panels inside the game),
  Harvest Crafts and Minion Unnerf. More of our mods, and what each one needs: https://github.com/marshmellion/EXile-Mods-Repository

Everything runs on your own computer. You need your own copy of the game.

## The easy way: the guided install

1. Open https://github.com/marshmellion/LocalExile/blob/EXile-Release/Exciting/install.cmd and click the **download** button
   (the arrow at the top right of the file, "Download raw file").
2. Double-click the downloaded **`install.cmd`** (if Windows says it protected your PC: **More info**, then **Run anyway**).
3. Do what it says. It checks each program you need and opens its download page when one is missing, downloads this
   build, walks you through getting the 3.29.3d client from your own Steam account, sets everything up, explains
   Waypoint, and starts the game. Stopped halfway? Run it again: it skips what is done.
   Have some of it already? It lists its six steps first and you can start at any of them. It also finds a 3.29.3d
   client already on your PC (and offers to move or copy it instead of downloading), and can turn a LocalExile you
   installed from Git (Waypoint's "Source code" install) into this build, keeping your characters.

## Keeping it up to date: `update-all.cmd`

Every so often (or when we post an update), close the game and the servers and double-click
**`Exciting\update-all.cmd`** in your install. It updates everything at once:

- **this build**: LocalExile with our changes, and the mods that come with it (Exciting Items, Cosmetic Drops, Body
  Auras, Quality of Life, Harvest Crafts, Minion Unnerf);
- **every other mod you added** from [our mods repository](https://github.com/marshmellion/EXile-Mods-Repository) (for
  example State Control, or one you installed through Waypoint), whenever the repository has a newer version.

Your characters, accounts, keys and mod settings are never touched. It keeps you on the build you chose (released or
testing, see [The testing build](#the-testing-build)).

The rest of this page is the same thing by hand, and what to do when something goes wrong.

## With Waypoint

[Waypoint](https://github.com/LocalExile/Waypoint/releases) is LocalExile's launcher (it needs the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)). After the install above:

1. In Waypoint choose **Add a folder you already have...** and pick your install folder (Waypoint then shows the
   `EXile-Release` branch's updates under Versions).
2. Start and stop the game with Waypoint's buttons; **Mods** has every mod's settings.
3. To get more of our mods: **Mods** -> **Browse** -> the **...** menu -> **Add repository**, paste
   `https://github.com/marshmellion/EXile-Mods-Repository`, and accept the warning that it is not the official list. Each
   mod's description starts with what it needs ("Needs the EX-citing Build" means this install).

## What you need

| | Why | How to check |
|---|---|---|
| Windows 10 or 11, about 60 GB free | the client is about 45 GB | |
| [Git](https://git-scm.com/download/win) | gets this build and its updates | `git --version` |
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | builds and runs the servers | `dotnet --list-sdks` shows `10.x` |
| [Node.js](https://nodejs.org) (LTS) | unpacks the game's files | `node --version` |
| Path of Exile in your Steam library (free) | `get-client.cmd` downloads version 3.29.3d from it | |
| [Python 3](https://www.python.org/downloads/windows/) (optional, tick "Add python.exe to PATH") | makes Body Auras' effects from your client (add Pillow `py -m pip install pillow` only if using the optional local orb recolour script) | `py --version` |

Install the three programs with their installers (defaults are fine), then open a new PowerShell window.

### Getting the 3.29.3d client

LocalExile runs only the client versions it knows (3.29.3c and 3.29.3d); your normal Steam install is newer.
**`Exciting\get-client.cmd`** (after step 1 of Install below; the guided install runs it for you) gets the right one:

1. If Path of Exile is not in your Steam library yet, click **Play Game** on its
   [Steam page](https://store.steampowered.com/app/238960/Path_of_Exile/) (it is free).
2. Double-click `Exciting\get-client.cmd` and press Enter to download into the install's `Client\` folder. It fetches
   [DepotDownloader](https://github.com/SteamRE/DepotDownloader) by itself, asks your Steam account name, and
   DepotDownloader asks your password and Steam Guard code (they go to Steam only).
3. Wait for about 45 GB. It checks that the result is exactly 3.29.3d. If it stops, run it again: it carries on.

## Install

1. Open PowerShell in the folder where you want the game (for example `D:\Games`) and run:

   ```powershell
   git clone -b EXile-Release https://github.com/marshmellion/LocalExile.git LocalExile-Exciting
   ```

2. Open the new `LocalExile-Exciting` folder and double-click **`Exciting\setup.cmd`**. It:
   - checks Git, .NET and Node, and prepares the file unpacker (`Tools\ooz`);
   - asks for your 3.29.3d client folder and copies it into `Client\` (your own install is only read);
   - makes your own login keys and a patched copy of the client that trusts them (`Client\Game.patched.exe`);
   - copies the mods into `Mods\Binaries\` (Exciting Items ships original orb art out of the box; `Exciting\client-art.ps1` only runs an optional local orb override if present);
   - offers to make your login account.

3. Double-click **`Exciting\play.cmd`** (**`Exciting\stop.cmd`** stops the game and the servers). The first start builds the servers and the game data (a few minutes), puts the
   mods' content into the game, and opens the game. Log in with the account from step 2. With Python, the second start
   also makes the Body Auras (they read the game data the first start made).

To make another account later:

```powershell
"your-password" | dotnet run --project src\GameServer.Auth -c Release -- register yourname
```

## More mods: `add-mod.cmd`

Double-click **`Exciting\add-mod.cmd`**: it lists every mod of [our mods repository](https://github.com/marshmellion/EXile-Mods-Repository)
with what it does; type the one you want (its id, the first column), then restart the servers. `update-all.cmd` keeps it
up to date from then on. For example **State Control** (`statecontrol`): `/state organise_stash confirm` sorts your
stash into themed, coloured folders with a tab per item kind, which Quality of Life's Deposit all then fills.

## The testing build (EXile Testing Grounds)

New things go to **EXile Testing Grounds** first (the branch `EXile-Testing-Grounds`) and become **EXile Release** (`EXile-Release`)
once they have been played for a while. To try them early, close the game and the servers and double-click
**`Exciting\use-testing.cmd`**; **`Exciting\use-release.cmd`** goes back. `update.cmd` keeps you on the one you chose
(in Waypoint, Versions shows both branches). Expect bugs there, and back up `data\` first: a character played on the
testing build may use things the released build does not know yet. A new install straight on the testing build:
`install.cmd -Testing`.

## Update

Close the game and the servers, then double-click **`Exciting\update-all.cmd`**. It gets the newest build (`git pull`),
installs its mods again, and updates every other mod you added from
[our mods repository](https://github.com/marshmellion/EXile-Mods-Repository) to its newest version (`update.cmd` does only
the first two). Your characters, accounts, keys and mod settings stay (they are in `data\`).

## Playing

- **Mod settings**: every mod has its settings in `Mods\Binaries\<mod>\settings.json` (names, defaults and ranges); your
  own values are kept in `data\mods\<mod>.json`. In game, `/mod` lists the mods and why any did not load.
- **Quality of Life**: its overlay window (started with the servers) has the buttons (Loot, Sort, Prices, and on the
  stash Deposit all, Vendor tab, Sort tab, Upgrade maps) and the keys F5 loot, F6 sort, F7 deposit all, F8 price lines,
  F9 hide, F10 alternate quality gems. `/qol` does the same by chat.
- **The in-game buttons (LECE)**: setup installs [LECE 1.2.4](https://github.com/LocalExile/LocalExile-ClientExtender)
  (the LocalExile Client Extender, the same one Waypoint installs) and the QoL buttons and panels inside the game
  (Loot, Sort, Deposit all, Sort tab, prices, the gem and Harvest panels). Client mods live in `Client\Mods\<id>\`
  (older builds used `Mods\Client\`: setup moves them and keeps their settings). `Exciting\setup.cmd -NoLece` turns
  them off (updates keep it off), `-Lece` on again. Their places and sizes: `Client\Mods\qol\settings.json`
  ("buttons").
- **Exciting Items**: `/exciting` lists its commands. Its README is in `Mods\Binaries\excitingitems\README.md`. All 27 custom orbs ship with 100% original custom icons; if you prefer client-recoloured orb art built locally from your own client's `.dds` textures (via Python + Pillow), use [`tools/generators/excitingitems/make_orb_art.py`](https://github.com/marshmellion/EXile-Mods-Repository/blob/main/tools/generators/excitingitems/make_orb_art.py) in the mods repository.

## When something goes wrong

| What you see | What to do |
|---|---|
| "Deserialised a mod that we don't recognise" | The client has no content yet: read `logs\content-patch.log` (the content step of `play.cmd`) |
| New currency shows as a plain or missing item | The same: `logs\content-patch.log` |
| No buttons inside the game (only the overlay window) | Run `Exciting\setup.cmd -Lece` (they need the 3.29.3d client) |
| The game closes at start | Run `Exciting\setup.cmd -NoLece` (the in-game buttons off) and tell us (log: `Client\nativemods-shim.log`) |
| A mod does not load | `/mod` in game, and `logs\live-gateway.log` |
| Waypoint's Stop says "nothing was running" but the servers run | Waypoint has another LocalExile folder chosen (top left): pick this install there (**Add a folder you already have...** once), or double-click `Exciting\stop.cmd` |
| `Game.patched.exe` disappears | Your antivirus removed it (a patched executable): allow it, then run `setup.cmd` again |
| `setup.cmd` or `update.cmd` stops with a red line | It says what is missing; fix that and run it again (each step is safe to repeat) |
| `update-all.cmd` fails with `You changed these files of the checkout` / `Put them back first` or git pull errors | Close the game and servers, download [`Exciting/repair-update.cmd`](https://github.com/marshmellion/LocalExile/blob/EXile-Release/Exciting/repair-update.cmd) (or run `Exciting\repair-update.cmd` in your install), and double-click it — it fixes the build files automatically without touching your characters, accounts, client, or mod settings |
| `view fx_stats already exists` or a `world.db` SQL error (after switching from normal LocalExile) | Close the game and servers, delete `data\world.db` (and `world.db-wal` / `world.db-shm` if present), and start again; `world.db` is rebuilt from `sql\` and your accounts/characters stay |
| No Body Auras in the cosmetics | Python was missing: install it, run `setup.cmd`, then start twice |
| Anything else | LocalExile's own guide: `Agents\GettingStarted.md` |

To take the content out of your client copy: `dotnet run --project tools\ContentPatch -c Release -- restore`.
To remove LECE completely: delete `Client\version.dll`, `Client\LocalExile.ClientHost.dll`,
`Client\nativemods-host\` and `Client\Mods\`.

## What this build is made of

The branch `EXile-Release` of https://github.com/marshmellion/LocalExile is LocalExile's main (at the commit in
`Exciting\BUILD.md`) with these branches merged in, kept up to date by its maintainer:

| Branch | What it adds |
|---|---|
| `effect-rules-tables` | the effect rules engine and its tables |
| `modding-api` | modding hooks, the content patcher (standalone and Steam clients) |
| `private-hooks` | more modding hooks (hand rules, gem stats, minion kills, spell repeats, monster names, ...) |
| `local-hooks` | the hand-overs Legacy Restored uses (supports, skill stats, currency use, Imprint items) |
| `jewel-allocates` | jewels that "Allocate" a passive grant it while socketed |
| `piety-crash-fix` | fixes for two client crashes (Tempest Shield, Piety's retreat) |
| `le-trade-patch` | what the LE.trade bridge needs (abyssal sockets in item specs, the trade panel) |
| (picked from LocalExile main) | you walk through your own minions and totems, as in the game; monsters still bump into them (the minion bit of the client's team field) |
| `exciting-kit` | this folder: the setup scripts, the mods, LECE (the in-game buttons) and these docs |

Licenses: LocalExile is GNU GPL v2; LECE's license and source are in its repository (`Exciting\lece\SOURCE.md` says
which build). LocalExile is not affiliated with or endorsed by Grinding Gear Games, and is for local play only.
