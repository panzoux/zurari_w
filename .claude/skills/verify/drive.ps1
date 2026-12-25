#Requires -Version 7
# Drives a real Zurari.App window: start / do / check / stop. See SKILL.md for the step list.
# Keep this file ASCII (Japanese names are built from code points).
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('start', 'do', 'check', 'stop')][string]$Command,
    [Parameter(Position = 1, ValueFromRemainingArguments)][string[]]$Steps = @(),
    [string]$Exe,
    [switch]$Keep,      # start: keep the fixture and the isolated profile (restart tests)
    [switch]$Build,     # start: build Debug first
    [int]$Width = 1280,
    [int]$Height = 760
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$run = Join-Path ([System.IO.Path]::GetTempPath()) 'zurari-verify'
$marker = Join-Path $run '.zurari-verify'
$work = Join-Path $run 'work'
$home2 = Join-Path $run 'profile'
$tmp = Join-Path $run 'tmp'
$shots = Join-Path $run 'shots'
$log = Join-Path $tmp 'zurari-input.log'
$pidFile = Join-Path $run 'app.pid'
if (-not $Exe) { $Exe = Join-Path $repo 'src\Zurari.App\bin\Debug\net8.0-windows\Zurari.App.exe' }

Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Zv {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MOUSEINPUT m; [FieldOffset(0)] public KEYBDINPUT k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
  [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
  [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  public static uint PidOf(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
  public static uint PidAt(int x, int y) { return PidOf(WindowFromPoint(new POINT { X = x, Y = y })); }
  static void Send(INPUT i) { if (SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT))) != 1) throw new Exception("SendInput was blocked"); }
  public static void Key(ushort vk, bool up) {
    bool ext = (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x5D;
    var i = new INPUT { type = 1 };
    i.u.k = new KEYBDINPUT { vk = vk, scan = (ushort)MapVirtualKey(vk, 0), flags = (up ? 2u : 0) | (ext ? 1u : 0) };
    Send(i);
  }
  public static void Char(char c) {
    foreach (uint f in new uint[] { 4, 6 }) { var i = new INPUT { type = 1 }; i.u.k = new KEYBDINPUT { scan = c, flags = f }; Send(i); }
  }
  // 1 move, 2/4 left, 8/0x10 right, 0x20/0x40 middle, 0x800 wheel
  public static void Mouse(uint flags, int data) { var i = new INPUT { type = 0 }; i.u.m = new MOUSEINPUT { flags = flags, data = unchecked((uint)data) }; Send(i); }
  public static void Move(int x, int y) { SetCursorPos(x, y); Mouse(1, 0); }
}
'@
[Zv]::SetProcessDPIAware() | Out-Null

function New-Fixture {
    # Only a folder this script made (it holds the marker) is ever removed.
    if (Test-Path $run) {
        if (-not (Test-Path $marker)) { throw "$run exists but was not made by this script" }
        # The marker goes last, so a run that fails half way can still be cleaned up by the next one.
        Get-ChildItem $run -Force | Where-Object Name -ne '.zurari-verify' | Remove-Item -Recurse -Force
    }
    $memo = -join [char[]](0x30E1, 0x30E2)                       # "memo" in katakana
    $nihongo = -join [char[]](0x65E5, 0x672C, 0x8A9E)            # "nihongo"
    foreach ($d in 'a\inner', 'b\sub', '1fol\tr', '1fol_2', '256', 'many', 'deep\l1\l2\l3\l4\l5', 'empty', 'hidden-dir') {
        New-Item -ItemType Directory -Force (Join-Path $work $d) | Out-Null
    }
    New-Item -ItemType Directory -Force $tmp, $shots, "$home2\AppData\Roaming\zurari_w", "$home2\AppData\Local", "$home2\Desktop", "$home2\Documents", "$home2\Downloads" | Out-Null
    Set-Content $marker 'made by .claude/skills/verify/drive.ps1'
    $files = [ordered]@{
        'a\memo.txt' = 'memo in a'; 'a\only-a.txt' = 'only in a'; 'a\inner\x.txt' = 'x'; 'b\memo.txt' = 'memo in b'
        '1fol\tr\t.txt' = 't'; '1fol_2\second.txt' = '2'; 'zz-file.txt' = 'zz'
    }
    $files["a\$nihongo$memo.txt"] = 'japanese'
    foreach ($n in 22..28) { $files["256\$n"] = "$n" }
    $at = 'deep'
    foreach ($n in 1..5) { $files["$at\file$n.txt"] = "$n"; $at += "\l$n" }
    foreach ($f in $files.Keys) { [System.IO.File]::WriteAllText((Join-Path $work $f), $files[$f]) }
    foreach ($n in 1..200) { [System.IO.File]::WriteAllText("$work\many\f$('{0:000}' -f $n).txt", "$n") }
    (Get-Item "$work\b\memo.txt").LastWriteTime = (Get-Date).AddDays(-3)
    # Leaves a line behind each time it is opened: tells a click from an open without starting an editor.
    [System.IO.File]::WriteAllText("$work\run-me.cmd", "@echo opened>>`"%~dp0opened.log`"`r`n")
    [System.IO.File]::WriteAllBytes("$work\a\data.bin", [byte[]](0..255))
    $bmp = [System.Drawing.Bitmap]::new(64, 48)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::Orange); $g.Dispose()
    $bmp.Save("$work\a\pic.png"); $bmp.Dispose()
    (Get-Item "$work\hidden-dir").Attributes = 'Directory, Hidden'
    # One source / destination pair per check that changes files; memo.txt is in both, older in dst.
    foreach ($n in 1..14) {
        $at = "$work\jobs\$n"
        New-Item -ItemType Directory -Force "$at\src\box", "$at\dst" | Out-Null
        foreach ($f in 'one.txt', 'two.txt') { [System.IO.File]::WriteAllText("$at\src\$f", "$f of job $n") }
        [System.IO.File]::WriteAllText("$at\src\memo.txt", "newer memo $n"); [System.IO.File]::WriteAllText("$at\dst\memo.txt", 'older')
        (Get-Item "$at\dst\memo.txt").LastWriteTime = (Get-Date).AddDays(-3)
    }
    # A pin, so the drive pane has a place row whose colour and icon can be looked at.
    Set-Content "$home2\AppData\Roaming\zurari_w\settings.json" (@{ PinnedPaths = @($work); PreviewWidth = 260 } | ConvertTo-Json)
}

function Get-App {
    if (-not (Test-Path $pidFile)) { throw 'Not started. Run: drive.ps1 start' }
    $p = Get-Process -Id ([int](Get-Content $pidFile)) -ErrorAction SilentlyContinue
    if (-not $p -or $p.ProcessName -ne 'Zurari.App') { throw 'The app is gone (crashed or closed). See the log: ' + $log }
    $p
}

# Input goes only to our own process. If the person at the PC takes the foreground, stop.
function Assert-Front {
    if ([Zv]::PidOf([Zv]::GetForegroundWindow()) -eq $script:app.Id) { return }
    [Zv]::SetForegroundWindow($script:hwnd) | Out-Null
    Start-Sleep -Milliseconds 150
    if ([Zv]::PidOf([Zv]::GetForegroundWindow()) -ne $script:app.Id) {
        throw 'zurari is not in the foreground (someone is using the PC?). Nothing was sent.'
    }
}

$vk = @{
    enter = 0x0D; esc = 0x1B; tab = 9; space = 0x20; back = 8; del = 0x2E; ins = 0x2D; home = 0x24; end = 0x23
    pgup = 0x21; pgdn = 0x22; left = 0x25; up = 0x26; right = 0x27; down = 0x28; apps = 0x5D
    ctrl = 0x11; shift = 0x10; alt = 0x12; '-' = 0xBD; '.' = 0xBE; '/' = 0xBF
}
foreach ($n in 1..12) { $vk["f$n"] = 0x6F + $n }

function Get-Vk([string]$name) {
    if ($vk.ContainsKey($name)) { return [uint16]$vk[$name] }
    if ($name -match '^[a-z0-9]$') { return [uint16][char]$name.ToUpperInvariant() }
    throw "Unknown key '$name'"
}

# Delete acts on whatever the cursor is on, so every path on screen must be inside the fixture.
function Assert-Fixture {
    if (-not [Zv]::IsWindowEnabled($script:hwnd)) { return }   # a message box has the keys
    $script:seen = $null
    $paths = @(Get-Texts | Where-Object { $_ -match '^([A-Z]:\\|\\\\)' })
    $outside = @($paths | Where-Object { -not $_.StartsWith($work + '\', [StringComparison]::OrdinalIgnoreCase) })
    if (-not $paths.Count -or $outside.Count) { throw "Delete refused: the cursor is not inside $work ($($paths -join ' | '))" }
}

function Send-Chord([string]$chord) {
    Assert-Front
    if ($chord -match '(^|\+)del$') { Assert-Fixture }
    $codes = foreach ($part in $chord.ToLowerInvariant() -split '\+') { Get-Vk $part }
    $codes = @($codes)
    $down = [System.Collections.Generic.Stack[uint16]]::new()
    try { foreach ($c in $codes) { [Zv]::Key($c, $false); $down.Push($c) } }
    finally { while ($down.Count) { [Zv]::Key($down.Pop(), $true) } }
}

$ae = [System.Windows.Automation.AutomationElement]
$ct = [System.Windows.Automation.ControlType]
$tree = [System.Windows.Automation.TreeScope]

# Rows and texts visible in the window. One query costs about a second, so its result is kept until
# the next step that sends input or waits (Invoke-Step drops it).
function Get-Rows { if (-not $script:seen) { Read-Window }; $script:seen.Rows }
function Get-Texts { if (-not $script:seen) { Read-Window }; $script:seen.Texts }

function Read-Window {
    $cache = [System.Windows.Automation.CacheRequest]::new()
    foreach ($prop in $ae::NameProperty, $ae::BoundingRectangleProperty, $ae::ControlTypeProperty, $ae::IsOffscreenProperty) { $cache.Add($prop) }
    $either = [System.Windows.Automation.OrCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, $ct::ListItem),
        [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty, $ct::Text))
    $w = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$w) | Out-Null
    $scope = $cache.Activate()
    try { $found = $ae::FromHandle($script:hwnd).FindAll($tree::Descendants, $either) } finally { $scope.Dispose() }
    $rows = [System.Collections.Generic.List[object]]::new(); $row = $null
    $texts = [System.Collections.Generic.List[string]]::new()
    foreach ($e in $found) {
        $c = $e.Cached; $r = $c.BoundingRectangle
        if ($c.ControlType -eq $ct::Text -and -not $c.IsOffscreen -and $c.Name) { $texts.Add($c.Name) }
        if ($c.ControlType -eq $ct::ListItem) {
            $row = $null
            if ($c.IsOffscreen -or $r.IsEmpty -or $r.X -lt $w.L -or $r.X + 20 -gt $w.R) { continue }
            $row = [pscustomobject]@{ Name = ''; X = [int]$r.X; Y = [int]$r.Y; W = [int]$r.Width; H = [int]$r.Height; TextX = [double]::MaxValue }
            $rows.Add($row)
        }
        elseif ($row -and $r.Y -ge $row.Y - 2 -and $r.Y -lt $row.Y + $row.H -and $r.X -lt $row.TextX) { $row.Name = $c.Name; $row.TextX = $r.X }
    }
    $script:seen = @{ Rows = $rows.ToArray(); Texts = $texts.ToArray() }
}
# "x,y" (window pixels, as in a shot), "@name[#2][+dx,dy]" (a row; #2 = second match) or "=name" (a button or text).
function Get-Point([string]$spec) {
    $r = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$r) | Out-Null
    if ($spec -match '^=(.+)$') {
        $e = $ae::FromHandle($script:hwnd).FindFirst($tree::Descendants, [System.Windows.Automation.PropertyCondition]::new($ae::NameProperty, $Matches[1]))
        if (-not $e) { throw "Nothing named '$($Matches[1])' on screen" }
        $b = $e.Current.BoundingRectangle
        return @([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2))
    }
    if ($spec -match '^(-?\d+),(-?\d+)$') { return @(($r.L + [int]$Matches[1]), ($r.T + [int]$Matches[2])) }
    if ($spec -notmatch '^@(.+?)(?:#(\d+))?(?:\+(-?\d+),(-?\d+))?$') { throw "Bad point '$spec'" }
    $name = $Matches[1]; $nth = $Matches[2] ? [int]$Matches[2] : 1
    $dx = $Matches[3] ? [int]$Matches[3] : 0; $dy = $Matches[4] ? [int]$Matches[4] : 0
    $hit = @(Get-Rows | Where-Object Name -eq $name)
    if ($hit.Count -lt $nth) { throw "No row '$spec' on screen. Rows: $((Get-Rows).Name -join ' | ')" }
    $h = $hit[$nth - 1]
    @(($h.X + [Math]::Min(40, [int]($h.W / 2)) + $dx), ($h.Y + [int]($h.H / 2) + $dy))
}

# How many rows carry that name; "name#2" asks for a second one.
function Test-Row([string]$spec) {
    $nth = $spec -match '#(\d+)$' ? [int]$Matches[1] : 1
    @(Get-Rows | Where-Object Name -eq ($spec -replace '#\d+$', '')).Count -ge $nth
}

function Move-To([string]$spec, [int]$parts = 1) {
    $to = Get-Point $spec
    $from = $script:at ?? $to
    foreach ($n in 1..$parts) {
        [Zv]::Move($from[0] + ($to[0] - $from[0]) * $n / $parts, $from[1] + ($to[1] - $from[1]) * $n / $parts)
        if ($parts -gt 1) { Start-Sleep -Milliseconds 15 }
    }
    $script:at = $to
    if (-not $script:held -and [Zv]::PidAt($to[0], $to[1]) -ne $script:app.Id) { throw "Another window covers $spec. Nothing was clicked." }
}

function Get-Bitmap([bool]$screen) {
    $r = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$r) | Out-Null
    $bmp = [System.Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    if ($screen) { $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size) }
    else { $dc = $g.GetHdc(); [Zv]::PrintWindow($script:hwnd, $dc, 2) | Out-Null; $g.ReleaseHdc($dc) }
    $g.Dispose(); $bmp
}

function Write-Verdict([bool]$ok, [string]$claim, [string]$otherwise) {
    if ($ok) { "  PASS $claim" } else { $script:failures++; "  FAIL $claim - $otherwise" }
}

# The log is held open by the app: read a copy.
function Copy-Log { $to = Join-Path $tmp 'log-copy.txt'; Copy-Item $log $to -Force; $to }

function Get-LogCount([string]$text) {
    $n = 0
    foreach ($line in [System.IO.File]::ReadAllLines((Copy-Log))) { if ($line.Contains($text)) { $n++ } }
    $n
}

# The row's background just inside its right-hand end, above the text. Names are the colours in
# src/Zurari.Controls/CursorBrushes.cs and Themes/Generic.xaml.
function Get-RowColor([string]$spec) {
    $nth = $spec -match '#(\d+)$' ? [int]$Matches[1] : 1
    $h = @(Get-Rows | Where-Object Name -eq ($spec -replace '#\d+$', ''))
    if ($h.Count -lt $nth) { return 'absent' }
    $h = $h[$nth - 1]
    $r = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$r) | Out-Null
    $x = [Math]::Min($h.X - $r.L + $h.W - 30, $r.R - $r.L - 1)
    $bmp = Get-Bitmap $false
    $c = $bmp.GetPixel($x, $h.Y - $r.T + 4); $bmp.Dispose()
    $hex = '#{0:X2}{1:X2}{2:X2}' -f $c.R, $c.G, $c.B
    switch ($hex) { '#B3D3F2' { 'blue' } '#E0E0E0' { 'grey' } '#CCE8FF' { 'mark' } '#FFFFFF' { 'plain' } default { $hex } }
}

# The checks live in reported-bugs.md: "### ID title", then a line "- \u624B\u9806:" holding `steps`.
function Get-Checks {
    $id = $null
    foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'reported-bugs.md'))) {
        if ($line -match '^### (\S+) (.+)$') { $id = $Matches[1]; $title = $Matches[2] }
        elseif ($id -and $line -match '^- \u624B\u9806: ') {
            [pscustomobject]@{ Id = $id; Title = $title; Steps = @([regex]::Matches($line, '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value }) }
        }
    }
}

function Invoke-Step([string]$step) {
    $verb, $arg = $step -split ' ', 2
    if ($verb -notin 'is', 'row', 'norow', 'says', 'silent', 'order', 'moves', 'nomarks', 'rows', 'texts', 'color', 'shot',
        'exists', 'missing', 'same', 'differ', 'title', 'log', 'files', 'lastmode') {
        # Dropped afterwards too: finding the row to click reads the window as it was before the click.
        $script:seen = $null
        try { Invoke-Input $verb $arg } finally { $script:seen = $null }
        return
    }
    Invoke-Input $verb $arg
}

function Invoke-Input([string]$verb, [string]$arg) {
    switch ($verb) {
        'key' { foreach ($c in $arg -split ' ') { $k, $n = $c -split '\*'; foreach ($i in 1..($n ? [int]$n : 1)) { Send-Chord $k; Start-Sleep -Milliseconds 40 } }; Start-Sleep -Milliseconds 150 }
        'text' { Assert-Front; foreach ($c in $arg.ToCharArray()) { [Zv]::Char($c) }; Start-Sleep -Milliseconds 200 }
        'goto' {
            # Enter would answer an open message box ("delete for good?") with yes.
            if (-not [Zv]::IsWindowEnabled($script:hwnd)) { throw 'A message box is open: answer it first (key y / key n)' }
            $path = [System.IO.Path]::GetFullPath((Join-Path $work ($arg ?? '.')))
            # Type only once the box is open: what is typed before that lands on the rows, Enter included.
            $before = Get-LogCount 'dispatch BeginAddress'
            Send-Chord 'ctrl+l'
            foreach ($i in 1..15) { Start-Sleep -Milliseconds 200; if ((Get-LogCount 'dispatch BeginAddress') -gt $before) { break } }
            if ((Get-LogCount 'dispatch BeginAddress') -le $before) { throw 'Ctrl+L did not open the address box' }
            Start-Sleep -Milliseconds 200; Send-Chord 'ctrl+a'
            foreach ($c in $path.ToCharArray()) { [Zv]::Char($c) }
            $before = Get-LogCount 'dispatch EndAddress'
            Start-Sleep -Milliseconds 100; Send-Chord 'enter'; Start-Sleep -Milliseconds 700
            if ((Get-LogCount 'dispatch EndAddress') -le $before) { throw "The address box did not take '$path'" }
        }
        { $_ -in 'click', 'dclick', 'rclick', 'mclick', 'ctrlclick' } {
            Assert-Front; Move-To $arg; Start-Sleep -Milliseconds 40
            $d, $u = switch ($verb) { 'rclick' { 8, 0x10 } 'mclick' { 0x20, 0x40 } default { 2, 4 } }
            if ($verb -eq 'ctrlclick') { [Zv]::Key(0x11, $false) }
            try { foreach ($i in 1..($verb -eq 'dclick' ? 2 : 1)) { [Zv]::Mouse($d, 0); Start-Sleep -Milliseconds 50; [Zv]::Mouse($u, 0); Start-Sleep -Milliseconds 50 } }
            finally { if ($verb -eq 'ctrlclick') { [Zv]::Key(0x11, $true) } }
            Start-Sleep -Milliseconds 400
        }
        'down' { Assert-Front; Move-To $arg; $script:held = $true; [Zv]::Mouse(2, 0) }
        'move' { Assert-Front; Move-To $arg 20; Start-Sleep -Milliseconds 100 }
        { $_ -in 'band', 'drag' } {
            # band|drag <from> <to> [shot] [ms to stay before the release]: both ends are looked up BEFORE the press - a lookup takes a
            # second, and a row pressed for more than 300 ms starts a file drag instead of a rubber band.
            $p = $arg -split ' '
            Assert-Front
            $from = Get-Point $p[0]; $to = Get-Point $p[1]
            [Zv]::Move($from[0], $from[1])
            if ([Zv]::PidAt($from[0], $from[1]) -ne $script:app.Id) { throw "Another window covers $($p[0]). Nothing was pressed." }
            Start-Sleep -Milliseconds 80
            $script:held = $true; [Zv]::Mouse(2, 0)
            Start-Sleep -Milliseconds ($verb -eq 'drag' ? 450 : 30)
            foreach ($n in 1..15) { [Zv]::Move($from[0] + ($to[0] - $from[0]) * $n / 15, $from[1] + ($to[1] - $from[1]) * $n / 15); Start-Sleep -Milliseconds 12 }
            Start-Sleep -Milliseconds ($p.Count -gt 3 ? [int]$p[3] : 250)
            if ($p.Count -gt 2 -and $p[2] -ne '-') { Invoke-Step "shot $($p[2])" }
            [Zv]::Mouse(4, 0); $script:held = $false; Start-Sleep -Milliseconds 400
        }
        'up' { [Zv]::Mouse(4, 0); $script:held = $false; Start-Sleep -Milliseconds 400 }
        'hold' { Send-Hold $arg }
        'wheel' { Assert-Front; $p, $n = $arg -split ' '; Move-To $p; [Zv]::Mouse(0x800, 120 * [int]$n); Start-Sleep -Milliseconds 300 }
        'wait' { Start-Sleep -Milliseconds ([int]$arg) }
        { $_ -in 'shot', 'screen' } {
            if ($verb -eq 'screen') { Assert-Front }
            $bmp = Get-Bitmap ($verb -eq 'screen'); $out = Join-Path $shots "$arg.png"; $bmp.Save($out); $bmp.Dispose(); "shot $out"
        }
        'color' { "color $arg = $(Get-RowColor $arg)" }
        'panes' {
            $now = 1
            foreach ($line in [System.IO.File]::ReadAllLines((Copy-Log))) { if ($line -match 'state pane=\d+/(\d)') { $now = [int]$Matches[1] } }
            if ($now -ne [int]$arg) { Send-Chord 'ctrl+w'; Start-Sleep -Milliseconds 700 }
        }
        'is' {
            # is <row>[#n] blue|grey|mark|plain|chosen
            $row, $want = $arg -split ' (?=\S+$)', 2
            $got = Get-RowColor $row
            # "chosen": part of the selection; the cursor's own row is painted blue over its mark.
            Write-Verdict ($got -eq $want -or ($want -eq 'chosen' -and $got -in 'mark', 'blue')) "$row is $want" "it is $got"
        }
        'row' { Write-Verdict (Test-Row $arg) "row '$arg' is on screen" 'it is not' }
        'norow' { Write-Verdict (-not (Test-Row $arg)) "row '$arg' is not on screen" 'it is' }
        'says' { $all = Get-Texts; Write-Verdict (@($all -match $arg).Count -gt 0) "the window says /$arg/" 'it does not' }
        'silent' { $all = Get-Texts; $hit = @($all -match $arg); Write-Verdict ($hit.Count -eq 0) "the window does not say /$arg/" "it says: $($hit -join ' | ')" }
        'exists' { Write-Verdict (Test-Path -LiteralPath (Join-Path $work $arg)) "$arg exists" 'it does not' }
        'missing' { Write-Verdict (-not (Test-Path -LiteralPath (Join-Path $work $arg))) "$arg does not exist" 'it does' }
        'title' { $script:app.Refresh(); $got = $script:app.MainWindowTitle; Write-Verdict ($got -match $arg) "the title matches /$arg/" "it is '$got'" }
        'order' {
            $first, $then = $arg -split ' '; $names = @((Get-Rows).Name)
            Write-Verdict ($names.IndexOf($first) -ge 0 -and $names.IndexOf($first) -lt $names.IndexOf($then)) "$first is above $then" "rows: $($names -join ' | ')"
        }
        { $_ -in 'same', 'differ' } {
            $a, $b = $arg -split ' ' | ForEach-Object { [System.IO.File]::ReadAllText((Join-Path $work $_)) }
            Write-Verdict (($a -eq $b) -eq ($verb -eq 'same')) "$verb`: $arg" "contents: '$a' / '$b'"
        }
        'has-dir' { $d = @(Get-ChildItem (Join-Path $work $arg) -Directory); Write-Verdict ($d.Count -gt 0) "$arg holds a new folder" 'it holds none' }
        'nomarks' {
            $marked = @(foreach ($h in @((Get-Rows).Name | Select-Object -First 60)) { if ($h -like 'f*' -and (Get-RowColor $h) -eq 'mark') { $h } })
            Write-Verdict ($marked.Count -eq 0) 'no row is marked' "marked: $($marked -join ' ')"
        }
        'lastmode' {
            $mode = $null
            foreach ($line in [System.IO.File]::ReadAllLines((Copy-Log))) { if ($line -match 'state pane=\S+ mode=(\S+)') { $mode = $Matches[1] } }
            Write-Verdict ($mode -eq $arg) "the input mode is $arg" "it is $mode"
        }
        'moves' {
            # Rows the cursor went through since the last "goto", from the highlighted name fNNN.txt.
            $at = @((Get-Rows).Name | Where-Object { $_ -like 'f???.txt' } | Where-Object { (Get-RowColor $_) -eq 'blue' })
            $n = $at.Count ? [int]$at[0].Substring(1, 3) - 1 : 0
            Write-Verdict ($n -ge [int]$arg) "the cursor moved $arg rows or more ($n)" "it moved $n"
        }
        'show-hidden' {
            $now = $false
            foreach ($line in [System.IO.File]::ReadAllLines((Copy-Log))) { if ($line -match 'state pane=.* hidden=(\w+)') { $now = $Matches[1] -eq 'True' } }
            if ($now -ne ($arg -eq '1')) { Send-Chord 'ctrl+shift+.'; Start-Sleep -Milliseconds 400 }
        }
        'keydown' { Assert-Front; $script:heldKey = Get-Vk $arg; [Zv]::Key($script:heldKey, $false) }
        'keyup' { [Zv]::Key((Get-Vk $arg), $true); $script:heldKey = $null }
        'drag-preview' {
            # drag-preview <dx> [shot]: drags the splitter left of the preview; the shot is taken before the release.
            $dx, $name = $arg -split ' '
            $r = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$r) | Out-Null
            $box = $ae::FromHandle($script:hwnd).FindFirst($tree::Descendants, [System.Windows.Automation.PropertyCondition]::new($ae::AutomationIdProperty, 'PreviewSplitter'))
            if (-not $box) { throw 'No preview splitter' }
            $b = $box.Current.BoundingRectangle; $x = [int]($b.X + $b.Width / 2) - $r.L; $y = [int]($b.Y + $b.Height / 2) - $r.T
            Invoke-Step "down $x,$y"; Invoke-Step "move $($x + [int]$dx),$y"
            if ($name) { Invoke-Step "shot $name" }
            Invoke-Step 'up'
        }
        'drag-scrollbar' {
            # drag-scrollbar <@row> <dy>: drags the scroll bar thumb at the right-hand edge of the row's column.
            $p, $dy = $arg -split ' '; $name = $p.TrimStart('@')
            $h = @(Get-Rows | Where-Object Name -eq $name)[0]
            $r = New-Object Zv+RECT; [Zv]::GetWindowRect($script:hwnd, [ref]$r) | Out-Null
            $x = $h.X + $h.W + 9 - $r.L; $y = $h.Y - $r.T
            Invoke-Step "down $x,$y"; Invoke-Step "move $x,$($y + [int]$dy)"; Invoke-Step 'up'
        }
        'bigfile' { $p, $mb = $arg -split ' '; $f = [System.IO.File]::Create((Join-Path $work $p)); $f.SetLength([long]$mb * 1MB); $f.Dispose(); Start-Sleep -Milliseconds 300 }
        'remove' {
            $p = [System.IO.Path]::GetFullPath((Join-Path $work $arg))
            if (-not $p.StartsWith($work + '\')) { throw "$p is outside the fixture" }
            [System.IO.File]::Delete($p); Start-Sleep -Milliseconds 900
        }
        'video' {
            if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'SKIP: no ffmpeg on this PC' }
            ffmpeg -loglevel error -y -f lavfi -i testsrc=duration=2:size=320x240:rate=10 -pix_fmt yuv420p (Join-Path $work $arg)
            Start-Sleep -Milliseconds 600
        }
        'restart' { Stop-App; Start-App; $script:app = Get-App; $script:hwnd = $script:app.MainWindowHandle }
        'texts' { (Get-Texts) -join "`n" }
        'rows' { (Get-Rows | ForEach-Object { '{0} @{1},{2}' -f $_.Name, $_.X, $_.Y }) -join "`n" }
        'log' { Get-Content $log -Tail ([int]($arg ? $arg : 15)) -Encoding utf8 }
        'files' { Get-ChildItem (Join-Path $work ($arg ?? '.')) | ForEach-Object { '{0} {1}' -f $_.Name, ($_.PSIsContainer ? '<dir>' : $_.Length) } }
        'touch' { [System.IO.File]::WriteAllText((Join-Path $work $arg), 'made outside the app'); Start-Sleep -Milliseconds 900 }
        default { throw "Unknown step '$step'" }
    }
}

function Start-App {
    Remove-Item $log -ErrorAction SilentlyContinue
    # Through the shell, so the app does not inherit our output handle: with it, "drive.ps1 ... | grep"
    # would only end when the app does. The shell takes the environment from this process.
    # USERPROFILE moves %APPDATA% / %LOCALAPPDATA% / Desktop as the app sees them; TEMP moves the log.
    $env2 = @{ USERPROFILE = $home2; APPDATA = "$home2\AppData\Roaming"; LOCALAPPDATA = "$home2\AppData\Local"; TEMP = $tmp; TMP = $tmp }
    $old = @{}
    foreach ($n in $env2.Keys) { $old[$n] = [Environment]::GetEnvironmentVariable($n) }
    try {
        foreach ($n in $env2.Keys) { [Environment]::SetEnvironmentVariable($n, $env2[$n]) }
        $info = [System.Diagnostics.ProcessStartInfo]::new($Exe, '--debug-input')
        $info.UseShellExecute = $true; $info.WorkingDirectory = $work
        $p = [System.Diagnostics.Process]::Start($info)
    }
    finally { foreach ($n in $old.Keys) { [Environment]::SetEnvironmentVariable($n, $old[$n]) } }
    Set-Content $pidFile $p.Id
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not $p.MainWindowHandle -and $sw.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 200; $p.Refresh() }
    if (-not $p.MainWindowHandle) { throw 'No window after 20 s' }
    # WPF sets its own size while it loads; repeat until ours is the one that stays.
    $r = New-Object Zv+RECT
    foreach ($i in 1..10) {
        Start-Sleep -Milliseconds 250
        [Zv]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        if ($i -gt 3 -and $r.R - $r.L -eq $Width -and $r.L -eq 60) { break }
        [Zv]::MoveWindow($p.MainWindowHandle, 60, 40, $Width, $Height, $true) | Out-Null
    }
    # Windows may refuse the foreground to a program started from a script; restoring a minimised window gets it.
    $script:app = $p; $script:hwnd = $p.MainWindowHandle
    foreach ($i in 1..3) {
        if ([Zv]::PidOf([Zv]::GetForegroundWindow()) -eq $p.Id) { break }
        [Zv]::ShowWindow($script:hwnd, 6) | Out-Null; [Zv]::ShowWindow($script:hwnd, 9) | Out-Null
        Start-Sleep -Milliseconds 400
    }
    # Keys pressed before the window listens are lost: go on once one has arrived.
    $before = Get-LogCount 'dispatch '
    foreach ($i in 1..10) {
        Send-Chord 'f5'; Start-Sleep -Milliseconds 300
        if ((Get-LogCount 'dispatch ') -gt $before) { return }
    }
    throw 'The window takes no keys'
}

function Stop-App {
    $p = Get-App
    # A fixture file the app opened (Notepad on a .txt) keeps the folder in use: close those, nothing else.
    Get-CimInstance Win32_Process -Filter "ParentProcessId = $($p.Id)" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($work) } |
        ForEach-Object { Stop-Process -Id $_.ProcessId; "closed $($_.Name) on a fixture file" }
    $p.CloseMainWindow() | Out-Null
    if (-not $p.WaitForExit(8000)) { $p.Kill(); 'did not close by itself: killed' } else { 'closed' }
    Remove-Item $pidFile
}

# Never leave a button or a modifier down behind us.
function Clear-Held {
    if ($script:held) { [Zv]::Mouse(4, 0); $script:held = $false }
    if ($script:heldKey) { [Zv]::Key($script:heldKey, $true); $script:heldKey = $null }
}

function Send-Hold([string]$arg) {
    # hold <chord> <ms>: auto-repeat, as a held key does.
    Assert-Front
    $k, $ms = $arg -split ' '; $code = Get-Vk $k; $sw = [Diagnostics.Stopwatch]::StartNew()
    try { while ($sw.ElapsedMilliseconds -lt [int]$ms) { [Zv]::Key($code, $false); Start-Sleep -Milliseconds 30 } }
    finally { [Zv]::Key($code, $true) }
}

switch ($Command) {
    'start' {
        if (Test-Path $pidFile) { try { $null = Get-App; throw 'Already running. Run: drive.ps1 stop' } catch { if ($_ -match 'Already') { throw } } }
        if ($Build) { dotnet build (Join-Path $repo 'src\Zurari.App') -v q --nologo; if ($LASTEXITCODE) { throw 'Build failed' } }
        if (-not (Test-Path $Exe)) { throw "No $Exe - use -Build" }
        if (-not ($Keep -and (Test-Path $marker))) { New-Fixture }
        Start-App
        $p = Get-App
        "started pid=$($p.Id)`nwork  $work`nshots $shots`nlog   $log"
        Get-Content $log -TotalCount 1 -Encoding utf8
    }
    'do' {
        $script:app = Get-App; $script:hwnd = $script:app.MainWindowHandle; $script:held = $false; $script:at = $null
        $script:failures = 0
        try { foreach ($s in $Steps) { $sw = [Diagnostics.Stopwatch]::StartNew(); Invoke-Step $s; if ($env:ZV_TIME) { "    [$($sw.ElapsedMilliseconds) ms] $s" } } }
        catch { "FAILED at '$s': $($_.Exception.Message)"; exit 1 }
        finally { Clear-Held }
        $null = Get-App
    }
    'check' {
        # check <id or prefix> ...: runs those checks; screenshots are named after the id.
        $script:app = Get-App; $script:hwnd = $script:app.MainWindowHandle
        $script:failures = 0; $ran = 0
        foreach ($c in Get-Checks) {
            $wanted = $false
            foreach ($s in $Steps) { if ($c.Id -eq $s -or ($s -match '^[A-Z]$' -and $c.Id.StartsWith($s))) { $wanted = $true } }
            if (-not $wanted) { continue }
            $ran++; "[$($c.Id)] $($c.Title)"
            $script:held = $false; $script:at = $null
            try { foreach ($s in $c.Steps) { Invoke-Step $s } }
            catch { $script:failures++; "  FAIL step '$s': $($_.Exception.Message)" }
            finally { Clear-Held }
            $null = Get-App
        }
        "ran $ran check(s), $($script:failures) failure(s)"
        if (-not $ran -or $script:failures) { exit 1 }
    }
    'stop' {
        Stop-App
    }
}
