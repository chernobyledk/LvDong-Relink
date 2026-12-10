param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$NodeRuntime,
    [Parameter(Mandatory)][string]$WebViewSdk
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$node = (Resolve-Path -LiteralPath $NodeRuntime).Path
$sdk = (Resolve-Path -LiteralPath $WebViewSdk).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Choose a new output directory.' }
if ($output.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose an output directory outside the source tree.'
}

$sdkBinaries = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
foreach ($name in $sdkBinaries) {
    Copy-Item -LiteralPath (Join-Path $sdk $name) -Destination (Join-Path $root "Ameki/$name") -Force
}
& (Join-Path $PSScriptRoot 'build-ui.ps1')

function Copy-PackageFile([string]$From, [string]$Destination) {
    $target = Join-Path $output $Destination
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath $From -Destination $target
}

Copy-PackageFile (Join-Path $root 'Hazel/COMPONENT.md') 'Hazel/COMPONENT.md'

$viridis = @(
    'access-policy.mjs', 'bridge-server.mjs', 'command-policy.mjs', 'contract.v2.json',
    'coordination.mjs', 'diagnostics.mjs', 'direct-backends.mjs', 'direct-draft.mjs',
    'direct-probe.mjs', 'library-store.mjs', 'local-commands.mjs', 'manager.mjs',
    'media-library.mjs', 'media.mjs', 'model-effort.json', 'model-options.mjs',
    'reverse-onebot.mjs', 'role-context.mjs', 'scheduler.mjs', 'send-budget.mjs',
    'version.json', 'components/astrbot-host.py', 'tests/desktop-bridge-fixture.mjs'
)
foreach ($name in $viridis) { Copy-PackageFile (Join-Path $root "Viridis/$name") "Viridis/$name" }
Copy-PackageFile (Join-Path $node 'node.exe') 'Viridis/runtime/node.exe'
Copy-PackageFile (Join-Path $node 'NODE-LICENSE.txt') 'Viridis/runtime/NODE-LICENSE.txt'

$ameki = @('LvDongRelink.Desktop.exe', 'LvDongRelink.Desktop.exe.config',
    'assets/LvD-Bureau.svg', 'assets/lvdong.ico', 'assets/lvdong.png',
    'third-party/WebView2/LICENSE.txt', 'third-party/WebView2/NOTICE.txt') + $sdkBinaries
foreach ($name in $ameki) { Copy-PackageFile (Join-Path $root "Ameki/$name") "Ameki/$name" }

foreach ($name in @('LICENSE', 'README.md', 'USER-GUIDE.zh-CN.md', 'ACKNOWLEDGEMENTS.md',
        'CHANGELOG.md', 'KNOWN-ISSUES.md', 'THIRD-PARTY-NOTICES.md', 'BUILD.md')) {
    Copy-PackageFile (Join-Path $root $name) "Ameki/docs/$name"
}
foreach ($name in @('lvdong.png', 'overview.png', 'diagnostics.png')) {
    Copy-PackageFile (Join-Path $root "assets/$name") "Ameki/docs/assets/$name"
}
$notices = Join-Path $output 'Ameki/docs/THIRD-PARTY-NOTICES.md'
$noticeText = [IO.File]::ReadAllText($notices).Replace('(Ameki/third-party/', '(../third-party/').Replace('(Viridis/runtime/', '(../../Viridis/runtime/')
[IO.File]::WriteAllText($notices, $noticeText)
$hazel = Join-Path $output 'Hazel/COMPONENT.md'
$hazelText = [IO.File]::ReadAllText($hazel).Replace('(../KNOWN-ISSUES.md)', '(../Ameki/docs/KNOWN-ISSUES.md)')
[IO.File]::WriteAllText($hazel, $hazelText)

$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$icon = Join-Path $root 'Ameki/assets/lvdong.ico'
$launcher = Join-Path $output 'LvDong Relink.exe'
& $csc /nologo /platform:x64 /target:winexe ('/out:' + $launcher) ('/win32icon:' + $icon) /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'Launcher.cs')
if ($LASTEXITCODE -ne 0) { throw 'Preview launcher build failed.' }
Write-Output $output
