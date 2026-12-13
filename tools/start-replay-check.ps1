param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string[]]$Recording,
    [Parameter(Mandatory)][switch]$CareerLoaded
)
$ErrorActionPreference = 'Stop'
if (!$CareerLoaded) { throw 'Load the career first. Do not run on the main menu.' }
$game = @(Get-Process -Name fm)
if ($game.Count -ne 1) { throw 'Expected one running game' }
$base = Join-Path $Output "Replay-$($game[0].Id)"
if (!(Test-Path "$base.ready") -or (Test-Path "$base.queue")) { throw 'Reader not ready or already used' }
$jobs = foreach ($file in $Recording) {
    $item = Get-Item -LiteralPath $file
    if ($item.Extension -ne '.pkm') { throw "Unexpected file $file" }
    "$( (Get-FileHash -LiteralPath $item.FullName).Hash )`t$($item.FullName)"
}
$jobs | Set-Content -LiteralPath "$base.pending" -Encoding utf8
Move-Item -LiteralPath "$base.pending" -Destination "$base.queue"
$base
