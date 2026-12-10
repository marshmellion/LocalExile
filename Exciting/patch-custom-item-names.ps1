# Patches PoE 3.29.3d Client\Game.patched.exe so item CustomName (MagicProperties bit 7, 0x80) displays on items.
# Why: ObjectMagicProperties::BuildName (0x14220ba50) already returns CustomName first, and monsters + ground labels
# already check (CustomName.size() != 0 || !NameWords.empty()). Five item UI sites only checked !NameWords.empty(),
# skipping BuildName whenever CustomName was sent without NameWords.
# Uses permanent zero padding at the end of .text (VA 0x142f4cb90..0x142f4cbf2, 98 bytes), so NativeMods rebuilding
# .lxhook can never overwrite the stubs. Safe to run again (idempotent) and auto-migrates the older .lxhook patch.
# Pass -Revert to restore the original bytes.
param(
    [string]$ExePath,
    [switch]$Revert
)
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $ExePath) {
    $ExePath = Join-Path (Split-Path -Parent $here) 'MAIN GAME PLAY HERE\Client\Game.patched.exe'
}
if (-not (Test-Path $ExePath)) {
    throw "Executable not found: $ExePath"
}

$running = Get-Process -Name 'Game.patched' -ErrorAction SilentlyContinue
if ($running) {
    throw "Game.patched.exe is currently running (PID $($running[0].Id)). Close the game first, then re-run."
}

[byte[]]$bytes = [System.IO.File]::ReadAllBytes($ExePath)

function Read-U16([byte[]]$b, [int]$o) { [BitConverter]::ToUInt16($b, $o) }
function Read-U32([byte[]]$b, [int]$o) { [BitConverter]::ToUInt32($b, $o) }
function Read-U64([byte[]]$b, [int]$o) { [BitConverter]::ToUInt64($b, $o) }

$pe = [int](Read-U32 $bytes 0x3c)
$nsec = [int](Read-U16 $bytes ($pe + 6))
$opt = [int](Read-U16 $bytes ($pe + 20))
$imgBase = [int64](Read-U64 $bytes ($pe + 24 + 24))
$secOff = $pe + 24 + $opt

$sections = @{}
for ($i = 0; $i -lt $nsec; $i++) {
    $s = $secOff + $i * 40
    $nameBytes = $bytes[$s..($s + 7)]
    $name = ([System.Text.Encoding]::ASCII.GetString($nameBytes)).TrimEnd([char]0)
    $vsize = [int64](Read-U32 $bytes ($s + 8))
    $va = $imgBase + [int64](Read-U32 $bytes ($s + 12))
    $rsize = [int64](Read-U32 $bytes ($s + 16))
    $roff = [int64](Read-U32 $bytes ($s + 20))
    $chars = Read-U32 $bytes ($s + 36)
    $sections[$name] = @{ VA = $va; VSize = $vsize; RSize = $rsize; ROff = $roff; Chars = $chars }
}

if (-not $sections.ContainsKey('.text')) {
    throw "Expected .text section in $ExePath."
}
$textSec = $sections['.text']

function Va-ToOffset([int64]$va) {
    foreach ($sec in $sections.Values) {
        if ($va -ge $sec.VA -and $va -lt ($sec.VA + $sec.RSize)) {
            return [int]($sec.ROff + ($va - $sec.VA))
        }
    }
    throw "VA 0x$($va.ToString('x')) not mapped to any section"
}

function Rel32([int64]$fromNext, [int64]$target) {
    $diff = $target - $fromNext
    if ($diff -lt [int]::MinValue -or $diff -gt [int]::MaxValue) {
        throw "rel32 out of range: from=0x$($fromNext.ToString('x')) to=0x$($target.ToString('x'))"
    }
    return [BitConverter]::GetBytes([int]$diff)
}

function Jmp-Rel32([int64]$at, [int64]$target, [int]$totalLen) {
    $out = New-Object System.Collections.Generic.List[byte]
    $out.Add(0xe9)
    $out.AddRange([byte[]](Rel32 ($at + 5) $target))
    for ($i = 5; $i -lt $totalLen; $i++) { $out.Add(0x90) }
    return [byte[]]$out.ToArray()
}

function Call-Rel32-WithTail([int64]$at, [int64]$target, [int]$nopCount, [byte[]]$tail) {
    $out = New-Object System.Collections.Generic.List[byte]
    $out.Add(0xe8)
    $out.AddRange([byte[]](Rel32 ($at + 5) $target))
    for ($i = 0; $i -lt $nopCount; $i++) { $out.Add(0x90) }
    $out.AddRange($tail)
    return [byte[]]$out.ToArray()
}

function Concat-Bytes([object[]]$parts) {
    $out = New-Object System.Collections.Generic.List[byte]
    foreach ($p in $parts) {
        if ($p -is [byte[]]) { $out.AddRange($p) }
        elseif ($p -is [object[]]) { foreach ($x in $p) { $out.Add([byte]$x) } }
        else { $out.Add([byte]$p) }
    }
    return [byte[]]$out.ToArray()
}

function Bytes-Equal([byte[]]$a, [int]$off, [byte[]]$b) {
    for ($i = 0; $i -lt $b.Length; $i++) {
        if ($a[$off + $i] -ne $b[$i]) { return $false }
    }
    return $true
}

# Permanent cave inside .text trailing zero padding (0x142f4cb90..0x142f4cbf1, 98 bytes).
$caveBase = [int64]0x142f4cb90
$caveEnd  = $caveBase + 0x62
if ($caveEnd -gt ($textSec.VA + $textSec.RSize)) {
    throw ".text cave out of section bounds."
}

# Stub 1 (32 bytes, 0x142f4cb90..0x142f4cbaf): Site 1 trampoline (main item tooltip name, r12 = ObjectMagicProperties*)
# If CustomName.size() != 0, jump straight to 0x1424010d8 (BuildName) so Foulborn Unique never derefs empty NameWords[0].
$c1 = $caveBase + 0x00
$t1 = Concat-Bytes @(
    [byte[]]@(0x49, 0x83, 0x7c, 0x24, 0x28, 0x00),                      # cmp qword ptr [r12+0x28], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c1 + 6 + 6) 0x1424010d8),           # jne 0x1424010d8
    [byte[]]@(0x49, 0x8b, 0x44, 0x24, 0x08),                            # mov rax, [r12+0x8]
    [byte[]]@(0x49, 0x39, 0x04, 0x24),                                  # cmp [r12], rax
    [byte[]]@(0x0f, 0x84), (Rel32 ($c1 + 21 + 6) 0x142401102),          # je  0x142401102
    [byte]0xe9, (Rel32 ($c1 + 27 + 5) 0x142400f55)                      # jmp 0x142400f55
)

# Stub 2 (16 bytes, 0x142f4cbb0..0x142f4cbbf): Shared call helper for Sites 2 & 4 (rbx+0x38 = ObjectMagicProperties*)
# Returns with ZF=0 if CustomName non-empty, else exact original cmp [rbx+0x38], [rbx+0x40] flags and rax.
$cRbx = $caveBase + 0x20
$tRbx = [byte[]]@(
    0x48, 0x83, 0x7b, 0x60, 0x00,                                       # cmp qword ptr [rbx+0x60], 0
    0x75, 0x08,                                                         # jne +8 (ret with ZF=0)
    0x48, 0x8b, 0x43, 0x40,                                             # mov rax, [rbx+0x40]
    0x48, 0x39, 0x43, 0x38,                                             # cmp [rbx+0x38], rax
    0xc3                                                                # ret
)

# Stub 3 (16 bytes, 0x142f4cbc0..0x142f4cbcf): Call helper for Site 5 (rdi+0x38 = ObjectMagicProperties*)
$cRdi = $caveBase + 0x30
$tRdi = [byte[]]@(
    0x48, 0x83, 0x7f, 0x60, 0x00,                                       # cmp qword ptr [rdi+0x60], 0
    0x75, 0x08,                                                         # jne +8 (ret with ZF=0)
    0x48, 0x8b, 0x47, 0x40,                                             # mov rax, [rdi+0x40]
    0x48, 0x39, 0x47, 0x38,                                             # cmp [rdi+0x38], rax
    0xc3                                                                # ret
)

# Stub 4 (34 bytes, 0x142f4cbd0..0x142f4cbf1): Call helper for Site 3 (rcx = ObjectMagicProperties*)
# Returns al=0 if CustomName non-empty, else calls 0x14030d520 (Win64 aligned) and returns al=(NameWords.empty()).
$cRcx = $caveBase + 0x40
$tRcx = Concat-Bytes @(
    [byte[]]@(0x48, 0x83, 0x79, 0x28, 0x00),                            # cmp qword ptr [rcx+0x28], 0
    [byte[]]@(0x75, 0x18),                                              # jne +0x18 (.has_custom)
    [byte[]]@(0x48, 0x83, 0xec, 0x28),                                  # sub rsp, 0x28
    [byte]0xe8, (Rel32 ($cRcx + 11 + 5) 0x14030d520),                   # call 0x14030d520
    [byte[]]@(0x48, 0x83, 0xc4, 0x28),                                  # add rsp, 0x28
    [byte[]]@(0x48, 0x8b, 0x48, 0x08),                                  # mov rcx, [rax+8]
    [byte[]]@(0x48, 0x39, 0x08),                                        # cmp [rax], rcx
    [byte[]]@(0x0f, 0x94, 0xc0),                                        # sete al
    [byte]0xc3,                                                         # ret
    [byte[]]@(0x31, 0xc0),                                              # xor eax, eax
    [byte]0xc3                                                          # ret
)

$caveBlob = Concat-Bytes @($t1, $tRbx, $tRdi, $tRcx)

# Optional legacy .lxhook+0xb00 jump signatures so older patched exes migrate cleanly
$legacyBase = if ($sections.ContainsKey('.lxhook')) { $sections['.lxhook'].VA + 0x0b00 } else { [int64]0 }

$sites = @(
    @{
        Name    = 'site1_tooltip_name'
        VA      = [int64]0x142400f46
        Orig    = [byte[]]@(0x49,0x8b,0x44,0x24,0x08,0x49,0x39,0x04,0x24,0x0f,0x84,0xad,0x01,0x00,0x00)
        Patched = (Jmp-Rel32 0x142400f46 $c1 15)
        Legacy  = if ($legacyBase -ne 0) { Jmp-Rel32 0x142400f46 ($legacyBase + 0x00) 15 } else { $null }
    },
    @{
        Name    = 'site2_banner_flag'
        VA      = [int64]0x141589c17
        Orig    = [byte[]]@(0x48,0x8b,0x43,0x40,0x48,0x39,0x43,0x38,0x74,0x20)
        Patched = (Call-Rel32-WithTail 0x141589c17 $cRbx 3 ([byte[]]@(0x74,0x20)))
        Legacy  = if ($legacyBase -ne 0) { Jmp-Rel32 0x141589c17 ($legacyBase + 0x30) 10 } else { $null }
    },
    @{
        Name    = 'site3_link_name'
        VA      = [int64]0x142412d5c
        Orig    = [byte[]]@(0xe8,0xbf,0xa7,0xef,0xfd,0x48,0x8b,0xc8,0xe8,0x47,0x8a,0xd1,0xfd,0x84,0xc0,0x75,0x59)
        Patched = (Call-Rel32-WithTail 0x142412d5c $cRcx 8 ([byte[]]@(0x84,0xc0,0x75,0x59)))
        Legacy  = if ($legacyBase -ne 0) { Jmp-Rel32 0x142412d5c ($legacyBase + 0x60) 17 } else { $null }
    },
    @{
        Name    = 'site4_copy_1'
        VA      = [int64]0x140316089
        Orig    = [byte[]]@(0x48,0x8b,0x43,0x40,0x48,0x39,0x43,0x38,0x0f,0x84,0xcb,0x00,0x00,0x00)
        Patched = (Call-Rel32-WithTail 0x140316089 $cRbx 3 ([byte[]]@(0x0f,0x84,0xcb,0x00,0x00,0x00)))
        Legacy  = if ($legacyBase -ne 0) { Jmp-Rel32 0x140316089 ($legacyBase + 0x98) 14 } else { $null }
    },
    @{
        Name    = 'site5_copy_2'
        VA      = [int64]0x140316190
        Orig    = [byte[]]@(0x48,0x8b,0x47,0x40,0x48,0x39,0x47,0x38,0x0f,0x84,0xc4,0x00,0x00,0x00)
        Patched = (Call-Rel32-WithTail 0x140316190 $cRdi 3 ([byte[]]@(0x0f,0x84,0xc4,0x00,0x00,0x00)))
        Legacy  = if ($legacyBase -ne 0) { Jmp-Rel32 0x140316190 ($legacyBase + 0xc8) 14 } else { $null }
    }
)

# Validate all sites first before writing anything
$alreadyPatched = 0
$legacyCount = 0
foreach ($s in $sites) {
    $off = Va-ToOffset $s.VA
    $isOrig = Bytes-Equal $bytes $off $s.Orig
    $isPatched = Bytes-Equal $bytes $off $s.Patched
    $isLegacy = ($null -ne $s.Legacy) -and (Bytes-Equal $bytes $off $s.Legacy)
    if (-not $isOrig -and -not $isPatched -and -not $isLegacy) {
        throw "Unexpected bytes at $($s.Name) (0x$($s.VA.ToString('x'))): not expected PoE 3.29.3d code."
    }
    if ($isPatched) { $alreadyPatched++ }
    if ($isLegacy) { $legacyCount++ }
}

$caveOff = Va-ToOffset $caveBase

if ($Revert) {
    foreach ($s in $sites) {
        $off = Va-ToOffset $s.VA
        [Array]::Copy($s.Orig, 0, $bytes, $off, $s.Orig.Length)
    }
    [Array]::Clear($bytes, $caveOff, $caveBlob.Length)
    [System.IO.File]::WriteAllBytes($ExePath, $bytes)
    Write-Host "Reverted custom item name patch (5 sites restored) in $ExePath"
    exit 0
}

# Verify .text cave region is zeroed (unless already containing our cave)
if ($alreadyPatched -eq 0) {
    for ($i = 0; $i -lt $caveBlob.Length; $i++) {
        if ($bytes[$caveOff + $i] -ne 0) {
            throw ".text cave at 0x$($caveBase.ToString('x')) is not empty at +0x$($i.ToString('x'))."
        }
    }
}

[Array]::Copy($caveBlob, 0, $bytes, $caveOff, $caveBlob.Length)
foreach ($s in $sites) {
    $off = Va-ToOffset $s.VA
    [Array]::Copy($s.Patched, 0, $bytes, $off, $s.Patched.Length)
    Write-Host ("  patched {0,-18} 0x{1:x} ({2} bytes)" -f $s.Name, $s.VA, $s.Patched.Length)
}

[System.IO.File]::WriteAllBytes($ExePath, $bytes)
$note = if ($legacyCount -gt 0) { " (migrated $legacyCount legacy .lxhook site(s) to .text cave)" } else { '' }
Write-Host "Applied custom item name patch (5 sites, $($caveBlob.Length)-byte .text cave at 0x$($caveBase.ToString('x')))$note to $ExePath (size=$($bytes.Length))"
