from __future__ import annotations
import base64, io, os, re, shutil, subprocess
from pathlib import Path
from PIL import Image

class AdbError(RuntimeError): pass

def find_adb():
    base = Path(__file__).resolve().parents[1]
    for path in [base.parent/'platform-tools'/'adb.exe', base.parent/'adb.exe', base.parent/'platform-tools'/'adb', base/'platform-tools'/'adb.exe', base/'adb.exe', base/'platform-tools'/'adb', Path(os.environ.get('ProgramFiles',r'C:\Program Files'))/'Netease'/'MuMuPlayer'/'nx_main'/'adb.exe']:
        if path.is_file(): return str(path)
    return shutil.which('adb') or ''

class Adb:
    def __init__(self, executable, serial=None):
        if not executable: raise AdbError('ADB 실행 파일을 먼저 지정하세요.')
        self.executable, self.serial = executable, serial
    def run(self, *args, device=False, binary=False, timeout=12):
        cmd = [self.executable]
        if device:
            if not self.serial: raise AdbError('대상 기기를 선택하세요.')
            cmd += ['-s', self.serial]
        cmd += [str(x) for x in args]
        try:
            r = subprocess.run(cmd, capture_output=True, timeout=timeout,
                               creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        except (OSError, subprocess.TimeoutExpired) as e:
            raise AdbError(f'ADB 실행 실패: {e}') from e
        if r.returncode:
            raise AdbError((r.stderr or r.stdout).decode('utf-8','replace').strip() or f'ADB 오류 {r.returncode}')
        return r.stdout if binary else r.stdout.decode('utf-8','replace').strip()
    def devices(self):
        rows=[]
        for line in self.run('devices','-l').splitlines():
            fields=line.split()
            if len(fields)>=2 and fields[0]!='List' and not line.startswith('*'):
                rows.append((fields[0],fields[1]))
        return rows
    def connect(self, endpoint):
        # Only local emulator endpoints; USB devices appear in devices().
        if not re.fullmatch(r'(?:127\.0\.0\.1|localhost):[0-9]{1,5}', endpoint):
            raise AdbError('연결 주소는 127.0.0.1:포트 형식으로 입력하세요.')
        if not 1 <= int(endpoint.rsplit(':',1)[1]) <= 65535: raise AdbError('포트 범위 오류')
        return self.run('connect',endpoint)
    def screenshot(self):
        raw=self.run('exec-out','screencap','-p',device=True,binary=True)
        try:
            with Image.open(io.BytesIO(raw)) as img:
                return img.convert('RGB')
        except Exception as e: raise AdbError('화면 캡처를 읽을 수 없습니다.') from e
    def tap(self, point):
        self.run('shell','input','tap',int(point[0]),int(point[1]),device=True)
    def clear_text(self):
        self.run('shell','input','keyevent','123',*(['67']*64),device=True)
    def text(self, code):
        if not re.fullmatch(r'[A-Za-z0-9_-]{1,64}', code): raise ValueError('지원하지 않는 쿠폰 문자')
        self.run('shell','input','text',code,device=True)
    IME = 'com.android.adbkeyboard/.AdbIME'
    def install_keyboard(self, apk):
        return self.run('install','-r',apk,device=True,timeout=90)
    def current_ime(self):
        return self.run('shell','settings','get','secure','default_input_method',device=True)
    def prepare_unicode(self):
        old=self.current_ime()
        if not re.fullmatch(r'[A-Za-z0-9_.$]+/[A-Za-z0-9_.$]+',old):
            raise AdbError('기존 키보드를 확인할 수 없어 변경하지 않습니다.')
        installed=self.run('shell','ime','list','-s','-a',device=True)
        if self.IME not in installed.splitlines():
            raise AdbError('ADBKeyBoard APK를 먼저 설치하세요.')
        if old==self.IME:return old
        try:
            self.run('shell','ime','enable',self.IME,device=True)
            self.run('shell','ime','set',self.IME,device=True)
            if self.current_ime()!=self.IME:raise AdbError('ADBKeyBoard 전환 실패')
        except Exception:
            self.restore_ime(old)
            raise
        return old
    def restore_ime(self, old):
        if old!=self.IME:
            self.run('shell','ime','set',old,device=True)
            if self.current_ime()!=old:raise AdbError('기존 키보드 복원 실패: 안드로이드 설정에서 직접 복원하세요.')
    def unicode_text(self, code):
        if self.current_ime()!=self.IME:raise AdbError('ADBKeyBoard가 활성화되어 있지 않습니다.')
        encoded=base64.b64encode(code.encode('utf-8')).decode('ascii')
        self.run('shell','am','broadcast','-a','ADB_INPUT_B64','-p','com.android.adbkeyboard','--es','msg',encoded,device=True)
    def back(self): self.run('shell','input','keyevent','4',device=True)
    def swipe(self,start,end,duration=350):
        self.run('shell','input','swipe',*map(int,(*start,*end,duration)),device=True)
    @staticmethod
    def validate_package(package):
        if not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+',package):raise ValueError('앱 패키지 이름을 확인하세요.')
    def close_app(self,package):
        self.validate_package(package);self.run('shell','am','force-stop',package,device=True)
    def launch_app(self,package):
        self.validate_package(package)
        out=self.run('shell','monkey','-p',package,'-c','android.intent.category.LAUNCHER','1',device=True)
        if 'No activities found' in out or 'monkey aborted' in out.lower():raise AdbError('앱 실행 실패: '+package)
    def restart_app(self,package):
        self.close_app(package);self.launch_app(package)
    def installed_packages(self):
        return sorted(x.removeprefix('package:').strip() for x in self.run('shell','pm','list','packages','-3',device=True).splitlines() if x.startswith('package:'))
    def foreground_package(self):
        output=self.run('shell','dumpsys','activity','activities',device=True)
        for line in output.splitlines():
            if 'mResumedActivity' in line or 'topResumedActivity' in line:
                m=re.search(r'([A-Za-z][\w]*(?:\.[A-Za-z][\w]*)+)/',line)
                if m:return m.group(1)
        raise AdbError('현재 앱 감지 실패: 앱 목록에서 선택하세요.')
    def home(self): self.run('shell','input','keyevent','3',device=True)
