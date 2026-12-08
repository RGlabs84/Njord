# server-smoke.ps1 [-Wait SEC] : headless dedicated-server smoke for Njord on WINDOWS (9L checks included).
# Copied from AwayFromHome's tools/server-smoke.ps1 (itself DvergrAllies', itself BlightedHeart's); Njord's log lines swapped in.
#
# ALWAYS through the machine's gate:
#   powershell -NoProfile -ExecutionPolicy Bypass -File $env:USERPROFILE\valheim-testbed\heavy.ps1 6G njord-server <this file>
#
# Boots a private copy of the dedicated server (%USERPROFILE%\valheim-testbed\autotest-njord-smoke\server-game) with BepInEx
# 5.4.2360 + Njord (bin/), a fresh world, waits for it, lets zones settle 30 s, and stops it (a hidden Windows server cannot be
# sent Ctrl+C: it is killed; the shutdown save is not checked here; tools/njord-autotest/run-mp.ps1 checks a real save).
# Patches: Njord logs "Invoking <rune>..." before each Harmony class and its success line right after; a failed rune logs nothing
# more unless debug is on, so a rune counts as bound only when its next Njord line is not another "Invoking".
# 9L: a Swedish translation override (one real key, one unknown) and a broken French file: the override must load, the broken
# file only warn. The registry (HKCU\Software\IronGate) is exported before and put back after.
# Exit 0 PASS, 1 FAIL, 4 NOT ASSESSED, 2/3 could not run.
param([int]$Wait = 300)
$ErrorActionPreference = 'Stop'
$Mod = (Resolve-Path "$PSScriptRoot\..").Path
$LT = (Resolve-Path "$Mod\..\libs-Tools").Path
$Steam = 'C:\Program Files (x86)\Steam\steamapps\common\Valheim dedicated server'
$Base = "$env:USERPROFILE\valheim-testbed\autotest-njord-smoke"
$Game = "$Base\server-game"
$Pack = "$Base\pack\BepInExPack_Valheim"
$Dll = "$Mod\bin\Njord.dll"
$Out = "$Base\server-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
$Version = (Select-String "$Mod\Njord.csproj" -Pattern '<NjordVersion>([^<]+)</NjordVersion>').Matches[0].Groups[1].Value
# the English source's keys (Translations/English/njord.json, one "njord_..." key per line)
$Tokens = ([regex]::Matches((Get-Content "$Mod\Translations\English\njord.json" -Raw -Encoding utf8), '(?m)^\s*"njord_\w+"\s*:')).Count
# every BindRune(...) call in the patch caller, the method's own definition left out
$Runes = @(Select-String "$Mod\Patches\NjordPatchCaller.cs" -Pattern '^\s*BindRune\(').Count

foreach ($f in @($Dll, "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip", "$Steam\valheim_server.exe")) { if (-not (Test-Path $f)) { Write-Output "smoke: missing $f"; exit 2 } }
$newer = @(Get-ChildItem $Mod -Include *.cs, *.json -Recurse -File | Where-Object { $_.FullName -notmatch '\\(bin|obj|tools|screenshots|screenshots-review|HexiumDist)\\' -and $_.LastWriteTime -gt (Get-Item $Dll).LastWriteTime })
if ($newer.Count) { Write-Output "smoke: $($newer[0].Name) is newer than the DLL - rebuild first"; exit 2 }
if (@(Get-Process valheim_server -ErrorAction SilentlyContinue).Count -gt 0) { Write-Output 'smoke: a valheim_server is already running: not starting'; exit 3 }

New-Item -ItemType Directory -Force $Out, "$Out\saves" | Out-Null
robocopy $Steam $Game /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Write-Output "smoke: copying the server failed (robocopy $LASTEXITCODE)"; exit 2 }
if (-not (Test-Path $Pack)) { Expand-Archive "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip" (Split-Path $Pack) -Force }
Copy-Item "$Pack\winhttp.dll", "$Pack\doorstop_config.ini" $Game -Force

$Prof = "$Out\profile"
$tr = "$Prof\BepInEx\config\Njord\Translations"
foreach ($d in 'BepInEx\plugins\Wubarrk-Njord', 'BepInEx\patchers', 'BepInEx\config') { New-Item -ItemType Directory -Force "$Prof\$d" | Out-Null }
New-Item -ItemType Directory -Force "$tr\Swedish", "$tr\French" | Out-Null
Copy-Item "$Pack\BepInEx\core" "$Prof\BepInEx\" -Recurse
Copy-Item "$Pack\BepInEx\config\BepInEx.cfg" "$Prof\BepInEx\config\"
Copy-Item $Dll, "$Mod\bin\Njord.pdb" "$Prof\BepInEx\plugins\Wubarrk-Njord\"
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText("$tr\Swedish\test.json", "{ `"njord_capsize_righted`": `"Njord rattar henne.`", `"njord_not_a_key`": `"x`" }`n", $utf8)
[IO.File]::WriteAllText("$tr\French\broken.json", "{ `"njord_capsize_righted`": `"oops", $utf8)

$RegKey = 'HKCU\Software\IronGate'
cmd /c "reg export `"$RegKey`" `"$Out\registry-before.reg`" /y >nul 2>&1"
$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
$Port = @(2650, 2652, 2654, 2656) | Where-Object { $used -notcontains $_ -and $used -notcontains ($_ + 1) } | Select-Object -First 1
if (-not $Port) { Write-Output 'smoke: ports 2650-2657 are all in use'; exit 3 }
"date $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); Njord $Version sha256 $((Get-FileHash $Dll).Hash.ToLower()); port $Port" | Tee-Object "$Out\run-info.txt"

$env:SteamAppId = '892970'
$p = Start-Process -FilePath "$Game\valheim_server.exe" -WorkingDirectory $Game -PassThru -WindowStyle Hidden -ArgumentList @(
  '--doorstop-enabled', 'true', '--doorstop-target-assembly', "`"$Prof\BepInEx\core\BepInEx.Preloader.dll`"",
  '-nographics', '-batchmode', '-name', 'NjordSmoke', '-port', "$Port", '-world', 'NjordDedi', '-password', 'njsmoke1234',
  '-public', '0', '-savedir', "`"$Out\saves`"", '-logFile', "`"$Out\console.log`"")
Write-Output "smoke: server pid $($p.Id), port $Port, waiting up to ${Wait}s"
$ready = $false; $t0 = Get-Date
while (-not $p.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt $Wait) {
  Start-Sleep -Seconds 5
  if (Select-String -Path "$Out\console.log" -Pattern 'Game server connected|Done generating locations|Opened Steam server' -Quiet -ErrorAction SilentlyContinue) {
    $ready = $true; Write-Output "smoke: server up after ~$([int]((Get-Date) - $t0).TotalSeconds) s; letting zones settle 30 s"; Start-Sleep -Seconds 30; break
  }
}
$exitedEarly = $p.HasExited
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; Start-Sleep -Seconds 3 }
Remove-Item Env:\SteamAppId -ErrorAction SilentlyContinue
cmd /c "reg export `"$RegKey`" `"$Out\registry-after.reg`" /y >nul 2>&1"
$regDiff = @(Compare-Object (Get-Content "$Out\registry-before.reg") (Get-Content "$Out\registry-after.reg") | ForEach-Object { $_.InputObject })
$regKeys = @($regDiff | Where-Object { $_ -match '^"' } | ForEach-Object { ($_ -split '=')[0].Trim('"') } | Sort-Object -Unique)
$regForeign = @($regKeys | Where-Object { $_ -notmatch '^(unity\.player_session|unity_connect\.)' })
if ($regDiff.Count -gt 0) { cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"; cmd /c "reg import `"$Out\registry-before.reg`" >nul 2>&1" }
cmd /c "reg export `"$RegKey`" `"$Out\registry-restored.reg`" /y >nul 2>&1"
$regRestored = -not (Compare-Object (Get-Content "$Out\registry-before.reg") (Get-Content "$Out\registry-restored.reg"))

$log = "$Prof\BepInEx\LogOutput.log"
$L = if (Test-Path $log) { @(Get-Content $log -Encoding utf8) } else { @() }
$NL = @($L | Where-Object { $_ -match '^\[\w+\s*:\s*Njord\]' })
Write-Output '==== Njord lines (BepInEx log, first 12)'
$NL | Select-Object -First 12
$allErrs = @($L | Where-Object { $_ -match '\[(Error|Fatal)|Exception|NullReference' })
$errs = @($allErrs | Where-Object { $_ -match 'Njord' })
Write-Output "==== $($allErrs.Count) error / exception line(s), $($errs.Count) naming Njord"
$allErrs | Group-Object | ForEach-Object { "  $($_.Count)x $($_.Name)" } | Select-Object -First 30

$nMod = @($L | Where-Object { $_ -match "Loading \[Njord $([regex]::Escape($Version))\]" }).Count
$woke = @($NL | Where-Object { $_ -match 'The runes awaken' }).Count -ge 1
$invoked = 0; $bound = 0; $unbound = @()
for ($i = 0; $i -lt $NL.Count; $i++) {
  if ($NL[$i] -match 'Invoking (.+?)\s*\u2026') {
    $invoked++
    if ($i + 1 -lt $NL.Count -and $NL[$i + 1] -notmatch 'Invoking ') { $bound++ } else { $unbound += $Matches[1] }
  }
}
$scribe = @($L | Where-Object { $_ -match 'Rune.scribe' }).Count
$locLine = @($NL | Where-Object { $_ -match 'Localization: ' }) | Select-Object -First 1
$svOk = @($L | Where-Object { $_ -match 'Translation override loaded: Swedish/test\.json' }).Count -eq 1
$unkOk = @($L | Where-Object { $_ -match 'Swedish.test\.json: 1 unknown key\(s\) ignored' -and $_ -match '\[Warning' }).Count -eq 1
$brokenWarn = @($L | Where-Object { $_ -match 'French.broken\.json skipped' -and $_ -match '\[Warning' }).Count -eq 1
$locOk = $locLine -match 'Localization: 11 languages' -and $locLine -match 'Swedish 1' -and $locLine -match "of $Tokens tokens"
$tmpl = Test-Path "$tr\TEMPLATE-English.json"

$why = ''
if (-not (Test-Path $log)) { $why = 'no BepInEx log: BepInEx never started' }
elseif ($exitedEarly) { $why = 'the server exited by itself before it was stopped' }
elseif (-not $ready) { $why = "the world never came up within ${Wait}s" }
elseif ($nMod -eq 0) { $why = "no 'Loading [Njord $Version]' line" }
$checks = @(
  @("Njord $Version loaded on a dedicated server (BepInEx 'Loading' line; the runes awaken: $woke)", ($nMod -eq 1 -and $woke)),
  @("every rune invoked: $invoked of $Runes BindRune calls in Patches/NjordPatchCaller.cs", ($invoked -eq $Runes)),
  @("every rune bound: $bound of $invoked$(if ($unbound.Count) { '; not bound: ' + ($unbound -join ', ') }); $scribe rune-scribe failure note(s)", ($bound -eq $invoked -and $invoked -gt 0 -and $scribe -eq 0)),
  @("9L: 11 languages (10 built in + the Swedish override) of $Tokens tokens: $locLine", [bool]$locOk),
  @('9L: Swedish override loaded', $svOk),
  @('9L: its unknown key ignored with a warning', $unkOk),
  @('9L: broken French file skipped with a warning', $brokenWarn),
  @('9L: TEMPLATE-English.json written beside the overrides', $tmpl),
  @("0 error / exception lines naming Njord ($($errs.Count); $($allErrs.Count - $errs.Count) other)", ($errs.Count -eq 0)),
  @("registry $RegKey exactly as before ($(if ($regKeys.Count) { "the run wrote $($regKeys -join ', '); put back" } else { 'untouched' }))", $regRestored),
  @("registry: no player setting written ($(if ($regForeign.Count) { $regForeign -join ', ' } else { 'only Unity session bookkeeping' }))", ($regForeign.Count -eq 0))
)
$nf = 0
foreach ($c in $checks) { if (-not $c[1]) { $nf++ }; Write-Output ("{0}  {1}" -f $(if ($c[1]) { 'PASS' } else { 'FAIL' }), $c[0]) }
$v = if ($why) { 'NOT ASSESSED' } elseif ($nf -gt 0) { 'FAIL' } else { 'PASS' }
if ($nf -gt 0) { $v = 'FAIL' }
Write-Output "==== VERDICT: $v  ($nf failed of $($checks.Count) checks; ready=$ready)"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output '     note: the shutdown save is not checked here (the hidden server is killed; run-mp.ps1 checks a real save); no client joined'
Write-Output "all output: $Out"
exit $(switch ($v) { 'PASS' { 0 } 'FAIL' { 1 } default { 4 } })
