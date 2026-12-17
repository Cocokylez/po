param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
$appRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath) { $OutputPath = Join-Path $appRoot 'USB-Coder.exe' }
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path -Parent $OutputPath) -Force | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler is unavailable.' }
$references = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','Microsoft.CSharp.dll','System.Xaml.dll','System.IO.Compression.dll') | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object { '/reference:' + (Join-Path (Join-Path $framework 'WPF') $_) }
$sources = @('USB-Coder.cs','Mind.cs','Personality.cs','Performance.cs','WindowStartup.cs','ResponsiveWork.cs','DeferredSaves.cs','ContextPlan.cs','ModelRequests.cs','AppSession.cs','ChatWindow.cs','PoView.cs','UsbFileTools.cs','FileAgent.cs','StreamApi.cs','ModifierShortcut.cs','Learning.cs','Installer.cs','Updater.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /noconfig /codepage:65001 /target:winexe /optimize+ /platform:anycpu "/out:$OutputPath" @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Output 'Built USB-Coder.exe'
