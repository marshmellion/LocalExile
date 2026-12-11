# EX-citing Build of LocalExile: sets up (or updates) this checkout to play.
#   setup.cmd            first time, and whenever you like: checks what you need, copies your client, makes your
#                        login keys and patched client, installs the mods and the in-game buttons (LECE, the LocalExile
#                        Client Extender; off with -NoLece, which is remembered; -Lece turns them on again)
#   update.cmd           pulls the newest build first (git pull), then does the same
#   update-all.cmd       update.cmd, then every other installed mod our mods repository has newer (update-all.ps1)
#   use-testing.cmd      switches to EXile Testing Grounds (branch EXile-Testing-Grounds: what is being tried before a release)
#   use-release.cmd      switches back to EXile Release (branch EXile-Release)
# The mods' client content (new items' art and text) goes into Client\ when the game starts (scripts\dev\live.ps1).
# Safe to run again: each step does nothing when it is already done. Nothing outside this folder is changed.
param([switch]$Update, [string]$ClientSource = '', [Alias('Lece')][switch]$NativeMods, [Alias('NoLece')][switch]$NoNativeMods, [ValidateSet('', 'EXile-Release', 'EXile-Testing-Grounds', 'exciting', 'exciting-testing')][string]$Branch = '')

$ErrorActionPreference = 'Stop'
$kit = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Split-Path -Parent $kit
Set-Location $repo

function Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }
function Ok([string]$text) { Write-Host "   $text" -ForegroundColor Green }
function Note([string]$text) { Write-Host "   $text" }
function Fail([string]$text) { Write-Host ''; Write-Host $text -ForegroundColor Red; exit 1 }
function Has([string]$command) { return [bool](Get-Command $command -ErrorAction SilentlyContinue) }
# Windows PowerShell 5.1 turns a program's error output into a script-stopping error when it is redirected and
# $ErrorActionPreference is Stop: these run a program with its error output dropped (Quiet) or kept as text (WithErrors).
function Quiet([scriptblock]$Command) { $ErrorActionPreference = 'Continue'; & $Command 2>$null }
function WithErrors([scriptblock]$Command) { $ErrorActionPreference = 'Continue'; & $Command 2>&1 | ForEach-Object { "$_" } }

# The 3.29.3d client the in-game buttons are made for (PathOfExileSteam.exe and PathOfExile.exe are the same file).
$build3293d = 'E9BA3D31C4D922E1826EF01D02FD22178A001B29E17264B68FC2446EFD41F53D'

Step 'Checking that the game and the servers are closed'
if (Get-Process -Name 'Game.patched' -ErrorAction SilentlyContinue) { Fail 'The game is running: close it, then run this again.' }
if (Get-Process -Name 'GameServer.Gateway', 'GameServer.Auth', 'GameServer.Patch' -ErrorAction SilentlyContinue) { Fail 'The servers are running: stop them (close their windows or Waypoint''s Stop), then run this again.' }
Ok 'closed'

Step 'Checking the programs you need'
if (-not (Has 'git')) { Fail 'Git is missing: install it from https://git-scm.com/download/win, then run this again.' }
if (-not (Has 'dotnet')) { Fail '.NET is missing: install the .NET 10 SDK from https://dotnet.microsoft.com/download, then run this again.' }
$sdks = @(Quiet { dotnet --list-sdks } | Where-Object { $_ -match '^10\.' })
if ($sdks.Count -eq 0) { Fail 'The .NET 10 SDK is missing (dotnet --list-sdks shows no 10.x): install it from https://dotnet.microsoft.com/download.' }
if (-not (Has 'node')) { Fail 'Node.js is missing: install it from https://nodejs.org (the LTS version), then run this again.' }
Ok "git, .NET $(($sdks[-1] -split ' ')[0]), Node $(& node --version)"
if (-not ((Has 'py') -or (Has 'python'))) { Note 'Python 3 not found (optional: Body Auras and the new orbs'' art need it): https://www.python.org/downloads/windows/' }

if ($Branch) { $Update = $true }
if ($Update) {
    Step 'Getting the newest build'
    $repairCmd = Join-Path $kit 'repair-update.cmd'
    $dirty = @(& git status --porcelain --untracked-files=no)
    if ($dirty.Count -gt 0) {
        $autoClean = @($dirty | Where-Object { $_ -match '^..\s(sql/updates/|Exciting/repair-update\.(cmd|ps1)$)' })
        if ($autoClean.Count -eq $dirty.Count) {
            Quiet { git reset -q HEAD -- sql/updates } | Out-Null
            Quiet { git checkout -- sql/updates } | Out-Null
            Quiet { git reset -q HEAD -- Exciting/repair-update.cmd Exciting/repair-update.ps1 } | Out-Null
            Quiet { git checkout -- Exciting/repair-update.cmd Exciting/repair-update.ps1 } | Out-Null
            $dirty = @(& git status --porcelain --untracked-files=no)
            if ($dirty.Count -eq 0) { Note 'Restored outdated sql/updates/ files before updating.' }
        }
    }
    if ($dirty.Count -gt 0) {
        Note 'You changed these files of the checkout:'
        $dirty | ForEach-Object { Note "  $_" }
        Fail "Update stopped. Double-click this file to repair and update automatically: $repairCmd`n(Your characters, accounts, Client and mod settings stay untouched.)"
    }
    $currentBranch = (& git rev-parse --abbrev-ref HEAD).Trim()
    $targetBranch = if ($Branch) { $Branch } else { $currentBranch }
    $remote = ("$(Quiet { git config "branch.$currentBranch.remote" })").Trim()
    if (-not $remote) { $remote = 'origin' }
    & git fetch $remote $targetBranch
    if ($LASTEXITCODE -ne 0) { Fail "Getting the branch $targetBranch failed: read what git printed above. If it keeps failing, double-click: $repairCmd" }
    if ($Branch -and $Branch -ne $currentBranch) {
        # The remote the current branch follows: origin for a clone of our fork, exciting for a LocalExile install the guided
        # install turned into the EX-citing Build.
        Quiet { git switch $Branch }
        if ($LASTEXITCODE -ne 0) { & git switch -c $Branch --track "$remote/$Branch" }
        if ($LASTEXITCODE -ne 0) { Fail "Switching to $Branch failed: read what git printed above, or double-click: $repairCmd" }
        Ok "now on $(if ($Branch -in 'EXile-Release', 'exciting') { 'EXile Release' } else { 'EXile Testing Grounds' }) ($Branch)"
    }
    Quiet { git merge --ff-only FETCH_HEAD } | Out-Null
    if ($LASTEXITCODE -ne 0) {
        if ($targetBranch -in 'EXile-Release', 'EXile-Testing-Grounds', 'exciting', 'exciting-testing') {
            Note 'Release branch history was rebuilt onto a newer LocalExile base: aligning checkout to the new build (your characters, accounts, client and mod settings stay untouched)...'
            & git reset --hard FETCH_HEAD
            if ($LASTEXITCODE -ne 0) { Fail "Aligning checkout failed. Double-click this file to repair and update automatically: $repairCmd" }
        }
        else {
            Fail "git pull failed: read what git printed above, or double-click: $repairCmd"
        }
    }
    Ok "now at $(& git log -1 --format='%h, %cd' --date=short)"
}

if (Test-Path 'data\world.db') {
    $hasRebuiltMarker = $false
    $hasMergedRulesMarker = $false
    $hasTable = $false
    foreach ($dbFile in @('data\world.db', 'data\world.db-wal')) {
        if (-not (Test-Path $dbFile)) { continue }
        $raw = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Resolve-Path $dbFile).Path))
        if ($raw.Contains('updates/pending_world/99_exciting_data_driven_full.sql')) { $hasRebuiltMarker = $true }
        if ($raw.Contains('updates/world/2026_12_11_022446_fx_tables_and_rules.sql')) { $hasMergedRulesMarker = $true }
        if ($raw.Contains('CREATE TABLE fx_stats')) { $hasTable = $true }
    }
    if (-not ($hasRebuiltMarker -and $hasMergedRulesMarker -and $hasTable)) {
        Step 'Resetting data\world.db for the EX-citing Build'
        foreach ($dbFile in @('data\world.db', 'data\world.db-wal', 'data\world.db-shm')) {
            if (Test-Path $dbFile) { Remove-Item $dbFile -Force }
        }
        Ok 'removed outdated world.db so the Gateway rebuilds it cleanly (accounts and characters untouched)'
    }
}

Step 'The decompressor for the game files (Tools\ooz)'
if (-not (Test-Path 'Tools\ooz\node_modules\ooz-wasm')) {
    Push-Location 'Tools\ooz'
    try { & npm install --no-audit --no-fund } finally { Pop-Location }
    if (-not (Test-Path 'Tools\ooz\node_modules\ooz-wasm')) { Fail 'npm install in Tools\ooz failed: read what it printed above.' }
}
Ok 'ready'

Step 'Your game client (Client\)'
$steam = Test-Path 'Client\Bundles2\_.index.bin'
$standalone = Test-Path 'Client\Content.ggpk'
if (-not $steam -and -not $standalone) {
    $source = $ClientSource
    if (-not $source) {
        Note 'This needs a copy of your Path of Exile 3.29.3d client (Steam layout: PathOfExileSteam.exe and a Bundles2 folder).'
        Note 'README.md says how to get one. Your own install is only read, never changed.'
        $source = Read-Host '   Folder of the client to copy'
    }
    $source = $source.Trim('"', ' ')
    if (-not (Test-Path (Join-Path $source 'Bundles2\_.index.bin')) -and -not (Test-Path (Join-Path $source 'Content.ggpk'))) {
        Fail "$source holds neither Bundles2\_.index.bin (Steam) nor Content.ggpk (standalone): that is not a Path of Exile folder."
    }
    Note 'Copying it (a few minutes for about 70 GB) ...'
    & robocopy $source 'Client' /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Fail "Copying the client failed (robocopy code $LASTEXITCODE)." }
    $steam = Test-Path 'Client\Bundles2\_.index.bin'
}
$exe = if (Test-Path 'Client\PathOfExileSteam.exe') { 'Client\PathOfExileSteam.exe' } elseif (Test-Path 'Client\PathOfExile.exe') { 'Client\PathOfExile.exe' } else { '' }
if (-not $exe) { Fail 'Client\ has no PathOfExileSteam.exe or PathOfExile.exe.' }
$copyExe = -not (Test-Path 'Client\Game.exe')
if (-not $copyExe) { $copyExe = (Get-FileHash $exe).Hash -ne (Get-FileHash 'Client\Game.exe').Hash }
if ($copyExe) { Copy-Item $exe 'Client\Game.exe' -Force; Note "Client\Game.exe is now a copy of $(Split-Path -Leaf $exe)" }
$is3293d = (Get-FileHash 'Client\Game.exe').Hash -eq $build3293d
if ($is3293d) { Ok "3.29.3d$(if ($steam) { ' (Steam layout)' } else { ' (standalone)' })" } else { Note 'not 3.29.3d: LocalExile may still run it (it says so at the next step), but the in-game buttons (LECE) need 3.29.3d' }

Step 'Your login keys and the patched client'
# A client started on its own (Game.patched.exe, not play.cmd) can leave a small Content.ggpk beside the Steam layout's
# Bundles2\. The patched copy would then be made for a Content.ggpk: it writes that file again and shows
# "Disconnected from patching server". So the small file is moved aside and the copy is made again.
$leftover = 'Client\Content.ggpk'
if ($steam -and (Test-Path $leftover) -and (Get-Item $leftover).Length -lt 1GB) {
    $aside = "$leftover.leftover-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
    try { Move-Item $leftover $aside -ErrorAction Stop } catch { Fail "Client\Content.ggpk is a leftover and could not be moved aside: close the game, then run this again. ($($_.Exception.Message))" }
    Note "moved a leftover Client\Content.ggpk aside (your game files are Client\Bundles2): $(Split-Path $aside -Leaf)"
    Remove-Item 'Client\Game.patched.exe' -Force -ErrorAction SilentlyContinue
}
if (-not (Test-Path 'data\login-keys.json')) {
    & dotnet run --project src\GameServer.Auth -c Release -- keygen Client\Game.exe
    if ($LASTEXITCODE -ne 0) { Fail 'Making the login keys failed: read what it printed above.' }
}
$patch = -not (Test-Path 'Client\Game.patched.exe')
if (-not $patch) { $patch = (Get-Item 'Client\Game.exe').LastWriteTimeUtc -gt (Get-Item 'Client\Game.patched.exe').LastWriteTimeUtc }
# A patched copy made with other keys (a client copied from another install, or keys made again) cannot log in: check it.
if (-not $patch) {
    Quiet { dotnet run --project src\GameServer.Auth -c Release -- verify-patch Client\Game.patched.exe data\login-keys.json } | Out-Null   # its complaint is expected here
    if ($LASTEXITCODE -ne 0) { Note 'Client\Game.patched.exe does not fit your login keys or your game files (made by another install, or for a Content.ggpk): making it again'; $patch = $true }
}
if ($patch) {
    & dotnet run --project src\GameServer.Auth -c Release -- patch Client\Game.exe Client\Game.patched.exe
    if ($LASTEXITCODE -ne 0) { Fail 'Patching the client failed: read what it printed above.' }
    & dotnet run --project src\GameServer.Auth -c Release -- verify-patch Client\Game.patched.exe data\login-keys.json
    if ($LASTEXITCODE -ne 0) { Fail 'The patched client still does not fit your login keys or your game files: read what it printed above.' }
}
Ok 'Client\Game.patched.exe trusts your keys (the item symbol hook and the mods'' content are added when the game starts)'

Step 'The in-game buttons and panels (LECE 1.6.11, the LocalExile Client Extender)'
# On unless you turned it off: -NoLece leaves Client\version.dll.off behind, which keeps it off at every update.
$NativeMods = if ($NoNativeMods) { $false } elseif ($NativeMods) { $true } else { -not (Test-Path 'Client\version.dll.off') }
if (-not $NativeMods) {
    if (Test-Path 'Client\version.dll') { Move-Item 'Client\version.dll' 'Client\version.dll.off' -Force }
    Note 'off: only the QoL overlay window (setup.cmd -Lece turns the in-game buttons on)'
}
elseif (-not $is3293d) { Note 'skipped: the in-game buttons are made for the 3.29.3d client' }
else {
    $hostDir = 'Client\nativemods-host'
    New-Item -ItemType Directory -Force -Path $hostDir, "$hostDir\addresses", "$hostDir\notices" | Out-Null
    Copy-Item "$kit\lece\version.dll", "$kit\lece\LocalExile.ClientHost.dll", "$kit\lece\version.txt" 'Client\' -Force
    Copy-Item "$kit\lece\version.dll" $hostDir -Force
    Remove-Item 'Client\version.dll.off' -Force -ErrorAction SilentlyContinue
    Copy-Item "$kit\lece\host\*.*" $hostDir -Force
    Copy-Item "$kit\lece\host\addresses\*.json" "$hostDir\addresses" -Force
    if (Test-Path "$kit\lece\host\notices\*") { Copy-Item "$kit\lece\host\notices\*" "$hostDir\notices" -Force }
    # LECE runs on .NET inside the game: a private copy of your .NET 10 runtime goes beside it (nothing is installed).
    $runtimes = @(& dotnet --list-runtimes | ForEach-Object {
        if ($_ -match '^Microsoft\.NETCore\.App (10\.\d+\.\d+) \[(.+)\]$') {
            [pscustomobject]@{ Version = [version]$Matches[1]; Text = $Matches[1]; Shared = $Matches[2] } } } | Sort-Object Version)
    if ($runtimes.Count -eq 0) { Fail 'No .NET 10 runtime found (dotnet --list-runtimes): install the .NET 10 SDK.' }
    $rt = $runtimes[-1]
    $runtimeDir = Join-Path $rt.Shared $rt.Text
    $fxr = Join-Path (Split-Path -Parent (Split-Path -Parent $rt.Shared)) "host\fxr\$($rt.Text)\hostfxr.dll"
    if (-not (Test-Path $fxr)) { Fail "$fxr is missing: repair your .NET 10 install." }
    & robocopy $runtimeDir $hostDir /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Fail "Copying the .NET runtime failed (robocopy code $LASTEXITCODE)." }
    Copy-Item $fxr $hostDir -Force
    $config = @"
{
  "runtimeOptions": {
    "tfm": "net10.0",
    "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "$($rt.Text)" } ],
    "configProperties": {
      "System.Reflection.Metadata.MetadataUpdater.IsSupported": false,
      "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization": false
    }
  }
}
"@
    [IO.File]::WriteAllText((Join-Path $repo "$hostDir\LocalExile.Client.Host.runtimeconfig.json"), $config)
    # Waypoint reads this to know which LECE is in the client (the same record its own install writes).
    New-Item -ItemType Directory -Force -Path 'Client\Mods' | Out-Null
    $state = [ordered]@{ extenderVersion = '1.6.11'; mode = 'ProxyVersionDll'; installedUtc = (Get-Date).ToUniversalTime().ToString('o')
        nativeShimSha256 = (Get-FileHash 'Client\LocalExile.ClientHost.dll').Hash.ToLower(); proxyDllSha256 = (Get-FileHash 'Client\version.dll').Hash.ToLower()
        managedHostFileCount = @(Get-ChildItem $hostDir -File -Recurse).Count; patchedExePath = 'Client/Game.patched.exe' }
    [IO.File]::WriteAllText((Join-Path $repo 'Client\Mods\.extender-state.json'), ($state | ConvertTo-Json))
    Ok "on: LECE 1.6.11, the in-game buttons and panels (on .NET $($rt.Text); log: Client\nativemods-shim.log)"
}

function ModVersion([string]$folder) {
    $file = Join-Path $folder 'mod.json'
    if (-not (Test-Path $file)) { return [version]'0.0.0' }
    try { return [version]((Get-Content $file -Raw | ConvertFrom-Json).version) } catch { return [version]'0.0.0' }
}

Step 'The mods'
New-Item -ItemType Directory -Force -Path 'Mods\Binaries' | Out-Null
New-Item -ItemType Directory -Force -Path 'Mods\Source' | Out-Null
foreach ($mod in Get-ChildItem "$kit\mods" -Directory) {
    $id = $mod.Name
    $isProject = @(Get-ChildItem $mod.FullName -Filter '*.csproj' -File -ErrorAction SilentlyContinue).Count -gt 0
    $to = if ($isProject) { "Mods\Source\$id" } else { "Mods\Binaries\$id" }
    $kitVer = ModVersion $mod.FullName
    $haveVer = [version[]]@((ModVersion "Mods\Source\$id"), (ModVersion "Mods\Binaries\$id")) | Sort-Object | Select-Object -Last 1
    if ($haveVer -gt $kitVer -and (Test-Path $to)) {
        Note "server mod: $id (kept installed $haveVer; newer than kit $kitVer)"
        continue
    }
    $hasNative = $false
    try {
        $mf = Get-Content (Join-Path $mod.FullName 'mod.json') -Raw | ConvertFrom-Json
        if ($mf.nativeClient) { $hasNative = $true }
    } catch {}
    # /MIR: a file the new version dropped goes too; saves\ (a mod's own records) stays, and so does what Body Auras
    # made from your client (its content\ and lists). Script mods with nativeClient exclude Client\ to satisfy Waypoint audit.
    $xd = @('saves', 'bin', 'obj')
    if ($id -eq 'bodyauras') { $xd += 'content' }
    if (-not $isProject -and $hasNative) { $xd += 'Client' }
    $keep = @('/XD') + $xd
    if ($id -eq 'bodyauras') { $keep += @('/XF', 'auras.index.json', 'cosmeticdrops.json') }
    New-Item -ItemType Directory -Force -Path $to | Out-Null
    & robocopy $mod.FullName $to /MIR @keep /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Fail "Copying the mod $id failed (robocopy code $LASTEXITCODE)." }
    Note "server mod: $id ($kitVer -> $to)"
}
if ($is3293d -and $NativeMods) {
    # LECE reads client mods from Client\Mods\<id>\. Older builds put them in Mods\Client\<id>\: their settings move over.
    New-Item -ItemType Directory -Force -Path 'Client\Mods' | Out-Null
    foreach ($mod in Get-ChildItem "$kit\client-mods" -Directory) {
        $id = $mod.Name
        $to = "Client\Mods\$id"
        $old = "Mods\Client\$id"
        if (Test-Path $old) {
            if ((Test-Path "$old\settings.json") -and -not (Test-Path "$to\settings.json")) { New-Item -ItemType Directory -Force -Path $to | Out-Null; Copy-Item "$old\settings.json" "$to\settings.json" }
            Remove-Item $old -Recurse -Force
            Note "moved $id from Mods\Client\ to Client\Mods\"
        }
        $assembly = ''
        try {
            $cmf = Get-Content (Join-Path $mod.FullName 'mod.json') -Raw | ConvertFrom-Json
            if ($cmf.nativeClient -and $cmf.nativeClient.assembly) { $assembly = [string]$cmf.nativeClient.assembly }
        } catch {}
        $kitClientVer = ModVersion $mod.FullName
        $haveClientVer = ModVersion $to
        $missingDll = $assembly -and (-not (Test-Path (Join-Path $to $assembly)))
        if ($missingDll -or ($haveClientVer -le $kitClientVer)) {
            $keep = Test-Path "$to\settings.json"
            if ($keep) { & robocopy $mod.FullName $to /E /XD source /XF settings.json SOURCE.md /NFL /NDL /NJH /NJS /NP | Out-Null }
            else { & robocopy $mod.FullName $to /E /XD source /XF SOURCE.md /NFL /NDL /NJH /NJS /NP | Out-Null }
            if ($LASTEXITCODE -ge 8) { Fail "Copying the client mod $id failed (robocopy code $LASTEXITCODE)." }
            # If the server mod is already newer than the kit's copy, align Client\Mods\<id>\mod.json so Waypoint stays in sync.
            foreach ($srv in @("Mods\Source\$id\mod.json", "Mods\Binaries\$id\mod.json")) {
                if ((Test-Path $srv) -and ((ModVersion (Split-Path -Parent $srv)) -gt (ModVersion $to))) {
                    Copy-Item $srv (Join-Path $to 'mod.json') -Force
                }
            }
            Note "in-game panels: $id$(if ($missingDll) { ' (restored missing LECE dll)' })$(if ($keep) { ' (your settings.json kept)' })"
        }
        else {
            Note "in-game panels: $id (kept installed $haveClientVer)"
        }
    }
    if ((Test-Path 'Mods\Client') -and -not (Get-ChildItem 'Mods\Client' -Force)) { Remove-Item 'Mods\Client' -Force }
}
Ok 'their settings are kept in data\mods\ (Waypoint''s Mods panel edits them)'

# The orbs' art and Body Auras' effects are made from your own client (client-art.ps1).
& (Join-Path $kit 'client-art.ps1')

Step 'Your login account'
if (-not (Test-Path 'data\auth.db')) {
    $name = Read-Host '   Make a login account now? Type a name (3-32 letters, digits, _ or -), or press Enter to skip'
    if ($name) {
        $secure = Read-Host '   Password (at least 4 characters)' -AsSecureString
        $plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
        $plain | & dotnet run --project src\GameServer.Auth -c Release -- register $name
        $plain = $null
    }
    else { Note 'skipped: README.md says how to make one later' }
}
else { Ok 'you have one (data\auth.db)' }

Write-Host ''
Write-Host 'Done. Start the game with Exciting\play.cmd (or Waypoint). The first start builds the servers and the' -ForegroundColor Green
Write-Host 'game data (a few minutes), then puts the mods'' content into the game.' -ForegroundColor Green

exit 0
