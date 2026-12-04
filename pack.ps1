# 机械黎明 · 发布打包脚本（Lead 用）
#
# 为什么需要它：r2modman / Thunderstore 的 zip 必须用「正斜杠」路径条目，
# PowerShell 的 Compress-Archive 在 .NET Framework/PowerShell 5.1 下会写成「反斜杠」，
# 部分解压器会把 `Resources\icons\item_6100.png` 当成文件名而不是目录层级。
# 另外 CopyToOutputDirectory 只做「有则覆盖」，改名/删除的图标会残留在 bin，
# 所以这里显式按源目录重建 Resources 树，不直接拷 bin。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File pack.ps1

$ErrorActionPreference = 'Stop'
$mod = Split-Path -Parent $MyInvocation.MyCommand.Path
$mtext = Get-Content (Join-Path $mod 'manifest.json') -Raw
if ($mtext -notmatch '"version_number"\s*:\s*"([^"]+)"') { throw 'manifest.json 里读不到 version_number' }
$version = $Matches[1]
$zip = Join-Path (Split-Path -Parent $mod) "dist\DSP_MechDawn-$version.zip"

Write-Host "[1/4] 构建 Release（经共享构建锁）..."
$repoRoot = Split-Path -Parent $mod
$buildScript = Join-Path $repoRoot '_tooling\mechdawn-build.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File $buildScript -Tag "pack-$version"
if ($LASTEXITCODE -ne 0) { throw '构建失败（mechdawn-build.ps1）' }

$dll = Join-Path $mod 'bin\Release\DSP-MechDawn.dll'
if (-not (Test-Path $dll)) { throw "找不到构建产物：$dll" }

Write-Host "[2/4] 暂存文件 ..."
$stage = Join-Path $env:TEMP ('mechdawn-pack-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $stage 'Resources\icons') | Out-Null
Copy-Item $dll $stage
Copy-Item (Join-Path $mod 'manifest.json') $stage
if (Test-Path (Join-Path $mod 'icon.png')) { Copy-Item (Join-Path $mod 'icon.png') $stage }
$srcIcons = Join-Path $mod 'Resources\icons'
$icons = Get-ChildItem $srcIcons -Filter *.png
if ($icons.Count -eq 0) { throw "图标目录为空：$srcIcons" }
$icons | Copy-Item -Destination (Join-Path $stage 'Resources\icons')

Write-Host "[3/4] 打包（正斜杠条目）..."
New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$fs = [System.IO.File]::Open($zip, 'Create')
$arc = New-Object System.IO.Compression.ZipArchive($fs, 'Create')
try {
    $root = (Resolve-Path $stage).Path.TrimEnd('\') + '\'
    foreach ($f in (Get-ChildItem $stage -Recurse -File)) {
        $rel = $f.FullName.Substring($root.Length).Replace('\', '/')
        $entry = $arc.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
        $es = $entry.Open()
        $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
        $es.Write($bytes, 0, $bytes.Length)
        $es.Close()
    }
}
finally {
    $arc.Dispose()
    $fs.Dispose()
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "[4/4] 校验 ..."
$a = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    $bad = @($a.Entries | Where-Object { $_.FullName.Contains('\') })
    $png = @($a.Entries | Where-Object { $_.FullName -like 'Resources/icons/*.png' })
    Write-Host ("  条目 {0} 个；资源图标 {1} 张；反斜杠条目 {2} 个" -f $a.Entries.Count, $png.Count, $bad.Count)
    if ($bad.Count -gt 0) { throw '存在反斜杠路径条目' }
    if ($png.Count -ne $icons.Count) { throw ("图标数量不一致：zip {0} vs 源 {1}" -f $png.Count, $icons.Count) }
    if (-not ($a.Entries | Where-Object { $_.FullName -eq 'DSP-MechDawn.dll' })) { throw 'zip 里没有 DLL' }
    if (-not ($a.Entries | Where-Object { $_.FullName -eq 'manifest.json' })) { throw 'zip 里没有 manifest.json' }
}
finally { $a.Dispose() }

Write-Host ("完成：{0}（{1:N2} MB）" -f $zip, ((Get-Item $zip).Length / 1MB))
