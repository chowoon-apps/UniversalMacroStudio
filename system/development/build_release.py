"""배포 ZIP 만들기.

사용: python system/development/build_release.py [--write-manifest] [--out dist]
- system/development/SHA256.json 을 현재 파일로 다시 계산합니다 (--write-manifest 일 때 저장소 파일도 갱신).
- dist/Universal_Macro_Studio.zip : 압축을 풀면 Universal_Macro_Studio 폴더 하나 (start.bat, 사용안내.txt, system).
- data, system/.venv, __pycache__ 는 넣지 않습니다.
"""
import argparse, hashlib, json, sys, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOP = 'Universal_Macro_Studio'
MANIFEST = 'system/development/SHA256.json'


def program_files(root=ROOT):
    out = [root / 'start.bat', root / '사용안내.txt']
    for p in sorted((root / 'system').rglob('*')):
        rel = p.relative_to(root).as_posix()
        parts = p.relative_to(root).parts
        if not p.is_file() or rel == MANIFEST:
            continue
        if any(x in ('.venv', '__pycache__', 'data') for x in parts) or p.suffix in ('.pyc', '.tmp'):
            continue
        out.append(p)
    return out


def manifest(root=ROOT):
    return {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in program_files(root)}


def build(root=ROOT, out=None, write_manifest=False):
    root = Path(root)
    listed = manifest(root)
    text = json.dumps(listed, ensure_ascii=False, indent=2) + '\n'
    if write_manifest:
        (root / MANIFEST).write_text(text, encoding='utf-8')
    out = Path(out or root / 'dist')
    out.mkdir(parents=True, exist_ok=True)
    target = out / (TOP + '.zip')
    with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for rel in sorted(listed):
            z.writestr(zipfile.ZipInfo(f'{TOP}/{rel}', (2026, 1, 1, 0, 0, 0)), (root / rel).read_bytes(),
                       compress_type=zipfile.ZIP_DEFLATED)
        z.writestr(zipfile.ZipInfo(f'{TOP}/{MANIFEST}', (2026, 1, 1, 0, 0, 0)), text.encode('utf-8'),
                   compress_type=zipfile.ZIP_DEFLATED)
    return target


if __name__ == '__main__':
    a = argparse.ArgumentParser()
    a.add_argument('--out')
    a.add_argument('--write-manifest', action='store_true')
    args = a.parse_args()
    path = build(out=args.out, write_manifest=args.write_manifest)
    print(path, hashlib.sha256(path.read_bytes()).hexdigest())
    sys.exit(0)
