param([string]$AppPath, [string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
if (-not $AppPath) { $AppPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'USB-Coder.exe' }
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'po-flow-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^po-flow-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
if (-not $WorkDirectory) { $WorkDirectory = Join-Path ([IO.Path]::GetTempPath()) ('po-flow-' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Path $WorkDirectory -Force | Out-Null
Copy-Item -LiteralPath $AppPath -Destination (Join-Path $WorkDirectory 'USB-Coder.exe') -Force
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$references = @('System.dll','System.Core.dll','System.Net.Http.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll') | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object { '/reference:' + (Join-Path (Join-Path $framework 'WPF') $_) }
& (Join-Path $framework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$WorkDirectory\RequestFlowChecks.exe" "/reference:$WorkDirectory\USB-Coder.exe" @references (Join-Path $PSScriptRoot 'RequestFlowChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Request flow checks did not compile.' }
& (Join-Path $WorkDirectory 'RequestFlowChecks.exe') (Join-Path $WorkDirectory 'data')
if ($LASTEXITCODE -ne 0) { throw 'Request flow checks failed.' }
