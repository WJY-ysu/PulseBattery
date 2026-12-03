param(
    [Parameter(Mandatory = $true)][string]$PfxPath,
    [string]$Password = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root "dist\PulseBattery.exe"
if (-not (Test-Path $exe)) { throw "找不到 dist\PulseBattery.exe，请先运行 build.ps1" }

$signtool = "signtool.exe"
$command = Get-Command $signtool -ErrorAction SilentlyContinue
if ($command) {
    $signtool = $command.Source
} else {
    $kits = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending
    foreach ($kit in $kits) {
        $candidate = Join-Path $kit.FullName "x64\signtool.exe"
        if (Test-Path $candidate) { $signtool = $candidate; break }
    }
}
if (-not (Test-Path $signtool)) { throw "找不到 signtool.exe，请安装 Windows SDK" }

$signArgs = @("sign", "/fd", "SHA256", "/f", $PfxPath)
if (-not [string]::IsNullOrEmpty($Password)) { $signArgs += @("/p", $Password) }
$signArgs += @("/tr", $TimestampUrl, "/td", "SHA256")
$signArgs += $exe

Write-Host "Signing $exe ..."
& $signtool @signArgs
if ($LASTEXITCODE -ne 0) { throw "签名失败，exit=$LASTEXITCODE" }

& $signtool verify /pa /v $exe
if ($LASTEXITCODE -ne 0) { throw "签名验证失败，exit=$LASTEXITCODE" }
Write-Host "Signed and verified: $exe"
