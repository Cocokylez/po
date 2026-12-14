param([string]$AppPath, [string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
if (-not $AppPath) { $AppPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'USB-Coder.exe' }
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'po-model-checks-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^po-model-checks-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
if (-not $WorkDirectory) { $WorkDirectory = Join-Path ([IO.Path]::GetTempPath()) ('po-model-checks-' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Path $WorkDirectory -Force | Out-Null
$taskExe = Join-Path $WorkDirectory 'USB-Coder.exe'
if (-not ([IO.Path]::GetFullPath($AppPath)).Equals([IO.Path]::GetFullPath($taskExe), [StringComparison]::OrdinalIgnoreCase)) { Copy-Item -LiteralPath $AppPath -Destination $taskExe }
$taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $taskFramework 'csc.exe'))) { $taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$taskReferences = @('System.dll','System.Core.dll') | ForEach-Object { '/reference:' + (Join-Path $taskFramework $_) }
& (Join-Path $taskFramework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$WorkDirectory\ModelRequestChecks.exe" "/reference:$taskExe" @taskReferences (Join-Path $PSScriptRoot 'ModelRequestChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Model request checks did not compile. The existing app has not been replaced.' }
& (Join-Path $WorkDirectory 'ModelRequestChecks.exe') (Join-Path $WorkDirectory 'data')
if ($LASTEXITCODE -ne 0) { throw 'Model request checks failed. The existing app has not been replaced.' }
