$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/projects.ps1"
Push-Location $Repo
try {
    foreach ($folder in $Projects.Keys) {
        if (!(Test-Path "$folder/.gitignore") -or (Test-Path "$folder/.git")) { throw "Unexpected layout for $folder" }
        git check-ignore --no-index -q "$folder/.local/build/probe"
        if ($LASTEXITCODE) { throw "Local output exposed in $folder" }
    }
    foreach ($hook in 'pre-commit','commit-msg','pre-push') {
        if ((git config core.hooksPath) -ne 'tools/hooks' -or !(Test-Path "tools/hooks/$hook")) { throw 'Run setup first.' }
    }
    python tools/guard.py all
    if ($LASTEXITCODE) { throw 'Index verification failed.' }
    $bad = git rev-list --all -i --grep='co-authored-by[:]' --count
    if ($LASTEXITCODE -or $bad -ne '0') { throw 'Unexpected commit trailers.' }
    $pattern = '^([a-z0-9-]+) <(?:[0-9]+\+)?\1@users\.noreply\.github\.com>$'
    $invalid = git log --all --format='%an <%ae>%n%cn <%ce>' | Where-Object { $_ -notmatch $pattern }
    if ($LASTEXITCODE -or $invalid) { throw 'Unexpected commit identity.' }
    git fsck --connectivity-only --no-dangling
    if ($LASTEXITCODE) { throw 'Git connectivity check failed.' }
    Write-Host 'Repository checks passed.'
} finally { Pop-Location }
