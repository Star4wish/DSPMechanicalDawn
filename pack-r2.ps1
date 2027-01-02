# 机械黎明 · R2 / Thunderstore 发布包
#
# 产出一个可直接上传 R2（或 Thunderstore 表单 / r2modman「从文件安装」）的 zip：
#
#   manifest.json                                  ← 包内版本（description 裁到 250 字符内）
#   icon.png                                       ← 256x256
#   README.md
#   CHANGELOG.md
#   BepInEx/plugins/DSP-MechDawn/DSP-MechDawn.dll
#   BepInEx/plugins/DSP-MechDawn/Resources/icons/*.png   ← 128 张，缺一张图标就会回退原版
#
# 为什么单独一个脚本（而不是改 pack.ps1）：
#   pack.ps1 产出的是「DLL + manifest + Resources」扁平包，适合手工丢进 BepInEx\plugins；
#   上传 R2 / Thunderstore 的包必须是「根级元数据 + BepInEx/plugins/<MOD>/ 路径」，
#   且 manifest.description 有 250 字符上限（工程里那份是 1280 字符，照抄会被拒收）。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File pack-r2.ps1
#   ... -NoBuild                      只打包，复用 bin\Release 里已有的 DLL
#   ... -Build                        先编译（离线环境需要联网补 NuGet 包，见 README）
#   ... -Version 0.4.1                指定版本（默认读 manifest.json）
#
# 成功标志：R2 PACKAGE OK
#
# 注意：本文件存为 UTF-8 BOM。Windows PowerShell 5.1 会把无 BOM 的 .ps1 当 ANSI 读，
#       中文注释会导致「The Try statement is missing its Catch or Finally block」这类误报。

param(
    [string]$Version = '',
    [string]$Dll = '',
    [string]$Description = '',
    [switch]$Build,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Fail([string]$message) {
    Write-Host ('R2 PACKAGE FAILED: ' + $message)
    exit 1
}

$mod = $PSScriptRoot
$repoRoot = Split-Path $mod -Parent
$manifestPath = Join-Path $mod 'manifest.json'
$iconPath = Join-Path $mod 'icon.png'
# 发布包里的 README.md 用玩家向说明（README-R2.md），不再打 72KB 的开发 README。
$readmePath = Join-Path $mod 'README-R2.md'
$changelogPath = Join-Path $mod 'CHANGELOG.md'
$iconSrcDir = Join-Path $mod 'Resources\icons'
$audioSrcDir = Join-Path $mod 'Resources\audio'
$modelSrcDir = Join-Path $mod 'Resources\models'
$distDir = Join-Path $repoRoot 'dist'
$stageRoot = Join-Path $repoRoot ('_tmp\r2\' + 'DSP_MechDawn')

# ---------------------------------------------------------------- 1. 读工程 manifest
if (-not (Test-Path $manifestPath)) { Fail ('找不到 ' + $manifestPath) }
$manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json

if (-not $Version) { $Version = [string]$manifest.version_number }
$name = [string]$manifest.name
$websiteUrl = [string]$manifest.website_url
$deps = @($manifest.dependencies)

# ---------------------------------------------------------------- 2. 校验（上传表单会检查这些）
if ($name -notmatch '^[A-Za-z0-9_]+$') { Fail ('name 只能含字母数字下划线：' + $name) }
if ($name.Length -gt 128) { Fail ('name 超过 128 字符：' + $name.Length) }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { Fail ('version 不是三段式 semver：' + $Version) }
if ($Version.Length -gt 16) { Fail ('version 超过 16 字符：' + $Version) }
foreach ($d in $deps) {
    if ($d -notmatch '^[A-Za-z0-9_]+-[A-Za-z0-9_]+-\d+\.\d+\.\d+$') { Fail ('依赖串格式应为 Team-Name-1.0.0：' + $d) }
}

# description：工程里那份是长文（1280 字符），这里单独维护一份 <=250 的摘要。
$defaultDescription = '《戴森球计划》工业大修与玩法扩展：9 座新建筑、83 种新材料、206 条新配方、61 项新科技与 6 轨固定开局宇宙，覆盖选矿冶金、现代化工、超导对撞与化工矩阵，含中英双语与中文顾问配音。原 DSP_MechDawn 更名而来，需 DSPCore 0.3.0、光子证券交易所与分子装配枢纽。'
if ($Description) { $defaultDescription = $Description }
$desc = $defaultDescription.Trim()
if ($desc -match '[\r\n]') { Fail 'description 必须单行' }
if ($desc.Length -gt 250) { Fail ('description 超过 250 字符：' + $desc.Length) }

# ---------------------------------------------------------------- 3. DLL
if (-not $Dll) { $Dll = Join-Path $mod 'bin\Release\DSP-MechDawn.dll' }
if (-not (Test-Path $Dll)) { Fail ('找不到 DLL：' + $Dll + '（先 -Build，或手动构建一次）') }
$Dll = (Resolve-Path $Dll).Path

if ($Build -and -not $NoBuild) {
    Write-Host '[1/5] 构建 Release ...'
    $dotnet = Join-Path $repoRoot 'tools\dotnet-sdk\dotnet.exe'
    if (-not (Test-Path $dotnet)) { Fail ('找不到便携 SDK：' + $dotnet) }
    $env:DOTNET_ROOT = Join-Path $repoRoot 'tools\dotnet-sdk'
    $env:DOTNET_CLI_HOME = Join-Path $repoRoot 'tools\dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $repoRoot 'tools\nuget-packages'
    $env:TMP = Join-Path $repoRoot 'tools\tmp'
    $env:TEMP = Join-Path $repoRoot 'tools\tmp'
    $env:APPDATA = Join-Path $repoRoot 'tools\appdata'
    $env:LOCALAPPDATA = Join-Path $repoRoot 'tools\localappdata'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $gameDir = $env:DSP_GAME_DIR
    if (-not $gameDir) { $gameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program' }

    # 本机离线缓存缺 DysonSphereProgram.GameLibs 与 Modding.CommonAPI 两个包，直接用游戏目录里的
    # 同一批程序集顶替（Assembly-CSharp / UnityEngine.UI / CommonAPI）。覆盖层只在构建期间存在。
    $overlayPath = Join-Path $mod 'Directory.Build.targets'
    $overlayText = @'
<Project>
  <PropertyGroup>
    <MechDawnCommonApiDir>$(DSPGameDir)\BepInEx\plugins\CommonAPI-CommonAPI</MechDawnCommonApiDir>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Remove="DysonSphereProgram.GameLibs" />
    <PackageReference Remove="DysonSphereProgram.Modding.CommonAPI" />
  </ItemGroup>
  <ItemGroup>
    <Reference Include="$(DSPManagedDir)\Assembly-CSharp.dll"><Private>false</Private></Reference>
    <Reference Include="$(DSPManagedDir)\UnityEngine.UI.dll"><Private>false</Private></Reference>
    <Reference Include="$(MechDawnCommonApiDir)\CommonAPI.dll"><Private>false</Private></Reference>
  </ItemGroup>
</Project>
'@
    $overlayCreated = $false
    $buildOk = $true
    try {
        if (Test-Path $overlayPath) {
            Write-Host '  注意：工程里已存在 Directory.Build.targets，沿用（不覆盖、不删除）'
        } else {
            [IO.File]::WriteAllText($overlayPath, $overlayText, $utf8Bom)
            $overlayCreated = $true
        }
        & $dotnet build (Join-Path $mod 'DSP-MechDawn.csproj') -c Release -v minimal ('-p:DSPGameDir=' + $gameDir)
        if ($LASTEXITCODE -ne 0) { $buildOk = $false }
    } finally {
        if ($overlayCreated -and (Test-Path $overlayPath)) { Remove-Item $overlayPath -Force }
    }
    if (-not $buildOk) { Fail '构建失败' }
} else {
    Write-Host '[1/5] 跳过构建（-NoBuild / 默认），使用现有 DLL'
}

$dllInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($Dll)
if ($dllInfo.FileVersion -ne ($Version + '.0')) {
    Fail ('DLL 文件版本 ' + $dllInfo.FileVersion + ' 与包版本 ' + $Version + ' 不一致（先 -Build）')
}
$newestSource = Get-ChildItem $mod -Recurse -Include *.cs -File |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' } |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($newestSource -and $newestSource.LastWriteTime -gt (Get-Item $Dll).LastWriteTime) {
    Write-Warning ('DLL 比源码旧：' + $newestSource.Name + '，建议 -Build')
}

# ---------------------------------------------------------------- 4. 暂存
Write-Host '[2/5] 暂存包内容 ...'
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
$pluginRel = 'BepInEx/plugins/DSP-MechDawn'
$pluginDir = Join-Path $stageRoot ($pluginRel.Replace('/', '\'))
$iconsOut = Join-Path $pluginDir 'Resources\icons'
New-Item -ItemType Directory -Force -Path $iconsOut | Out-Null

# manifest.json：只替换 description，其余（name / version / deps / website）照工程
$manifestOut = @(
    '{'
    '    "name": "' + $name + '",'
    '    "version_number": "' + $Version + '",'
    '    "website_url": "' + ($websiteUrl -replace '\\', '\\' -replace '"', '\"') + '",'
    '    "description": "' + ($desc -replace '\\', '\\' -replace '"', '\"') + '",'
    '    "dependencies": ['
) + (($deps | ForEach-Object { '        "' + $_ + '"' }) -join ",`n") + @(
    '    ]'
    '}'
)
$manifestText = ($manifestOut -join "`n") + "`n"
# 自检：生成的 manifest 必须能解析，且字段没被写坏
try {
    $check = $manifestText | ConvertFrom-Json
    if ($check.name -ne $name) { throw 'name 被写坏' }
    if ($check.version_number -ne $Version) { throw 'version 被写坏' }
    if (@($check.dependencies).Count -ne $deps.Count) { throw 'dependencies 数量不一致' }
} catch {
    Fail ('生成的 manifest.json 不合法：' + $_.Exception.Message)
}
[IO.File]::WriteAllText((Join-Path $stageRoot 'manifest.json'), $manifestText, $utf8NoBom)

Copy-Item $iconPath (Join-Path $stageRoot 'icon.png') -Force
Copy-Item $readmePath (Join-Path $stageRoot 'README.md') -Force
Copy-Item $changelogPath (Join-Path $stageRoot 'CHANGELOG.md') -Force
Copy-Item $Dll (Join-Path $pluginDir 'DSP-MechDawn.dll') -Force

$icons = @(Get-ChildItem $iconSrcDir -Filter *.png -File | Sort-Object Name)
if ($icons.Count -eq 0) { Fail ('图标目录为空：' + $iconSrcDir) }
$icons | Copy-Item -Destination $iconsOut -Force

$audioFiles = @()
if (Test-Path $audioSrcDir) {
    $audioFiles = @(Get-ChildItem $audioSrcDir -Filter *.wav -File | Sort-Object Name)
    if ($audioFiles.Count -gt 0) {
        $audioOut = Join-Path $pluginDir 'Resources\audio'
        New-Item -ItemType Directory -Force -Path $audioOut | Out-Null
        $audioFiles | Copy-Item -Destination $audioOut -Force
    }
}

$modelFiles = @()
if (Test-Path $modelSrcDir) {
    $modelFiles = @(Get-ChildItem $modelSrcDir -Filter *.obj -File | Sort-Object Name)
    if ($modelFiles.Count -gt 0) {
        $modelOut = Join-Path $pluginDir 'Resources\models'
        New-Item -ItemType Directory -Force -Path $modelOut | Out-Null
        $modelFiles | Copy-Item -Destination $modelOut -Force
    }
}

# 内置可视化编辑器（框架依赖单文件 exe；运行需 .NET 10 桌面运行时）
$editorSrc = Join-Path $repoRoot 'DSP-RecipeEditor\dist\DSP-RecipeEditor-v1.0.2\editor\DspRecipeEditor.exe'
if (-not (Test-Path $editorSrc)) { $editorSrc = Join-Path $repoRoot 'DSP-RecipeEditor\_pub\fd\DspRecipeEditor.exe' }
if (-not (Test-Path $editorSrc)) { $editorSrc = Join-Path $repoRoot 'DSP-RecipeEditor\src\App\bin\Release\net10.0-windows\DspRecipeEditor.exe' }
$hasEditor = $false
if (Test-Path $editorSrc) {
    $editorOut = Join-Path $pluginDir 'editor'
    New-Item -ItemType Directory -Force -Path $editorOut | Out-Null
    Copy-Item $editorSrc (Join-Path $editorOut 'DspRecipeEditor.exe') -Force
    $hasEditor = $true
} else {
    Write-Warning ('未找到编辑器发布产物（跳过内置编辑器）：' + $editorSrc)
}

# 编辑器用户说明（随包分发，路径与 README 引用一致）
$manualSrc = Join-Path $repoRoot '开发文档\机械黎明-可视化编辑器-用户使用说明-v1.0.md'
$hasManual = $false
if (Test-Path $manualSrc) {
    Copy-Item $manualSrc (Join-Path $pluginDir '可视化编辑器-用户使用说明.md') -Force
    $hasManual = $true
} else {
    Write-Warning ('未找到编辑器用户说明（跳过）：' + $manualSrc)
}

# ---------------------------------------------------------------- 5. 打包（正斜杠条目、可复现）
Write-Host '[3/5] 打包（正斜杠条目，固定时间戳以便复现）...'
if (-not (Test-Path $distDir)) { New-Item -ItemType Directory -Force -Path $distDir | Out-Null }
$zipPath = Join-Path $distDir ($name + '-' + $Version + '-r2modman.zip')
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$fixedTime = New-Object DateTimeOffset(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
$fs = [IO.File]::Open($zipPath, [IO.FileMode]::Create)
$arc = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
try {
    $root = (Resolve-Path $stageRoot).Path.TrimEnd('\') + '\'
    $files = @(Get-ChildItem $stageRoot -Recurse -File | Sort-Object { $_.FullName.Substring($root.Length) })
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($root.Length).Replace('\', '/')
        $entry = $arc.CreateEntry($rel, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = $fixedTime
        $es = $entry.Open()
        try {
            $bytes = [IO.File]::ReadAllBytes($f.FullName)
            $es.Write($bytes, 0, $bytes.Length)
        } finally {
            $es.Close()
        }
    }
} finally {
    $arc.Dispose()
    $fs.Dispose()
    Remove-Item $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------- 6. 校验
Write-Host '[4/5] 校验 zip ...'
$a = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = @($a.Entries | ForEach-Object { $_.FullName })
    $bad = @($names | Where-Object { $_.Contains('\') })
    if ($bad.Count -gt 0) { Fail ('存在反斜杠路径条目：' + ($bad -join ', ')) }

    foreach ($required in @('manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md', ($pluginRel + '/DSP-MechDawn.dll'))) {
        if ($names -notcontains $required) { Fail ('缺少条目：' + $required) }
    }
    if ($hasEditor -and ($names -notcontains ($pluginRel + '/editor/DspRecipeEditor.exe'))) {
        Fail '缺少编辑器条目：' + $pluginRel + '/editor/DspRecipeEditor.exe'
    }
    if ($hasManual -and ($names -notcontains ($pluginRel + '/可视化编辑器-用户使用说明.md'))) {
        Fail '缺少用户说明条目：' + $pluginRel + '/可视化编辑器-用户使用说明.md'
    }
    $pngEntries = @($names | Where-Object { $_ -like ($pluginRel + '/Resources/icons/*.png') })
    if ($pngEntries.Count -ne $icons.Count) { Fail ('图标数量不一致：zip ' + $pngEntries.Count + ' vs 源 ' + $icons.Count) }
    $wavEntries = @($names | Where-Object { $_ -like ($pluginRel + '/Resources/audio/*.wav') })
    if ($wavEntries.Count -ne $audioFiles.Count) { Fail ('语音数量不一致：zip ' + $wavEntries.Count + ' vs 源 ' + $audioFiles.Count) }
    $objEntries = @($names | Where-Object { $_ -like ($pluginRel + '/Resources/models/*.obj') })
    if ($objEntries.Count -ne $modelFiles.Count) { Fail ('模型数量不一致：zip ' + $objEntries.Count + ' vs 源 ' + $modelFiles.Count) }
    if (@($names | Where-Object { $_ -match '__MACOSX|\.DS_Store|Thumbs\.db' }).Count -gt 0) { Fail '包含系统垃圾文件' }

    # icon.png 尺寸/大小（Thunderstore：256x256、<=1MB；这里读 PNG 头，不依赖 System.Drawing）
    $iconEntry = $a.GetEntry('icon.png')
    if ($iconEntry.Length -gt 1MB) { Fail ('icon.png 超过 1MB：' + $iconEntry.Length) }
    $is = $iconEntry.Open()
    try {
        $hdr = New-Object byte[] 33
        $read = $is.Read($hdr, 0, 33)
    } finally { $is.Close() }
    if ($read -lt 33) { Fail 'icon.png 不是完整 PNG' }
    $w = ([int]$hdr[16] -shl 24) -bor ([int]$hdr[17] -shl 16) -bor ([int]$hdr[18] -shl 8) -bor [int]$hdr[19]
    $h = ([int]$hdr[20] -shl 24) -bor ([int]$hdr[21] -shl 16) -bor ([int]$hdr[22] -shl 8) -bor [int]$hdr[23]
    if ($w -ne 256 -or $h -ne 256) { Fail ('icon.png 必须是 256x256，实际 ' + $w + 'x' + $h) }

    # 包内 manifest 必须与将要上传的表单一致
    $mEntry = $a.GetEntry('manifest.json')
    $ms = $mEntry.Open()
    try {
        $sr = New-Object IO.StreamReader($ms, [Text.Encoding]::UTF8)
        $mText = $sr.ReadToEnd()
    } finally { $ms.Close() }
    $mObj = $mText | ConvertFrom-Json
    if ($mObj.version_number -ne $Version) { Fail '包内 manifest version 不一致' }
    if ([string]$mObj.description.Length -gt 250) { Fail '包内 manifest description 超过 250 字符' }

    $entryCount = $a.Entries.Count
} finally {
    $a.Dispose()
}

# ---------------------------------------------------------------- 7. 报告
Write-Host '[5/5] 完成'
$zipHash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
$dllHash = (Get-FileHash $Dll -Algorithm SHA256).Hash
$shaPath = $zipPath + '.sha256'
[IO.File]::WriteAllText($shaPath, ($zipHash.ToLower() + '  ' + (Split-Path $zipPath -Leaf) + "`n"), $utf8NoBom)

Write-Host ('R2 PACKAGE OK -> ' + $zipPath)
Write-Host ('  name           : ' + $name)
Write-Host ('  version        : ' + $Version)
Write-Host ('  entries        : ' + $entryCount + '（图标 ' + $pngEntries.Count + '，语音 ' + $wavEntries.Count + '，模型 ' + $objEntries.Count + '）')
Write-Host ('  size           : ' + (Get-Item $zipPath).Length + ' bytes')
Write-Host ('  sha256         : ' + $zipHash)
Write-Host ('  dll size/sha256: ' + (Get-Item $Dll).Length + ' / ' + $dllHash)
Write-Host ('  dll version    : ' + $dllInfo.FileVersion + ' (' + $dllInfo.ProductVersion + ')')
Write-Host ('  description    : ' + $desc.Length + ' / 250 chars')
Write-Host ('  checksum file  : ' + $shaPath)
exit 0
