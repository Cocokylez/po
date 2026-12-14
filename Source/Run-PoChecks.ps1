$ErrorActionPreference = 'Stop'
$taskRelease = Split-Path -Parent $PSScriptRoot
# Earlier runs' folders are removed first, so only the newest run's files stay in Temp.
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'po-checks-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^po-checks-[0-9a-f]{32}$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
$taskBin = Join-Path ([IO.Path]::GetTempPath()) ('po-checks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskBin | Out-Null
Copy-Item -LiteralPath (Join-Path $taskRelease 'USB-Coder.exe') -Destination (Join-Path $taskBin 'USB-Coder.exe')
$taskFramework = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$taskRefs = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll') | ForEach-Object { '/reference:' + (Join-Path $taskFramework $_) }
$taskRefs += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object { '/reference:' + (Join-Path (Join-Path $taskFramework 'WPF') $_) }
& (Join-Path $taskFramework 'csc.exe') /nologo /noconfig /codepage:65001 /target:exe "/out:$taskBin\PoChecks.exe" "/reference:$taskBin\USB-Coder.exe" @taskRefs (Join-Path $taskRelease 'Source\PoChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Po checks did not compile.' }
$taskData = Join-Path $taskBin 'data'
$taskOutside = Join-Path $taskBin 'outside'
New-Item -ItemType Directory -Path (Join-Path $taskData 'usb') -Force | Out-Null
New-Item -ItemType Directory -Path $taskOutside | Out-Null
[IO.File]::WriteAllText((Join-Path $taskOutside 'secret.txt'), 'outside test boundary')
try { New-Item -ItemType Junction -Path (Join-Path $taskData 'usb\outside-link') -Target $taskOutside | Out-Null }
catch { Write-Output 'SKIP physical junction test: this workspace does not permit creating junctions.' }
& (Join-Path $taskBin 'PoChecks.exe') $taskData
if ($LASTEXITCODE -ne 0) { throw 'Po checks failed.' }
Write-Output ('Po render artifacts: ' + $taskData)
