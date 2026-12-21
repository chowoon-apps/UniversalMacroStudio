"""Optional local Tesseract OCR; not required for normal operation."""
import shutil, subprocess, tempfile, os
from pathlib import Path

def extract_lines(text,mode='colon'):
    out=[]
    for line in text.splitlines():
        line=line.strip()
        if mode=='colon':
            line=line.replace('：',':')
            if ':' not in line:continue
            line=line.split(':',1)[0].strip().replace(' ','')
        if line and line not in out:out.append(line)
    return out

def recognize(im):
    path=shutil.which('tesseract') or next((str(p) for p in [Path(os.environ.get('ProgramFiles','C:/Program Files'))/'Tesseract-OCR'/'tesseract.exe'] if p.is_file()),None)
    if not path:raise RuntimeError('Tesseract OCR 설치가 필요합니다. 사용설명서의 OCR 안내를 확인하세요.')
    with tempfile.TemporaryDirectory() as td:
        p=Path(td)/'input.png';im.convert('RGB').save(p)
        r=subprocess.run([path,str(p),'stdout','-l','kor+eng','--psm','6'],capture_output=True,timeout=90)
        if r.returncode:raise RuntimeError(r.stderr.decode('utf-8','replace'))
        return r.stdout.decode('utf-8','replace')
