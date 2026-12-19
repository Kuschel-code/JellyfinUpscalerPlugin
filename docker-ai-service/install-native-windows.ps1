# Run from a normal user account. Supply -Python for a non-default interpreter.
[CmdletBinding()]
param(
    [ValidateSet('cpu','directml')][string]$Backend = 'cpu',
    [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
& $Python -I (Join-Path $PSScriptRoot 'native_launcher.py') install --backend ($Backend.ToLowerInvariant())
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
