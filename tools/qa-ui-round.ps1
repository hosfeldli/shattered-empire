# QA UI round (fb/qamove, 2026-12-28): drives a built Windows player with real mouse and keyboard input (SendInput) in
# the 'fbqa' sandbox staging (server/sim/devQaScenario.js: an idle army of 120 beside your headquarters, two targets),
# and saves a screenshot after every step, so selection, orders, the wheels and the HUD are checked as a player meets
# them. Starts a local server from this checkout and stops it (and the player) at the end.
#   powershell -File tools/qa-ui-round.ps1 -Player D:\...\ShatteredEmpires.exe -Out D:\...\qa_ui [-Port 8139] [-Width 1600 -Height 900]
param([string]$Player, [string]$Out, [int]$Port = 8139, [int]$Width = 1408, [int]$Height = 792, [string]$Steps = 'all')
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
# another player running (another lane's capture): wait for it, the input must not reach it
for ($w = 0; $w -lt 120 -and (Get-Process ShatteredEmpires -ErrorAction SilentlyContinue); $w++) { Start-Sleep 10 }
if (Get-Process ShatteredEmpires -ErrorAction SilentlyContinue) { throw 'another player is still running' }
$root = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class QaIn {
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] public struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public MOUSEINPUT mi; [FieldOffset(8)] public KEYBDINPUT ki; }
  [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] i, int size);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  public static void Mouse(uint flags, uint data = 0) { var a = new INPUT[1]; a[0].type = 0; a[0].mi.dwFlags = flags; a[0].mi.mouseData = data; SendInput(1, a, Marshal.SizeOf(typeof(INPUT))); }
  public static void Key(ushort vk, bool up) { var a = new INPUT[1]; a[0].type = 1; a[0].ki.wVk = vk; a[0].ki.dwFlags = up ? 2u : 0u; SendInput(1, a, Marshal.SizeOf(typeof(INPUT))); }
}
"@
[QaIn]::SetProcessDPIAware() | Out-Null   # physical pixels for the cursor, the client rect and the capture
$log = Join-Path $Out 'qa-ui.log'
"QA UI round $(Get-Date -Format s)" | Out-File $log -Encoding utf8
function Note($s) { $s | Out-File $log -Append -Encoding utf8; Write-Host $s }

$snap = Join-Path $env:TEMP ("se-qaui-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $snap | Out-Null
$env:PORT = "$Port"; $env:SNAPSHOT_DIR = $snap
$server = Start-Process -FilePath node -ArgumentList 'server/index.js' -WorkingDirectory $root -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $Out 'server.out') -RedirectStandardError (Join-Path $Out 'server.err')
Start-Sleep 4
$plog = Join-Path $Out 'player.log'
$p = Start-Process -FilePath $Player -ArgumentList @('-mode', 'sandbox', '-battle', 'fbqa', '-server', "ws://127.0.0.1:$Port/ws", '-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height", '-no-intro', '-quality', 'medium', '-logFile', $plog) -PassThru
try {
  $h = [IntPtr]::Zero
  for ($i = 0; $i -lt 60 -and $h -eq [IntPtr]::Zero; $i++) { Start-Sleep 1; $p.Refresh(); $h = $p.MainWindowHandle }
  if ($h -eq [IntPtr]::Zero) { throw 'no player window' }
  Note "window $h"
  # the user's standing rule: test runs open on the vertical monitor (DISPLAY2); the window keeps its size
  & powershell -ExecutionPolicy Bypass -File D:/Projects/se_scratch/fb/_tools/place-window.ps1 -ProcessId $p.Id | ForEach-Object { Note "place: $_" }
  Start-Sleep 2
  $rc = New-Object QaIn+RECT; [QaIn]::GetClientRect($h, [ref]$rc) | Out-Null; $Width = $rc.R - $rc.L; $Height = $rc.B - $rc.T; Note "client $Width x $Height"
  Start-Sleep 35   # world build, the descent, the staging
  function Focus { [QaIn]::ShowWindow($h, 9) | Out-Null; [QaIn]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 150 }
  function Origin { $pt = New-Object QaIn+POINT; [QaIn]::ClientToScreen($h, [ref]$pt) | Out-Null; return $pt }
  # input goes only to our own window: another lane's player on this shared PC must never get it
  function Ours { if ([QaIn]::GetForegroundWindow() -ne $h) { Focus }; if ([QaIn]::GetForegroundWindow() -ne $h) { Note "skipped input: the player is not in front"; return $false }; return $true }
  function At([double]$fx, [double]$fy) { $o = Origin; [QaIn]::SetCursorPos([int]($o.X + $fx * $Width), [int]($o.Y + $fy * $Height)) | Out-Null; Start-Sleep -Milliseconds 60 }
  function LClick($fx, $fy) { if (!(Ours)) { return }; At $fx $fy; [QaIn]::Mouse(2); Start-Sleep -Milliseconds 50; [QaIn]::Mouse(4); Start-Sleep -Milliseconds 120 }
  function RClick($fx, $fy) { if (!(Ours)) { return }; At $fx $fy; [QaIn]::Mouse(8); Start-Sleep -Milliseconds 50; [QaIn]::Mouse(16); Start-Sleep -Milliseconds 120 }
  function DblClick($fx, $fy) { LClick $fx $fy; Start-Sleep -Milliseconds 60; [QaIn]::Mouse(2); Start-Sleep -Milliseconds 40; [QaIn]::Mouse(4); Start-Sleep -Milliseconds 150 }
  function Drag($x0, $y0, $x1, $y1, [int]$down = 2, [int]$up = 4) { if (!(Ours)) { return }; At $x0 $y0; [QaIn]::Mouse($down); for ($k = 1; $k -le 12; $k++) { At ($x0 + ($x1 - $x0) * $k / 12) ($y0 + ($y1 - $y0) * $k / 12) }; [QaIn]::Mouse($up); Start-Sleep -Milliseconds 200 }
  function Wheel([int]$n) { [QaIn]::Mouse(0x800, [uint32]($n * 120 -band 0xffffffff)); Start-Sleep -Milliseconds 100 }
  function Key([int]$vk, [int[]]$mods = @()) { if (!(Ours)) { return }; foreach ($m in $mods) { [QaIn]::Key($m, $false) }; [QaIn]::Key($vk, $false); Start-Sleep -Milliseconds 40; [QaIn]::Key($vk, $true); foreach ($m in $mods) { [QaIn]::Key($m, $true) }; Start-Sleep -Milliseconds 200 }
  $script:n = 0
  function Shot($name) {
    $o = Origin; $bmp = New-Object System.Drawing.Bitmap $Width, $Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($o.X, $o.Y, 0, 0, $bmp.Size); $g.Dispose()
    $script:n++; $f = Join-Path $Out ('{0:D2}_{1}.png' -f $script:n, $name); $bmp.Save($f); $bmp.Dispose(); Note "shot $f"
  }
  $CTRL = 0x11; $SHIFT = 0x10; $ESC = 0x1B
  Focus; Shot 'start'
  # frame the army: select every unit (Ctrl+A), keep it as group 9, double-tap 9 to jump the camera there, Escape
  Key 0x41 @($CTRL); Key 0x39 @($CTRL); Key 0x39; Start-Sleep -Milliseconds 80; Key 0x39; Start-Sleep 2; Key $ESC; Start-Sleep -Milliseconds 300; Shot 'framed'
  # 1. box selection over the army block (the camera opens on the headquarters; the army stands beside it)
  Focus; Drag 0.20 0.20 0.80 0.80; Start-Sleep 1; Shot 'box_select_centre'
  # 2. a plain move across the field (right-click), then after 2 s and 8 s
  Focus; RClick 0.85 0.30; Start-Sleep -Milliseconds 300; Shot 'move_issued'; Start-Sleep 2; Shot 'move_2s'; Start-Sleep 6; Shot 'move_8s'
  # 3. control group: Ctrl+1, Escape, 1 (recall), 1 twice (jump)
  Focus; Key 0x31 @($CTRL); Key $ESC; Start-Sleep -Milliseconds 300; Shot 'deselected'; Key 0x31; Start-Sleep -Milliseconds 300; Shot 'group1_recalled'; Key 0x31; Start-Sleep -Milliseconds 100; Key 0x31; Start-Sleep 1; Shot 'group1_jump'
  # 4. select every unit (Ctrl+A), attack-move (F, then left-click), hold (H), stance (S)
  Focus; Key 0x41 @($CTRL); Start-Sleep -Milliseconds 400; Shot 'select_all'
  Key 0x46; Start-Sleep -Milliseconds 300; Shot 'attack_cursor'; LClick 0.50 0.25; Start-Sleep 2; Shot 'attack_move_2s'
  Key 0x48; Start-Sleep 1; Shot 'hold'; Key 0x53; Start-Sleep -Milliseconds 400; Shot 'stance_cycled'
  # 5. idle units (F1), double-click a unit (all of its type on screen), Q (select type), Escape
  Key 0x70; Start-Sleep 1; Shot 'idle_f1'; DblClick 0.5 0.5; Start-Sleep -Milliseconds 400; Shot 'double_click'; Key 0x51; Start-Sleep -Milliseconds 400; Shot 'select_type_q'; Key $ESC
  # 6. the wheels: build (B), command (C), terrain (T); the base wheel (click the headquarters at the screen centre after Backspace)
  Key 0x42; Start-Sleep -Milliseconds 600; Shot 'build_wheel'; Key $ESC; Key 0x43; Start-Sleep -Milliseconds 600; Shot 'command_wheel'; Key $ESC
  Key 0x54; Start-Sleep -Milliseconds 600; Shot 'terrain_wheel'; Key $ESC
  Key 0x08; Start-Sleep 1; LClick 0.5 0.5; Start-Sleep 1; Shot 'base_wheel'; Key $ESC
  # 7. HUD: event log (L), diagnostics (F3), pause (P), speed up (=), help (F1 with Shift? no: the menu), minimap click
  Key 0x4C; Start-Sleep -Milliseconds 600; Shot 'event_log'; Key 0x4C
  Key 0x72; Start-Sleep -Milliseconds 600; Shot 'diagnostics'; Key 0x72
  Key 0x50; Start-Sleep 1; Shot 'pause'; Key 0x50; Start-Sleep -Milliseconds 500
  Key 0xBB; Start-Sleep 1; Shot 'speed_faster'; Key 0xBD
  LClick 0.08 0.88; Start-Sleep 1; Shot 'minimap_click'
  Key 0x20; Start-Sleep 1; Shot 'alert_space'
  Key $ESC; Start-Sleep 1; Shot 'escape_menu'; Key $ESC
  # 8. air: select all, then only the aircraft? (no hotkey exists): box the helicopters near the HQ
  Key 0x08; Start-Sleep 1; Drag 0.40 0.40 0.60 0.60; Start-Sleep -Milliseconds 400; Shot 'box_hq_air'
  Key 0x50; Start-Sleep -Milliseconds 400; Shot 'air_patrol_cursor'; Key $ESC
  Note 'done'
} finally {
  Start-Sleep 1
  if (!$p.HasExited) { Stop-Process -Id $p.Id -Force }
  if (!$server.HasExited) { Stop-Process -Id $server.Id -Force }
  Remove-Item -Recurse -Force $snap -ErrorAction SilentlyContinue
}
