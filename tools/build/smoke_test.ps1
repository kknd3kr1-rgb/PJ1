# 만든 빌드를 켜서 확인한다.
#   기본:    창 없이 게임 한 판을 차리고 10초 돌린다 (그림은 확인하지 못함)
#   -Window: ★ 게임 창이 뜬다. 사용자가 허락했을 때만. 첫 화면·설정·스킨·로딩을 차례로 찍고 스스로 꺼진다 (약 40초)
# 두 방식 모두 스팀에 연결하지 않고 저장도 하지 않는다. 스팀 연결은 스팀에서 켜서 사람이 확인한다.
param([Parameter(Mandatory)][string]$Build, [switch]$Window, [int]$Seconds = 10)
$ErrorActionPreference = 'Stop'; [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$Build = (Resolve-Path $Build).Path
$out = Join-Path $repo "unity\Logs\smoke\$(Split-Path $Build -Leaf)-$(Get-Date -Format yyyyMMdd_HHmmss)"
New-Item -ItemType Directory -Force $out | Out-Null
$log = Join-Path $out 'player.log'
$list = @('-logFile', "`"$log`"", "`"-pj1-capture=$out`"", "-pj1-capture-seconds=$Seconds")
$list += if ($Window) { '-pj1-capture-menu' } else { '-batchmode' }   # -nographics 를 붙이면 그림 준비에서 오류가 나 시작하지 못한다
$p = Start-Process "$Build\PJ1.exe" -ArgumentList $list -WorkingDirectory $Build -PassThru
$closed = $p.WaitForExit(90000)
if (-not $closed) { $p.Kill(); $p.WaitForExit() }   # 여기서 켠 게임만 끈다
$text = Get-Content $log -Raw -Encoding utf8
$bad = @()
if (-not $closed) { $bad += '90초가 지나도 안 꺼져서 끔' } elseif ($p.ExitCode) { $bad += "종료 코드 $($p.ExitCode)" }
$errors = @($text -split "`n" | Where-Object { $_ -match '(Exception|DllNotFound|Crash!!!)' -and $_ -notmatch 'UnityCrashHandler|LogException' } | Select-Object -First 5)
if ($errors) { $bad += '오류 줄: ' + ($errors -join ' / ') }
$need = @('[시작] 실행 후', '[캡처]'); if ($Window) { $need += '[메뉴] 화면 Title' }
foreach ($n in $need) { if (-not $text.Contains($n)) { $bad += "기록에 '$n' 가 없음" } }
$text -split "`n" | Where-Object { $_ -match '^\[(시작|캡처|메뉴)\]' } | Select-Object -First 12
if ($Window) {
  $png = @(Get-ChildItem $out -Filter *.png)
  "찍은 그림 $($png.Count)장: $out"
  if (-not ($png | Where-Object Name -like 'menu*_title.png')) { $bad += '첫 화면 그림이 없음' } }
if ($bad) { $bad | ForEach-Object { "실패: $_" }; exit 1 }
"통과: $(if ($Window) { '첫 화면부터 게임까지 켜짐 (그림은 눈으로 확인)' } else { '창 없이 한 판을 차리고 정상 종료' })"
