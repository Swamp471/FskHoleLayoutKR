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
$match = [regex]::Match($content, 'AssemblyVersion\("(\d+)\.(\d+)\.(\d+)\.(\d+)"\)')
if (-not $match.Success) {
    throw "AssemblyVersion not found in: $AssemblyInfoPath"
}

$revision = [int]$match.Groups[4].Value + 1
$newVersion = '{0}.{1}.{2}.{3}' -f $match.Groups[1].Value, $match.Groups[2].Value, $match.Groups[3].Value, $revision

$content = [regex]::Replace(
    $content,
    'AssemblyVersion\("\d+\.\d+\.\d+\.\d+"\)',
    ('AssemblyVersion("' + $newVersion + '")')
)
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
