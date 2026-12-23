param([Parameter(Mandatory, Position=0)][string]$Mod)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    python tools/guard.py release $Mod
    if ($LASTEXITCODE) { throw 'No release tag created.' }
} finally { Pop-Location }
