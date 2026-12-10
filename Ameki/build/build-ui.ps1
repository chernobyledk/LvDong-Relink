$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $here) 'src') -Filter '*.cs' -File |
  ForEach-Object FullName
$out = Join-Path (Split-Path -Parent $here) 'LvDongRelink.Desktop.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Net.Http.dll','System.Security.dll') |
  ForEach-Object { '/r:' + (Join-Path $env:WINDIR ('Microsoft.NET/Framework64/v4.0.30319/' + $_)) }
$refs += @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll') |
  ForEach-Object { '/r:' + (Join-Path (Split-Path -Parent $out) $_) }
$refs += @('UIAutomationClient.dll', 'UIAutomationTypes.dll', 'WindowsBase.dll') |
  ForEach-Object { '/r:' + (Join-Path $env:WINDIR ('Microsoft.NET/Framework64/v4.0.30319/WPF/' + $_)) }
$icon = Join-Path (Split-Path -Parent $here) 'assets/lvdong.ico'
$manifest = Join-Path $here 'app.manifest'
& $csc /nologo /platform:x64 /target:winexe ("/out:$out") ("/win32icon:$icon") ("/win32manifest:$manifest") $refs $src
if ($LASTEXITCODE) { throw 'UI build failed' }
Copy-Item -LiteralPath (Join-Path $here 'app.config') -Destination ($out + '.config') -Force
Write-Output $out
