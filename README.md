# Universal Macro Studio

Windows에서 Android 앱플레이어(우선 MuMu)를 ADB로 연결해, 코딩 없이 GUI로 매크로를 만들고 실행하는 한국어 프로그램입니다.

- 형태: Python 소스 배포본(독립 EXE 아님). Windows, Python 3.11 이상 필요.
- 설치·실행: 릴리스의 ZIP을 새 폴더에 풀고 `start.bat`을 더블클릭합니다. 첫 실행 때 `system/.venv`를 만들고 필요한 라이브러리를 설치합니다.
- 업데이트: 0.15부터 프로그램의 **도구 ▾ → 업데이트 확인**으로 받습니다. `system` 폴더만 교체하며 `data`(프로젝트·이미지·진행 기록)는 건드리지 않습니다.
- 사용법: `사용안내.txt`
- 개발 문서: `docs/개선목록.md`, `docs/인수인계_v0.14.md`, 릴리스 방법은 `RELEASING.md`

## C# 버전 (미리보기, 0.20부터)

`UniversalMacroStudio.exe` 하나로 실행됩니다. Python이나 라이브러리를 설치하지 않습니다. [Releases](https://github.com/chowoon-apps/UniversalMacroStudio/releases)의 Pre-release에서 받습니다. 소스는 `csharp/`에 있습니다.

매크로를 금지하는 게임에서는 계정이 제재될 수 있습니다. 게임 약관을 확인하고 본인 계정에만 쓰세요.

결제·계정 삭제 같은 되돌릴 수 없는 동작은 자동화하지 않고 사용자가 직접 확인하도록 설계되어 있습니다.
