"""Local screen OCR. Region uses inclusive original device pixels; never sends input."""
import csv, io, os, re, shutil, subprocess, tempfile, time, unicodedata
from pathlib import Path
from PIL import ImageOps, Image

class Unreadable(RuntimeError): pass
MODES={'숫자만':'number','문자만':'text','문자와 숫자':'all'}

def validate_ocr(a,size):
    region=a.get('ocr_region')
    if not isinstance(region,(list,tuple)) or len(region)!=4 or any(type(v) is not int for v in region):raise ValueError('인식 영역을 지정하세요.')
    x,y,r,b=region
    if not size or len(size)!=2 or not (0<=x<r<size[0] and 0<=y<b<size[1]):raise ValueError('인식 영역이 화면 밖이거나 너무 작습니다.')
    if a.get('ocr_mode') not in MODES:raise ValueError('인식 종류 오류')
    name=a.get('name','')
    if not isinstance(name,str) or not name.strip() or name!=name.strip() or name.startswith('$') or name=='현재항목':raise ValueError('저장할 값 이름을 지정하세요 (현재항목 제외).')
    if type(a.get('digits')) is not int or not 0<=a['digits']<=64:raise ValueError('자릿수는 0~64')
    if type(a.get('attempts')) is not int or not 1<=a['attempts']<=5:raise ValueError('최대 시도 횟수는 1~5')
    if not 0<=float(a.get('confidence',80))<=100:raise ValueError('최소 인식 신뢰도는 0~100%')
    if a.get('ocr_language','한글+영문') not in ('한글+영문','영문'):raise ValueError('인식 언어 오류')
    if a.get('on_failure','정지') not in ('정지','건너뛰기'):raise ValueError('인식 실패 처리 오류')

def executable():
    p=shutil.which('tesseract')
    if p:return p
    for root in (os.environ.get('ProgramFiles','C:/Program Files'),os.environ.get('ProgramFiles(x86)','C:/Program Files (x86)'),os.environ.get('LOCALAPPDATA','')):
        p=Path(root)/'Tesseract-OCR'/'tesseract.exe'
        if p.is_file():return str(p)
    raise RuntimeError('Tesseract OCR 설치 필요: 사용안내.txt의 OCR 설치 안내를 확인하세요.')

def normalize(raw,mode,digits):
    raw=unicodedata.normalize('NFKC',raw).strip()
    if mode=='number':
        # Preserve leading zeroes. Accept only integer / thousands grouping / decimal forms.
        raw=re.sub(r'\s+','',raw)
        if not re.fullmatch(r'-?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?',raw):raise Unreadable('숫자 형식 불일치')
        raw=raw.replace(',','')
        if digits and (not raw.isascii() or not raw.isdigit() or len(raw)!=digits):raise Unreadable(f'{digits}자리 숫자 불일치')
    elif mode=='text':
        if not any(ch.isalpha() for ch in raw) or any(ch.isdigit() for ch in raw):raise Unreadable('문자 조건 불일치')
    elif not raw or not any(ch.isalnum() for ch in raw):raise Unreadable('빈 인식 결과')
    if len(raw)>256:raise Unreadable('인식 결과가 너무 깁니다.')
    return raw

def read_screen(im,a,checkpoint=lambda:None):
    validate_ocr(a,im.size);x,y,r,b=a['ocr_region'];mode=MODES[a['ocr_mode']]
    src=ImageOps.autocontrast(ImageOps.grayscale(im.crop((x,y,r+1,b+1))))
    factor=max(1,min(4,80//max(1,src.height)))
    if factor>1:src=src.resize((src.width*factor,src.height*factor),Image.Resampling.LANCZOS)
    # White background is preferred by OCR; invert bright-on-dark game text.
    if src.resize((1,1)).getpixel((0,0))<115:src=ImageOps.invert(src)
    src=ImageOps.expand(src,border=12,fill=255)
    lang='eng' if mode=='number' or a.get('ocr_language')=='영문' else 'kor+eng'
    args=[executable(), 'INPUT','stdout','-l',lang,'--psm','7']
    if mode=='number':args+=['-c','tessedit_char_whitelist=0123456789,.-']
    args+=['tsv']
    with tempfile.TemporaryDirectory() as td:
        p=Path(td)/'region.png';src.save(p);args[1]=str(p)
        flags=getattr(subprocess,'CREATE_NO_WINDOW',0)
        proc=subprocess.Popen(args,stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=flags)
        try:
            until=time.monotonic()+12
            while True:
                checkpoint()
                try:out,err=proc.communicate(timeout=.1);break
                except subprocess.TimeoutExpired:
                    if time.monotonic()>until:raise Unreadable('OCR 시간 초과')
            if proc.returncode:raise RuntimeError('OCR 실행 실패 (설치 및 언어 데이터 확인): '+err.decode('utf-8','replace')[:300])
        finally:
            if proc.poll() is None:proc.kill();proc.communicate()
    words=[];scores=[]
    for row in csv.DictReader(io.StringIO(out.decode('utf-8','replace')),delimiter='\t'):
        word=(row.get('text') or '').strip()
        if word:
            try:score=float(row['conf'])
            except (ValueError,TypeError,KeyError):continue
            if score>=0:words.append(word);scores.append(score)
    if not words:raise Unreadable('문자·숫자를 찾지 못했습니다.')
    score=min(scores)
    if score<float(a.get('confidence',80)):raise Unreadable(f'신뢰도 부족 ({score:.1f}%)')
    return normalize(' '.join(words),mode,a['digits']),score
