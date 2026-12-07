# ULTIMATE MARVEL VS. CAPCOM 3 (Steam) 한국어 패치 - 설치 / 원본 복원 / 상태 확인
#
#   install.bat, restore.bat, check.bat 이 이 스크립트를 부릅니다. 직접 실행할 때는:
#     powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action Install
#     powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action Restore
#     powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action Check -GameRoot "D:\SteamLibrary\steamapps\common\ULTIMATE MARVEL VS. CAPCOM 3"
#
#   이 파일은 UTF-8(BOM)로 저장되어 있어야 Windows PowerShell 5.1에서 한글이 깨지지 않습니다.
param(
    [ValidateSet('Install', 'Restore', 'Check')]
    [string]$Action = 'Install',
    [string]$GameRoot = ''
)

$ErrorActionPreference = 'Stop'
$GameDirName = 'ULTIMATE MARVEL VS. CAPCOM 3'
$PatchFile = Join-Path $PSScriptRoot 'patch\umvc3_ko.kpatch'
$SourceFile = Join-Path $PSScriptRoot 'installer\KoPatch.cs'

# 게임 폴더인지 봅니다. 설치가 중간에 끊겨 cmn.arc 가 빠졌어도 umvc3.exe 가 있고 원본 백업이나 옮겨 둔 파일이 있으면
# 게임 폴더로 봅니다 (-Strict 이면 cmn.arc 가 있어야 합니다).
# 연결되지 않은 드라이브나 잘못된 경로여도 오류로 멈추지 않고 $false 를 돌려줍니다.
function Test-GameRoot([string]$Path, [switch]$Strict) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $ui = [System.IO.Path]::Combine($Path, 'nativePCx64\ui')
        if (Test-Path -LiteralPath ([System.IO.Path]::Combine($ui, 'cmn.arc')) -PathType Leaf) { return $true }
        if ($Strict) { return $false }
        if (-not (Test-Path -LiteralPath ([System.IO.Path]::Combine($Path, 'umvc3.exe')) -PathType Leaf)) { return $false }
        if (-not (Test-Path -LiteralPath $ui -PathType Container)) { return $false }
        if (Test-Path -LiteralPath ([System.IO.Path]::Combine($Path, '_korean_patch_backup\nativePCx64\ui\cmn.arc')) -PathType Leaf) { return $true }
        return (@(Get-ChildItem -LiteralPath $ui -Filter 'cmn.arc.*.koprev' -File -ErrorAction SilentlyContinue).Count -gt 0)
    }
    catch { return $false }
}

# Steam 설치 폴더와 추가 라이브러리 폴더를 모읍니다.
function Get-SteamLibraries {
    $roots = @()
    # 지금 사용자의 Steam(HKCU)을 먼저 봅니다.
    $keys = @(
        @('HKCU:\Software\Valve\Steam', 'SteamPath'),
        @('HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath'),
        @('HKLM:\SOFTWARE\Valve\Steam', 'InstallPath')
    )
    foreach ($k in $keys) {
        try {
            $v = (Get-ItemProperty -LiteralPath $k[0] -Name $k[1] -ErrorAction Stop).($k[1])
            if ($v) { $roots += ($v -replace '/', '\') }
        } catch { }
    }
    foreach ($d in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if ($d) { $roots += [System.IO.Path]::Combine($d, 'Steam') }
    }
    $libs = @()
    foreach ($r in $roots) {
        try {
            if (-not (Test-Path -LiteralPath $r -PathType Container)) { continue }
            $libs += $r
            foreach ($vdf in @([System.IO.Path]::Combine($r, 'steamapps\libraryfolders.vdf'), [System.IO.Path]::Combine($r, 'config\libraryfolders.vdf'))) {
                if (-not (Test-Path -LiteralPath $vdf -PathType Leaf)) { continue }
                foreach ($line in [System.IO.File]::ReadAllLines($vdf, [System.Text.Encoding]::UTF8)) {
                    # 2021년 이후 형식: "path" "D:\\SteamLibrary"   그 전 형식: "1" "D:\\SteamLibrary"
                    if ($line -match '^\s*"(?:path|\d+)"\s+"(.+)"\s*$') {
                        $p = $Matches[1] -replace '\\\\', '\'
                        if ($p -match '^[A-Za-z]:\\' -or $p -match '^\\\\') { $libs += $p }
                    }
                }
            }
        } catch { }
    }
    return @($libs | Where-Object { $_ } | Select-Object -Unique)
}

# cmn.arc 가 있는 폴더를 먼저 찾고, 없으면 설치가 중간에 끊긴 폴더를 찾습니다.
function Find-Game {
    $libs = @(Get-SteamLibraries)
    foreach ($strict in @($true, $false)) {
        foreach ($lib in $libs) {
            try {
                # 연결되지 않은 드라이브의 라이브러리는 건너뜁니다.
                if (-not (Test-Path -LiteralPath $lib -PathType Container)) { continue }
                $p = [System.IO.Path]::Combine($lib, 'steamapps\common', $GameDirName)
                if (Test-GameRoot $p -Strict:$strict) { return $p }
            } catch { }
        }
    }
    return ''
}

try {
    Write-Host ''
    Write-Host 'ULTIMATE MARVEL VS. CAPCOM 3 한국어 패치' -ForegroundColor Cyan
    Write-Host ''

    if (-not (Test-Path -LiteralPath $PatchFile -PathType Leaf)) { throw "패치 파일이 없습니다: $PatchFile`n압축을 전부 푼 폴더에서 실행해 주세요." }
    if (-not (Test-Path -LiteralPath $SourceFile -PathType Leaf)) { throw "설치 프로그램 소스가 없습니다: $SourceFile`n압축을 전부 푼 폴더에서 실행해 주세요." }

    if ([string]::IsNullOrWhiteSpace($GameRoot)) { $GameRoot = Find-Game }
    if ([string]::IsNullOrWhiteSpace($GameRoot)) {
        Write-Host '게임 설치 폴더를 자동으로 찾지 못했습니다.'
        Write-Host 'Steam 라이브러리에서 게임을 우클릭 → 관리 → 로컬 파일 보기로 열리는 폴더의 경로를 붙여 넣어 주세요.'
        $GameRoot = Read-Host '게임 폴더 경로'
    }
    $GameRoot = ([string]$GameRoot).Trim().Trim('"')
    if (-not (Test-GameRoot $GameRoot)) {
        throw "게임 폴더가 아닙니다: $GameRoot`n이 폴더 안에 nativePCx64\ui\cmn.arc 가 있어야 합니다. umvc3.exe 가 들어 있는 폴더를 지정해 주세요."
    }
    $GameRoot = (Resolve-Path -LiteralPath $GameRoot).ProviderPath
    Write-Host "게임 폴더: $GameRoot"

    if ($Action -ne 'Check' -and (Get-Process -Name 'umvc3' -ErrorAction SilentlyContinue)) {
        throw '게임이 실행 중입니다. 게임을 종료한 뒤 다시 실행해 주세요.'
    }

    if (-not ('KoPatch' -as [type])) {
        Add-Type -IgnoreWarnings -TypeDefinition ([System.IO.File]::ReadAllText($SourceFile, [System.Text.Encoding]::UTF8))
    }
    [KoPatch]::Log = [Action[string]] { param($m) Write-Host "  $m" }
    Write-Host ('패치 버전: ' + [KoPatch]::Label($PatchFile))
    Write-Host ''

    switch ($Action) {
        'Install' {
            $msg = [KoPatch]::Install($GameRoot, $PatchFile)
            Write-Host ''
            Write-Host $msg -ForegroundColor Green
            Write-Host ''
            Write-Host 'Steam에서 이 게임의 언어가 English인지 확인해 주세요 (라이브러리에서 게임 우클릭 → 속성 → 일반 → 언어). 한국어는 영어 자리에 들어갑니다.'
        }
        'Restore' {
            $msg = [KoPatch]::Restore($GameRoot, $PatchFile)
            Write-Host ''
            Write-Host $msg -ForegroundColor Green
        }
        'Check' {
            $names = @{ original = '원본'; patched = '한국어 패치'; oldpatch = '한국어 패치 (이전 빌드)'; other = '알 수 없는 파일'; missing = '파일 없음' }
            Write-Host '게임 파일 상태 확인 중...'
            $states = [KoPatch]::Check($GameRoot, $PatchFile)
            foreach ($s in $states) {
                $backup = ''
                if ($s.Backup) { $backup = '   [원본 백업 있음]' }
                Write-Host ('  {0,-34} {1}{2}' -f $s.Rel, $names[$s.State], $backup)
            }
            $kinds = @($states | ForEach-Object { $_.State } | Select-Object -Unique)
            $verify = "Steam 라이브러리에서 게임을 우클릭 → 속성 → 설치된 파일 → '게임 파일 무결성 검사'를 실행하면 원본으로 돌아갑니다."
            # 원본이 아닌데 원본 백업도 없는 파일: restore.bat 으로는 되돌릴 수 없습니다.
            $noBackup = @($states | Where-Object { ($_.State -eq 'patched' -or $_.State -eq 'oldpatch') -and -not $_.Backup })
            # 원본 백업이 있어도 파일이 들어갈 폴더가 없으면 설치·복원이 멈추므로 백업 없음과 똑같이 봅니다.
            $missingNoBackup = @($states | Where-Object { $_.State -eq 'missing' -and (-not $_.Backup -or -not (Test-Path -LiteralPath ([System.IO.Path]::GetDirectoryName([System.IO.Path]::Combine($GameRoot, ($_.Rel -replace '/', '\')))) -PathType Container)) })
            # 설치나 복원이 끊기면 게임 파일이 <파일>.<8자리>.koprev 로 옮겨진 채 남을 수 있습니다.
            $stale = [KoPatch]::StaleCount($GameRoot, $PatchFile)
            $staleShown = $false
            Write-Host ''
            if ($kinds.Count -eq 1 -and $kinds[0] -eq 'patched') { Write-Host '한국어 패치가 설치되어 있습니다.' -ForegroundColor Green }
            elseif ($kinds.Count -eq 1 -and $kinds[0] -eq 'original') { Write-Host '원본 상태입니다. install.bat 으로 설치할 수 있습니다.' -ForegroundColor Green }
            elseif ($kinds.Count -eq 1 -and $kinds[0] -eq 'missing' -and $stale -eq 0) { Write-Host '이 폴더에는 바꿀 게임 파일이 하나도 없습니다. 게임이 설치된 폴더가 맞는지 확인해 주세요. 게임을 지웠다면 다시 설치한 뒤 실행해 주세요.' -ForegroundColor Yellow }
            elseif ($kinds -contains 'other') { Write-Host "이 패치가 모르는 파일이 있습니다. 게임 버전이 다르거나 다른 패치·모드가 적용된 파일입니다.`n$verify 그 뒤에 설치해 주세요." -ForegroundColor Yellow }
            elseif (($kinds -contains 'missing') -and $stale -gt 0) {
                Write-Host '설치나 복원이 중간에 끊긴 흔적이 있습니다. install.bat 이나 restore.bat 을 실행하면 옮겨 둔 파일을 먼저 제자리로 돌려놓습니다.' -ForegroundColor Yellow
                $staleShown = $true
            }
            elseif ($missingNoBackup.Count -gt 0) { Write-Host "게임 파일이 없습니다. 게임 폴더가 맞는지 확인해 주세요.`n$verify" -ForegroundColor Yellow }
            elseif ($kinds -contains 'missing') { Write-Host '설치나 복원이 중간에 끊겨 빠진 파일이 있지만 원본 백업이 있습니다. restore.bat 으로 원본으로 되돌리거나 install.bat 으로 설치하면 채워집니다.' -ForegroundColor Yellow }
            elseif (-not ($kinds -contains 'original')) { Write-Host '이전 빌드의 한국어 패치가 설치되어 있습니다. install.bat 으로 새 빌드로 바꿀 수 있습니다.' -ForegroundColor Yellow }
            else { Write-Host '일부만 패치된 상태입니다. install.bat 을 다시 실행하면 나머지를 설치합니다.' -ForegroundColor Yellow }
            if ($noBackup.Count -gt 0 -and -not ($kinds -contains 'other')) {
                Write-Host "원본 백업이 없는 패치 파일이 있어 restore.bat 으로는 그 파일을 되돌릴 수 없습니다. $verify" -ForegroundColor Yellow
            }
            if ($stale -gt 0 -and -not $staleShown) { Write-Host "이전 실행이 남긴 임시 파일이 $stale 개 있습니다. install.bat 이나 restore.bat 을 실행하면 정리합니다." -ForegroundColor Yellow }
        }
    }
    exit 0
}
catch {
    Write-Host ''
    $e = $_.Exception.GetBaseException()
    Write-Host ('[실패] ' + $e.Message) -ForegroundColor Red
    if ($e -is [System.UnauthorizedAccessException]) {
        Write-Host '파일을 쓸 권한이 없습니다. 게임 폴더가 읽기 전용이거나 백신 프로그램이 막았을 수 있습니다. install.bat 이나 restore.bat 을 마우스 오른쪽 단추 → 관리자 권한으로 실행해 보세요.' -ForegroundColor Yellow
    }
    exit 1
}
