# Builds Sectoroid for Windows with Unity 7 in batch mode. Output: Build\Windows\Sectoroid.exe
param([string]$Unity = "C:\Program Files\Unity\Hub\Editor\7000.0.0b1\Editor\Unity.exe")
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$log = Join-Path $root 'Logs\build.log'
& $Unity -batchmode -nographics -projectPath $root -executeMethod Sectoroid.EditorTools.BuildScript.BuildWindows -logFile $log | Out-Null
if ($LASTEXITCODE -ne 0) { Get-Content $log -Tail 40; throw "Unity build failed ($LASTEXITCODE); see $log" }
Write-Host "Built $(Join-Path $root 'Build\Windows\Sectoroid.exe')"
