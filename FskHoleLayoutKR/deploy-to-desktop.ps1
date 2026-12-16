param(
    [string]$Configuration = 'Debug',
    [string]$TargetDir = ''
)

$ErrorActionPreference = 'Stop'

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($null -eq $TargetDir) { $TargetDir = '' }
$TargetDir = $TargetDir.Trim()
if ($TargetDir.StartsWith('"') -and $TargetDir.EndsWith('"')) { $TargetDir = $TargetDir.Substring(1, $TargetDir.Length - 2) }
$TargetDir = $TargetDir.TrimEnd('\','/')
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $projectDir ("bin\" + $Configuration)
}

$desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($desktop)) {
    throw 'Desktop path not found.'
}

$root = Join-Path $desktop 'FskHoleLayoutKR'
$inner = Join-Path $root 'FskHoleLayoutKR'
New-Item -ItemType Directory -Force -Path $inner | Out-Null
Get-ChildItem -Path $inner -File -ErrorAction SilentlyContinue | Remove-Item -Force

$manifestTemplate = Join-Path $projectDir 'FskHoleLayoutKR.addin'
if (-not (Test-Path $manifestTemplate)) {
    throw "Manifest not found: $manifestTemplate"
}

$manifest = [System.IO.File]::ReadAllText($manifestTemplate)
$manifest = $manifest.Replace('__ASSEMBLY_PATH__', 'FskHoleLayoutKR\FskHoleLayoutKR.dll')
[System.IO.File]::WriteAllText(
    (Join-Path $root 'FskHoleLayoutKR.addin'),
    $manifest,
    (New-Object System.Text.UTF8Encoding($false))
)

$files = @(
    'FskHoleLayoutKR.dll',
    'ClosedXMLFSK.dll',
    'DocumentFormat.OpenXml.dll'
)

foreach ($name in $files) {
    $source = Join-Path $TargetDir $name
    if (Test-Path $source) {
        Copy-Item -Path $source -Destination $inner -Force
    } elseif ($name -eq 'FskHoleLayoutKR.dll') {
        throw "Project DLL not found: $source"
    }
}

Write-Host "Desktop package updated: $root"
