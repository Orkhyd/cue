[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('mark', 'stop')][string]$Mode)

$ErrorActionPreference = 'SilentlyContinue'
$payload = $null
$raw = [Console]::In.ReadToEnd()
if ($raw -and $raw.Trim()) { try { $payload = $raw | ConvertFrom-Json } catch { exit 0 } }

$root = [IO.Path]::GetFullPath((Split-Path (Split-Path $PSScriptRoot -Parent) -Parent))
$session = if ($payload.session_id) { $payload.session_id -replace '[^a-zA-Z0-9_-]', '_' } else { 'default' }
$marker = Join-Path $env:TEMP "cue-dirty-$session.flag"

if ($Mode -eq 'mark') {
    $file = $payload.tool_input.file_path
    if (-not $file) { exit 0 }
    $full = [IO.Path]::GetFullPath($file)
    if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { exit 0 }
    $extension = [IO.Path]::GetExtension($full).ToLowerInvariant()
    if ($extension -in '.cs', '.csproj', '.props', '.sln', '.ps1', '.json', '.config') { Set-Content -Path $marker -Value $full -Encoding UTF8 }
    exit 0
}

if ($payload.stop_hook_active -eq $true) { Remove-Item $marker -Force; exit 0 }
if (-not (Test-Path $marker)) { exit 0 }

$output = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\verify.ps1') -Quiet
$code = $LASTEXITCODE
Remove-Item $marker -Force
if ($code -eq 0) { exit 0 }
[Console]::Error.WriteLine('verify failed. Fix this before finishing:')
$output | ForEach-Object { [Console]::Error.WriteLine("$_") }
exit 2
