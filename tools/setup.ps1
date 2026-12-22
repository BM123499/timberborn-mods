$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/projects.ps1"
Push-Location $Repo
try {
    $common = git rev-parse --path-format=absolute --git-common-dir
    if ($LASTEXITCODE -or (Resolve-Path (git rev-parse --show-toplevel)).Path -ne (Resolve-Path $Repo).Path) {
        throw 'Run setup in the unified repository.'
    }
    Get-Command python -ErrorAction Stop | Out-Null
    foreach ($folder in $Projects.Keys) {
        foreach ($part in 'experiments','build','tests','logs','benchmarks','scratch') {
            [IO.Directory]::CreateDirectory((Join-Path $Repo "$folder/.local/$part")) | Out-Null
        }
    }
    $rules = Join-Path $common 'info/blocked-terms'
    [IO.Directory]::CreateDirectory((Split-Path $rules)) | Out-Null
    if (!(Test-Path $rules)) { New-Item -ItemType File $rules | Out-Null }
    $settings = @{
        'user.name'='Timberborn Mods'
        'user.email'='mods@example.invalid'
        'core.hooksPath'='tools/hooks'
        'commit.gpgsign'='false'
    }
    foreach ($pair in $settings.GetEnumerator()) {
        git config --local $pair.Key $pair.Value
        if ($LASTEXITCODE) { throw 'Local Git configuration failed.' }
    }
} finally { Pop-Location }
