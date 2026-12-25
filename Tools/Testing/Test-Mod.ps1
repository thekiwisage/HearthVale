# Builds Hearthvale with its self-tests and runs them on throwaway servers, several worlds side by side.
# See docs\MASTER.md, "Testing". Nothing here touches the installed mod or the player's own worlds.
#
#   .\Test-Mod.ps1                              five standard worlds
#   .\Test-Mod.ps1 -Seeds 1105,3001             chosen seeds; a world is made the first time a seed is used
#   .\Test-Mod.ps1 -Worlds 'D:\x\My_World.wld'  copies of real worlds (the .twld beside it is copied too)
#   .\Test-Mod.ps1 -Mode Reload                 grow, save, restart, and compare
#   .\Test-Mod.ps1 -Mode Model -Seeds 1105      talks to the real language model (run Reload for that seed first, close the game)
param(
	[string[]]$Seeds,
	[string[]]$Worlds = @(),
	[ValidateSet('Full', 'Reload', 'Model')][string]$Mode = 'Full',
	[int]$AtOnce = 5,
	[int]$TimeoutSec = 150,
	[switch]$NoBuild,
	# To run two sets at the same time, give the second another folder and other ports.
	[int]$Port = 17800,
	[string]$Work = (Join-Path $env:TEMP 'hearthvale-tests'),
	[string]$Game = 'C:\Program Files (x86)\Steam\steamapps\common\tModLoader'
)
$project = Split-Path (Split-Path $PSScriptRoot)
if (-not $Seeds -and -not $Worlds) { $Seeds = '1105', '3001', '3003', '7101', '2101' }
$reports = Join-Path $Work 'reports'
New-Item -ItemType Directory -Force "$Work\build\Mods", $reports | Out-Null

if (-not $NoBuild) {
	$said = dotnet build "$project\HearthVale.csproj" -c Debug -v quiet --nologo "-p:ExtraBuildModFlags=-tmlsavedirectory $Work\build"
	if ($LASTEXITCODE -ne 0) { $said | Select-String 'error' | Select-Object -Unique; 'The build failed, so nothing was tested.'; exit 1 }
}

# Every run is a name, a folder of its own, and perhaps a world to copy in.
$runs = @()
foreach ($seed in $Seeds) { $runs += [pscustomobject]@{ Name = $seed; Seed = $seed; Source = $null } }
foreach ($world in $Worlds) { $runs += [pscustomobject]@{ Name = [IO.Path]::GetFileNameWithoutExtension($world) -replace '\W', '_'; Seed = '1'; Source = $world } }

function Start-Run($run, $port, $report) {
	$save = Join-Path $Work "worlds\$($run.Name)"
	New-Item -ItemType Directory -Force "$save\Mods", "$save\Worlds" | Out-Null
	Copy-Item "$Work\build\Mods\HearthVale.tmod" "$save\Mods" -Force
	[IO.File]::WriteAllText("$save\Mods\enabled.json", '["HearthVale"]')
	foreach ($old in $report, "$report.partial") { if (Test-Path $old) { Remove-Item $old } }
	$env:HEARTHVALE_SELFTEST = $report
	$env:HEARTHVALE_KEEP = $(if ($Mode -eq 'Reload') { "$save\kept.txt" })
	$env:HEARTHVALE_MODEL = $(if ($Mode -eq 'Model') { '1' })
	try {
		$line = "tModLoader.dll -server -tmlsavedirectory `"$save`" -world `"$save\Worlds\w.wld`" -autocreate 1 -worldname w -seed $($run.Seed) -port $port -ip 127.0.0.1"
		Start-Process dotnet -ArgumentList $line -WorkingDirectory $Game -PassThru -WindowStyle Hidden -RedirectStandardOutput "$report.server.txt"
	}
	finally { $env:HEARTHVALE_SELFTEST = $env:HEARTHVALE_KEEP = $env:HEARTHVALE_MODEL = $null }
}

$clock = [Diagnostics.Stopwatch]::StartNew()
$ok = 0; $failed = 0
for ($first = 0; $first -lt $runs.Count; $first += $AtOnce) {
	$batch = $runs[$first..([Math]::Min($first + $AtOnce, $runs.Count) - 1)]
	foreach ($run in $batch) {
		$save = Join-Path $Work "worlds\$($run.Name)"
		New-Item -ItemType Directory -Force "$save\Worlds" | Out-Null
		if ($run.Source) { foreach ($e in 'wld', 'twld') { Copy-Item ([IO.Path]::ChangeExtension($run.Source, $e)) "$save\Worlds\w.$e" -Force } }
		if ($Mode -eq 'Reload') { foreach ($f in 'kept.txt', 'kept.txt.after') { if (Test-Path "$save\$f") { Remove-Item "$save\$f" } } }
	}
	# Reload needs two goes: the first grows the village and saves, the second loads it again and compares.
	foreach ($go in 1..$(if ($Mode -eq 'Reload') { 2 } else { 1 })) {
		$started = @(); $next = $Port
		foreach ($run in $batch) { $next++; $started += Start-Run $run $next "$reports\$($run.Name)-$Mode$go.txt" }
		$end = (Get-Date).AddSeconds($TimeoutSec)
		foreach ($p in $started) {
			if (-not $p.WaitForExit([int][Math]::Max(1, ($end - (Get-Date)).TotalMilliseconds))) { $p.Kill() }
		}
		foreach ($run in $batch) {
			$report = "$reports\$($run.Name)-$Mode$go.txt"
			"== $($run.Name)$(if ($Mode -eq 'Reload') { " run $go" })"
			if (-not (Test-Path $report)) {
				$failed++
				# No partial report either means that the mod never loaded: look in the server log.
				if (Test-Path "$report.partial") { 'NOT FINISHED IN TIME. Got as far as:'; Get-Content "$report.partial" -Tail 2 }
				else { "NEVER STARTED. See $Game\tModLoader-Logs\server*.log" }
				continue
			}
			$lines = [IO.File]::ReadAllLines($report)
			$ok += @($lines -match '^ok').Count; $failed += @($lines -match '^FAIL').Count
			$lines -match $(if ($Mode -eq 'Model') { '^(FAIL|TALK|INFO)' } else { '^FAIL|^   at HearthVale' }) | ForEach-Object { $_.Substring(0, [Math]::Min(230, $_.Length)) }
		}
	}
}
"TOTAL $ok ok, $failed failed, in $([int]$clock.Elapsed.TotalSeconds)s. Full reports: $reports"
