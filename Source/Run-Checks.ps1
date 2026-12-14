param([string]$AppPath, [string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
$taskApp = Split-Path -Parent $PSScriptRoot
if (-not $AppPath) { $AppPath = Join-Path $taskApp 'USB-Coder.exe' }
$taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $taskFramework 'csc.exe'))) { $taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'usb-coder-checks-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^usb-coder-checks-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
if (-not $WorkDirectory) { $WorkDirectory = Join-Path ([IO.Path]::GetTempPath()) ('usb-coder-checks-' + [Guid]::NewGuid().ToString('N')) }
$taskChecks = $WorkDirectory
New-Item -ItemType Directory -Path $taskChecks | Out-Null
if (-not ([IO.Path]::GetFullPath($AppPath)).Equals([IO.Path]::GetFullPath((Join-Path $taskChecks 'USB-Coder.exe')), [StringComparison]::OrdinalIgnoreCase)) { Copy-Item -LiteralPath $AppPath -Destination (Join-Path $taskChecks 'USB-Coder.exe') }
$taskReferences = @('System.dll','System.Core.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Windows.Forms.dll','System.Drawing.dll') | ForEach-Object { '/reference:' + (Join-Path $taskFramework $_) }
& (Join-Path $taskFramework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$taskChecks\CoreChecks.exe" "/reference:$taskChecks\USB-Coder.exe" @taskReferences (Join-Path $PSScriptRoot 'CoreChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Checks did not compile.' }
& (Join-Path $taskChecks 'CoreChecks.exe') (Join-Path $taskChecks 'data')
if ($LASTEXITCODE -ne 0) { throw 'Checks failed.' }
