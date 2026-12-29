$ErrorActionPreference = 'Stop'
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = @('WPF\WindowsBase.dll','System.Web.Extensions.dll','System.Windows.Forms.dll','System.Drawing.dll')
$refs += @('WPF\UIAutomationClient.dll','WPF\UIAutomationTypes.dll')
$arguments = $refs | ForEach-Object { '/reference:' + (Join-Path $fx $_) }
$out = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$source = @('src/Metrics.cs','src/Catalog.cs','src/Pulse.cs','src/Lucide.cs','tests/Check.cs','src/Focus.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
& (Join-Path $fx 'csc.exe') /nologo /platform:x64 /codepage:65001 /optimize+ /target:winexe "/out:$out\CodexPulse.exe" @arguments @source
if ($LASTEXITCODE -ne 0) { throw 'CodexPulse build failed' }
& (Join-Path $fx 'csc.exe') /nologo /platform:x64 /codepage:65001 /optimize+ /target:winexe "/out:$out\CodexWithPulse.exe" (Join-Path $PSScriptRoot 'src/Launcher.cs')
if ($LASTEXITCODE -ne 0) { throw 'Launcher build failed' }
