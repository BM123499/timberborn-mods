$Projects = [ordered]@{
    Beaver_Breeze = 'BeaverBreeze'
    BeaverCurrents = 'BeaverCurrents'
    BuildingRules = 'BuildingRules'
    TimberProfiler = 'TimberProfiler'
    TimberReload = 'TimberReload'
}
$Repo = Split-Path $PSScriptRoot -Parent

function Invoke-ModCommand($Action, $Mod, $All, $Configuration, $NoRestore) {
    if ($All -and $Mod) { throw 'Choose one mod or -All.' }
    if (!$All -and (!$Mod -or !$Projects.Contains($Mod))) { throw 'Specify a mod folder or -All.' }
    $targets = if ($All) { $Projects.Keys } else { $Mod }
    $failed = @()
    foreach ($folder in $targets) {
        $name = $Projects[$folder]
        $project = if ($Action -eq 'test') { "tests/$name.Tests/$name.Tests.csproj" } else { "src/$name/$name.csproj" }
        $options = @('-c', $Configuration, '-p:Deploy=false', '-p:NuGetAudit=false')
        if ($NoRestore) { $options += '--no-restore' }
        Push-Location (Join-Path $Repo $folder)
        try {
            Write-Host "Running $Action for $folder"
            & dotnet $Action $project @options
            if ($LASTEXITCODE) { $failed += $folder }
        } finally { Pop-Location }
    }
    if ($failed) { throw "Failed $Action for $($failed -join ', ')" }
}
