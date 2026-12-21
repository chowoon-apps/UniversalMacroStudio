"""GitHub 릴리스 업데이트 (0.15).

- 사용자가 [업데이트 확인]을 누를 때만 동작합니다. 자동 확인·상주 없음.
- 받는 파일: chowoon-apps/UniversalMacroStudio 최신 공개 릴리스의 Universal_Macro_Studio.zip
  (릴리스 설명의 SHA256 줄, 크기, ZIP 안의 버전·SHA256.json을 모두 검사)
- 교체 대상: 프로그램 파일(현재 system/development/SHA256.json 목록 + 새 ZIP의 파일)만.
  data 폴더, system/.venv, 사용자가 넣어 둔 adb 등 목록에 없는 파일은 건드리지 않습니다.
- 교체 전 파일은 data/update_backup/v<이전버전>_<시각>/ 에 보관하고, 실패하면 되돌립니다.
"""
import hashlib, json, os, re, shutil, subprocess, time, urllib.error, urllib.request, uuid, zipfile
from pathlib import Path, PurePosixPath
from .version import VERSION

REPO = 'chowoon-apps/UniversalMacroStudio'
API = f'https://api.github.com/repos/{REPO}/releases/latest'
ASSET = 'Universal_Macro_Studio.zip'
TOP = 'Universal_Macro_Studio'
DOWNLOAD_PREFIX = f'https://github.com/{REPO}/releases/download/'
MAX_BYTES = 50 * 1024 * 1024
ROOT = Path(__file__).resolve().parents[2]
MANIFEST = 'system/development/SHA256.json'
REQUIRED = ('start.bat', '사용안내.txt', 'system/main.py', 'system/launch.pyw', 'system/requirements.txt',
            'system/setup.bat', 'system/macro/version.py', MANIFEST)


class UpdateError(RuntimeError):
    pass


def parse_version(text):
    m = re.fullmatch(r'v?(\d{1,4})\.(\d{1,4})\.(\d{1,4})', str(text).strip())
    if not m:
        raise UpdateError(f'버전 형식이 올바르지 않습니다: {text}')
    return tuple(int(x) for x in m.groups())


def http_get(url, timeout=20):
    req = urllib.request.Request(url, headers={'User-Agent': 'UniversalMacroStudio-Updater',
                                               'Accept': 'application/vnd.github+json'})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            data = r.read(MAX_BYTES + 1)
    except urllib.error.HTTPError as e:
        if e.code == 404:
            raise UpdateError('아직 공개된 릴리스가 없습니다.') from e
        if e.code in (403, 429):
            raise UpdateError('GitHub 확인 횟수 제한에 걸렸습니다. 잠시 후(최대 1시간) 다시 시도하세요.') from e
        raise UpdateError(f'GitHub 응답 오류 ({e.code})') from e
    except (urllib.error.URLError, OSError) as e:
        raise UpdateError('인터넷 연결 또는 GitHub 접속을 확인하세요.') from e
    if len(data) > MAX_BYTES:
        raise UpdateError('받은 파일이 너무 큽니다.')
    return data


class Release:
    def __init__(self, tag, version, notes, url, size, sha256):
        self.tag, self.version, self.notes, self.url, self.size, self.sha256 = tag, version, notes, url, size, sha256

    @property
    def text(self):
        return '.'.join(map(str, self.version))


def parse_release(data):
    if not isinstance(data, dict) or data.get('draft') or data.get('prerelease'):
        raise UpdateError('공개된 정식 릴리스가 아닙니다.')
    tag = str(data.get('tag_name', ''))
    version = parse_version(tag)
    if not tag.startswith('v'):
        raise UpdateError('릴리스 태그는 v로 시작해야 합니다.')
    assets = [a for a in data.get('assets') or [] if isinstance(a, dict) and a.get('name') == ASSET]
    if len(assets) != 1:
        raise UpdateError(f'릴리스에 {ASSET} 파일이 없습니다.')
    asset = assets[0]
    url = str(asset.get('browser_download_url', ''))
    if not url.startswith(DOWNLOAD_PREFIX + tag + '/'):
        raise UpdateError('다운로드 주소가 이 프로그램 저장소가 아닙니다.')
    body = str(data.get('body') or '')
    hashes = re.findall(r'^SHA256:\s*([0-9A-Fa-f]{64})\s*$', body, flags=re.M)
    if len(hashes) != 1:
        raise UpdateError('릴리스 설명에 SHA256 값이 없습니다.')
    sha = hashes[0].lower()
    digest = asset.get('digest')
    if digest and str(digest).lower() != 'sha256:' + sha:
        raise UpdateError('릴리스의 SHA256 값이 서로 다릅니다.')
    try:
        size = int(asset.get('size'))
    except (TypeError, ValueError) as e:
        raise UpdateError('파일 크기 정보가 없습니다.') from e
    if not 0 < size <= MAX_BYTES:
        raise UpdateError('파일 크기가 올바르지 않습니다.')
    notes = re.sub(r'^SHA256:.*$', '', body, flags=re.M).strip()
    return Release(tag, version, notes, url, size, sha)


def check(fetch=http_get, current=VERSION):
    """새 버전이 있으면 Release, 없으면 None."""
    raw = fetch(API)
    try:
        data = json.loads(raw.decode('utf-8'))
    except (UnicodeDecodeError, ValueError) as e:
        raise UpdateError('GitHub 응답을 읽을 수 없습니다.') from e
    release = parse_release(data)
    return release if release.version > parse_version(current) else None


def download(release, folder, fetch=http_get):
    data = fetch(release.url, timeout=60)
    if len(data) != release.size:
        raise UpdateError('받은 파일 크기가 릴리스 정보와 다릅니다. 다시 시도하세요.')
    if hashlib.sha256(data).hexdigest() != release.sha256:
        raise UpdateError('받은 파일의 SHA256 검사에 실패했습니다. 파일이 손상되었거나 바뀌었습니다.')
    folder = Path(folder)
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / (ASSET + '.download')
    path.write_bytes(data)
    return path


def _relative(name):
    """ZIP 안의 이름을 프로그램 기준 상대 경로로 바꾸고, 위험하거나 허용되지 않는 경로는 거부합니다."""
    if '\\' in name or ':' in name or name.startswith('/'):
        raise UpdateError('ZIP에 허용되지 않는 경로가 있습니다: ' + name)
    parts = PurePosixPath(name).parts
    if len(parts) < 2 or parts[0] != TOP or any(p in ('', '.', '..') for p in parts):
        raise UpdateError('ZIP 구조가 올바르지 않습니다: ' + name)
    rel = parts[1:]
    if any(p == '__pycache__' or p.endswith('.pyc') for p in rel):
        raise UpdateError('ZIP에 캐시 파일이 들어 있습니다: ' + name)
    if rel[0] == 'system':
        if len(rel) > 1 and rel[1] in ('.venv', 'data'):
            raise UpdateError('ZIP에 사용자 환경 파일이 들어 있습니다: ' + name)
    elif len(rel) != 1 or rel[0] not in ('start.bat', '사용안내.txt'):
        raise UpdateError('ZIP 최상위에 허용되지 않는 항목이 있습니다: ' + name)
    return '/'.join(rel)


def inspect_zip(path, expected_version):
    """검사를 통과하면 {상대경로: 내용(bytes)}를 돌려줍니다."""
    try:
        with zipfile.ZipFile(path) as z:
            infos = [i for i in z.infolist() if not i.is_dir()]
            if sum(i.file_size for i in infos) > MAX_BYTES:
                raise UpdateError('압축을 풀었을 때 크기가 너무 큽니다.')
            files = {}
            for info in infos:
                rel = _relative(info.filename)
                if rel in files:
                    raise UpdateError('ZIP에 같은 파일이 두 번 들어 있습니다: ' + rel)
                files[rel] = z.read(info)
    except zipfile.BadZipFile as e:
        raise UpdateError('ZIP 파일이 손상되었습니다.') from e
    missing = [r for r in REQUIRED if r not in files]
    if missing:
        raise UpdateError('ZIP에 필수 파일이 없습니다: ' + ', '.join(missing))
    m = re.search(r"VERSION\s*=\s*'([0-9.]+)'", files['system/macro/version.py'].decode('utf-8', 'replace'))
    if not m or parse_version(m.group(1)) != parse_version(expected_version):
        raise UpdateError('ZIP 안의 프로그램 버전이 릴리스 버전과 다릅니다.')
    try:
        listed = json.loads(files[MANIFEST].decode('utf-8-sig'))
    except ValueError as e:
        raise UpdateError('ZIP의 파일 목록(SHA256.json)을 읽을 수 없습니다.') from e
    if set(listed) != set(files) - {MANIFEST}:
        raise UpdateError('ZIP의 파일 목록(SHA256.json)과 실제 파일이 다릅니다.')
    for rel, digest in listed.items():
        if hashlib.sha256(files[rel]).hexdigest() != digest:
            raise UpdateError('ZIP 안 파일의 SHA256이 다릅니다: ' + rel)
    return files


def installed_files(root):
    p = Path(root) / MANIFEST
    try:
        listed = json.loads(p.read_text(encoding='utf-8-sig'))
    except (OSError, ValueError) as e:
        raise UpdateError('현재 프로그램의 파일 목록(SHA256.json)을 읽을 수 없어 교체하지 않습니다.') from e
    out = set()
    for rel in [*listed, MANIFEST]:
        parts = PurePosixPath(rel).parts
        if not parts or any(x in ('', '.', '..') for x in parts) or '\\' in rel or ':' in rel:
            raise UpdateError('현재 파일 목록에 올바르지 않은 경로가 있습니다.')
        out.add(rel)
    return out


def _restore(root, backup, placed, moved):
    errors = []
    for rel in placed:
        try:
            (root / rel).unlink(missing_ok=True)
        except OSError as e:
            errors.append(f'{rel}: {e}')
    for rel in moved:
        try:
            (root / rel).parent.mkdir(parents=True, exist_ok=True)
            os.replace(backup / rel, root / rel)
        except OSError as e:
            errors.append(f'{rel}: {e}')
    return errors


def apply(root, zip_path, expected_version, _fail_after=None):
    """새 버전 파일로 교체합니다. 실패하면 즉시 되돌리고 UpdateError. 성공하면 백업 폴더 경로."""
    root = Path(root)
    files = inspect_zip(zip_path, expected_version)
    old = installed_files(root)
    data = root / 'data'
    backup = data / 'update_backup' / f'v{VERSION}_{time.strftime("%Y%m%d-%H%M%S")}'
    n = 1
    while backup.exists():
        n += 1
        backup = backup.with_name(backup.name.split('#')[0] + f'#{n}')
    staging = data / 'update' / 'staging'
    shutil.rmtree(staging, ignore_errors=True)
    for rel, content in files.items():
        p = staging / rel
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_bytes(content)
    moved, placed = [], []
    try:
        for rel in sorted(old | set(files)):
            p = root / rel
            if p.is_file():
                (backup / rel).parent.mkdir(parents=True, exist_ok=True)
                os.replace(p, backup / rel)
                moved.append(rel)
        for i, rel in enumerate(sorted(files)):
            if _fail_after is not None and i >= _fail_after:
                raise OSError('시험용 실패')
            (root / rel).parent.mkdir(parents=True, exist_ok=True)
            os.replace(staging / rel, root / rel)
            placed.append(rel)
    except Exception as e:
        errors = _restore(root, backup, placed, moved)
        detail = ' 일부 파일을 되돌리지 못했습니다: ' + '; '.join(errors) if errors else ' 이전 버전으로 되돌렸습니다.'
        raise UpdateError(f'파일 교체 실패 ({e}).' + detail) from e
    finally:
        shutil.rmtree(staging, ignore_errors=True)
    (backup / 'update.json').write_text(json.dumps(
        {'from': VERSION, 'to': '.'.join(map(str, parse_version(expected_version))), 'placed': placed, 'moved': moved},
        ensure_ascii=False, indent=2), encoding='utf-8')
    return backup


def rollback(root, backup):
    """apply 이후 새 버전이 시작되지 않았을 때 백업으로 되돌립니다. 되돌리지 못한 항목 목록을 돌려줍니다."""
    root, backup = Path(root), Path(backup)
    info = json.loads((backup / 'update.json').read_text(encoding='utf-8'))
    errors = _restore(root, backup, info['placed'], info['moved'])
    if not errors:
        info['rolled_back'] = True
        (backup / 'update.json').write_text(json.dumps(info, ensure_ascii=False, indent=2), encoding='utf-8')
    return errors


def requirements_changed(root):
    """새 requirements.txt가 .venv에 설치된 구성과 다르면 True (start.bat이 설치를 다시 실행함)."""
    root = Path(root)
    try:
        return (root / 'system/requirements.txt').read_bytes() != (root / 'system/.venv/ums_requirements.txt').read_bytes()
    except OSError:
        return True


# 새 버전 시작 확인: 이전 버전이 pending.json을 쓰고 start.bat을 실행 → 새 버전이 창을 띄운 뒤 ready.json을 씀.
def _update_dir(data):
    p = Path(data) / 'update'
    p.mkdir(parents=True, exist_ok=True)
    return p


def write_pending(data, to_version):
    token = uuid.uuid4().hex
    folder = _update_dir(data)
    (folder / 'ready.json').unlink(missing_ok=True)
    (folder / 'pending.json').write_text(json.dumps({'token': token, 'to': to_version}), encoding='utf-8')
    return token


def signal_ready(data, version=VERSION):
    """새 버전이 정상 시작되면 호출. 기다리는 이전 버전에게 알립니다. 오류는 무시합니다."""
    try:
        folder = Path(data) / 'update'
        pending = json.loads((folder / 'pending.json').read_text(encoding='utf-8'))
        if parse_version(pending['to']) != parse_version(version):
            return False
        (folder / 'ready.json').write_text(json.dumps({'token': pending['token'], 'version': version}), encoding='utf-8')
        (folder / 'pending.json').unlink(missing_ok=True)
        return True
    except Exception:
        return False


def is_ready(data, token):
    try:
        return json.loads((Path(data) / 'update' / 'ready.json').read_text(encoding='utf-8')).get('token') == token
    except Exception:
        return False


def clear_pending(data):
    for name in ('pending.json', 'ready.json'):
        try:
            (Path(data) / 'update' / name).unlink(missing_ok=True)
        except OSError:
            pass


def launch(root):
    """start.bat으로 새 버전을 시작합니다 (필요하면 라이브러리 설치 창이 보입니다)."""
    if os.name != 'nt':
        raise UpdateError('다시 시작은 Windows에서만 지원합니다.')
    subprocess.Popen(['cmd', '/c', str(Path(root) / 'start.bat')], cwd=str(root),
                     creationflags=subprocess.CREATE_NEW_CONSOLE)
