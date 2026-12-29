# 시스템 요구사항용 성능 측정. 게임 창이 뜨므로 사용자가 허락했을 때만 돌린다 (-Check 는 창 없이 준비 상태만 본다).
# -Offscreen: 창 없이 그림에 그리며 잰다 (사용자 결정 2026-12-29). 원격으로 연결돼 있어도 재고 그 사실을 적는다. HUD 와 화면 내보내기는 빠진다.
# 유니티와 다른 PJ1.exe 가 -CalmSeconds 동안 없을 때만 시작한다. 품질 하나에 약 1분 15초.
# 품질을 + 로 이으면 게임을 한 번만 켜서 차례로 잰다 (새 빌드만). 쉼표는 게임을 새로 켠다.
# 예: pwsh -File tools/bench/run_bench.ps1 -Build unity\Builds\Bench-새커밋 -Commit 새커밋 -Qualities 0+1+2+2m,2m+2+1+0
# 예: pwsh -File tools/bench/run_bench.ps1 -Build unity\Builds\Bench-9c1c352 -Commit 9c1c352 -Qualities 2,0,0,2
param(
  [Parameter(Mandatory)][string]$Build,      # PJ1.exe 가 든 폴더
  [Parameter(Mandatory)][string]$Commit,     # 빌드한 커밋 (결과에 적음)
  [string]$Qualities = '2,0,0,2',            # 0 낮음, 1 보통, 2 높음, 2m 높음+MSAA. 순서대로 한 판씩 (앞뒤로 섞어 열 영향을 고르게)
  [int]$CalmSeconds = 120, [int]$WaitMinutes = 25, [int]$RestSeconds = 60,
  [string]$Size = '1920x1080',               # 전체 화면으로 잴 크기. 게임에 저장된 창 크기와 상관없이 늘 같게
  [switch]$Offscreen,                        # 창 없이 (-batchmode -pj1bench-offscreen, 늘 1920x1080)
  [switch]$AllowRemote,                      # 원격 데스크톱으로 연결된 채 재기 (사양을 정하는 데는 쓰지 않음)
  [switch]$Check)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
if (-not [IO.Path]::IsPathRooted($Build)) { $Build = Join-Path $repo $Build }
$out = Join-Path $repo "unity\Logs\bench\$(Get-Date -Format yyyyMMdd_HHmmss)_$Commit"
$list = @($Qualities -split ',' | ForEach-Object { $_.Trim() })
if ($list | Where-Object { $_ -notmatch '^(0|1|2|2m)(\+(0|1|2|2m))*$' }) { throw '품질은 0, 1, 2, 2m 만 (한 번에 이어 재려면 + 로 잇기)' }
$exe = Join-Path $Build 'PJ1.exe'
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
if ($Size -notmatch '^\d+x\d+$') { throw '크기는 1920x1080 처럼' }
$width, $height = $Size -split 'x'
Add-Type -AssemblyName System.Windows.Forms
$remote = [Windows.Forms.SystemInformation]::TerminalServerSession   # 원격 데스크톱은 화면을 보내느라 fps 가 달라질 수 있다

function Get-Others([int]$Mine = 0) { @(Get-Process Unity, PJ1 -ErrorAction Ignore | Where-Object Id -ne $Mine) }
function Get-Sample {
  $c = Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'"
  [pscustomobject]@{ Mhz = [int]($cpu.MaxClockSpeed * $c.PercentProcessorPerformance / 100); Load = [int]$c.PercentProcessorTime }
}
function Get-Power {
  $b = Get-CimInstance Win32_Battery -ErrorAction Ignore | Select-Object -First 1
  if (-not $b) { '배터리 없음' } elseif ($b.BatteryStatus -eq 1) { "배터리로 돌아감 ($($b.EstimatedChargeRemaining)%)" } else { "전원 연결 ($($b.EstimatedChargeRemaining)%)" }
}
function Wait-Calm {
  $limit = (Get-Date).AddMinutes($WaitMinutes); $since = Get-Date
  while (((Get-Date) - $since).TotalSeconds -lt $CalmSeconds) {
    if ((Get-Date) -gt $limit) { return $false }
    if (Get-Others) { $since = Get-Date }
    Start-Sleep 3 }
  $true
}

if ($Check) {
  $s = Get-Sample
  "실행 파일: $(if (Test-Path $exe) { "있음, $((Get-Item $exe).LastWriteTime.ToString('yyyy-MM-dd HH:mm'))" } else { '없음' })"
  "CPU: $($cpu.Name.Trim()), 기본 $($cpu.MaxClockSpeed)MHz, 지금 $($s.Mhz)MHz, 사용률 $($s.Load)%"
  "전원: $(Get-Power)"
  "원격 데스크톱: $(if ($remote) { '연결됨 → 이대로는 재지 않음. 노트북 앞에서 직접 로그인해 재기 (-Offscreen 은 잼)' } else { '아님' })"
  "화면: $(if ($Offscreen) { '창 없이 1920x1080 그림에' } else { "$Size 전체 화면" })"
  "켜져 있는 유니티·PJ1: $((Get-Others).Count)개"
  "잴 순서(품질): $($list -join ', ')"
  exit 0
}
if (-not (Test-Path $exe)) { throw "PJ1.exe 가 없음: $exe" }
if ($remote -and -not $AllowRemote -and -not $Offscreen) { '원격 데스크톱으로 연결돼 있어 재지 않음. 노트북 앞에서 직접 로그인해 다시 실행 (참고값이면 -AllowRemote)'; exit 3 }
New-Item -ItemType Directory -Force $out | Out-Null

$n = 0
foreach ($q in $list) {
  $n++; $steps = $q -split '\+'; $minutes = 2 + 2 * $steps.Count
  if ($n -gt 1) { Start-Sleep $RestSeconds }
  if (-not (Wait-Calm)) { "$WaitMinutes 분 동안 유니티·PJ1 이 꺼지지 않아 멈춤 ($n 번째 판 앞)"; exit 2 }
  $power = Get-Power
  $t0 = Get-Date; $end = $t0.AddMinutes($minutes); $rows = @(); $dirty = $false
  $how = if ($Offscreen) { '-batchmode', '-pj1bench-offscreen', '-logFile', "`"$(Join-Path $out ('{0:00}_player.log' -f $n))`"" } else { '-screen-width', $width, '-screen-height', $height, '-screen-fullscreen', '1' }
  $p = Start-Process $exe -ArgumentList (@('-pj1bench', "-pj1bench-quality=$($steps -join ',')") + $how) -WorkingDirectory $Build -PassThru
  while (-not $p.HasExited) {
    if ((Get-Date) -gt $end) { Stop-Process -Id $p.Id; "$minutes 분이 지나도 안 꺼져서 켠 게임만 닫음"; break }
    $s = Get-Sample
    if (Get-Others $p.Id) { $dirty = $true }
    $rows += [pscustomobject]@{ Sec = [int]((Get-Date) - $t0).TotalSeconds; Mhz = $s.Mhz; Load = $s.Load }
    Start-Sleep 3 }
  $files = @(Get-ChildItem $Build -Filter 'PJ1_*.txt' | Where-Object { $_.LastWriteTime -ge $t0 -and $_.Name -match '^PJ1_(bench|result)_' } | Sort-Object Name)
  $made = @($files | Where-Object Name -match '_q\dm?\.txt$').Count
  if ($made -ne $steps.Count) { "$n 번째 판(품질 $q): 결과 파일이 $($steps.Count)개여야 하는데 $made 개"; $files.FullName; exit 1 }
  $mhz = $rows.Mhz | Measure-Object -Average -Minimum -Maximum; $load = $rows.Load | Measure-Object -Average
  $extra = @('', '[측정 스크립트가 적은 것]', "커밋: $Commit", "전원: $power", "원격 데스크톱: $(if ($remote) { '연결됨 (참고값)' } else { '아님' })",
    ('CPU 속도: 평균 {0:0}MHz, 최소 {1:0}, 최대 {2:0} (기본 {3})' -f $mhz.Average, $mhz.Minimum, $mhz.Maximum, $cpu.MaxClockSpeed),
    ('CPU 사용률: 평균 {0:0}%' -f $load.Average),
    "다른 유니티·PJ1: $(if ($dirty) { '있었음 (이 판은 쓰지 않음)' } else { '없었음' })",
    "속도 기록(초:MHz): $(($rows | ForEach-Object { "$($_.Sec):$($_.Mhz)" }) -join ' ')")
  foreach ($file in $files) {
    Add-Content $file.FullName $extra -Encoding utf8
    Move-Item $file.FullName (Join-Path $out ('{0:00}_{1}' -f $n, $file.Name)) }
  Get-ChildItem $Build -Filter 'PJ1_shot_*.png' | Where-Object { $_.LastWriteTime -ge $t0 } | ForEach-Object { Move-Item $_.FullName (Join-Path $out ('{0:00}_{1}' -f $n, $_.Name)) }
  "$n 번째 판(품질 $q) 끝"
}
"결과 폴더: $out"
