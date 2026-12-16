# Soak test: one test KeyFish runs for hours under typing, and what slowly goes wrong is looked for: memory, handles,
# GDI or USER objects that keep growing, the hook lost, fixes, hotkeys or a chat box that stop working after a while,
# the windows' thread not answering, fixes and hotkeys getting slower.
# Rounds until -Until (or for -Hours): rough typing (ChaosTyper, mixed mode, with the "ghbdtn " sentinel at its end),
# Change case twice on a selection (Typer), and every third round a chat box in Edge (Enter sends the fixed word).
# Every -Idle rounds the keyboard rests for 5 minutes (timers and hooks after a pause). Resources are taken after each
# round into tests\bin\soak\resources.csv; the report is tests\bin\soak\report.txt.
# To stop early and cleanly, create tests\bin\soak.stop. Don't touch the keyboard or mouse while it runs.
# Usage: powershell -ExecutionPolicy Bypass -File tests\soak.ps1 [-Hours 5 | -Until 08:30] [-Ops 300] [-Idle 15] [-Rounds N]
# -ChatOnly: only the chat box in Edge, every round (what a browser opened again and again leaves behind)
param([double]$Hours = 5, [string]$Until, [int]$Ops = 300, [int]$Idle = 15, [int]$Rounds = 0, [switch]$ChatOnly)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $PSScriptRoot 'bin'
$app = Join-Path $bin 'KeyFish.exe'
$out = Join-Path $bin 'soak'
$utf8 = New-Object Text.UTF8Encoding $false
if (-not (Test-Path $app)) { throw "Build tests\bin\KeyFish.exe first" }
$deadline = if ($Until) { $d = [DateTime]::Today + [TimeSpan]::Parse($Until); if ($d -lt (Get-Date)) { $d.AddDays(1) } else { $d } } else { (Get-Date).AddHours($Hours) }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:winexe /out:"$bin\ChaosTyper.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\ChaosTyper.cs"
if ($LASTEXITCODE) { throw 'ChaosTyper.cs did not compile' }
& $csc /nologo /codepage:65001 /target:winexe /out:"$bin\Typer.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\Typer.cs"
if ($LASTEXITCODE) { throw 'Typer.cs did not compile' }
& $csc /nologo /codepage:65001 /out:"$bin\BrowserTyper.exe" "$PSScriptRoot\BrowserTyper.cs"
if ($LASTEXITCODE) { throw 'BrowserTyper.cs did not compile' }
Copy-Item "$PSScriptRoot\chat.html" $bin -Force
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
Remove-Item (Join-Path $bin 'soak.stop') -ErrorAction SilentlyContinue

Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SoakGui {
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);
}
'@

# Settings and lists backed up and restored as in chaos.ps1 (registry through Explorer: a sandboxed shell's writes stay in its sandbox)
$files = 'replacements.txt', 'ignored-words.txt', 'learned-words.txt', 'app-layouts.txt', 'exclusions.txt', 'no-auto-layouts.txt'
$regNames = 'AutoCorrect', 'Sound', 'SwitchWhileTyping', 'Typos', 'Typography', 'QuietFullscreen', 'CorrectionTips', 'IntroShown', 'QuickKey', 'Hints'
$backupDir = Join-Path $PSScriptRoot 'backup-soak'
$script:calls = 0
function Real-Reg($lines) {
  $n = ++$script:calls
  $done = Join-Path $bin "soak-reg-$n.done"
  $script = @('@echo off') + $lines + ('echo done> "' + $done + '"')
  [IO.File]::WriteAllLines((Join-Path $bin "soak-reg-$n.cmd"), [string[]]$script, $utf8)
  Start-Sleep -Milliseconds 800
  explorer.exe (Join-Path $bin "soak-reg-$n.cmd")
  for ($i = 0; $i -lt 150 -and -not (Test-Path $done); $i++) { Start-Sleep -Milliseconds 100 }
  if (-not (Test-Path $done)) { throw 'reg.cmd did not run' }
}
function Set-Real($values) {
  Real-Reg ($values.GetEnumerator() | ForEach-Object {
    if ("$($_.Value)" -ne '') { "reg add HKCU\Software\KeyFish /v $($_.Key) /t REG_DWORD /d $($_.Value) /f >nul" }
    else { "reg delete HKCU\Software\KeyFish /v $($_.Key) /f >nul 2>nul" } })
}
function Get-Real($names) {
  $f = Join-Path $bin 'soak-reg.txt'
  Real-Reg (@('type nul > "' + $f + '"') + ($names | ForEach-Object { '(reg query HKCU\Software\KeyFish /v ' + $_ + ' 2>nul | find "REG_") >> "' + $f + '"' }))
  $found = @{}
  foreach ($l in Get-Content $f) { if ($l -match '^\s*(\S+)\s+REG_DWORD\s+0x([0-9a-fA-F]+)') { $found[$Matches[1]] = [Convert]::ToInt32($Matches[2], 16) } }
  $names | ForEach-Object { "$_=" + $(if ($found.ContainsKey($_)) { $found[$_] } else { '' }) }
}
function Stop-KeyFish { Get-Process KeyFish -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 800 }
function Start-TestKeyFish {
  explorer.exe $app
  for ($i = 0; $i -lt 60 -and -not (Test-Path (Join-Path $bin '~keyfish.running')); $i++) { Start-Sleep -Milliseconds 250 }
  Start-Sleep 4
  if (-not (Test-Path (Join-Path $bin '~keyfish.running'))) { throw 'The test KeyFish did not start in tests\bin' }
}
function Restore-Backup {
  Stop-KeyFish
  foreach ($f in $files) { $p = Join-Path $bin $f; $s = Join-Path $backupDir $f; if (Test-Path $s) { Copy-Item $s $p -Force } elseif (Test-Path $p) { Remove-Item $p } }
  $values = [ordered]@{}
  foreach ($line in Get-Content (Join-Path $backupDir 'registry.txt')) { $n, $v = $line -split '=', 2; $values[$n] = $v }
  Set-Real $values
  $was = Get-Content (Join-Path $backupDir 'running.txt')
  Remove-Item $backupDir -Recurse -Force
  if ($was -eq 'store') { explorer.exe 'shell:AppsFolder\MaximPravko.KeyFish_q2dp1ns3fa4wr!KeyFish' } elseif ($was -and (Test-Path $was)) { explorer.exe $was }
  Remove-Item "$bin\soak-reg*" -ErrorAction SilentlyContinue
}
# The main KeyFish process (the first started; the second is its password check)
function Main-Process {
  Get-Process KeyFish -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app } | Sort-Object StartTime | Select-Object -First 1
}

if (Test-Path (Join-Path $backupDir 'complete')) { Restore-Backup; 'The previous run was cut short: settings restored first' }
elseif (Test-Path $backupDir) { Remove-Item $backupDir -Recurse -Force }
New-Item -ItemType Directory -Force $backupDir | Out-Null
$running = @(Get-Process KeyFish -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -ne $app } | Select-Object -ExpandProperty Path -Unique)
Set-Content (Join-Path $backupDir 'running.txt') $(if ($running | Where-Object { $_ -like '*\WindowsApps\*' }) { 'store' } elseif ($running) { $running[0] } else { '' }) -Encoding utf8
foreach ($f in $files) { $p = Join-Path $bin $f; if (Test-Path $p) { Copy-Item $p (Join-Path $backupDir $f) } }
Get-Real $regNames | Set-Content (Join-Path $backupDir 'registry.txt') -Encoding ascii
Set-Content (Join-Path $backupDir 'complete') 'ok' -Encoding ascii

$report = New-Object Collections.Generic.List[string]
$csv = Join-Path $out 'resources.csv'
'time,round,private MB,working set MB,handles,threads,GDI,USER,processor s,guard private MB,guard handles' | Set-Content $csv -Encoding ascii
$fails = New-Object Collections.Generic.List[string]
$failLog = Join-Path $out 'failures.txt'
$counts = @{ chaos = 0; sentinel = 0; hotkey = 0; hotkeyOk = 0; chat = 0; chatOk = 0; nofocus = 0; restarts = 0 }
$debugLog = Join-Path $bin 'debug-log.txt'
try {
  foreach ($f in $files) { [IO.File]::WriteAllText((Join-Path $bin $f), '', $utf8) }
  Set-Real ([ordered]@{ AutoCorrect = 1; Sound = 0; SwitchWhileTyping = 1; Typos = 0; Typography = 0; QuietFullscreen = 1; CorrectionTips = 2; IntroShown = 1; QuickKey = 1; Hints = 0 })
  Stop-KeyFish
  Set-Content $debugLog '' -Encoding utf8
  Start-TestKeyFish
  $started = Get-Date
  $round = 0
  while ((Get-Date) -lt $deadline -and (-not $Rounds -or $round -lt $Rounds) -and -not (Test-Path (Join-Path $bin 'soak.stop'))) {
    $round++
    $stamp = (Get-Date).ToString('HH:mm:ss')
    if (-not $ChatOnly) {
    # 1. Rough typing with the sentinel
    $o = Join-Path $out 'chaos.txt'
    Start-Process "$bin\ChaosTyper.exe" -ArgumentList @("`"$o`"", (1000 + $round), $Ops, 'mixed', 'sentinel') -Wait
    $t = Get-Content $o -Raw -Encoding utf8
    $counts.chaos++
    if ($t -like 'NOFOCUS*') { $counts.nofocus++ }
    elseif ((($t -split "`r?`n")[-1]) -ceq 'привет ') { $counts.sentinel++ }
    else { $fails.Add("$stamp round ${round}: sentinel not fixed, last line '$((($t -split "`r?`n")[-1]))'"); Add-Content $failLog $fails[-1] -Encoding utf8 }
    # 2. Change case twice on a selection
    Start-Process "$bin\Typer.exe" -ArgumentList "`"$bin\out.txt`" `"hello~~%a~~^&~~~~~~^&~~~~~~`"" -Wait
    $r = Get-Content "$bin\out.txt" -Encoding utf8 -Raw
    $counts.hotkey++
    if ($r -ceq 'HELLO') { $counts.hotkeyOk++ } else { $fails.Add("$stamp round ${round}: Change case gave '$r'"); Add-Content $failLog $fails[-1] -Encoding utf8 }
    }
    # 3. The chat box in Edge, every third round
    if ($ChatOnly -or $round % 3 -eq 0) {
      $pages = "file:///$($bin -replace '\\', '/')"
      Start-Process "$bin\BrowserTyper.exe" -ArgumentList "`"$pages/chat.html`" KFCH `"ghbdtn vbh`$~~~~`" `"$bin\out.txt`"" -Wait
      $r = ((Get-Content "$bin\out.txt" -Encoding utf8 -Raw) -replace ' - \[InPrivate\].*', '').Trim()
      $counts.chat++
      if ($r -ceq 'KFCH:привет мир/') { $counts.chatOk++ } else { $fails.Add("$stamp round ${round}: chat gave '$r'"); Add-Content $failLog $fails[-1] -Encoding utf8 }
    }
    # 4. Resources
    $p = Main-Process
    if (-not $p) {
      $fails.Add("$stamp round ${round}: KEYFISH IS NOT RUNNING, started again")
      $counts.restarts++
      Start-TestKeyFish
      continue
    }
    $p.Refresh()
    $guardP = Get-Process KeyFish -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app -and $_.Id -ne $p.Id } | Select-Object -First 1
    $gdi = [SoakGui]::GetGuiResources($p.Handle, 0); $user = [SoakGui]::GetGuiResources($p.Handle, 1)
    $line = '{0},{1},{2:0.0},{3:0.0},{4},{5},{6},{7},{8:0.0},{9},{10}' -f $stamp, $round, ($p.PrivateMemorySize64 / 1MB), ($p.WorkingSet64 / 1MB), $p.HandleCount, $p.Threads.Count, $gdi, $user, $p.TotalProcessorTime.TotalSeconds,
      $(if ($guardP) { '{0:0.0}' -f ($guardP.PrivateMemorySize64 / 1MB) } else { '' }), $(if ($guardP) { $guardP.HandleCount } else { '' })
    Add-Content $csv $line -Encoding ascii
    # 5. A rest now and then
    if ($round % $Idle -eq 0 -and (Get-Date).AddMinutes(6) -lt $deadline) { Start-Sleep 300 }
  }
  $ended = Get-Date
  Copy-Item $debugLog "$out\debug-log.txt" -ErrorAction SilentlyContinue

  $report.Add(("Soak test: {0:HH:mm} to {1:HH:mm} ({2:0.0} h), {3} rounds" -f $started, $ended, ($ended - $started).TotalHours, $round))
  $report.Add("rough typing: $($counts.chaos) runs, sentinel fixed after $($counts.sentinel), focus lost in $($counts.nofocus)")
  $report.Add("Change case twice: $($counts.hotkeyOk) of $($counts.hotkey)")
  $report.Add("chat box in Edge: $($counts.chatOk) of $($counts.chat)")
  $report.Add("KeyFish restarted after it was gone: $($counts.restarts) times")
  $rows = @(Import-Csv $csv)
  if ($rows.Count -ge 2) {
    foreach ($col in 'private MB', 'working set MB', 'handles', 'threads', 'GDI', 'USER', 'guard private MB', 'guard handles') {
      $v = @($rows | ForEach-Object { $_.$col } | Where-Object { $_ -ne '' } | ForEach-Object { [double]$_ })
      if ($v.Count -lt 2) { continue }
      $q = [Math]::Max(1, [int]($v.Count / 4))
      $first = ($v[0..($q - 1)] | Measure-Object -Average).Average; $last = ($v[($v.Count - $q)..($v.Count - 1)] | Measure-Object -Average).Average
      $report.Add(("{0,-17} first quarter {1,8:0.0}, last quarter {2,8:0.0}, lowest {3,8:0.0}, highest {4,8:0.0}" -f $col, $first, $last, ($v | Measure-Object -Minimum).Minimum, ($v | Measure-Object -Maximum).Maximum))
    }
    $cpu = ([double]$rows[-1].'processor s' - [double]$rows[0].'processor s') / [Math]::Max(1, ($ended - $started).TotalSeconds) * 100
    $report.Add(("processor of the main process: {0:0.00} % of one core on average" -f $cpu))
  }
  $log = @(Get-Content "$out\debug-log.txt" -ErrorAction SilentlyContinue)
  $report.Add("diagnostics: $($log.Count) lines")
  foreach ($pattern in 'error in', 'stuck', 'reinstalled', 'slow hook', 'late hook', "windows' thread", 'not applied', 'clipboard', 'NOT IN PLACE', 'word dropped') {
    $m = @($log | Where-Object { $_ -match [regex]::Escape($pattern) })
    if ($m.Count) { $report.Add("  '$pattern': $($m.Count) lines, e.g. $($m[0].Substring(0, [Math]::Min(160, $m[0].Length)))") }
  }
  # Fix and hotkey times per half-minute summary: their medians and the worst 95th percentile over the night
  $fx = @($log | ForEach-Object { if ($_ -match 'fixes typed in: (\d+) times, median (\d+) ms, 95% (\d+) ms, longest (\d+) ms') { , @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) } })
  if ($fx.Count) { $report.Add(("fixes typed in: {0} fixes; median of the medians {1} ms, worst 95% {2} ms, longest {3} ms" -f ($fx | ForEach-Object { $_[0] } | Measure-Object -Sum).Sum, (@($fx | ForEach-Object { $_[1] } | Sort-Object)[[int]($fx.Count / 2)]), ($fx | ForEach-Object { $_[2] } | Measure-Object -Maximum).Maximum, ($fx | ForEach-Object { $_[3] } | Measure-Object -Maximum).Maximum)) }
  $hk = @($log | ForEach-Object { if ($_ -match 'hotkeys done in: (\d+) times, median (\d+) ms, 95% (\d+) ms, longest (\d+) ms') { , @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) } })
  if ($hk.Count) { $report.Add(("hotkeys done in: {0} hotkeys; median of the medians {1} ms, worst 95% {2} ms, longest {3} ms" -f ($hk | ForEach-Object { $_[0] } | Measure-Object -Sum).Sum, (@($hk | ForEach-Object { $_[1] } | Sort-Object)[[int]($hk.Count / 2)]), ($hk | ForEach-Object { $_[2] } | Measure-Object -Maximum).Maximum, ($hk | ForEach-Object { $_[3] } | Measure-Object -Maximum).Maximum)) }
  $hookMax = @($log | ForEach-Object { if ($_ -match 'hook ([\d.]+) ms on average, ([\d.]+) ms at most') { [double]$Matches[2] } })
  if ($hookMax.Count) { $report.Add(("keyboard hook: longest per half minute up to {0} ms; half-minutes with over 5 ms: {1} of {2}" -f ($hookMax | Measure-Object -Maximum).Maximum, @($hookMax | Where-Object { $_ -gt 5 }).Count, $hookMax.Count)) }
  $report.Add("failures: $($fails.Count)")
  $fails | Select-Object -First 30 | ForEach-Object { $report.Add("  $_") }
}
finally {
  Remove-Item $debugLog -ErrorAction SilentlyContinue
  Restore-Backup
  $report | Set-Content "$out\report.txt" -Encoding utf8
}
$report
