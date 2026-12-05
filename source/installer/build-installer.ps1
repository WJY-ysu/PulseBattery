param(
    [string]$Version = "0.1.5",
    [string]$Payload = "",
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Split-Path -Parent $here
if ([string]::IsNullOrWhiteSpace($Payload)) { $Payload = Join-Path $root "dist\PulseBattery.exe" }
if ([string]::IsNullOrWhiteSpace($Output)) { $Output = Join-Path $here "PulseBatterySetup-$Version.exe" }
if (-not (Test-Path -LiteralPath $Payload)) { throw "找不到主程序：$Payload" }

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) { $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
if (-not (Test-Path -LiteralPath $csc)) { throw "找不到 .NET Framework csc.exe" }

$icon = Join-Path $root "assets\app.ico"
$source = Join-Path $here "PulseBatterySetup.cs"
$uninstallerSource = Join-Path $here "PulseBatteryUninstaller.cs"
$uninstallerOut = Join-Path $env:TEMP ("PulseBatteryUninstaller-" + [guid]::NewGuid().ToString("N") + ".exe")
if (Test-Path -LiteralPath $Output) { Remove-Item -LiteralPath $Output -Force }
if (-not (Test-Path -LiteralPath $uninstallerSource)) { throw "找不到卸载程序源码" }

$uninstallerArgs = @(
    "/nologo", "/codepage:65001", "/target:winexe", "/optimize+", "/debug-",
    "/out:$uninstallerOut",
    "/r:System.dll", "/r:System.Core.dll", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll"
)
if (Test-Path -LiteralPath $icon) { $uninstallerArgs += "/win32icon:$icon" }
$uninstallerArgs += $uninstallerSource
& $csc @uninstallerArgs 2>&1 | Tee-Object -FilePath (Join-Path $here "installer-build.log")
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $uninstallerOut)) {
    throw "卸载程序编译失败，请查看 installer\installer-build.log"
}

$cscArgs = @(
    "/nologo", "/codepage:65001", "/target:winexe", "/optimize+", "/debug-",
    "/out:$Output",
    "/r:System.dll", "/r:System.Core.dll", "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/resource:$Payload,PulseBattery.Payload.exe",
    "/resource:$uninstallerOut,PulseBattery.Uninstaller.exe"
)
if (Test-Path -LiteralPath $icon) { $cscArgs += "/win32icon:$icon" }
$cscArgs += $source

& $csc @cscArgs 2>&1 | Tee-Object -FilePath (Join-Path $here "installer-build.log") -Append
try { Remove-Item -LiteralPath $uninstallerOut -Force -ErrorAction SilentlyContinue } catch { }
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $Output)) {
    throw "安装程序编译失败，请查看 installer\installer-build.log"
}

Write-Host "Setup: $Output"
Write-Host ("Size : " + (Get-Item -LiteralPath $Output).Length)
