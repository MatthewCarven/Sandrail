# Runs the headless oracles and prints one line each (docs/M1-PLAN.md, M1a and M1c).
#
#   pwsh tools/oracles.ps1                     all eighteen
#   pwsh tools/oracles.ps1 -Oracles drop       just one
#   pwsh tools/oracles.ps1 -Spec variant.json  another spec than the shipped buggy
#   pwsh tools/oracles.ps1 -Check              against tools/oracles-baseline.txt: fails if a line has moved
#   pwsh tools/oracles.ps1 -Update             writes that baseline, after a change that's meant to move one
#
# CI runs -Check on every push to main (.github/workflows/ci.yml), so a change that moves an oracle on purpose
# commits the new baseline with it, and the diff says which moved. Both take -Oracles, for just those lines.
#
# straight, drop, brake, circle, handbrake, sweeper, respawn and climb drive the bare plain on road grip, as at M1a; jump, air, loop, bumps and lap
# drive the test ground; pieces drives the showroom (M2b), pieces2 the pieces added since and the crossing (PIECES-PLAN); track drives the shakedown, start to finish (M2d); bank climbs a generated track's tallest banks from rest (M3d); ghost records the shakedown as a ghost and plays it back against the car (M4b).
#
# --fixed-fps 120 makes every frame exactly one physics tick, so a run takes as long as the CPU
# needs rather than the seconds it simulates, and two runs of the same spec read the same.
param(
    [string[]]$Oracles = @("straight", "drop", "brake", "circle", "handbrake", "sweeper", "respawn", "climb", "jump", "air", "loop", "bumps", "lap", "pieces", "pieces2", "track", "bank", "ghost"),
    [string]$Spec = "",
    [switch]$Check,
    [switch]$Update,
    [string]$Godot = "Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64_console.exe"
)

$ErrorActionPreference = "Stop"
if ($Check -and $Update) { throw "-Check or -Update, not both." }
if ($Spec -and ($Check -or $Update)) { throw "The baseline is the shipped buggy's: -Spec doesn't go with -Check or -Update." }

# Resolved before moving to the repository root, so a relative path means relative to where you ran it.
$specPath = if ($Spec) { (Resolve-Path $Spec).Path } else { "" }
Set-Location (Split-Path $PSScriptRoot -Parent)

dotnet build Sandrail.Game --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed - not running stale code." }

# The oracles' log goes in the temp folder, not the game's user://logs, where Godot keeps only the last five and
# eighteen oracles would push out every one of Matthew's (2026-11-27).
$log = Join-Path ([System.IO.Path]::GetTempPath()) "sandrail-oracles.log"

$baseline = Join-Path $PSScriptRoot "oracles-baseline.txt"
$lines = [ordered]@{}

foreach ($oracle in $Oracles) {
    $flags = @("--oracle=$oracle")
    if ($specPath) { $flags += "--spec=$specPath" }
    $output = & $Godot --log-file $log --path Sandrail.Game --headless --fixed-fps 120 -- @flags 2>&1
    $line = $output | Where-Object { "$_" -match "^oracle " }
    if ($line) { $line } else { "oracle ${oracle}: NO RESULT"; $output | Select-Object -Last 15 }
    $lines[$oracle] = "$line"
}

if (-not ($Check -or $Update)) { return }

# The baseline, a line an oracle, by name. The file is UTF-8, as Godot writes, but what's caught above was read in the
# console's code page, which isn't the same on every machine: the file's lines are read the same way to match, and
# written back as the bytes they were.
$kept = [ordered]@{}
if (Test-Path $baseline) {
    foreach ($line in [Console]::OutputEncoding.GetString([System.IO.File]::ReadAllBytes($baseline)) -split "\r?\n") {
        if ($line -match "^oracle (\w+):") { $kept[$Matches[1]] = $line }
    }
}

$silent = @($Oracles | Where-Object { -not $lines[$_] })
if ($Update) {
    if ($silent) { throw "No result from $($silent -join ', '): the baseline is left as it was." }
    foreach ($oracle in $Oracles) { $kept[$oracle] = $lines[$oracle] }
    [System.IO.File]::WriteAllBytes($baseline, [Console]::OutputEncoding.GetBytes(($kept.Values -join "`n") + "`n"))
    ""
    "Baseline written: $baseline"
    return
}

$moved = @($Oracles | Where-Object { $lines[$_] -cne $kept[$_] })
""
if (-not $moved) { "All $($Oracles.Count) as the baseline has them."; exit 0 }
foreach ($oracle in $moved) {
    # Only the parts that moved, when the line still has the same parts: pieces2's is thousands of letters long.
    $was = @("$($kept[$oracle])" -split "(?<=[|;]) ")
    $now = @("$($lines[$oracle])" -split "(?<=[|;]) ")
    if (-not $kept[$oracle]) { $was = @("(not in the baseline)") }
    if (-not $lines[$oracle]) { $now = @("NO RESULT") }
    "MOVED: oracle $oracle"
    if ($was.Count -eq $now.Count) {
        for ($i = 0; $i -lt $was.Count; $i++) {
            if ($was[$i] -cne $now[$i]) { "  was  $($was[$i])"; "  now  $($now[$i])" }
        }
    }
    else { "  was  $($was -join ' ')"; "  now  $($now -join ' ')" }
}
""
"$($moved.Count) of $($Oracles.Count) moved: $($moved -join ', '). If the change was meant to move them, run"
"  pwsh tools/oracles.ps1 -Update"
"and commit tools/oracles-baseline.txt with it."
exit 1
