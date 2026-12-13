# Repairs a LocalExile (EX-citing Build) checkout whose tracked build files are dirty or on pre-rebuild history,
# then runs Exciting\update-all.ps1. Never touches characters, accounts, login keys, Client\, Mods\, or data\mods\.
param([string]$Folder = '', [switch]$NoRunUpdateAll)
$ErrorActionPreference = 'Stop'

function Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }
function Ok([string]$text) { Write-Host "   $text" -ForegroundColor Green }
function Note([string]$text) { Write-Host "   $text" }
function Fail([string]$text) { Write-Host ''; Write-Host $text -ForegroundColor Red; exit 1 }
function Has([string]$command) { return [bool](Get-Command $command -ErrorAction SilentlyContinue) }
function Quiet([scriptblock]$Command) { $ErrorActionPreference = 'Continue'; & $Command 2>$null }
function Test-InstallFolder([string]$dir) {
    if (-not $dir) { return $false }
    return (Test-Path (Join-Path $dir '.git')) -and (Test-Path (Join-Path $dir 'Exciting\setup.ps1'))
}
function Find-InstallFolders {
    $hits = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    foreach ($drive in Get-PSDrive -PSProvider FileSystem | Where-Object { $null -ne $_.Free }) {
        $root = $drive.Root
        $candidates = New-Object System.Collections.Generic.List[string]
        $candidates.Add($root)
        Get-ChildItem $root -Directory -ErrorAction SilentlyContinue | Where-Object {
            $_.Name -notin 'Windows', '$Recycle.Bin', 'System Volume Information'
        } | ForEach-Object {
            $candidates.Add($_.FullName)
            Get-ChildItem $_.FullName -Directory -ErrorAction SilentlyContinue | ForEach-Object {
                $candidates.Add($_.FullName)
            }
        }
        foreach ($cand in $candidates) {
            if (-not (Test-InstallFolder $cand)) { continue }
            $key = $cand.TrimEnd('\').ToLowerInvariant()
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $hits.Add($cand)
        }
    }
    return @($hits)
}

Step 'Checking that the game and the servers are closed'
if (Get-Process -Name 'Game.patched' -ErrorAction SilentlyContinue) {
    Fail 'The game is running: close it, then double-click repair-update.cmd again.'
}
if (Get-Process -Name 'GameServer.Gateway', 'GameServer.Auth', 'GameServer.Patch' -ErrorAction SilentlyContinue) {
    Fail 'The servers are running: stop them (close their windows or click Stop in Waypoint), then double-click repair-update.cmd again.'
}
Ok 'closed'

if (-not (Has 'git')) { Fail 'Git is missing: install it from https://git-scm.com/download/win, then run this again.' }

Step 'Finding your LocalExile (EX-citing Build) folder'
$Folder = $Folder.Trim('"', ' ')
if (-not (Test-InstallFolder $Folder)) {
    $kitDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    $parent = Split-Path -Parent $kitDir
    if (Test-InstallFolder $parent) {
        $Folder = $parent
    }
    else {
        $found = @(Find-InstallFolders)
        if ($found.Count -eq 1) {
            Note "Found install: $($found[0])"
            $ans = (Read-Host '   >> Press Enter to repair this folder, or drag/paste a different folder path').Trim('"', ' ')
            $Folder = if ($ans) { $ans } else { $found[0] }
        }
        elseif ($found.Count -gt 1) {
            Note 'Found more than one LocalExile folder:'
            for ($i = 0; $i -lt $found.Count; $i++) {
                Note ("   {0}) {1}" -f ($i + 1), $found[$i])
            }
            $ans = (Read-Host '   >> Type the number (1..N) or drag/paste your folder path').Trim('"', ' ')
            if ($ans -match '^\d+$' -and [int]$ans -ge 1 -and [int]$ans -le $found.Count) {
                $Folder = $found[[int]$ans - 1]
            }
            else {
                $Folder = $ans
            }
        }
        else {
            $Folder = (Read-Host '   >> Drag your LocalExile folder into this window (or paste its path) and press Enter').Trim('"', ' ')
        }
    }
}
if (-not (Test-InstallFolder $Folder)) {
    Fail "'$Folder' does not look like a LocalExile EX-citing Build folder (missing .git or Exciting\setup.ps1)."
}
Ok $Folder

Step 'Aligning build files to the official release'
Note 'Your characters, accounts, Client folder, and mod settings will NOT be touched.'
Push-Location $Folder
try {
    $currentBranch = ("$(Quiet { git rev-parse --abbrev-ref HEAD })").Trim()
    $targetBranch = if ($currentBranch -in 'EXile-Release', 'EXile-Testing-Grounds', 'exciting', 'exciting-testing') {
        $currentBranch
    }
    else {
        'EXile-Release'
    }
    $remote = ("$(Quiet { git config "branch.$currentBranch.remote" })").Trim()
    if (-not $remote) {
        $remotes = @(Quiet { git remote })
        $remote = if ($remotes -contains 'exciting') { 'exciting' } else { 'origin' }
    }

    Note "Fetching $remote/$targetBranch ..."
    & git fetch $remote $targetBranch
    if ($LASTEXITCODE -ne 0) { Fail "Fetching $remote/$targetBranch failed: check your internet connection and what git printed above." }

    if ($currentBranch -ne $targetBranch) {
        Quiet { git switch $targetBranch } | Out-Null
        if ($LASTEXITCODE -ne 0) {
            & git switch -f -C $targetBranch --track "$remote/$targetBranch"
            if ($LASTEXITCODE -ne 0) { Fail "Switching to $targetBranch failed: read what git printed above." }
        }
    }

    & git reset --hard FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { Fail 'Resetting tracked build files failed: read what git printed above.' }
    Ok "Synced to $(& git log -1 --format='%h, %cd' --date=short)"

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
            foreach ($dbFile in @('data\world.db', 'data\world.db-wal', 'data\world.db-shm')) {
                if (Test-Path $dbFile) { Remove-Item $dbFile -Force }
            }
            Ok 'Cleared outdated data\world.db so the Gateway rebuilds it cleanly (accounts and characters untouched)'
        }
    }
}
finally {
    Pop-Location
}

if (-not $NoRunUpdateAll) {
    $updateAll = Join-Path $Folder 'Exciting\update-all.ps1'
    if (Test-Path $updateAll) {
        & $updateAll
        exit $LASTEXITCODE
    }
}

Write-Host ''
Write-Host 'Repair finished. Run Exciting\update-all.cmd (or Exciting\play.cmd) next.' -ForegroundColor Green
exit 0
