$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$assets = Join-Path $root 'assets'
$dist = Join-Path $root 'dist'
$out = Join-Path $dist 'PulseBattery.exe'

$frameworkRoot = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $frameworkRoot 'csc.exe'))) {
    $frameworkRoot = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $frameworkRoot 'csc.exe'
if (-not (Test-Path $csc)) { throw '找不到 .NET Framework 4.x 的 csc.exe' }

$winmdCandidates = @()
$winmdCandidates += Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\UnionMetadata' -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.' } |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'Windows.winmd' }
$winmdCandidates += Get-ChildItem 'C:\Program Files\Windows Kits\10\UnionMetadata' -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.' } |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'Windows.winmd' }
$winmd = $winmdCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $winmd) { throw '找不到 Windows.winmd（需要 Windows 10/11 SDK 元数据）' }

$gac = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL'
$wr = (Get-ChildItem (Join-Path $gac 'System.Runtime.WindowsRuntime') -Recurse -Filter 'System.Runtime.WindowsRuntime.dll' -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
$sr = (Get-ChildItem (Join-Path $gac 'System.Runtime') -Recurse -Filter 'System.Runtime.dll' -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
$iw = (Get-ChildItem (Join-Path $gac 'System.Runtime.InteropServices.WindowsRuntime') -Recurse -Filter '*.dll' -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
if (-not $wr -or -not $sr -or -not $iw) { throw '找不到 WinRT 互操作程序集' }

$sources = Get-ChildItem $src -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '\\Updater\\' } |
    Sort-Object FullName | ForEach-Object { $_.FullName }
if ($sources.Count -eq 0) { throw 'src 下没有 C# 源文件' }
New-Item -ItemType Directory -Force $dist | Out-Null

$updaterSource = Join-Path $src 'Updater\UpdaterProgram.cs'
$updaterOut = Join-Path $dist 'PulseBatteryUpdater.exe'
if (-not (Test-Path $updaterSource)) { throw '找不到 src\Updater\UpdaterProgram.cs' }
if (Test-Path $updaterOut) { Remove-Item $updaterOut -Force }
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /debug- /out:"$updaterOut" `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "$updaterSource" 2>&1 |
    Tee-Object -FilePath (Join-Path $root 'updater-build.log')
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $updaterOut)) { throw 'Updater 编译失败，请查看 updater-build.log' }

$rsp = Join-Path $root 'build.rsp'
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('/nologo')
$lines.Add('/codepage:65001')
$lines.Add('/target:winexe')
$lines.Add('/platform:anycpu')
$lines.Add('/optimize+')
$lines.Add('/debug-')
$lines.Add('/warn:4')
$lines.Add('/out:"' + $out + '"')
$manifest = Join-Path $assets 'app.manifest'
$icon = Join-Path $assets 'app.ico'
if (Test-Path $manifest) { $lines.Add('/win32manifest:"' + $manifest + '"') }
if (Test-Path $icon) { $lines.Add('/win32icon:"' + $icon + '"') }
$lines.Add('/resource:"' + $updaterOut + '",PulseBattery.Updater.exe')
$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Web.Extensions.dll',
    'System.Runtime.Serialization.dll',
    $winmd,
    $wr,
    $sr,
    $iw
)
foreach ($ref in $refs) { $lines.Add('/r:"' + $ref + '"') }
foreach ($source in $sources) { $lines.Add('"' + $source + '"') }
$lines | Set-Content -Encoding UTF8 $rsp
if (Test-Path $out) { Remove-Item $out -Force }

Write-Host ('Compiling ' + $sources.Count + ' source files...')
Write-Host ('Windows.winmd: ' + $winmd)
& $csc "@$rsp" 2>&1 | Tee-Object -FilePath (Join-Path $root 'build.log')
$compileExit = $LASTEXITCODE
if ($compileExit -ne 0 -or -not (Test-Path $out)) { throw '编译失败，未生成 exe。请查看 build.log' }

# 某些安全软件会对“刚被编译器写入”的 exe 做额外拦截；复制刷新一次文件元数据。
$refresh = Join-Path $dist 'PulseBattery.launch.exe'
Copy-Item $out $refresh -Force
Remove-Item $out -Force
Move-Item $refresh $out -Force
Remove-Item $updaterOut -Force

$size = [Math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host ('Built: ' + $out + '  (' + $size + ' KB)')
Write-Host ('Config: ' + (Join-Path $dist 'pulse.config.json') + ' (首次运行生成)')
