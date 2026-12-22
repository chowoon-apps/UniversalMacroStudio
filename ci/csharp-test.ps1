# GitHub Actions(Windows) 시험: C# 버전 빌드 → 프로그램 안 시험(엔진·이미지·화면) → 업데이트 교체/되돌리기 → Python 버전과 결과 비교
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
dotnet build "$repo\csharp" -c Release -nologo; if ($LASTEXITCODE) { throw '빌드 실패' }
$exe = "$repo\csharp\bin\Release\net48\UniversalMacroStudio.exe"
Write-Host "EXE 크기: $([math]::Round((Get-Item $exe).Length / 1KB)) KB"
if (-not (Get-Command tesseract -ErrorAction SilentlyContinue)) {
  try { choco install tesseract -y --no-progress | Out-Null } catch { Write-Host '::warning::Tesseract 설치 실패' }
  if (Test-Path 'C:\Program Files\Tesseract-OCR') { $env:PATH = "C:\Program Files\Tesseract-OCR;$env:PATH" }
}
function Run-Copy($name, $arguments, $timeout) {
  $dir = Join-Path $env:RUNNER_TEMP $name; Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $dir | Out-Null
  $copy = Join-Path $dir 'UniversalMacroStudio.exe'; Copy-Item $exe $copy
  $p = Start-Process $copy -ArgumentList ($arguments -replace 'REPORT', "$dir\report.txt" -replace 'SHOTS', "$dir\screens") -PassThru; $null = $p.Handle
  if (-not $p.WaitForExit($timeout * 1000)) { $p.Kill(); throw "시간 초과: $name" }
  return @{ Dir = $dir; Exe = $copy; Code = $p.ExitCode; Text = $(if (Test-Path "$dir\report.txt") { Get-Content "$dir\report.txt" -Raw -Encoding utf8 } else { '(보고서 없음)' }) }
}
Write-Host '== 프로그램 안 시험'
$r = Run-Copy 'cs-self' '--self-test "REPORT" "SHOTS"' 300; Write-Host $r.Text
if ($env:SHOW_SCREENS -eq '1') { foreach ($f in Get-ChildItem "$($r.Dir)\screens" -Filter *.png) { $b = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName)); for ($i = 0; $i -lt $b.Length; $i += 8000) { Write-Host "SCRN $($f.BaseName.Substring(0,2)) $($b.Substring($i, [Math]::Min(8000, $b.Length - $i)))" } } }
if ($r.Code -ne 0) { throw '프로그램 안 시험 실패' }
Write-Host '== 업데이트 교체'
$r = Run-Copy 'cs-update' '--self-test-update "REPORT"' 90; for ($i = 0; $i -lt 60 -and (Test-Path "$($r.Exe).old"); $i++) { Start-Sleep -Milliseconds 500 }
$child = Get-Content "$($r.Dir)\report.txt.child" -Raw -ErrorAction SilentlyContinue; Write-Host "$($r.Text) / 새 버전: $child"
if ($r.Text -ne 'SWAPPED' -or $child -notlike 'PASS*' -or (Test-Path "$($r.Exe).old")) { throw '업데이트 교체 실패' }
$r = Run-Copy 'cs-back' '--self-test-update "REPORT" broken' 90; Write-Host $r.Text
if ($r.Text -notlike 'ROLLBACK True*' -or (Get-FileHash $r.Exe).Hash -ne (Get-FileHash $exe).Hash) { throw '되돌리기 실패' }
Write-Host '== GitHub에 공개된 릴리스 실제로 받아 보기'
$r = Run-Copy 'cs-fetch' '--self-test-fetch "REPORT"' 120; Write-Host $r.Text
if ($r.Text -like 'ERROR*') { if ($r.Text -match '횟수 제한|연결하지 못했습니다') { Write-Host "::warning::$($r.Text)" } else { throw '릴리스 받기 실패' } }
Write-Host '== Python 버전과 결과 비교'
python -m pip install -q -r "$repo\system\requirements.txt"; $env:PYTHONUTF8 = '1'
python "$repo\csharp\tests\parity.py" $exe --parity; if ($LASTEXITCODE) { throw 'Python 버전과 결과가 다름' }
Write-Host 'C# 버전 시험 모두 통과'
