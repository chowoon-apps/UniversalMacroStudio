"""0.15 GitHub 업데이트 시험. 네트워크 없이 가짜 릴리스로 검사합니다."""
import hashlib, json, shutil, sys, tempfile, time, unittest, zipfile, tkinter as tk
from pathlib import Path
from unittest.mock import patch
BASE = Path(__file__).resolve().parents[2]; sys.path.insert(0, str(BASE)); sys.path.insert(0, str(BASE / 'development'))
import build_release
from macro import updater, update_ui
from macro.version import VERSION

REPO_ROOT = BASE.parent


def tree_hashes(root):
    return {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(Path(root).rglob('*')) if p.is_file()}


def copy_program(dst):
    for p in build_release.program_files(REPO_ROOT):
        q = dst / p.relative_to(REPO_ROOT)
        q.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, q)
    (dst / updater.MANIFEST).parent.mkdir(parents=True, exist_ok=True)
    (dst / updater.MANIFEST).write_text(json.dumps(build_release.manifest(dst), ensure_ascii=False), encoding='utf-8')


def release_json(tag, zip_bytes, **over):
    url = f'{updater.DOWNLOAD_PREFIX}{tag}/{updater.ASSET}'
    sha = hashlib.sha256(zip_bytes).hexdigest()
    asset = {'name': updater.ASSET, 'browser_download_url': url, 'size': len(zip_bytes), 'digest': 'sha256:' + sha}
    asset.update(over.pop('asset', {}))
    data = {'tag_name': tag, 'draft': False, 'prerelease': False, 'body': f'바뀐 점\n\nSHA256: {sha}', 'assets': [asset]}
    data.update(over)
    return data


class Fixture(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp()); self.addCleanup(shutil.rmtree, self.tmp, True)
        self.root = self.tmp / 'Universal_Macro_Studio'; copy_program(self.root)
        (self.root / 'data').mkdir(); (self.root / 'data/projects.json').write_text('{"current":"내 프로젝트"}', encoding='utf-8')
        (self.root / 'system/.venv').mkdir(); (self.root / 'system/.venv/marker.txt').write_text('venv', encoding='utf-8')
        (self.root / 'system/platform-tools').mkdir(); (self.root / 'system/platform-tools/adb.exe').write_bytes(b'user adb')
        self.before = tree_hashes(self.root)
        # 새 버전 원본: 버전 99.0.0, 새 파일 추가, 기존 파일 하나 삭제
        src = self.tmp / 'src'; copy_program(src)
        (src / 'system/macro/version.py').write_text("VERSION = '99.0.0'\n", encoding='utf-8')
        (src / 'system/macro/new_in_99.py').write_text('X = 1\n', encoding='utf-8')
        (src / 'system/macro/windowing.py').unlink()
        self.zip = build_release.build(src, self.tmp / 'dist', write_manifest=True)
        self.zip_bytes = self.zip.read_bytes()

    def make_zip(self, entries):
        p = self.tmp / 'bad.zip'
        with zipfile.ZipFile(self.zip) as src, zipfile.ZipFile(p, 'w') as z:
            for i in src.infolist():
                z.writestr(i, src.read(i))
            for name, data in entries.items():
                z.writestr(name, data)
        return p


class UpdaterTests(Fixture):
    def test_version_and_check(self):
        self.assertEqual(updater.parse_version('v0.15.0'), (0, 15, 0))
        self.assertGreater(updater.parse_version('0.15.0'), updater.parse_version('0.14.9'))
        for bad in ('0.15', 'v0.15.0-beta', 'abc'):
            with self.assertRaises(updater.UpdateError): updater.parse_version(bad)
        fetch = lambda url, timeout=20: json.dumps(release_json('v99.0.0', self.zip_bytes)).encode()
        r = updater.check(fetch)
        self.assertEqual(r.text, '99.0.0'); self.assertEqual(r.notes, '바뀐 점')
        same = lambda url, timeout=20: json.dumps(release_json('v' + VERSION, self.zip_bytes)).encode()
        self.assertIsNone(updater.check(same))
        self.assertIsNone(updater.check(fetch, current='99.0.0'))

    def test_release_rejections(self):
        good = release_json('v99.0.0', self.zip_bytes)
        cases = [dict(draft=True), dict(prerelease=True), dict(body='설명만'),
                 dict(asset={'digest': 'sha256:' + '0' * 64}),
                 dict(asset={'browser_download_url': 'https://example.com/Universal_Macro_Studio.zip'}),
                 dict(asset={'browser_download_url': updater.DOWNLOAD_PREFIX + 'v98.0.0/' + updater.ASSET}),
                 dict(asset={'name': 'other.zip'}), dict(tag_name='99.0.0')]
        for over in cases:
            data = json.loads(json.dumps(good))
            if 'asset' in over: data['assets'][0].update(over.pop('asset'))
            data.update(over)
            with self.subTest(over=over), self.assertRaises(updater.UpdateError):
                updater.parse_release(data)

    def test_download_checks_size_and_hash(self):
        r = updater.parse_release(release_json('v99.0.0', self.zip_bytes))
        path = updater.download(r, self.tmp / 'dl', lambda url, timeout=60: self.zip_bytes)
        self.assertEqual(path.read_bytes(), self.zip_bytes)
        tampered = bytearray(self.zip_bytes); tampered[-30] ^= 1
        with self.assertRaises(updater.UpdateError): updater.download(r, self.tmp / 'dl', lambda url, timeout=60: bytes(tampered))
        with self.assertRaises(updater.UpdateError): updater.download(r, self.tmp / 'dl', lambda url, timeout=60: self.zip_bytes[:-1])

    def test_zip_rejections(self):
        top = updater.TOP
        bad = [{f'{top}/../evil.py': b'x'}, {f'{top}/system/.venv/x.py': b'x'}, {f'{top}/data/projects.json': b'{}'},
               {f'{top}/other.exe': b'x'}, {'Other/start.bat': b'x'}, {f'{top}/system/macro/__pycache__/a.pyc': b'x'},
               {f'{top}/system/macro/extra.py': b'not in manifest'}]
        for entries in bad:
            with self.subTest(entries=list(entries)), self.assertRaises(updater.UpdateError):
                updater.inspect_zip(self.make_zip(entries), '99.0.0')
        with self.assertRaises(updater.UpdateError): updater.inspect_zip(self.zip, '98.0.0')
        files = updater.inspect_zip(self.zip, '99.0.0')
        self.assertIn('사용안내.txt', files); self.assertIn('system/macro/new_in_99.py', files)

    def test_tampered_file_in_zip(self):
        p = self.tmp / 'tampered.zip'
        with zipfile.ZipFile(self.zip) as src, zipfile.ZipFile(p, 'w') as z:
            for i in src.infolist():
                data = src.read(i)
                if i.filename.endswith('system/macro/studio.py'): data += b'\n# changed\n'
                z.writestr(i, data)
        with self.assertRaises(updater.UpdateError): updater.inspect_zip(p, '99.0.0')

    def test_apply_keeps_user_files_and_rollback(self):
        backup = updater.apply(self.root, self.zip, '99.0.0')
        after = tree_hashes(self.root)
        self.assertIn("'99.0.0'", (self.root / 'system/macro/version.py').read_text(encoding='utf-8'))
        self.assertTrue((self.root / 'system/macro/new_in_99.py').is_file())
        self.assertFalse((self.root / 'system/macro/windowing.py').exists())
        for user in ('data/projects.json', 'system/.venv/marker.txt', 'system/platform-tools/adb.exe'):
            self.assertEqual(after[user], self.before[user], user)
        self.assertTrue((backup / 'system/macro/windowing.py').is_file())
        self.assertEqual(backup.parent, self.root / 'data/update_backup')
        self.assertFalse((self.root / 'data/update/staging').exists())
        self.assertEqual(updater.rollback(self.root, backup), [])
        restored = {k: v for k, v in tree_hashes(self.root).items() if not k.startswith('data/update')}
        self.assertEqual(restored, self.before)

    def test_failure_midway_restores_everything(self):
        with self.assertRaises(updater.UpdateError) as cm:
            updater.apply(self.root, self.zip, '99.0.0', _fail_after=5)
        self.assertIn('되돌렸습니다', str(cm.exception))
        now = {k: v for k, v in tree_hashes(self.root).items() if not k.startswith('data/update')}
        self.assertEqual(now, self.before)

    def test_missing_manifest_refuses(self):
        (self.root / updater.MANIFEST).unlink()
        with self.assertRaises(updater.UpdateError): updater.apply(self.root, self.zip, '99.0.0')
        self.assertTrue((self.root / 'system/main.py').is_file())

    def test_ready_handshake(self):
        data = self.root / 'data'
        token = updater.write_pending(data, '99.0.0')
        self.assertFalse(updater.is_ready(data, token))
        self.assertFalse(updater.signal_ready(data, '98.0.0'))
        self.assertTrue(updater.signal_ready(data, '99.0.0'))
        self.assertTrue(updater.is_ready(data, token)); self.assertFalse((data / 'update/pending.json').exists())
        self.assertFalse(updater.signal_ready(self.tmp / 'nothing', '99.0.0'))

    def test_repo_manifest_matches_files(self):
        listed = json.loads((REPO_ROOT / updater.MANIFEST).read_text(encoding='utf-8-sig'))
        self.assertEqual(listed, build_release.manifest(REPO_ROOT), 'build_release.py --write-manifest 를 실행하세요.')
        self.assertIn('system/macro/version.py', listed)


class UpdateUITests(Fixture):
    def setUp(self):
        super().setUp()
        import main
        from macro.project_ui import make_studio
        from macro.ui08 import enhance
        from macro.ui09 import enhance09
        main.DATA = self.root / 'data'
        self.tk = tk.Tk(); self.addCleanup(self.destroy_tk)
        cls = enhance09(enhance(make_studio(main.Studio.__mro__[3], main.DATA, main.blank, main.atomic), main.blank))
        self.app = cls(self.tk); self.tk.update()
        self.destroyed = []

    def destroy_tk(self):
        for timer in self.tk.tk.call('after', 'info'): self.tk.after_cancel(timer)
        tk.Tk.destroy(self.tk)

    def pump(self, until, seconds=15):
        end = time.monotonic() + seconds
        while time.monotonic() < end and not until():
            self.tk.update(); time.sleep(.02)
        self.assertTrue(until())

    def fetch(self, url, timeout=20):
        return self.zip_bytes if url.endswith('.zip') else json.dumps(release_json('v99.0.0', self.zip_bytes)).encode()

    def test_menu_and_title(self):
        labels = {}
        def capture(menu, *a):
            labels.update({menu.entrycget(i, 'label'): menu.entrycget(i, 'state') for i in range(menu.index('end') + 1) if menu.type(i) == 'command'})
        with patch.object(tk.Menu, 'tk_popup', capture): self.app.tools_menu()
        self.assertEqual(labels['업데이트 확인'], 'normal')
        self.assertEqual(self.tk.title(), 'Universal Macro Studio v' + VERSION)

    def test_latest_message(self):
        same = lambda url, timeout=20: json.dumps(release_json('v' + VERSION, self.zip_bytes)).encode()
        shown = []
        with patch('macro.update_ui.messagebox.showinfo', lambda *a, **k: shown.append(a)):
            update_ui.check(self.app, self.root, same); self.pump(lambda: shown)
        self.assertIn('최신 버전', shown[0][1]); self.assertFalse(self.app.busy)

    def test_update_success_restarts(self):
        launched = []
        def launch(root):
            launched.append(root); updater.signal_ready(Path(root) / 'data', '99.0.0')
        with patch('macro.update_ui.messagebox.askyesno', return_value=True), \
             patch.object(self.tk, 'destroy', lambda: self.destroyed.append(True)):
            update_ui.check(self.app, self.root, self.fetch, launch); self.pump(lambda: self.destroyed)
        self.assertEqual(launched, [self.root])
        self.assertTrue((self.root / 'system/macro/new_in_99.py').is_file())
        self.assertEqual(tree_hashes(self.root)['system/.venv/marker.txt'], self.before['system/.venv/marker.txt'])

    def test_no_start_rolls_back(self):
        errors = []
        with patch('macro.update_ui.messagebox.askyesno', return_value=True), \
             patch('macro.update_ui.messagebox.showerror', lambda *a, **k: errors.append(a)), \
             patch.object(update_ui, 'READY_TIMEOUT', 1), patch.object(update_ui, 'SETUP_TIMEOUT', 1):
            update_ui.check(self.app, self.root, self.fetch, lambda root: None); self.pump(lambda: errors)
        self.assertIn('되돌렸습니다', errors[0][1])
        self.assertFalse((self.root / 'system/macro/new_in_99.py').exists())
        self.assertIn(VERSION, (self.root / 'system/macro/version.py').read_text(encoding='utf-8'))
        self.assertFalse(self.app.busy); self.assertEqual(self.tk.state(), 'normal')

    def test_declined_changes_nothing(self):
        with patch('macro.update_ui.messagebox.askyesno', return_value=False) as ask:
            update_ui.check(self.app, self.root, self.fetch, lambda root: None); self.pump(lambda: ask.called)
        self.tk.update()
        self.assertFalse((self.root / 'system/macro/new_in_99.py').exists()); self.assertFalse(self.app.busy)


if __name__ == '__main__':
    unittest.main(verbosity=2)
