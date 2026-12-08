# run-mp.ps1 [-Keep] [-Dry] : Njord's TWO-PARTY test on WINDOWS (port of run-mp.sh, 2026-12-07; same driver, same checks).
#
# A throwaway dedicated server (port 2630, not public, its own save folder, seed SailTest01) running Njord + the driver in its
# server role, and the real Valheim client (windowed 1280 x 720) joining it twice:
#   session 1  owner change, deals and a trade-goods sale settled by the server, two buyers for the last item, and a deal
#              sent with the client killed before the answer (the dropped buyer);
#   server     stopped WITH A SAVE and started again;
#   session 2  the dropped deal waits as an owed row, its nonce is still refused, it is collected once.
# Two clients on one Steam account would show the server the same Steam id, so the server plays the second party.
#
# How it differs from run-mp.sh (Linux):
#   - no fake HOME: the client's characters and worlds go to <run>\client-saves (NJ_AUTOTEST_SAVEDIR -> Utils.SetSaveDataPath),
#     the server's to <run>\saves (-savedir); the registry (HKCU\Software\IronGate) is exported before and put back after, and the
#     real game data (AppData\LocalLow\IronGate, Steam Cloud 892970) is hashed before and after;
#   - the stop: a hidden Windows server cannot be sent Ctrl+C. The runner drops stop-request.txt in the server's out folder; the
#     driver saves the world (ZNet.Save sync) and quits (src/Multiplayer.cs MpServerMain). Killed only if it does not.
#   - the game copies: the client is MIRRORED to autotest-njord\client-game (shared with run-autotest.ps1, which never runs at the
#     same time: both refuse while any Valheim runs), the server to autotest-njord-mp\server-game. BepInEx only there.
#
# ALWAYS through the gate, from the mod folder (a server AND a client: one heavy job):
#     powershell -NoProfile -ExecutionPolicy Bypass -File $env:USERPROFILE\valheim-testbed\heavy.ps1 12G njord-mp powershell -NoProfile -ExecutionPolicy Bypass -File tools\njord-autotest\run-mp.ps1
# Needs: Steam running, both Valheim installs, both builds (Njord.csproj -> bin\Njord.dll, NjordAutoTest.csproj -> bin\NjordAutoTest.dll).
# It takes over the screen for ~20 minutes: run it only on the owner's go.
# Results: %USERPROFILE%\valheim-testbed\autotest-njord-mp\runs\<stamp>\ . Exit 0 PASS, 1 FAIL, 2 setup error, 3 not safe to start, 4 NOT ASSESSED.
param([switch]$Keep, [switch]$Dry)
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = (Resolve-Path "$Mod\..\libs-Tools").Path
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamRoot = "C:\Program Files (x86)\Steam"
$SteamClient = "$SteamRoot\steamapps\common\Valheim"
$SteamServer = "$SteamRoot\steamapps\common\Valheim dedicated server"
$TB = "$env:USERPROFILE\valheim-testbed"
$Base = "$TB\autotest-njord-mp"
$ClientGame = "$TB\autotest-njord\client-game"
$ServerGame = "$Base\server-game"
$Pack = "$Base\pack"
$ModDll = "$Mod\bin\Njord.dll"
$DriverDll = "$Here\bin\NjordAutoTest.dll"
$Port = 2630; $Password = "njmp2630"   # throwaway local test server only, not public
$Version = ([xml](Get-Content "$Mod\Njord.csproj" -Raw)).Project.PropertyGroup.NjordVersion | Where-Object { $_ } | Select-Object -First 1
$Ts = Get-Date -Format yyyyMMdd-HHmmss
$W = "$Base\runs\$Ts"

function Log($text) { $line = "[mp $(Get-Date -Format HH:mm:ss)] $text"; Write-Output $line; Add-Content "$W\rig.log" $line -Encoding utf8 }

# ---- preflight (nothing changes before these pass) ------------------------------------------------------------------------------------------------
foreach ($f in @($ModDll, $DriverDll, $BepZip, "$SteamServer\valheim_server.exe", "$SteamClient\valheim.exe")) { if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 } }
$newer = @(Get-ChildItem $Mod -Recurse -Include *.cs, *.json -File | Where-Object { $_.FullName -notmatch '\\(tools|bin|obj|HexiumDist|screenshots|LOG to debug)\\' -and $_.LastWriteTime -gt (Get-Item $ModDll).LastWriteTime })
if ($newer.Count -gt 0) { Write-Output "the mod source is newer than $ModDll ($($newer[0].Name)): rebuild first"; exit 2 }
$newerDrv = @(Get-ChildItem "$Here\src" -Filter *.cs -File | Where-Object { $_.LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime })
if ($newerDrv.Count -gt 0) { Write-Output "the driver source is newer than $DriverDll ($($newerDrv[0].Name)): rebuild first"; exit 2 }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "REFUSING: Steam is not running"; exit 3 }
$foreign = @(Get-Process valheim, valheim_server -ErrorAction SilentlyContinue)
if ($foreign.Count -gt 0) { Write-Output "REFUSING: a Valheim client or server is already running (pid $($foreign.Id -join ', ')): the owner may be playing, or another job is running"; exit 3 }
$used = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | ForEach-Object LocalPort)
if ($used -contains $Port -or $used -contains ($Port + 1)) { Write-Output "REFUSING: UDP $Port or $($Port + 1) is in use"; exit 3 }
$freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
if ($freeMb -lt 9000) { Write-Output "REFUSING: only $freeMb MB of RAM free (a server and a client need about 6 GB, plus the desktop)"; exit 3 }
Write-Output "Njord $Version (sha256 $((Get-FileHash $ModDll).Hash.Substring(0,12))), driver $((Get-FileHash $DriverDll).Hash.Substring(0,12)), port $Port, $freeMb MB free"
if ($Dry) { exit 0 }

New-Item -ItemType Directory -Force $W, "$W\saves", "$W\client-saves", "$W\server-out", "$W\client-1", "$W\client-2" | Out-Null
Log "run $Ts"

# ---- private game copies, BepInEx, the mod --------------------------------------------------------------------------------------------------------
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
function Install-Profile($game) {
    Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $game -Force
    if (Test-Path "$game\BepInEx") { Remove-Item "$game\BepInEx" -Recurse -Force }
    New-Item -ItemType Directory -Force "$game\BepInEx\config", "$game\BepInEx\plugins\Wubarrk-Njord", "$game\BepInEx\plugins\NjordAutoTest" | Out-Null
    Copy-Item "$bp\BepInEx\core" "$game\BepInEx\" -Recurse -Force
    Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$game\BepInEx\config\" -Force
    Copy-Item $ModDll "$game\BepInEx\plugins\Wubarrk-Njord\" -Force
    Copy-Item $DriverDll "$game\BepInEx\plugins\NjordAutoTest\" -Force
}
foreach ($pair in @(@($SteamClient, $ClientGame), @($SteamServer, $ServerGame))) {
    Log "mirroring $($pair[0]) into $($pair[1]) (first time: a few GB; afterwards only what changed)"
    robocopy $pair[0] $pair[1] /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Log "copying failed (robocopy $LASTEXITCODE)"; exit 2 }
    Install-Profile $pair[1]
}
Get-ChildItem "$ClientGame\BepInEx\plugins", "$ServerGame\BepInEx\plugins" -Recurse -Filter *.dll | Get-FileHash | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content "$W\dll.sha256"

# The throwaway server's admin list: the Steam account(s) this machine's Steam client is signed in with, so the test client may
# send admin console commands (njord.harbour.forget) to the server. The ids stay in this results folder and are never printed.
$vdf = "$SteamRoot\config\loginusers.vdf"
$ids = @(); if (Test-Path $vdf) { $ids = @([regex]::Matches((Get-Content $vdf -Raw), '"(\d{17})"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) }
Set-Content "$W\saves\adminlist.txt" $ids -Encoding ascii
Log "admin list for the throwaway server: $($ids.Count) account(s)"

# ---- safety baseline: the real game data and the registry -----------------------------------------------------------------------------------------
$RealData = @("$env:USERPROFILE\AppData\LocalLow\IronGate") + @(Get-ChildItem "$SteamRoot\userdata" -Directory -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)\892970" } | Where-Object { Test-Path $_ })
function Hash-Real { $rows = foreach ($d in $RealData) { if (Test-Path $d) { Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { "$((Get-FileHash $_.FullName -ErrorAction SilentlyContinue).Hash)  $($_.FullName)" } } }; @($rows | Sort-Object) }
$realBefore = Hash-Real
$realBefore | Set-Content "$W\real-data-before.txt"
$RegKey = "HKCU\Software\IronGate"
$hadReg = $false
cmd /c "reg query `"$RegKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$RegKey`" `"$W\registry-before.reg`" /y >nul 2>&1"; $hadReg = $true }
Log "safety baseline: $($realBefore.Count) real game-data file(s) hashed; registry $RegKey $(if ($hadReg) { 'exported' } else { 'absent' })"

# ---- server and client ----------------------------------------------------------------------------------------------------------------------------
$Console = "$W\server-console.log"
$script:server = $null
$script:client = $null
$MpVars = "SteamAppId", "NJ_AUTOTEST_OUT", "NJ_AUTOTEST_TIMEOUT", "NJ_AUTOTEST_SAVEDIR", "NJ_MP_ROLE", "NJ_MP_TARGET", "NJ_MP_PASSWORD", "NJ_MP_SESSION", "NJ_MP_STATE"
function Clear-MpEnv { foreach ($v in $MpVars) { Remove-Item "Env:\$v" -ErrorAction SilentlyContinue } }

function Start-Server($label) {
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:NJ_AUTOTEST_OUT = "$W\server-out"; $env:NJ_MP_ROLE = "server"; $env:NJ_AUTOTEST_TIMEOUT = "3000"
    # Each start logs to its own file (Unity truncates -logFile); once it is up, it is appended to server-console.log.
    $logFile = "$W\server-console-$(Get-Date -Format HHmmss).log"
    $script:server = Start-Process "$ServerGame\valheim_server.exe" -WorkingDirectory $ServerGame -PassThru -WindowStyle Hidden -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ServerGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-nographics", "-batchmode", "-name", "NjordMP", "-port", "$Port", "-world", "NjordMP", "-password", $Password,
        "-public", "0", "-savedir", "`"$W\saves`"", "-saveinterval", "1800", "-logFile", "`"$logFile`"")
    Clear-MpEnv
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 400) {
        Start-Sleep -Seconds 2
        if (Select-String -Path $logFile -Pattern "Opened Steam server" -Quiet -ErrorAction SilentlyContinue) {
            Get-Content $logFile | Add-Content $Console
            Start-Sleep -Seconds 5
            Log "server up ($label), pid $($script:server.Id), after $([int]((Get-Date) - $t0).TotalSeconds) s"
            return $true
        }
    }
    Log "server ($label) did not open for joins; see $logFile"
    return $false
}

function Stop-Server {
    if (-not $script:server -or $script:server.HasExited) { return }
    Remove-Item "$W\server-out\stop-saved.txt" -ErrorAction SilentlyContinue
    Set-Content "$W\server-out\stop-request.txt" "stop" -Encoding ascii
    Log "asked the server to save and quit (stop-request.txt)"
    $t0 = Get-Date
    while (-not $script:server.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 90) { Start-Sleep -Seconds 1 }
    $saved = if (Test-Path "$W\server-out\stop-saved.txt") { (Get-Content "$W\server-out\stop-saved.txt" -Raw).Trim() } else { "no stop-saved.txt" }
    if (-not $script:server.HasExited) { Log "server did not quit in 90 s ($saved): killing it"; Stop-Process -Id $script:server.Id -Force; Start-Sleep -Seconds 5 }
    else { Log "server quit: $saved" }
    Copy-Item "$ServerGame\BepInEx\LogOutput.log" "$W\server-out\LogOutput-$(Get-Date -Format HHmmss).log" -ErrorAction SilentlyContinue
}

function Run-Client($session) {
    $O = "$W\client-$session"
    Remove-Item "$O\done.txt" -ErrorAction SilentlyContinue
    Clear-MpEnv
    $env:SteamAppId = "892970"; $env:NJ_AUTOTEST_OUT = $O; $env:NJ_AUTOTEST_TIMEOUT = "900"; $env:NJ_AUTOTEST_SAVEDIR = "$W\client-saves"
    $env:NJ_MP_TARGET = "127.0.0.1:$Port"; $env:NJ_MP_PASSWORD = $Password; $env:NJ_MP_SESSION = "$session"; $env:NJ_MP_STATE = $W
    $script:client = Start-Process "$ClientGame\valheim.exe" -WorkingDirectory $ClientGame -PassThru -ArgumentList @(
        "--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$ClientGame\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-logFile", "`"$O\Player.log`"")
    Clear-MpEnv
    Log "client session $session (pid $($script:client.Id); a Valheim window opens)"
    $t0 = Get-Date; $doneAt = $null
    while (-not $script:client.HasExited -and ((Get-Date) - $t0).TotalSeconds -lt 1100) {
        if (-not $doneAt -and (Test-Path "$O\done.txt")) { $doneAt = Get-Date }
        if ($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 120) { break }
        Start-Sleep -Seconds 2
    }
    if (-not $script:client.HasExited) {
        Log "client $session still up: stopping it"
        $script:client.CloseMainWindow() | Out-Null
        if (-not $script:client.WaitForExit(20000)) { $script:client.Kill(); $script:client.WaitForExit(10000) | Out-Null }
    }
    $script:client = $null
    for ($i = 0; $i -lt 6 -and @(Get-Process valheim -ErrorAction SilentlyContinue).Count -gt 0; $i++) { Start-Sleep -Seconds 5 }
    Copy-Item "$ClientGame\BepInEx\LogOutput.log" "$O\" -ErrorAction SilentlyContinue
    $first = if (Test-Path "$O\results.txt") { (Get-Content "$O\results.txt" -TotalCount 1) } else { "no results" }
    Log "    $first"
}

$ranToEnd = $false
try {
    if (-not (Start-Server "first start")) { throw "server did not start" }
    Run-Client 1
    Log "the dropped deal: giving the server 10 s, then stopping it with a save"
    Start-Sleep -Seconds 10
    Stop-Server
    if (-not (Start-Server "after the restart")) { throw "server did not restart" }
    Run-Client 2
    Stop-Server
    $ranToEnd = $true
}
catch { Log "stopped early: $($_.Exception.Message)" }
finally {
    $ErrorActionPreference = "Continue"
    if ($script:client -and -not $script:client.HasExited) { $script:client.Kill() }
    if ($script:server -and -not $script:server.HasExited) { Stop-Server }
    Clear-MpEnv
    if ($hadReg) {
        cmd /c "reg export `"$RegKey`" `"$W\registry-after-run.reg`" /y >nul 2>&1"
        cmd /c "reg delete `"$RegKey`" /f >nul 2>&1"
        cmd /c "reg import `"$W\registry-before.reg`" >nul 2>&1"
        cmd /c "reg export `"$RegKey`" `"$W\registry-restored.reg`" /y >nul 2>&1"
        $regOk = -not (Compare-Object (Get-Content "$W\registry-before.reg") (Get-Content "$W\registry-restored.reg"))
    } else {
        cmd /c "reg query `"$RegKey`" >nul 2>&1"; if ($LASTEXITCODE -eq 0) { cmd /c "reg delete `"$RegKey`" /f >nul 2>&1" }
        $regOk = $true
    }
    $realAfter = Hash-Real
    $realAfter | Set-Content "$W\real-data-after.txt"
    $realDiff = @(Compare-Object $realBefore $realAfter | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
}

# ---- the verdict: FAIL > NOT ASSESSED > PASS, with the denominator ---------------------------------------------------------------------------------
$Res = "$W\results.txt"
$rows = foreach ($s in "server-out", "client-1", "client-2") {
    if (Test-Path "$W\$s\results.txt") { Get-Content "$W\$s\results.txt" -Encoding utf8 | Where-Object { $_ -match '^(PASS|FAIL|INFO|WARN)' } | ForEach-Object { "[$s] $_" } }
}
$rows += "[rig] $(if ($regOk) { 'PASS' } else { 'FAIL' })  the game's registry settings ($RegKey) are exactly as before"
$rows += "[rig] $(if ($realDiff.Count -eq 0) { 'PASS' } else { 'FAIL' })  the real game data ($($realBefore.Count) file(s)) is byte-identical before and after$(if ($realDiff.Count) { ': SAFETY VIOLATION ' + (($realDiff | Select-Object -First 3) -join ' | ') })"
$rows | Set-Content $Res -Encoding utf8
$nPass = @($rows | Where-Object { $_ -match '\] PASS' }).Count
$nFail = @($rows | Where-Object { $_ -match '\] FAIL' }).Count
$why = ""
function Has($file, $text) { (Test-Path $file) -and (Select-String -Path $file -SimpleMatch $text -Quiet) }
if (-not $ranToEnd) { $why = "the run stopped early (see rig.log)" }
elseif (-not (Has "$W\client-1\results.txt" "state for session 2 written")) { $why = "session 1 never reached the drop" }
elseif (-not (Has "$W\client-1\results.txt" "forget <range> forgets only the sites within it")) { $why = "the harbour-forget check never passed or ran (client not an admin on the server?)" }
elseif (-not (Has "$W\client-2\results.txt" "the dropped buyer collects once")) { $why = "session 2 never reached its last check" }
$nErr = 0
foreach ($f in @(Get-ChildItem "$W\client-*\LogOutput.log", "$W\server-out\LogOutput-*.log" -ErrorAction SilentlyContinue)) {
    $hits = @(Select-String -Path $f.FullName -Pattern '\[(Error|Fatal)|Exception' | Where-Object { $_.Line -notmatch 'RESULT' -and $_.Line -match '(?i)njord' })
    $nErr += $hits.Count
    $hits | Select-Object -First 5 | ForEach-Object { "    $($f.Directory.Name)\$($f.Name): $($_.Line)" }
}
Get-Content $Res -Encoding utf8
$v = if ($nFail -gt 0 -or $nErr -gt 0) { "FAIL" } elseif ($why) { "NOT ASSESSED" } else { "PASS" }
Write-Output ""
Write-Output "==== VERDICT: $v  ($nPass pass, $nFail fail of $($nPass + $nFail) checks; $nErr Njord error lines across the client and server logs)"
if ($why) { Write-Output "     not assessed because: $why" }
Write-Output "all output: $W"
Add-Content $Res "VERDICT: $v" -Encoding utf8
if (-not $Keep) { Remove-Item "$W\client-saves" -Recurse -Force -ErrorAction SilentlyContinue }
exit $(switch ($v) { "PASS" { 0 } "FAIL" { 1 } default { 4 } })
