param(
    [Parameter(Mandatory, Position=0)][string]$Mod,
    [switch]$UpdateReadme
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if ($UpdateReadme) {
        . "$PSScriptRoot/projects.ps1"
        $folder = $Projects.Keys | Where-Object { $_ -eq $Mod }
        if (!$folder) { throw 'Specify a mod folder from the repository.' }
        $manifest = "$folder/mod/manifest.json"
        $version = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).Version
        if ($version -notmatch '^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}$') {
            throw 'Expected a numeric major.minor.patch version.'
        }
        $path = Join-Path $Repo 'README.md'
        $text = [IO.File]::ReadAllText($path)
        $pattern = '\[`v[0-9]+\.[0-9]+\.[0-9]+`\]\(' + [regex]::Escape($manifest) + '\)'
        if ([regex]::Matches($text, $pattern).Count -ne 1) {
            throw 'Expected exactly one version link for this mod in README.md.'
        }
        $updated = [regex]::Replace($text, $pattern, ('[`v{0}`]({1})' -f $version, $manifest))
        if ($updated -cne $text) { [IO.File]::WriteAllText($path, $updated) }
        Write-Host "README version for $folder is v$version. No tag created."
        return
    }
    python tools/guard.py release $Mod
    if ($LASTEXITCODE) { throw 'No release tag created.' }
} finally { Pop-Location }
