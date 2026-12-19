# Builds the portable package: downloads pinned components, compiles the plugins
# and the launcher, and writes dist\L4D2-Server (and the zip with -Zip).
param([switch]$Zip)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$root = $PSScriptRoot
$dl = Join-Path $root 'build\dl'
$dist = Join-Path $root 'dist\L4D2-Server'
$files = Join-Path $dist 'files'
$sm = Join-Path $files 'overlay\left4dead2\addons\sourcemod'
$identityBase = 'https://raw.githubusercontent.com/GJKen/L4d2_plugins/bf96a36a84cd6450e01d0479a9c20d81770410f4/%E5%BF%85%E9%80%89-%E4%BF%AE%E5%A4%8D%E5%B9%B8%E5%AD%98%E8%80%85%E8%BA%AB%E4%BB%BD(Merudo,Shadowysn)(v1.7)/left4dead2/addons/sourcemod'

function New-Dir($path) { New-Item -ItemType Directory -Force $path | Out-Null }

function Get-Component($url, $file, $sha256) {
    $target = Join-Path $dl $file
    if (-not (Test-Path -LiteralPath $target)) {
        Write-Host "Downloading $file"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $target
    }
    $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
    if ($hash -ne $sha256) { throw "Checksum mismatch for ${file}: $hash" }
    return $target
}

function Expand-Component($zip) {
    $out = Join-Path $dl ('x_' + [IO.Path]::GetFileNameWithoutExtension($zip))
    if (-not (Test-Path -LiteralPath $out)) {
        New-Dir $out
        # tar skips the odd entry some of these zips contain; required files are checked on copy.
        & "$env:SystemRoot\System32\tar.exe" -xf $zip -C $out
    }
    return $out
}

function Copy-Tree($from, $to) {
    if (-not (Test-Path -LiteralPath $from)) { throw "Missing $from" }
    New-Dir $to
    Get-ChildItem -LiteralPath $from -Force | Copy-Item -Destination $to -Recurse -Force
}

New-Dir $dl
$x = @{}
$components = Get-Content (Join-Path $root 'components.json') -Raw | ConvertFrom-Json
foreach ($c in $components) {
    $path = Get-Component $c.url $c.file $c.sha256
    if ($path.EndsWith('.zip')) { $x[$c.name] = Expand-Component $path } else { $x[$c.name] = $path }
}
$idTxt = Get-Component "$identityBase/gamedata/l4d_survivor_identity_fix.txt" 'l4d_survivor_identity_fix.txt' 'adfe5ea1b6442689f52ad7d4d553f504f1f06e1b3da53f4322809e40a338bc67'
$idSp = Get-Component "$identityBase/scripting/l4d_survivor_identity_fix.sp" 'l4d_survivor_identity_fix.sp' 'c7ee88f20b0d1b0c1d9bd85ebc97046184e3f022f128dc40e1dad3ef22bb6cc6'

# Only the generated part is cleared: the downloaded server, settings and playit key stay.
if (Test-Path $files) { Remove-Item -Recurse -Force $files }
New-Dir $sm

# --- Metamod, SourceMod and extensions
$game = Join-Path $files 'overlay\left4dead2'
Copy-Tree "$($x.metamod)\addons" "$game\addons"
Copy-Tree "$($x.sourcemod)\addons" "$game\addons"
Copy-Tree "$($x.sourcemod)\cfg" "$game\cfg"
Copy-Item "$($x.l4dtoolz)\l4dtoolz.dll", "$($x.l4dtoolz)\l4dtoolz.vdf" "$game\addons"
Copy-Tree "$($x.sourcescramble)\addons\sourcemod\extensions" "$sm\extensions"
# 3.9.2 is the last release for SourceMod 1.12; 4.x needs 1.13.
Copy-Item "$($x.actions)\actions.ext\extensions\actions.ext.2.l4d2.dll" "$sm\extensions"
Copy-Tree "$($x.actions)\actions.ext\gamedata" "$sm\gamedata"
# Nextmap does not support L4D2.
Remove-Item -Recurse -Force "$sm\scripting", "$sm\plugins\nextmap.smx"

# --- Precompiled plugins
$l4dh = (Get-ChildItem $x.left4dhooks -Directory | Select-Object -First 1).FullName
foreach ($d in 'data', 'gamedata', 'plugins') { Copy-Tree "$l4dh\sourcemod\$d" "$sm\$d" }

$harry = Join-Path $x.harry 'Harry-L4D1_2-Plugins-1.12'
$harryPlugins = 'l4dmultislots', 'l4dinfectedbots', 'l4d_CreateSurvivorBot', 'spawn_infected_nolimit',
    'l4d_full_slot_bot_replace_fix', 'l4dafkfix_deadbot', 'l4d_afk_commands', 'l4d_both_fixUpgradePack',
    'l4d_versus_waitforfinalefix', 'l4d2_transition_info_fix', 'l4d2_rescue_vehicle_multi',
    'l4d2_trigger_flow_fix', 'l4d2_vocalizebasedmodel', 'l4d_forcefinalestart_fix', 'l4d2_maptankfix'
foreach ($p in $harryPlugins) {
    foreach ($d in 'data', 'gamedata', 'plugins', 'translations') {
        if (Test-Path "$harry\$p\$d") { Copy-Tree "$harry\$p\$d" "$sm\$d" }
    }
}

Copy-Item "$harry\AI_HardSI\addons\sourcemod\plugins\AI_HardSI.smx" "$sm\plugins"
Copy-Tree "$harry\AI_HardSI\cfg" "$game\cfg"

# --- Plugins compiled from source
$obj = Join-Path $root 'build\obj'
if (Test-Path $obj) { Remove-Item -Recurse -Force $obj }
New-Dir $obj
$moyu = (Get-ChildItem $x.moyu -Directory | Select-Object -First 1).FullName
$defib = (Get-ChildItem $x.left4fix -Directory | Select-Object -First 1).FullName + '\left 4 fix\Defib_Fix'
$sources = @($idSp, "$defib\scripting\Defib_Fix.sp")
Copy-Item -LiteralPath $idTxt "$sm\gamedata"
Copy-Tree "$defib\gamedata" "$sm\gamedata"
foreach ($p in 'l4d_pz_health_forward', 'l4d_unrestrict_panic_battlefield', 'l4d2_fix_changelevel', 'l4d2_fix_character_mixed') {
    $sources += "$moyu\The Last Stand\$p\scripting\$p.sp"
    if (Test-Path "$moyu\The Last Stand\$p\gamedata") { Copy-Tree "$moyu\The Last Stand\$p\gamedata" "$sm\gamedata" }
}
$spRoot = "$($x.sourcemod)\addons\sourcemod\scripting"
foreach ($src in $sources) {
    $name = [IO.Path]::GetFileNameWithoutExtension($src)
    Copy-Item -LiteralPath $src $obj
    $spArgs = @("$obj\$name.sp", "-i$l4dh\sourcemod\scripting\include", "-i$spRoot\include", "-i$moyu\include",
        "-i$defib\scripting\include", "-i$($x.sourcescramble)\addons\sourcemod\scripting\include", "-o$sm\plugins\$name.smx")
    $out = & "$spRoot\spcomp.exe" @spArgs
    if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "Failed to compile $name" }
}

# --- Own configuration, SteamCMD and playit
Copy-Tree (Join-Path $root 'overlay\left4dead2') $game
New-Dir "$files\steamcmd"
Copy-Item "$($x.steamcmd)\steamcmd.exe" "$files\steamcmd"
New-Dir "$files\playit"
Copy-Item $x.playitd "$files\playit\playitd.exe"
Copy-Tree (Join-Path $root 'docs') $dist

# --- Competitive package (ZoneMod): a whole plugin set of its own, which the launcher swaps in
$comp = Join-Path $files 'overlay_competitive\left4dead2'
foreach ($d in 'addons', 'cfg', 'scripts') { Copy-Tree "$($x.competitive)\$d" "$comp\$d" }
Remove-Item -Force "$comp\addons\sourcemod\data\sqlite\*.sq3"
# Names, passwords and the Steam group belong to the launcher, which runs last.
$serverCfg = Get-Content "$comp\cfg\server.cfg" |
    Where-Object { $_ -notmatch '^\s*(hostname|rcon_password|sv_steamgroup|sv_steamgroup_exclusive|sv_search_key|motdfile|hostfile)\s' }
$serverCfg += '', 'exec launcher.cfg'
[IO.File]::WriteAllLines("$comp\cfg\server.cfg", [string[]]$serverCfg)

# --- ZoneMod for more than 4 per team: its rules, plus the fixes for 5 or more survivors.
# The launcher writes confogl.cfg there, with the limits for the chosen team size.
$compSm = "$comp\addons\sourcemod"
$bigFixes = 'l4d_survivor_identity_fix', 'l4d2_fix_character_mixed', 'l4d2_rescue_vehicle_multi',
    'l4d2_transition_info_fix', 'l4d2_vocalizebasedmodel', 'l4dafkfix_deadbot', 'l4d_versus_waitforfinalefix'
New-Dir "$compSm\plugins\optional\bigteams"
foreach ($p in $bigFixes) {
    Copy-Item "$sm\plugins\$p.smx" "$compSm\plugins\optional\bigteams"
    if (Test-Path "$sm\gamedata\$p.txt") { Copy-Item "$sm\gamedata\$p.txt" "$compSm\gamedata" }
}
$out = & "$spRoot\spcomp.exe" "$root\src\plugins\launcher_big_teams.sp" "-i$spRoot\include" "-o$compSm\plugins\optional\bigteams\launcher_big_teams.smx"
if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw 'Failed to compile launcher_big_teams' }

$zonemod = "$comp\cfg\cfgogl\zonemod"
$big = "$comp\cfg\cfgogl\zmbig"
New-Dir $big
Copy-Item "$zonemod\confogl_off.cfg", "$zonemod\mapinfo.txt" $big
$plugins = @('launcher_big_teams') + $bigFixes | ForEach-Object { "sm plugins load optional/bigteams/$_.smx" }
[IO.File]::WriteAllLines("$big\confogl_plugins.cfg", [string[]]($plugins + 'exec cfgogl/zonemod/confogl_plugins.cfg'))
$perTeam = 'l4d_ready_cfg_name|confogl_pills_limit|z_common_limit|exec cfgogl/zonemod/zonemod\.cfg'
$base = Get-Content "$zonemod\confogl.cfg" | Where-Object { $_ -notmatch $perTeam }
[IO.File]::WriteAllLines("$big\base.cfg", [string[]](@($base) + 'exec cfgogl/zmbig/zmbig.cfg'))
$rules = Get-Content "$zonemod\zonemod.cfg" | Where-Object { $_ -notmatch '^\s*l4d_wlimits_' }
[IO.File]::WriteAllLines("$big\zmbig.cfg", [string[]]$rules)

# --- Launcher (compiler that ships with Windows: no SDK to build, no runtime to install)
$csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$cs = Get-ChildItem (Join-Path $root 'src\launcher\*.cs') | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 "/win32manifest:$root\src\launcher\app.manifest" `
    "/win32icon:$root\src\launcher\app.ico" "/resource:$root\src\launcher\app.ico,app.ico" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
    "/out:$dist\L4D2 Server.exe" $cs
if ($LASTEXITCODE -ne 0) { throw 'Failed to compile the launcher' }

if ($Zip) {
    $zipPath = Join-Path $root 'dist\L4D2-Server.zip'
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    # Explicit list: server files, settings and the playit key must never reach the zip.
    $entries = @('files', 'L4D2 Server.exe') + (Get-ChildItem (Join-Path $root 'docs')).Name
    $entries = $entries | ForEach-Object { "L4D2-Server/$_" }
    & "$env:SystemRoot\System32\tar.exe" -a -cf $zipPath -C (Join-Path $root 'dist') $entries
    if ($LASTEXITCODE -ne 0) { throw 'Failed to create the zip' }
    Write-Host ("Zip: {0} ({1:N0} MB)" -f $zipPath, ((Get-Item $zipPath).Length / 1MB))
}
Write-Host "Done: $dist"
