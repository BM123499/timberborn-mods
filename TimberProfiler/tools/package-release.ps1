$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifestPath = Join-Path $root 'mod\manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$project = Join-Path $root 'src\TimberProfiler\TimberProfiler.csproj'

& dotnet build $project -c Release -p:Deploy=false --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

$dll = Join-Path $root 'src\TimberProfiler\bin\Release\netstandard2.1\TimberProfiler.dll'
$assemblyVersion = [System.Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
if ($assemblyVersion -ne $manifest.Version) {
  throw "Manifest version $($manifest.Version) differs from DLL version $assemblyVersion."
}

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$archivePath = Join-Path $dist "TimberProfiler-$($manifest.Version).zip"
if (Test-Path -LiteralPath $archivePath) { Remove-Item -LiteralPath $archivePath -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($archivePath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
  [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $manifestPath, 'manifest.json') | Out-Null
  [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dll, 'Scripts/TimberProfiler.dll') | Out-Null
  $dataRoot = Join-Path $root 'mod\Data'
  Get-ChildItem -LiteralPath $dataRoot -File -Recurse | Sort-Object FullName | ForEach-Object {
    $entryName = $_.FullName.Substring($dataRoot.Length + 1).Replace('\', '/')
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entryName) | Out-Null
  }
} finally {
  $archive.Dispose()
}

Write-Output "Release archive: $archivePath"
