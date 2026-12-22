# 릴리스 방법 (업데이트 버튼이 읽는 규칙)

[도구 ▾ → 업데이트 확인]은 `GET https://api.github.com/repos/chowoon-apps/UniversalMacroStudio/releases/latest`를 읽습니다.

1. 버전 올리기: `system/macro/version.py`의 `VERSION`.
2. 파일 목록 갱신: `python system/development/build_release.py --write-manifest` (SHA256.json 다시 계산, test_v15가 일치 여부 검사).
3. 릴리스 설명: `release-notes/v<버전>.md`
4. main에 push → `test.yml`(Windows 시험) 통과 확인.
5. 저장소 주인이 Actions → `release` → [Run workflow] (이 환경에서 태그 push는 403).
   Windows 서버가 ZIP 만들기 → 사용자처럼 설치(setup.bat) → 전체 unittest → 실제 업데이트 교체·재시작·되돌리기 시험 → **Draft 릴리스**(설명 끝에 `SHA256:` 자동 추가).
6. Releases에서 Draft를 열어 **[Publish release]**. Draft·Pre-release는 업데이트 버튼에 잡히지 않습니다.

## 업데이트가 받아들이는 조건 (system/macro/updater.py)
- 태그 `vX.Y.Z`, 첨부 파일 이름 정확히 `Universal_Macro_Studio.zip`, 주소가 `https://github.com/chowoon-apps/UniversalMacroStudio/releases/download/<태그>/`
- 크기 일치, 설명의 `SHA256:` 줄 일치(GitHub asset digest가 있으면 그것과도 일치)
- ZIP 최상위 `Universal_Macro_Studio/` 하나, 안에는 start.bat·사용안내.txt·system만, `.venv`·`data`·`__pycache__`·`..` 경로 금지
- ZIP의 `system/macro/version.py`가 태그와 같고, `system/development/SHA256.json`이 실제 파일과 정확히 일치

## 교체 흐름
확인 → 사용자 승인 → `data/update/`에 받기·검사 → `data/update/staging`에 풀기 →
현재 SHA256.json 목록 + 새 파일 목록에 해당하는 기존 파일을 `data/update_backup/v<이전>_<시각>/`로 이동 → 새 파일 배치(실패 시 즉시 되돌림) →
저장 후 `data/update/pending.json` 작성 → `start.bat` 실행 → 이전 버전은 창을 숨기고 기다림 →
새 버전이 창을 띄우면 `ready.json` 작성 → 이전 버전 종료.
90초(라이브러리 재설치가 필요하면 600초) 안에 신호가 없으면 백업으로 되돌리고 이전 창을 다시 보여 줍니다.
백업은 자동으로 지우지 않습니다.

# C# 버전 (0.20부터, csharp/)

1. 버전: `csharp/src/Updater.cs`의 `AppInfo.Version`과 `csharp/UniversalMacroStudio.csproj`의 Version/AssemblyVersion/FileVersion을 같은 값으로.
2. 설명: `release-notes/v<버전>.md` → main push → `test.yml`의 **csharp-test** 통과 확인.
3. Actions → **release-csharp** → [Run workflow] → Draft(Pre-release) → 내용 확인 후 [Publish release]. **Pre-release 표시를 끄지 않습니다**(끄면 Python 0.15의 업데이트 확인이 오류를 냄).
4. 업데이트 조건: 태그 `vX.Y.Z`, 첨부 `UniversalMacroStudio.exe`, 설명의 `SHA256:` 줄과 크기·GitHub digest 일치, EXE 이름·버전 일치.
