"""도구 ▾ → 업데이트 확인 화면 흐름. 네트워크·파일 작업은 백그라운드 스레드, 화면 갱신은 Tk 스레드에서만 합니다."""
import queue, threading
from pathlib import Path
from tkinter import messagebox
from . import updater
from .version import VERSION

READY_TIMEOUT = 90     # 새 버전 창이 뜰 때까지 기다리는 시간(초)
SETUP_TIMEOUT = 600    # 라이브러리 구성이 바뀌어 설치가 필요한 경우


def _run_background(app, job, done):
    q = queue.Queue()

    def worker():
        try:
            q.put((True, job()))
        except Exception as e:  # 화면에 이유를 보여 주기 위해 모두 받음
            q.put((False, e))

    def poll():
        try:
            ok, value = q.get_nowait()
        except queue.Empty:
            app.root.after(150, poll)
            return
        done(ok, value)

    threading.Thread(target=worker, daemon=True).start()
    app.root.after(150, poll)


def check(app, root=None, fetch=updater.http_get, launch=None):
    """[업데이트 확인] 버튼 동작."""
    if app.busy:
        return
    root = Path(root or updater.ROOT)
    data = root / 'data'
    launch = launch or updater.launch
    app.set_busy(True)
    app.status.set('업데이트 확인 중')

    def checked(ok, value):
        if not ok:
            app.set_busy(False)
            messagebox.showerror('업데이트 확인', str(value), parent=app.root)
            return
        if value is None:
            app.set_busy(False)
            messagebox.showinfo('업데이트 확인', f'최신 버전입니다. (현재 {VERSION})', parent=app.root)
            return
        release = value
        notes = release.notes if len(release.notes) <= 1200 else release.notes[:1200] + '\n…'
        question = (f'새 버전 {release.text}이(가) 있습니다. (현재 {VERSION})\n\n{notes}\n\n'
                    '지금 업데이트할까요?\n'
                    '· 프로젝트·이미지·진행 기록(data 폴더)은 그대로 유지됩니다.\n'
                    '· 교체 전 파일은 data\\update_backup 에 보관합니다.\n'
                    '· 업데이트 후 프로그램이 다시 시작됩니다.')
        if not messagebox.askyesno('업데이트', question, parent=app.root):
            app.set_busy(False)
            return
        app.status.set('업데이트 받는 중')
        _run_background(app, lambda: install(release, root, fetch), installed)

    def installed(ok, value):
        if not ok:
            app.set_busy(False)
            messagebox.showerror('업데이트', str(value), parent=app.root)
            return
        backup, release = value
        restart(app, root, data, backup, release, launch)

    _run_background(app, lambda: updater.check(fetch), checked)


def install(release, root, fetch):
    path = updater.download(release, Path(root) / 'data' / 'update', fetch)
    try:
        backup = updater.apply(root, path, release.text)
    finally:
        path.unlink(missing_ok=True)
    return backup, release


def restart(app, root, data, backup, release, launch):
    try:
        app.persist()
    except Exception as e:
        app.log('저장 오류: ' + str(e))
    timeout = SETUP_TIMEOUT if updater.requirements_changed(root) else READY_TIMEOUT
    token = updater.write_pending(data, release.text)
    try:
        launch(root)
    except Exception as e:
        fail(app, root, data, backup, f'새 버전을 시작하지 못했습니다: {e}')
        return
    app.log(f'{release.text} 시작 확인 중 (최대 {timeout}초)')
    app.root.withdraw()
    waited = [0.0]

    def poll():
        if updater.is_ready(data, token):
            updater.clear_pending(data)
            app.root.destroy()
            return
        waited[0] += .5
        if waited[0] >= timeout:
            fail(app, root, data, backup, f'새 버전이 {timeout}초 안에 시작되지 않았습니다.')
            return
        app.root.after(500, poll)

    app.root.after(500, poll)


def fail(app, root, data, backup, reason):
    updater.clear_pending(data)
    errors = updater.rollback(root, backup)
    app.root.deiconify()
    app.set_busy(False)
    if errors:
        messagebox.showerror('업데이트 실패', reason + '\n\n일부 파일을 되돌리지 못했습니다. 아래 백업 폴더의 파일을 직접 복사하세요.\n'
                             + str(backup) + '\n\n' + '\n'.join(errors[:10]), parent=app.root)
    else:
        messagebox.showerror('업데이트 실패', reason + f'\n\n이전 버전({VERSION})으로 되돌렸습니다. '
                             '혹시 새 창이 따로 열려 있으면 닫아 주세요.', parent=app.root)
