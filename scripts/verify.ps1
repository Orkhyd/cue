[CmdletBinding()]
param([switch]$Quiet)

$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
$limit = 40
$failed = $false

function Show-Failure([string]$Name, [object[]]$Lines) {
    $script:failed = $true
    $useful = @($Lines | ForEach-Object { "$_".Trim() } | Where-Object { $_ } | Select-Object -Unique)
    Write-Output "FAIL $Name"
    $useful | Select-Object -First $limit | ForEach-Object { Write-Output "  $_" }
    if ($useful.Count -gt $limit) { Write-Output "  ... $($useful.Count - $limit) more lines" }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $env:PATH = "$env:ProgramFiles\dotnet;$env:PATH" }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { $env:PATH = "$env:ProgramFiles\Git\cmd;$env:PATH" }
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:DOTNET_NOLOGO = '1'

$format = Start-Job -ArgumentList $root -ScriptBlock {
    param($root)
    Set-Location $root
    $out = dotnet format whitespace . --folder --exclude dist --verify-no-changes 2>&1 | ForEach-Object { "$_" }
    [pscustomobject]@{ Code = $LASTEXITCODE; Out = $out }
}

Push-Location $root
try {
    $build = dotnet build Cue.sln -v q 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { Show-Failure 'build' ($build | Where-Object { $_ -match 'error' }) }
    else {
        if (-not $Quiet) { Write-Output 'ok   build' }
        $test = dotnet test tests/Cue.Tests --no-build --logger 'console;verbosity=minimal' 2>&1 | ForEach-Object { "$_" }
        if ($LASTEXITCODE -ne 0) { Show-Failure 'tests' ($test | Where-Object { $_ -notmatch '^\s+at (System|Xunit|Microsoft)|^\[xUnit' }) }
        elseif (-not $Quiet) { Write-Output "ok   tests: $(($test | Select-String 'Passed!').Line)" }
    }
}
finally { Pop-Location }

$result = Receive-Job $format -Wait -AutoRemoveJob
if ($result.Code -ne 0) { Show-Failure 'format (fix: dotnet format whitespace . --folder --exclude dist)' $result.Out }
elseif (-not $Quiet) { Write-Output 'ok   format' }

if ($failed) { exit 1 }
exit 0
