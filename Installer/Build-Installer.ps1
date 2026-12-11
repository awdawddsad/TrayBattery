param(
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$InstallerDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectDir   = Split-Path -Parent $InstallerDir
$CsprojPath   = Join-Path $ProjectDir 'TrayBattery.csproj'
$IssPath      = Join-Path $InstallerDir 'TrayBattery.iss'
$ReadmePath   = Join-Path $InstallerDir 'README.txt'
$ReleaseExe   = Join-Path $ProjectDir 'bin\Release\TrayBattery.exe'
$DistDir      = Join-Path $ProjectDir 'dist'

function Find-MSBuild {
    $candidates = @(
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($p in $candidates) {
        if (Test-Path $p) { return $p }
    }
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $found = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($found -and (Test-Path $found)) { return $found }
    }
    $cmd = Get-Command msbuild -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

function Find-InnoSetup {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($p in $candidates) {
        if (Test-Path $p) { return $p }
    }
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

if (-not $SkipBuild) {
    $msbuild = Find-MSBuild
    if (-not $msbuild) {
        throw "找不到 MSBuild.exe，請先安裝 Visual Studio 2022 或 Build Tools。"
    }
    Write-Host "[1/3] 正在建置 Release 版本..." -ForegroundColor Cyan
    & $msbuild $CsprojPath /p:Configuration=Release /t:Rebuild /v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild 建置失敗 (ExitCode=$LASTEXITCODE)。"
    }
}

if (-not (Test-Path $ReleaseExe)) {
    throw "找不到建置產物：$ReleaseExe"
}

$verInfo = (Get-Item $ReleaseExe).VersionInfo
$AppVersion = "$($verInfo.FileMajorPart).$($verInfo.FileMinorPart).$($verInfo.FileBuildPart)"
Write-Host "[Info] 偵測組件版本：v$AppVersion" -ForegroundColor Gray

New-Item -ItemType Directory -Path $DistDir -Force | Out-Null

# 產生免安裝版 ZIP（方便直接壓縮分享）
$zipPath = Join-Path $DistDir "TrayBattery-$AppVersion-Portable.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Write-Host "[2/3] 正在打包免安裝 ZIP：$zipPath" -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $ReleaseExe, (Split-Path -Leaf $ReleaseExe), [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $ReadmePath, (Split-Path -Leaf $ReadmePath), [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
} finally {
    $zip.Dispose()
}

# 編譯 Inno Setup 安裝檔
$iscc = Find-InnoSetup
if ($iscc) {
    Write-Host "[3/3] 正在使用 Inno Setup 編譯安裝程式..." -ForegroundColor Cyan
    & $iscc "/DMyAppVersion=$AppVersion" $IssPath
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup 編譯失敗 (ExitCode=$LASTEXITCODE)。"
    }
    $setupExe = Join-Path $DistDir "TrayBattery-Setup-$AppVersion.exe"
    Write-Host "`n完成！產出檔案位於 $DistDir：" -ForegroundColor Green
    Write-Host "  - 安裝精靈：$setupExe"
    Write-Host "  - 免安裝包：$zipPath"
} else {
    Write-Host "`n[提示] 免安裝包已產生：$zipPath" -ForegroundColor Yellow
    Write-Host "[提示] 本機尚未安裝 Inno Setup 6，無法直接編譯 .exe 安裝檔。" -ForegroundColor Yellow
    Write-Host "       請執行下列指令安裝後，再重跑本腳本即可自動編譯：" -ForegroundColor Yellow
    Write-Host "         winget install JRSoftware.InnoSetup" -ForegroundColor White
    Write-Host "       或至官網下載安裝：https://jrsoftware.org/isdl.php" -ForegroundColor White
    Write-Host "       安裝後亦可直接右鍵或雙擊開啟腳本按 F9 編譯：$IssPath" -ForegroundColor White
}
