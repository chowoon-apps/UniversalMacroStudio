# GitHub Actions(Windows) 시험: 배포 ZIP 만들기 → 사용자처럼 풀고 setup.bat → 전체 unittest → 실제 업데이트 교체·재시작·되돌리기
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

Write-Host '== 배포 ZIP 만들기'
python "$repo\system\development\build_release.py" --out "$repo\dist"
if ($LASTEXITCODE) { throw 'ZIP 만들기 실패' }

$inst = Join-Path $env:RUNNER_TEMP 'inst'
Remove-Item $inst -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$repo\dist\Universal_Macro_Studio.zip" -DestinationPath $inst
$root = Join-Path $inst 'Universal_Macro_Studio'
$top = (Get-ChildItem $inst).Name
if ($top -ne 'Universal_Macro_Studio') { throw "압축 해제 최상위 폴더가 하나가 아닙니다: $top" }

Write-Host '== Tesseract 설치 (OCR 시험용, 실패해도 계속)'
try {
  choco install tesseract -y --no-progress | Out-Null
  $tess = 'C:\Program Files\Tesseract-OCR'
  if (Test-Path "$tess\tesseract.exe") { $env:PATH = "$tess;$env:PATH"; & "$tess\tesseract.exe" --version | Select-Object -First 1 }
} catch { Write-Host "::warning::Tesseract 설치 실패 — 실제 OCR 시험은 건너뜁니다." }

Write-Host '== 사용자처럼 설치 (system\setup.bat)'
cmd /c "`"$root\system\setup.bat`" < NUL"
if ($LASTEXITCODE) { throw 'setup.bat 실패' }
if (-not (Test-Path "$root\system\.venv\ums_requirements.txt")) { throw '설치 표시 파일(ums_requirements.txt)이 없습니다.' }

Write-Host '== 전체 unittest (설치된 배포본 기준)'
$py = "$root\system\.venv\Scripts\python.exe"
$env:PYTHONPATH = "$root\system"
& $py -m unittest discover -s "$root\system\development\tests" -v
if ($LASTEXITCODE) { throw 'unittest 실패' }
Remove-Item Env:PYTHONPATH

Write-Host '== 실제 업데이트 교체·재시작·되돌리기'
& $py "$repo\ci\update_test.py" $root
if ($LASTEXITCODE) { throw '업데이트 시험 실패' }
Write-Host '모든 Windows 시험 통과'
