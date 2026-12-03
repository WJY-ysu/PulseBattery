param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$ExePath = "dist\PulseBattery.exe",
    [Parameter(Mandatory = $true)][string]$BaseUrl,
    [string]$Notes = "",
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if (-not (Test-Path $ExePath)) { $ExePath = Join-Path $root $ExePath }
if (-not (Test-Path $ExePath)) { throw "找不到安装包：$ExePath" }
if ($BaseUrl -notmatch '^https://') { throw "BaseUrl 必须是 HTTPS 地址" }

$parsed = $null
if (-not [Version]::TryParse($Version, [ref]$parsed)) { throw "Version 格式错误，例如 0.1.1" }
$BaseUrl = $BaseUrl.TrimEnd('/')
$OutputDir = Join-Path $root $OutputDir
New-Item -ItemType Directory -Force $OutputDir | Out-Null

$fileName = "PulseBattery-$Version.exe"
$package = Join-Path $OutputDir $fileName
Copy-Item $ExePath $package -Force
$hash = (Get-FileHash $package -Algorithm SHA256).Hash.ToLowerInvariant()
$size = (Get-Item $package).Length

$manifest = [ordered]@{
    Version = $Version
    Url = "$BaseUrl/$fileName"
    Sha256 = $hash
    Signature = ""
    Notes = $Notes
    Mandatory = $false
    Size = $size
}
$manifestPath = Join-Path $OutputDir "manifest.json"
$manifest | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 $manifestPath

Write-Host "Package : $package"
Write-Host "Manifest: $manifestPath"
Write-Host "SHA256  : $hash"
Write-Host "Size    : $size"
Write-Host ""
Write-Host "把这两个文件上传到云服务器的同一目录，并保证 manifest.json 使用 HTTPS 访问。"
