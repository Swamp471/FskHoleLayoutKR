param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [string]$RevitAddinsPath = "$env:ProgramData\Autodesk\Revit\Addins\2019"
)

$ErrorActionPreference = 'Stop'

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$dll = Join-Path $projectDir "bin\$Configuration\FskHoleLayoutKR.dll"
$manifestTemplate = Join-Path $projectDir 'FskHoleLayoutKR.addin'

if (-not (Test-Path $dll)) {
    throw "Сначала соберите проект: $dll"
}
if (-not (Test-Path $RevitAddinsPath)) {
    New-Item -ItemType Directory -Path $RevitAddinsPath -Force | Out-Null
}

Copy-Item -Path $dll -Destination $RevitAddinsPath -Force

# Зависимости, которые должны лежать рядом с плагином.
# RevitAPI/RevitAPIUI/AdWindows не копируем — их загружает сам Revit.
$dependencyNames = @(
    'ClosedXML.dll',
    'DocumentFormat.OpenXml.dll',
    'ExcelNumberFormat.dll',
    'System.IO.Packaging.dll',
    'System.IO.FileSystem.Primitives.dll'
)

foreach ($name in $dependencyNames) {
    $source = Join-Path $projectDir "bin\$Configuration\$name"
    if (-not (Test-Path $source)) {
        throw "Не найдена зависимость: $source. Пересоберите проект."
    }
    Copy-Item -Path $source -Destination $RevitAddinsPath -Force
}

$manifest = [System.IO.File]::ReadAllText($manifestTemplate)
$manifest = $manifest.Replace('__ASSEMBLY_PATH__', (Join-Path $RevitAddinsPath 'FskHoleLayoutKR.dll'))
[System.IO.File]::WriteAllText(
    (Join-Path $RevitAddinsPath 'FskHoleLayoutKR.addin'),
    $manifest,
    (New-Object System.Text.UTF8Encoding($false))
)

Write-Host "Плагин установлен в $RevitAddinsPath"
Write-Host "Перезапустите Revit 2019 и при необходимости разрешите загрузку аддина."
