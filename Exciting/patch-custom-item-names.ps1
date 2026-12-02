# Patches PoE 3.29.3d Client\Game.patched.exe so item CustomName (MagicProperties bit 7, 0x80) displays on items.
# Why: ObjectMagicProperties::BuildName (0x14220ba50) already returns CustomName first, and monsters + ground labels
# already check (CustomName.size() != 0 || !NameWords.empty()). Five item UI sites only checked !NameWords.empty(),
# skipping BuildName whenever CustomName was sent without NameWords.
# Uses free space in the existing .lxhook section (VA 0x144d9ab00..0x144d9ac00), keeping file size unchanged.
# Safe to run again (idempotent). Pass -Revert to restore the original bytes.
param(
    [string]$ExePath,
    [switch]$Revert
)
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $ExePath) {
    $ExePath = Join-Path (Split-Path -Parent $here) 'Client\Game.patched.exe'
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

if (-not $sections.ContainsKey('.text') -or -not $sections.ContainsKey('.lxhook')) {
    Write-Host "Skipping custom item name patch (no .lxhook section yet in $ExePath)."
    exit 0
}
$textSec = $sections['.text']
$hookSec = $sections['.lxhook']
if (($hookSec.Chars -band 0x20000000) -eq 0) {
    throw ".lxhook section is not executable (chars=0x$($hookSec.Chars.ToString('x8')))."
}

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

$caveBase = $hookSec.VA + 0x0b00
if (($hookSec.RSize) -lt 0x0c80) {
    throw ".lxhook too small (0x$($hookSec.RSize.ToString('x')))"
}

# Build all 5 trampolines inside .lxhook + 0x0b00..0x0c00
# Site 1: Main item tooltip name (0x142400f46, 15 bytes)
#   r12 = ObjectMagicProperties* -> CustomName.size() at [r12+0x28].
#   If CustomName non-empty, jump straight to 0x1424010d8 (BuildName) so Foulborn Unique never derefs empty NameWords[0].
$c1 = $caveBase + 0x00
$t1 = Concat-Bytes @(
    [byte[]]@(0x49, 0x83, 0x7c, 0x24, 0x28, 0x00),                      # cmp qword ptr [r12+0x28], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c1 + 6 + 6) 0x1424010d8),           # jne 0x1424010d8
    [byte[]]@(0x49, 0x8b, 0x44, 0x24, 0x08),                            # mov rax, [r12+0x8]
    [byte[]]@(0x49, 0x39, 0x04, 0x24),                                  # cmp [r12], rax
    [byte[]]@(0x0f, 0x84), (Rel32 ($c1 + 21 + 6) 0x142401102),          # je  0x142401102
    [byte]0xe9, (Rel32 ($c1 + 27 + 5) 0x142400f55)                      # jmp 0x142400f55
)

# Site 2: Tooltip 2-line header banner flag 0x10 (0x141589c17, 10 bytes)
#   rbx+0x38 = ObjectMagicProperties* -> CustomName.size() at [rbx+0x60].
$c2 = $caveBase + 0x30
$t2 = Concat-Bytes @(
    [byte[]]@(0x48, 0x83, 0x7b, 0x60, 0x00),                            # cmp qword ptr [rbx+0x60], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c2 + 5 + 6) 0x141589c21),           # jne 0x141589c21
    [byte[]]@(0x48, 0x8b, 0x43, 0x40),                                  # mov rax, [rbx+0x40]
    [byte[]]@(0x48, 0x39, 0x43, 0x38),                                  # cmp [rbx+0x38], rax
    [byte[]]@(0x0f, 0x84), (Rel32 ($c2 + 19 + 6) 0x141589c41),          # je  0x141589c41
    [byte]0xe9, (Rel32 ($c2 + 25 + 5) 0x141589c21)                      # jmp 0x141589c21
)

# Site 3: Secondary item tooltip / link name (0x142412d5c, 17 bytes)
#   rcx = ObjectMagicProperties* -> CustomName.size() at [rcx+0x28].
$c3 = $caveBase + 0x60
$t3 = Concat-Bytes @(
    [byte[]]@(0x48, 0x83, 0x79, 0x28, 0x00),                            # cmp qword ptr [rcx+0x28], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c3 + 5 + 6) 0x142412d6d),           # jne 0x142412d6d
    [byte]0xe8, (Rel32 ($c3 + 11 + 5) 0x14030d520),                     # call 0x14030d520 (get NameWords)
    [byte[]]@(0x48, 0x8b, 0xc8),                                        # mov rcx, rax
    [byte]0xe8, (Rel32 ($c3 + 19 + 5) 0x14012b7b0),                     # call 0x14012b7b0 (NameWords.empty)
    [byte[]]@(0x84, 0xc0),                                              # test al, al
    [byte[]]@(0x0f, 0x85), (Rel32 ($c3 + 26 + 6) 0x142412dc6),          # jne 0x142412dc6
    [byte]0xe9, (Rel32 ($c3 + 32 + 5) 0x142412d6d)                      # jmp 0x142412d6d
)

# Site 4: Item text / Ctrl+C copy site 1 (0x140316089, 14 bytes)
#   rbx+0x38 = ObjectMagicProperties* -> CustomName.size() at [rbx+0x60].
$c4 = $caveBase + 0x98
$t4 = Concat-Bytes @(
    [byte[]]@(0x48, 0x83, 0x7b, 0x60, 0x00),                            # cmp qword ptr [rbx+0x60], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c4 + 5 + 6) 0x140316097),           # jne 0x140316097
    [byte[]]@(0x48, 0x8b, 0x43, 0x40),                                  # mov rax, [rbx+0x40]
    [byte[]]@(0x48, 0x39, 0x43, 0x38),                                  # cmp [rbx+0x38], rax
    [byte[]]@(0x0f, 0x84), (Rel32 ($c4 + 19 + 6) 0x140316162),          # je  0x140316162
    [byte]0xe9, (Rel32 ($c4 + 25 + 5) 0x140316097)                      # jmp 0x140316097
)

# Site 5: Item text / Ctrl+C copy site 2 (0x140316190, 14 bytes)
#   rdi+0x38 = ObjectMagicProperties* -> CustomName.size() at [rdi+0x60].
$c5 = $caveBase + 0xc8
$t5 = Concat-Bytes @(
    [byte[]]@(0x48, 0x83, 0x7f, 0x60, 0x00),                            # cmp qword ptr [rdi+0x60], 0
    [byte[]]@(0x0f, 0x85), (Rel32 ($c5 + 5 + 6) 0x14031619e),           # jne 0x14031619e
    [byte[]]@(0x48, 0x8b, 0x47, 0x40),                                  # mov rax, [rdi+0x40]
    [byte[]]@(0x48, 0x39, 0x47, 0x38),                                  # cmp [rdi+0x38], rax
    [byte[]]@(0x0f, 0x84), (Rel32 ($c5 + 19 + 6) 0x140316262),          # je  0x140316262
    [byte]0xe9, (Rel32 ($c5 + 25 + 5) 0x14031619e)                      # jmp 0x14031619e
)

$sites = @(
    @{ Name = 'site1_tooltip_name'; VA = [int64]0x142400f46; Orig = [byte[]]@(0x49,0x8b,0x44,0x24,0x08,0x49,0x39,0x04,0x24,0x0f,0x84,0xad,0x01,0x00,0x00); Patched = (Jmp-Rel32 0x142400f46 $c1 15); CaveVA = $c1; Cave = $t1 },
    @{ Name = 'site2_banner_flag';  VA = [int64]0x141589c17; Orig = [byte[]]@(0x48,0x8b,0x43,0x40,0x48,0x39,0x43,0x38,0x74,0x20);                          Patched = (Jmp-Rel32 0x141589c17 $c2 10); CaveVA = $c2; Cave = $t2 },
    @{ Name = 'site3_link_name';    VA = [int64]0x142412d5c; Orig = [byte[]]@(0xe8,0xbf,0xa7,0xef,0xfd,0x48,0x8b,0xc8,0xe8,0x47,0x8a,0xd1,0xfd,0x84,0xc0,0x75,0x59); Patched = (Jmp-Rel32 0x142412d5c $c3 17); CaveVA = $c3; Cave = $t3 },
    @{ Name = 'site4_copy_1';       VA = [int64]0x140316089; Orig = [byte[]]@(0x48,0x8b,0x43,0x40,0x48,0x39,0x43,0x38,0x0f,0x84,0xcb,0x00,0x00,0x00);      Patched = (Jmp-Rel32 0x140316089 $c4 14); CaveVA = $c4; Cave = $t4 },
    @{ Name = 'site5_copy_2';       VA = [int64]0x140316190; Orig = [byte[]]@(0x48,0x8b,0x47,0x40,0x48,0x39,0x47,0x38,0x0f,0x84,0xc4,0x00,0x00,0x00);      Patched = (Jmp-Rel32 0x140316190 $c5 14); CaveVA = $c5; Cave = $t5 }
)

# Validate all sites first before writing anything
$alreadyPatched = 0
foreach ($s in $sites) {
    $off = Va-ToOffset $s.VA
    $isOrig = Bytes-Equal $bytes $off $s.Orig
    $isPatched = Bytes-Equal $bytes $off $s.Patched
    if (-not $isOrig -and -not $isPatched) {
        throw "Unexpected bytes at $($s.Name) (0x$($s.VA.ToString('x'))): not expected PoE 3.29.3d code."
    }
    if ($isPatched) { $alreadyPatched++ }
}

if ($Revert) {
    foreach ($s in $sites) {
        $off = Va-ToOffset $s.VA
        [Array]::Copy($s.Orig, 0, $bytes, $off, $s.Orig.Length)
        $coff = Va-ToOffset $s.CaveVA
        [Array]::Clear($bytes, $coff, $s.Cave.Length)
    }
    [System.IO.File]::WriteAllBytes($ExePath, $bytes)
    Write-Host "Reverted custom item name patch (5 sites restored) in $ExePath"
    exit 0
}

# Verify cave region is zeroed (unless already patched)
$caveOff = Va-ToOffset $caveBase
if ($alreadyPatched -eq 0) {
    for ($i = 0; $i -lt 0x100; $i++) {
        if ($bytes[$caveOff + $i] -ne 0) {
            throw ".lxhook + 0x0b00 region is not empty at +0x$($i.ToString('x'))."
        }
    }
}

foreach ($s in $sites) {
    $off = Va-ToOffset $s.VA
    $coff = Va-ToOffset $s.CaveVA
    [Array]::Copy($s.Cave, 0, $bytes, $coff, $s.Cave.Length)
    [Array]::Copy($s.Patched, 0, $bytes, $off, $s.Patched.Length)
    Write-Host ("  patched {0,-18} 0x{1:x} -> 0x{2:x} ({3} bytes)" -f $s.Name, $s.VA, $s.CaveVA, $s.Cave.Length)
}

[System.IO.File]::WriteAllBytes($ExePath, $bytes)
Write-Host "Applied custom item name patch (5 sites) to $ExePath (size=$($bytes.Length))"
