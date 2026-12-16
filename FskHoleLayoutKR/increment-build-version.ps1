param(
    [string]$AssemblyInfoPath
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($AssemblyInfoPath)) {
    throw 'AssemblyInfoPath is not set.'
}
if (-not (Test-Path $AssemblyInfoPath)) {
    throw "AssemblyInfo not found: $AssemblyInfoPath"
}

$content = [System.IO.File]::ReadAllText($AssemblyInfoPath, [System.Text.Encoding]::UTF8)
$match = [regex]::Match($content, 'AssemblyFileVersion\("(\d+)\.(\d+)\.(\d+)\.(\d+)"\)')
if (-not $match.Success) {
    throw "AssemblyFileVersion not found in: $AssemblyInfoPath"
}

$revision = [int]$match.Groups[4].Value + 1
$newVersion = '{0}.{1}.{2}.{3}' -f $match.Groups[1].Value, $match.Groups[2].Value, $match.Groups[3].Value, $revision

# AssemblyVersion остаётся фиксированным: смена identity сборки ломает загрузку
# WPF-ресурсов в Add-In Manager, если в сессии Revit уже загружена прежняя версия.
$content = [regex]::Replace(
    $content,
    'AssemblyFileVersion\("\d+\.\d+\.\d+\.\d+"\)',
    ('AssemblyFileVersion("' + $newVersion + '")')
)

[System.IO.File]::WriteAllText(
    $AssemblyInfoPath,
    $content,
    (New-Object System.Text.UTF8Encoding($false))
)

Write-Host "Build version: $newVersion"
