$ErrorActionPreference = 'Stop'
$taskApp = Split-Path -Parent $PSScriptRoot
$taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $taskFramework 'csc.exe'))) { $taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'po-responsive-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^po-responsive-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
$taskChecks = Join-Path ([IO.Path]::GetTempPath()) ('po-responsive-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskChecks | Out-Null
Copy-Item -LiteralPath (Join-Path $taskApp 'USB-Coder.exe') -Destination (Join-Path $taskChecks 'USB-Coder.exe')
$taskReferences = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll') | ForEach-Object { '/reference:' + (Join-Path $taskFramework $_) }
$taskReferences += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object { '/reference:' + (Join-Path (Join-Path $taskFramework 'WPF') $_) }
& (Join-Path $taskFramework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$taskChecks\ResponsivenessChecks.exe" "/reference:$taskChecks\USB-Coder.exe" @taskReferences (Join-Path $PSScriptRoot 'ResponsivenessChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Responsiveness checks did not compile.' }
& (Join-Path $taskChecks 'ResponsivenessChecks.exe') (Join-Path $taskChecks 'data')
if ($LASTEXITCODE -ne 0) { throw 'Responsiveness checks failed.' }
