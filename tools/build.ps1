param(
    [Parameter(Position=0)][string]$Mod,
    [switch]$All,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/projects.ps1"
Invoke-ModCommand 'build' $Mod $All $Configuration $NoRestore
