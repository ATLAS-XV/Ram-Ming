# Builds Ram-Ming with the compiler that ships with Windows. ASCII only: PowerShell 5.1 reads this file as ANSI.
#   -Setup  also builds the installer, Ram-Ming-Setup.exe      -To <folder>  puts them there instead
#   -Tests <folder>  also builds the tests there                -NoApp  tests only
param([string]$Tests, [string]$To, [switch]$NoApp, [switch]$Setup)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$net = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$net\csc.exe"
$common = '/nologo', '/optimize+', '/platform:x64', '/codepage:65001', '/utf8output', '/warn:4', '/highentropyva+'
$lib = 'Core.cs', 'Native.cs', 'Closer.cs', 'Guard.cs', 'Shortcut.cs', 'Startup.cs' | ForEach-Object { Join-Path $src $_ }

$ico = Join-Path $src 'app.ico'   # drawn by make-icon.ps1

if (-not $NoApp) {
    $out = Join-Path $(if ($To) { $To } else { Split-Path $src }) 'Ram-Ming.exe'
    $wpf = 'PresentationCore', 'PresentationFramework', 'WindowsBase' | ForEach-Object { "/reference:$net\WPF\$_.dll" }
    $store = "/reference:$net\System.Runtime.dll", "/reference:$net\System.Runtime.InteropServices.WindowsRuntime.dll", "/reference:$env:windir\System32\WinMetadata\Windows.ApplicationModel.winmd", "/reference:$env:windir\System32\WinMetadata\Windows.Foundation.winmd", "/reference:$env:windir\System32\WinMetadata\Windows.Services.winmd"
    $app = 'About.cs', 'App.cs', 'Update.cs', 'Pack.cs', 'Shell.cs', 'Look.cs', 'Demo.cs' | ForEach-Object { Join-Path $src $_ }
    & $csc $common /target:winexe "/out:$out" $wpf $store "/resource:$src\logo.png,logo.png" "/resource:$src\terms.txt,terms.txt" "/resource:$src\privacy.txt,privacy.txt" "/resource:$src\terms.el.txt,terms.el.txt" "/resource:$src\privacy.el.txt,privacy.el.txt" "/resource:$src\home.txt,home.txt" "/reference:$net\System.Xaml.dll" "/reference:$net\WPF\WindowsFormsIntegration.dll" "/win32icon:$ico" "/win32manifest:$src\app.manifest" "/resource:$src\Window.xaml,Window.xaml" "/resource:$ico,app.ico" $lib $app
    if ($LASTEXITCODE) { throw 'app build failed' }
    "built Ram-Ming.exe: $([math]::Round((Get-Item -LiteralPath $out).Length / 1KB)) KB"
    if ($Setup) {
        $sout = Join-Path (Split-Path $out) 'Ram-Ming-Setup.exe'
        $parts = 'About.cs', 'Setup.cs', 'Install.cs', 'Look.cs' | ForEach-Object { Join-Path $src $_ }
        & $csc $common /target:winexe "/out:$sout" $wpf "/reference:$net\System.Xaml.dll" "/resource:$out,Ram-Ming.exe" "/resource:$(Join-Path (Split-Path $src) 'LICENSE'),LICENSE" "/resource:$src\home.txt,home.txt" "/resource:$src\Window.xaml,Window.xaml" "/resource:$src\Setup.xaml,Setup.xaml" "/resource:$ico,app.ico" "/win32icon:$ico" "/win32manifest:$src\app.manifest" $lib $parts
        if ($LASTEXITCODE) { throw 'installer build failed' }
        "built Ram-Ming-Setup.exe: $([math]::Round((Get-Item -LiteralPath $sout).Length / 1KB)) KB"
    }
}
if ($Tests) {
    New-Item -ItemType Directory -Force $Tests | Out-Null
    & $csc $common /target:winexe "/out:$(Join-Path $Tests 'Fake.exe')" (Join-Path $src 'tests\Fake.cs')
    if ($LASTEXITCODE) { throw 'fake build failed' }
    & $csc $common /target:exe "/out:$(Join-Path $Tests 'Tests.exe')" $lib (Join-Path $src 'Update.cs') (Join-Path $src 'Install.cs') (Join-Path $src 'tests\Tests.cs')
    if ($LASTEXITCODE) { throw 'tests build failed' }
    'built tests'
}
