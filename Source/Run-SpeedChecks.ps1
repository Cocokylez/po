$ErrorActionPreference = 'Stop'
$taskApp = Split-Path -Parent $PSScriptRoot
$taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $taskFramework 'csc.exe'))) { $taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'po-speed-checks-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^po-speed-checks-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
$taskChecks = Join-Path ([IO.Path]::GetTempPath()) ('po-speed-checks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskChecks | Out-Null
Copy-Item -LiteralPath (Join-Path $taskApp 'USB-Coder.exe') -Destination (Join-Path $taskChecks 'USB-Coder.exe')
$taskReferences = @('System.dll','System.Core.dll','System.IO.Compression.dll') | ForEach-Object { '/reference:' + (Join-Path $taskFramework $_) }
& (Join-Path $taskFramework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$taskChecks\SpeedChecks.exe" "/reference:$taskChecks\USB-Coder.exe" @taskReferences (Join-Path $PSScriptRoot 'SpeedChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Speed checks did not compile.' }
& (Join-Path $taskChecks 'SpeedChecks.exe') (Join-Path $taskChecks 'data')
if ($LASTEXITCODE -ne 0) { throw 'Speed checks failed.' }
