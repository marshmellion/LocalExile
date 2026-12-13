# Updates everything to the newest: the EX-citing Build (LocalExile plus our changes), then installs any missing
# EX-citing mods and updates every mod from our mods repository (https://github.com/marshmellion/EXile-Mods-Repository,
# kept in Tools\LocalExile-Mods\), including rebuilding or restoring LECE client halves into Client\Mods\<id>\.
# Never downgrades an installed mod to an older version. Your characters, accounts, keys and mod settings stay.
#   add-mod.cmd (update-all.ps1 -Add <id>) adds a mod from our mods repository (lists them when you give none).
param([string]$Add = '')
$ErrorActionPreference = 'Stop'
$kit = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Split-Path -Parent $kit
Set-Location $repo
$modsUrl = 'https://github.com/marshmellion/EXile-Mods-Repository.git'
$modsFallbackUrl = 'https://github.com/marshmellion/LocalExile-Mods.git'

function Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }
function Ok([string]$text) { Write-Host "   $text" -ForegroundColor Green }
function Note([string]$text) { Write-Host "   $text" }
function Fail([string]$text) { Write-Host ''; Write-Host $text -ForegroundColor Red; exit 1 }
function Quiet([scriptblock]$Command) { $ErrorActionPreference = 'Continue'; & $Command 2>$null }
function WithErrors([scriptblock]$Command) { $ErrorActionPreference = 'Continue'; & $Command 2>&1 | ForEach-Object { "$_" } }
function ModVersion([string]$folder) {
    $file = Join-Path $folder 'mod.json'
    if (-not (Test-Path $file)) { return [version]'0.0.0' }
    try { return [version]((Get-Content $file -Raw | ConvertFrom-Json).version) } catch { return [version]'0.0.0' }
}

function GetRepository {
    $cache = 'Tools\LocalExile-Mods'
    if (Test-Path "$cache\.git") {
        Quiet { git -C $cache remote set-url origin $modsUrl }
        Quiet { git -C $cache fetch -q --depth 1 origin main }
        if ($LASTEXITCODE -ne 0) {
            Quiet { git -C $cache remote set-url origin $modsFallbackUrl }
            & git -C $cache fetch -q --depth 1 origin main
        }
        if ($LASTEXITCODE -eq 0) { & git -C $cache reset -q --hard FETCH_HEAD }
    }
    else {
        if (Test-Path $cache) { Remove-Item $cache -Recurse -Force }
        Quiet { git clone -q --depth 1 $modsUrl $cache }
        if ($LASTEXITCODE -ne 0) {
            if (Test-Path $cache) { Remove-Item $cache -Recurse -Force }
            & git clone -q --depth 1 $modsFallbackUrl $cache
        }
    }
    if ($LASTEXITCODE -ne 0) { Fail 'Getting our mods repository failed: read what git printed above.' }
    return $cache
}

function GetRepoMods([string]$cache) {
    $indexPath = Join-Path $cache 'mods.json'
    if (Test-Path $indexPath) {
        try {
            $idx = Get-Content $indexPath -Raw | ConvertFrom-Json
            if ($idx.mods) {
                return @($idx.mods | ForEach-Object {
                    [pscustomobject]@{ Id = [string]$_.id; Name = [string]$_.name; Text = [string]$_.description; Version = [string]$_.version }
                })
            }
        } catch {}
    }
    return @(Get-ChildItem "$cache\mods" -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'mod.json') } | ForEach-Object {
        $m = Get-Content (Join-Path $_.FullName 'mod.json') -Raw | ConvertFrom-Json
        [pscustomobject]@{ Id = $_.Name; Name = "$($m.name)"; Text = "$($m.description)"; Version = "$($m.version)" }
    })
}

# Where a repository mod goes: a project mod (a .csproj) as source in Mods\Source\<id>\, which the next start builds
# into Mods\Binaries\<id>\; a script mod straight into Mods\Binaries\<id>\.
function ModTarget([string]$source, [string]$id) {
    if (Get-ChildItem $source -Filter '*.csproj' -File -ErrorAction SilentlyContinue) { return "Mods\Source\$id" }
    return "Mods\Binaries\$id"
}

function CopyMod([string]$source, [string]$to, [string]$id) {
    New-Item -ItemType Directory -Force -Path $to | Out-Null
    $isProject = @(Get-ChildItem $source -Filter '*.csproj' -File -ErrorAction SilentlyContinue).Count -gt 0
    $hasNative = $false
    try {
        $mf = Get-Content (Join-Path $source 'mod.json') -Raw | ConvertFrom-Json
        if ($mf.nativeClient) { $hasNative = $true }
    } catch {}
    $xd = @('saves', 'bin', 'obj')
    if ($id -eq 'bodyauras') { $xd += 'content' }
    if ($id -in 'excitingitems', 'bodyauras') { $xd += 'tools' }
    if (-not $isProject -and $hasNative) { $xd += 'Client' }
    $keep = @('/XD') + $xd
    if ($id -eq 'bodyauras') { $keep += @('/XF', 'auras.index.json', 'cosmeticdrops.json') }
    & robocopy $source $to /MIR @keep /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Fail "Copying the mod to $to failed (robocopy code $LASTEXITCODE)." }
}

function SyncClientMod([string]$id, [string]$source) {
    if (Test-Path 'Client\version.dll.off') { return $false }
    if (-not (Test-Path 'Client\nativemods-host\LocalExile.Client.Sdk.dll')) { return $false }
    $manifestPath = $null
    foreach ($cand in @("Mods\Source\$id\mod.json", "Mods\Binaries\$id\mod.json", (Join-Path $source 'mod.json'))) {
        if ($cand -and (Test-Path $cand)) { $manifestPath = $cand; break }
    }
    if (-not $manifestPath) { return $false }
    $mf = $null
    try { $mf = Get-Content $manifestPath -Raw | ConvertFrom-Json } catch { return $false }
    if (-not ($mf.nativeClient -and $mf.nativeClient.assembly)) { return $false }

    $assembly = [string]$mf.nativeClient.assembly
    $dest = "Client\Mods\$id"
    $dllPath = Join-Path $dest $assembly
    $serverVer = ModVersion (Split-Path -Parent $manifestPath)
    $clientVer = ModVersion $dest
    $needsSync = (-not (Test-Path $dllPath)) -or ($clientVer -lt $serverVer)
    if (-not $needsSync) { return $false }

    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    $savedSettings = $null
    if (Test-Path "$dest\settings.json") {
        $savedSettings = [IO.File]::ReadAllBytes((Join-Path $repo "$dest\settings.json"))
    }

    $synced = $false
    $clientProj = @(Get-ChildItem (Join-Path $source 'Client') -Filter '*.csproj' -File -ErrorAction SilentlyContinue)
    if ($clientProj.Count -eq 1) {
        $outAbs = (Join-Path $repo $dest) + '\'
        $buildOut = WithErrors { dotnet build $clientProj[0].FullName -c Release -nologo -v:minimal "-p:LocalExileRoot=$repo" "-p:ModClientOutput=$outAbs" }
        if ($LASTEXITCODE -eq 0 -and (Test-Path $dllPath)) {
            $synced = $true
        }
    }
    if (-not $synced -and (Test-Path "$kit\client-mods\$id")) {
        & robocopy "$kit\client-mods\$id" $dest /E /XD source /XF settings.json SOURCE.md /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -lt 8 -and (Test-Path $dllPath)) {
            $synced = $true
        }
    }
    if ($synced) {
        Copy-Item $manifestPath (Join-Path $dest 'mod.json') -Force
        if ($null -ne $savedSettings) {
            [IO.File]::WriteAllBytes((Join-Path $repo "$dest\settings.json"), $savedSettings)
        }
        Ok "LECE client half synced: $id ($serverVer -> Client\Mods\$id\)"
        return $true
    }
    return $false
}

if ($PSBoundParameters.ContainsKey('Add')) {
    Step 'Adding a mod from our mods repository'
    $cache = GetRepository
    $all = GetRepoMods $cache
    while (-not ($all | Where-Object { $_.Id -eq $Add })) {
        if ($Add) { Note "There is no mod '$Add' there." }
        foreach ($m in $all) { $t = if ($m.Text.Length -gt 90) { $m.Text.Substring(0, 87) + '...' } else { $m.Text }; Write-Host ("   {0,-24} {1}" -f $m.Id, $t) }
        $Add = (Read-Host '   >> Type the id of the mod to add (the first column), or press Enter to stop').Trim()
        if (-not $Add) { exit 0 }
    }
    $source = Join-Path $cache "mods\$Add"
    $to = ModTarget $source $Add
    CopyMod $source $to $Add
    [void](SyncClientMod $Add $source)
    Ok "added $Add ($(ModVersion $source)) to $to"
    Note 'Restart the servers (or start the game) to load it; its settings are in Waypoint''s Mods panel, or in data\mods\.'
    exit 0
}

# 1. Refresh repair-update tool so it is ready if needed, then update the build and its setup.
$repairUrlBase = 'https://raw.githubusercontent.com/marshmellion/LocalExile/EXile-Release/Exciting'
$repairCmd = Join-Path $kit 'repair-update.cmd'
$repairPs1 = Join-Path $kit 'repair-update.ps1'
try {
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest -UseBasicParsing "$repairUrlBase/repair-update.cmd" -OutFile $repairCmd -ErrorAction Stop
    Invoke-WebRequest -UseBasicParsing "$repairUrlBase/repair-update.ps1" -OutFile $repairPs1 -ErrorAction Stop
}
catch {}

& (Join-Path $kit 'setup.ps1') -Update
if ($LASTEXITCODE -ne 0) {
    Write-Host ''
    Write-Host 'The update ran into an error that needs the repair tool.' -ForegroundColor Red
    Write-Host "Double-click this file to fix it automatically: $repairCmd" -ForegroundColor Yellow
    Write-Host '(Found in your Exciting folder. Your characters, accounts, Client and mod settings stay untouched.)'
    exit $LASTEXITCODE
}

# 2. Install any new EX-citing mods and update every mod from EXile-Mods-Repository (including built-in mods).
Step 'Updating all EX-citing mods (from EXile-Mods-Repository)'
$cache = GetRepository
$repoMods = GetRepoMods $cache
$updated = 0
$repaired = 0
$needArt = $false
foreach ($entry in $repoMods) {
    $id = $entry.Id
    $source = Join-Path $cache "mods\$id"
    if (-not (Test-Path (Join-Path $source 'mod.json'))) { continue }
    $to = ModTarget $source $id
    $have = [version[]]@((ModVersion "Mods\Source\$id"), (ModVersion "Mods\Binaries\$id")) | Sort-Object | Select-Object -Last 1
    $new = ModVersion $source
    if ($have -eq [version]'0.0.0') {
        CopyMod $source $to $id
        Ok "installed new mod: $id ($new -> $to)"
        if ($id -in 'excitingitems', 'bodyauras') { $needArt = $true }
        $updated++
    }
    elseif ($new -gt $have) {
        CopyMod $source $to $id
        Ok "updated $id`: $have -> $new"
        if ($id -in 'excitingitems', 'bodyauras') { $needArt = $true }
        $updated++
    }
    if (SyncClientMod $id $source) { $repaired++ }
}
if ($needArt) { & (Join-Path $kit 'client-art.ps1') }
if ($updated -eq 0 -and $repaired -eq 0) { Note 'all mods and LECE client halves are up to date' }
Note "more mods: Exciting\add-mod.cmd lists and adds them (or Waypoint's Mods -> Browse)"

Write-Host ''
Write-Host 'Everything is up to date. Start the game with Exciting\play.cmd (or Waypoint).' -ForegroundColor Green
exit 0
