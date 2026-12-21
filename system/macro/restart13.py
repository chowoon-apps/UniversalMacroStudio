"""Conservative MuMu restart. Never select another emulator by guess."""
import json, subprocess, time, re
from pathlib import Path

def manager_path(adb, explicit=''):
    candidates=[Path(explicit)] if explicit else [p/n for p in (Path(adb.executable).parent,Path(adb.executable).parent.parent/'shell') for n in ('mumu-cli.exe','MuMuManager.exe')]
    for p in candidates:
        if p.is_file() and p.name.lower() in ('mumu-cli.exe','mumumanager.exe'):return p
    raise RuntimeError('MuMu 관리 도구를 찾을 수 없습니다. mumu-cli.exe 또는 MuMuManager.exe를 지정하세요.')

def cli(path,*args):
    r=subprocess.run([str(path),*map(str,args)],capture_output=True,timeout=15,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
    text=r.stdout.decode('utf-8','replace').strip()
    if r.returncode:raise RuntimeError('MuMu 관리 도구 실패: '+(r.stderr.decode('utf-8','replace') or text))
    return text

def info(path,index):
    raw=json.loads(cli(path,'info','--vmindex',index))
    if isinstance(raw,dict) and 'adb_port' not in raw and str(index) in raw:raw=raw[str(index)]
    if isinstance(raw,list):raw=next((x for x in raw if str(x.get('index'))==str(index)),{})
    if not isinstance(raw,dict) or str(raw.get('index',index))!=str(index):raise RuntimeError('인스턴스 정보 확인 실패')
    if raw.get('error_code',0):raise RuntimeError('MuMu 인스턴스 오류')
    return raw

def endpoint(meta):
    port=int(meta.get('adb_port') or 0)
    return f'127.0.0.1:{port}' if 0<port<=65535 else ''

def same_device(adb,ep):
    if ep and adb.serial in (ep,ep.replace('127.0.0.1','localhost')):return True
    # Emulator serials can be mapped by device identity, not by port arithmetic.
    if not ep:return False
    from .adb import Adb
    adb.connect(ep)
    other=Adb(adb.executable,ep)
    try:
        a=adb.run('shell','settings','get','secure','android_id',device=True)
        b=other.run('shell','settings','get','secure','android_id',device=True)
        boot_a=adb.run('shell','cat','/proc/sys/kernel/random/boot_id',device=True)
        boot_b=other.run('shell','cat','/proc/sys/kernel/random/boot_id',device=True)
        return bool(a and a!='null' and a==b and re.fullmatch(r'[0-9a-fA-F-]{36}',boot_a) and boot_a==boot_b)
    except Exception:return False

def restart_device(adb,a,ctl,log,player=False):
    timeout=float(a.get('boot_timeout',120));end=time.monotonic()+timeout;original=adb.serial
    if player:
        path=manager_path(adb,a.get('manager',''));index=int(a.get('instance',0));meta=info(path,index);ep=endpoint(meta)
        if not same_device(adb,ep):raise RuntimeError('선택한 ADB 기기와 MuMu 인스턴스 번호가 일치하는지 확인하세요. 종료하지 않았습니다.')
        ctl.checkpoint();log(f'MuMu {index}번 종료');cli(path,'control','--vmindex',index,'shutdown')
        while True:
            ctl.checkpoint();meta=info(path,index)
            if meta.get('is_process_started') is False:break
            if time.monotonic()>=end:raise RuntimeError('MuMu 종료 확인 시간 초과')
            ctl.wait(.5)
        ctl.wait(2);ctl.checkpoint();log(f'MuMu {index}번 실행');cli(path,'control','--vmindex',index,'launch')
    else:
        ctl.checkpoint();adb.run('reboot',device=True);ctl.wait(3)
    while time.monotonic()<end:
        ctl.checkpoint()
        try:
            serial=endpoint(info(path,index)) if player else original
            if serial:
                if ':' in serial:adb.connect(serial)
                adb.serial=serial
                if adb.run('shell','getprop','sys.boot_completed',device=True,timeout=4)=='1':
                    adb.screenshot();log('안드로이드 부팅 및 ADB 캡처 확인');return
        except Exception:pass
        ctl.wait(1)
    raise RuntimeError('부팅/ADB 재연결 시간 초과 — 추가 동작 없이 정지')
