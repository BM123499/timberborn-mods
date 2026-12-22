param(
    [Parameter(Mandatory,Position=0)][ValidateSet('create','list','remove')][string]$Action,
    [Parameter(Position=1)][string]$Mod,
    [Parameter(Position=2)][string]$Name,
    [switch]$Branch
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/projects.ps1"
Push-Location $Repo
try {
    if ($Action -eq 'list') {
        git worktree list
        if ($LASTEXITCODE) { throw 'Cannot list worktrees.' }
        return
    }
    if ($Action -eq 'remove' -and !$Name) { $Name = $Mod }
    if ($Name -notmatch '^[a-z0-9][a-z0-9_-]{0,59}$') { throw 'Use a short experiment name with letters, digits, underscores or hyphens.' }
    $common = git rev-parse --path-format=absolute --git-common-dir
    if ($LASTEXITCODE -or (Resolve-Path $common).Path -ne (Join-Path $Repo '.git')) { throw 'Use the main checkout.' }
    $parent = Join-Path $Repo '.worktrees'
    if ((Test-Path $parent) -and ((Get-Item -Force $parent).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected worktree directory link.' }
    $path = Join-Path $parent $Name
    if ($Action -eq 'create') {
        if (!$Mod -or !$Projects.Contains($Mod)) { throw 'Specify a mod folder.' }
        if (Test-Path $path) { throw 'Experiment already exists.' }
        [string[]]$options = if ($Branch) { @('-b',"experiment/$Mod/$Name") } else { @('--detach') }
        git worktree add @options $path HEAD
        if ($LASTEXITCODE) { throw 'Cannot create worktree.' }
        & "$path/tools/setup.ps1"
        Write-Host "Experiment ready in $path/$Mod"
    } else {
        if (!(Test-Path "$path/.git" -PathType Leaf) -or ((Get-Item -Force $path).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unknown experiment.' }
        $other = git -C $path rev-parse --path-format=absolute --git-common-dir
        if ($LASTEXITCODE -or $common -ne $other) { throw 'Not a linked worktree.' }
        $dirty = git -C $path status --porcelain --ignored --untracked-files=all
        if ($LASTEXITCODE -or $dirty) { throw 'Save changes and clear any local or generated files first.' }
        $refs = git for-each-ref --contains=$(git -C $path rev-parse HEAD) --format='%(objectname)' refs/heads refs/tags
        if ($LASTEXITCODE -or !$refs) { throw 'Save detached commits on a branch first.' }
        git worktree remove $path
        if ($LASTEXITCODE) { throw 'Worktree removal failed.' }
    }
} finally { Pop-Location }
