# 출시 빌드(IL2CPP)를 커밋 하나에서 만들고 점검한다. 게임 창은 띄우지 않는다. 유니티를 켜므로 "테스트" 세션이 돌린다.
# 작업 폴더의 커밋 안 된 코드가 섞이지 않게 커밋만 꺼낸 복사본(C:\PJ1-build\커밋)에서 빌드하고, 판 번호도 복사본에만 적는다.
#   준비만 보기:  pwsh -File tools/build/build_release.ps1 -Version 0.2.0 -Check
#   빌드:         pwsh -File tools/build/build_release.ps1 -Version 0.2.0
#   스팀 없는 것: -Steam off (같은 빌드에서 steam_api64.dll 만 빼낸다. 게임은 스팀 없이 그대로 켜진다)
param(
  [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
  [string]$Commit = 'HEAD',
  [ValidateSet('on', 'off')][string]$Steam = 'on',
  [string]$Out,             # 기본 unity\Builds\Release-판번호-커밋
  [string]$WorkRoot,        # 복사본을 둘 자리. 기본 C:\PJ1-build. 사용자 폴더 안이면 윈도우 사용자 이름이 GameAssembly.dll 에 남으므로 막는다
  [switch]$Scan,            # 끝난 뒤 백신으로 폴더 검사 (검사만, 지우지 않음)
  [switch]$Ship,            # 주의도 통과시키지 않음 (스팀에 올릴 빌드)
  [switch]$AllowUserPath,   # 우리끼리 쓰는 시험 빌드만: 사용자 폴더 안에서도 빌드 (-Ship 과 함께 못 씀)
  [switch]$Check)
$ErrorActionPreference = 'Stop'; [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
function Invoke-Git { $r = & git -C $repo @args; if ($LASTEXITCODE) { throw "git $args 실패" }; $r }
$sha = (Invoke-Git rev-parse --short=7 "$Commit^{commit}").Trim()
if (-not $WorkRoot) { $WorkRoot = 'C:\PJ1-build' }
$WorkRoot = [IO.Path]::GetFullPath($WorkRoot, $repo)
$inUser = "$WorkRoot\".StartsWith("$(Split-Path $env:USERPROFILE)\", [StringComparison]::OrdinalIgnoreCase)
$work = Join-Path $WorkRoot $sha; $project = Join-Path $work 'unity'
if (-not $Out) { $Out = Join-Path $repo "unity\Builds\Release-$Version-$sha$(if ($Steam -eq 'off') { '-nosteam' })" }
elseif (-not [IO.Path]::IsPathRooted($Out)) { $Out = Join-Path $repo $Out }
$log = Join-Path $repo "unity\Logs\build-release-$sha.log"
$editorVersion = ((Invoke-Git show "${sha}:unity/ProjectSettings/ProjectVersion.txt") -match '^m_EditorVersion:')[0].Split(':')[1].Trim()
$editor = "C:\Program Files\Unity\Hub\Editor\$editorVersion\Editor\Unity.exe"
$settings = Join-Path $project 'ProjectSettings\ProjectSettings.asset'
$running = @(Get-Process Unity -ErrorAction Ignore)
$pushed = [bool](Invoke-Git branch -r --contains $sha)
$dirty = @(Invoke-Git status --porcelain -- unity/Assets unity/Packages unity/ProjectSettings)
$freeGB = [int]((Get-PSDrive ($WorkRoot.Substring(0, 1))).Free / 1GB)
$stop = @()
if ($inUser -and ($Ship -or -not $AllowUserPath)) { $stop += "복사본 자리가 사용자 폴더 안이라 사용자 이름이 빌드에 남음: $WorkRoot (-WorkRoot 를 밖으로. 시험 빌드면 -AllowUserPath)" }
if ($inUser -and $AllowUserPath -and -not $Ship) { "주의: 사용자 이름이 빌드에 남음. 밖에 주지 않는 시험 빌드로만 쓰기" }
if (-not (Test-Path $editor)) { $stop += "유니티 $editorVersion 이 없음" }
if (Test-Path $Out) { $stop += "나올 폴더가 이미 있음 (덮어쓰지 않음): $Out" }
if ($freeGB -lt 25) { $stop += "디스크가 ${freeGB}GB 남음 (25GB 필요)" }
if ($running) { $stop += "유니티가 $($running.Count)개 켜져 있음" }
if ((Test-Path $work) -and @(git -C $work status --porcelain -- unity/Assets unity/Packages unity/ProjectSettings)) { $stop += "복사본이 커밋과 다름 (다른 -WorkRoot 를 쓰기): $work" }

"커밋 $sha ($(Invoke-Git log -1 --format=%s $sha | ForEach-Object { if ($_.Length -gt 60) { $_.Substring(0, 60) + '…' } else { $_ } }))"
"푸시됨: $(if ($pushed) { '예' } else { '아니요 (주의)' }), 빌드에 들어가지 않는 커밋 전 파일 $($dirty.Count)개"
"판 번호 $Version, 스팀 $Steam, 유니티 $editorVersion"
"복사본 $work ($(if (Test-Path $work) { '있음, 다시 씀' } else { '새로 만듦' })), 남은 디스크 ${freeGB}GB"
"나올 폴더 $Out"
$stop | ForEach-Object { "막힘: $_" }
if ($Check) { "준비만 확인함 (빌드하지 않음)"; exit $(if ($stop) { 1 } else { 0 }) }
if ($stop) { exit 1 }

if (-not (Test-Path $work)) { Invoke-Git worktree add --detach $work $sha | Out-Null }
if (-not (Test-Path "$project\Library")) {   # 그림·패키지를 처음부터 다시 읽지 않게. Bee(컴파일 캐시)는 자리마다 새로 만들게 뺀다
  robocopy "$repo\unity\Library" "$project\Library" /E /MT:8 /XD "$repo\unity\Library\Bee" /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "Library 복사 실패 ($LASTEXITCODE)" } }
$before = [IO.File]::ReadAllText($settings)
$after = [regex]::Replace($before, '(?m)^(  bundleVersion: ).*?(\r?)$', "`${1}$Version`${2}")
if ($after -notmatch "(?m)^  bundleVersion: $([regex]::Escape($Version))\r?$") { throw '판 번호 자리를 찾지 못함' }
try {
  [IO.File]::WriteAllText($settings, $after)
  $t0 = Get-Date
  $p = Start-Process $editor -PassThru -ArgumentList '-batchmode', '-nographics', '-quit', '-projectPath', "`"$project`"", '-logFile', "`"$log`"", '-executeMethod', 'PJ1.EditorTools.PlayerBuild.Windows', '--', '-out', "`"$Out\PJ1.exe`""
  if (-not $p.WaitForExit(45 * 60000)) { $p.Kill($true); throw "45분이 지나 켠 유니티를 멈춤. 기록: $log" }
  Select-String $log -Pattern '\[PlayerBuild\]' | ForEach-Object Line
  if ($p.ExitCode) { throw "빌드 실패 ($($p.ExitCode)). 기록: $log" }
  '빌드 시간 {0:0}분' -f ((Get-Date) - $t0).TotalMinutes
} finally { [IO.File]::WriteAllText($settings, $before) }

if ($Steam -eq 'off') {
  New-Item -ItemType Directory -Force "${Out}_DoNotShip" | Out-Null
  Move-Item "$Out\PJ1_Data\Plugins\x86_64\steam_api64.dll" "${Out}_DoNotShip\" }
$more = @(); if ($Ship) { $more += '--ship' }
python -I "$PSScriptRoot\check_release.py" $Out --source $work --version $Version --steam $Steam @more
$result = $LASTEXITCODE
if ($Scan) {
  & 'C:\Program Files\Windows Defender\MpCmdRun.exe' -Scan -ScanType 3 -File $Out -DisableRemediation
  if ($LASTEXITCODE) { "백신이 무언가 찾았거나 검사하지 못함 ($LASTEXITCODE)"; $result = 1 } }
"다음: 켜지는지 확인  pwsh -File tools/build/smoke_test.ps1 -Build `"$Out`""
exit $result
