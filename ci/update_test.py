"""Windows 실제 업데이트 시험 (GitHub Actions 전용).

설치된 폴더(사용자처럼 ZIP을 풀고 setup.bat까지 마친 곳)에서
1) 99.0.0 으로 교체 → start.bat 재시작 → 새 버전 창이 ready 신호를 보내는지
2) 시작하지 못하는 99.0.1 로 교체 → 신호 없음 → 되돌리기 → 99.0.0 이 다시 정상 시작되는지
3) data 폴더와 system/.venv 가 그대로인지
를 확인합니다. 사용: python ci/update_test.py <설치 폴더>
"""
import hashlib, shutil, subprocess, sys, tempfile, time
from pathlib import Path

root = Path(sys.argv[1]).resolve()
sys.path.insert(0, str(root / 'system')); sys.path.insert(0, str(root / 'system' / 'development'))
from macro import updater  # noqa: E402
import build_release  # noqa: E402

data = root / 'data'
tmp = Path(tempfile.mkdtemp())


def kill():
    subprocess.run(['taskkill', '/F', '/IM', 'pythonw.exe'], capture_output=True)
    time.sleep(2)


def digest(p):
    return hashlib.sha256(Path(p).read_bytes()).hexdigest()


def make(version, broken=False):
    src = tmp / f'src-{version}'
    shutil.copytree(root, src, ignore=shutil.ignore_patterns('.venv', 'data', '__pycache__'))
    (src / 'system/macro/version.py').write_text(f"VERSION = '{version}'\n", encoding='utf-8')
    if broken:
        (src / 'system/main.py').write_text("raise RuntimeError('CI: 일부러 시작하지 못하는 버전')\n", encoding='utf-8')
    return build_release.build(src, tmp / f'dist-{version}', write_manifest=True)


def wait_ready(token, seconds):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if updater.is_ready(data, token):
            return True
        time.sleep(.5)
    return False


def installed_version():
    return (root / 'system/macro/version.py').read_text(encoding='utf-8')


data.mkdir(exist_ok=True)
(data / 'ci_sentinel.txt').write_text('사용자 데이터', encoding='utf-8')
venv_cfg = root / 'system/.venv/pyvenv.cfg'
venv_before = digest(venv_cfg)
results = []

# 1) 정상 업데이트
backup1 = updater.apply(root, make('99.0.0'), '99.0.0')
token = updater.write_pending(data, '99.0.0')
started = time.monotonic(); updater.launch(root)
ok = wait_ready(token, 180)
results.append(('99.0.0 교체 후 start.bat 재시작 → ready 신호', ok, f'{time.monotonic() - started:.1f}초'))
kill()
results.append(('교체된 버전 파일', "'99.0.0'" in installed_version(), ''))
results.append(('이전 파일 백업 위치', backup1.parent == data / 'update_backup' and (backup1 / 'system/main.py').is_file(), str(backup1.name)))

# 2) 시작하지 못하는 버전 → 되돌리기
backup2 = updater.apply(root, make('99.0.1', broken=True), '99.0.1')
token = updater.write_pending(data, '99.0.1'); updater.launch(root)
no_signal = not wait_ready(token, 40)
results.append(('시작 실패 버전은 ready 신호 없음', no_signal, ''))
kill()
errors = updater.rollback(root, backup2); updater.clear_pending(data)
results.append(('되돌리기 오류 없음', errors == [], '; '.join(errors)))
results.append(('되돌린 뒤 버전 99.0.0', "'99.0.0'" in installed_version(), ''))
token = updater.write_pending(data, '99.0.0'); updater.launch(root)
results.append(('되돌린 버전 다시 정상 시작', wait_ready(token, 120), ''))
kill()

# 3) 사용자 데이터·가상환경 보존
results.append(('data 폴더 보존', (data / 'ci_sentinel.txt').read_text(encoding='utf-8') == '사용자 데이터', ''))
results.append(('system/.venv 보존', digest(venv_cfg) == venv_before, ''))

log = data / 'startup.log'
print('--- data/startup.log ---')
print(log.read_text(encoding='utf-8', errors='replace')[-3000:] if log.exists() else '(없음)')
print('--- 결과 ---')
for name, passed, note in results:
    print(('통과 ' if passed else '실패 ') + name + (f' ({note})' if note else ''))
sys.exit(0 if all(p for _, p, _ in results) else 1)
