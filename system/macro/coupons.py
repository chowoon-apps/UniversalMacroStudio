from __future__ import annotations
from dataclasses import dataclass, field, asdict
import base64, io, json, re, threading, time, random
from PIL import Image, ImageChops, ImageStat
from pathlib import Path

RESULTS = {
    'success': ('success_msg', 'confirm', '성공'),
    'duplicate': ('duplicate_msg', 'duplicate_confirm', '중복'),
    'invalid': ('invalid_msg', 'invalid_confirm', '유효하지 않음'),
}

@dataclass
class Profile:
    name: str='신궁 키우기'
    size: tuple[int,int]|None=None
    points: dict=field(default_factory=dict)
    focus_wait: float=0.6
    input_wait: float=0.5
    result_wait: float=2.0
    confirm_wait: float=0.7
    clear: bool=True
    hide_keyboard: bool=False
    use_confirm: bool=False
    use_input_confirm: bool=False
    result_reference: str=""
    references: dict=field(default_factory=dict)
    click_regions: dict=field(default_factory=dict)
    result_retries: int=5
    max_seconds: float=0
    def validate(self):
        if not self.size or len(self.size)!=2 or any(type(n)!=int or n<=0 for n in self.size): raise ValueError('먼저 화면 캡처 및 좌표를 지정하세요.')
        for key in ['input','submit']+(['confirm'] if self.use_confirm else [])+(['input_confirm'] if self.use_input_confirm else []):
            p=self.points.get(key)
            if not p or len(p)!=2 or any(type(x)!=int for x in p) or not (0<=p[0]<self.size[0] and 0<=p[1]<self.size[1]): raise ValueError(f'{key} 좌표를 확인하세요.')
        if self.use_input_confirm and self.hide_keyboard: raise ValueError('하단 확인과 뒤로 키는 동시에 사용하지 마세요.')
        for k in ['focus_wait','input_wait','result_wait','confirm_wait']:
            if not 0.1 <= getattr(self,k) <= 60: raise ValueError('대기시간은 0.1~60초로 입력하세요.')
        if not 1 <= self.result_retries <= 30 or not 0 <= self.max_seconds <= 86400: raise ValueError("실행 제한 설정 오류")
        for k,r in self.click_regions.items():
            if k not in self.points or len(r)!=4 or not all(type(v)==int for v in r) or not (0<=r[0]<=self.points[k][0]<=r[2]<self.size[0] and 0<=r[1]<=self.points[k][1]<=r[3]<self.size[1]): raise ValueError("클릭 영역이 기준 좌표 또는 화면 범위를 벗어났습니다.")
    def click_point(self,key):
        r=self.click_regions.get(key)
        return [random.randint(r[0],r[2]),random.randint(r[1],r[3])] if r else self.points[key]
    def validate_results(self):
        if not self.use_confirm: return
        for msg, btn, label in RESULTS.values():
            for key in (msg, btn):
                point=self.points.get(key)
                if not point or len(point)!=2 or not all(type(n)==int for n in point) or not (0<=point[0]<self.size[0] and 0<=point[1]<self.size[1]) or not self.references.get(key):
                    raise ValueError(f'{label} 팝업의 문구와 확인 버튼을 모두 캡처하여 지정하세요.')
    def save(self, path):
        self.validate()
        Path(path).write_text(json.dumps(asdict(self),ensure_ascii=False,indent=2),encoding='utf-8')
    @classmethod
    def load(cls,path):
        p=cls(**json.loads(Path(path).read_text(encoding='utf-8')))
        p.size=tuple(p.size) if p.size else None
        p.validate(); return p

def parse_codes(text):
    codes=list(dict.fromkeys(s.strip() for s in text.splitlines() if s.strip()))
    if not codes: raise ValueError('쿠폰을 한 줄에 하나씩 입력하세요.')
    for code in codes:
        if not re.fullmatch(r'[A-Za-z0-9_가-힣-]{1,64}',code): raise ValueError(f'지원하지 않는 쿠폰 형식: {code} (한글, 영문, 숫자, _, -만 가능)')
    return codes

def result_patch(img, point):
    x,y=point; w,h=img.size
    dx=max(6,round(w*.035)); dy=max(6,round(h*.012))
    return img.crop((max(0,x-dx),max(0,y-dy),min(w,x+dx),min(h,y+dy))).convert('RGB').resize((40,24))

def encode_reference(img, point):
    b=io.BytesIO(); result_patch(img,point).save(b,format='PNG'); return base64.b64encode(b.getvalue()).decode('ascii')

def result_matches(img, point, reference):
    with Image.open(io.BytesIO(base64.b64decode(reference))) as ref:
        diff=ImageChops.difference(result_patch(img,point),ref.convert('RGB'))
        return sum(ImageStat.Stat(diff).mean)/3 <= 24

def message_patch(img, point):
    # Compare bright glyphs, not moving game background or the reward icon.
    x,y=point; w,h=img.size
    dx=round(w*.265); dy=max(8,round(h*.018))
    crop=img.crop((x-dx,y-dy,x+dx,y+dy)).convert('L').resize((256,32),Image.Resampling.BILINEAR)
    return crop.point(lambda v:255 if v>=155 else 0)

def encode_message(img, point):
    b=io.BytesIO(); message_patch(img,point).save(b,format='PNG'); return base64.b64encode(b.getvalue()).decode('ascii')

def message_score(img, point, reference):
    current=message_patch(img,point)
    with Image.open(io.BytesIO(base64.b64decode(reference))) as source:
        ref=source.convert('L')
        if ImageStat.Stat(ref).sum[0]/255 < 35: return 0.0
        best=0.0
        # Allow small render shifts. Crop/pad instead of wrapping edges.
        for dx in (-2,0,2):
            for dy in (-1,0,1):
                moved=Image.new('L',current.size); moved.paste(current,(dx,dy))
                intersection=ImageStat.Stat(ImageChops.darker(moved,ref)).sum[0]
                union=ImageStat.Stat(ImageChops.lighter(moved,ref)).sum[0]
                if union: best=max(best,intersection/union)
        return best

def classify_result(img, profile):
    if img.size!=tuple(profile.size): return None
    matches=[]
    for outcome,(msg,btn,label) in RESULTS.items():
        score=message_score(img,profile.points[msg],profile.references[msg])
        if score>=.78 and result_matches(img,profile.points[btn],profile.references[btn]):
            matches.append((outcome,score))
    return matches[0][0] if len(matches)==1 else None

class Cancelled(Exception): pass
class Control:
    def __init__(self):
        self.stop=threading.Event(); self.paused=threading.Event(); self.safe_stop=threading.Event(); self.parked=threading.Event(); self.wait_values={}; self.deadline=None; self.stop_after=None; self.reached_stop=False
    def checkpoint(self):
        try:
            while self.paused.is_set():
                self.parked.set()
                if self.stop.wait(.08): raise Cancelled()
        finally: self.parked.clear()
        if self.stop.is_set() or (self.deadline is not None and time.monotonic()>=self.deadline): raise Cancelled()
    def wait(self,seconds):
        left=seconds
        while left>0:
            self.checkpoint(); step=min(.08,left)
            if self.stop.wait(step): raise Cancelled()
            left-=step
        self.checkpoint()

def run_coupons(adb, profile, codes, control, log, progress, on_begin=lambda code:None, on_finish=lambda code,outcome:None, on_frame=lambda img:None):
    profile.validate()
    codes=parse_codes('\n'.join(codes))
    def act(fn,*args):
        control.checkpoint(); return fn(*args)
    def wait(key):
        control.checkpoint(); control.wait(control.wait_values.get(key,getattr(profile,key)))
    def shot():
        img=act(adb.screenshot); on_frame(img); return img
    if profile.max_seconds: control.deadline=time.monotonic()+profile.max_seconds
    count=0
    stats={k:0 for k in RESULTS}
    if profile.references and profile.use_confirm: profile.validate_results()
    old_ime=None
    unicode_needed=any(not code.isascii() for code in codes)
    try:
        if unicode_needed:
            old_ime=act(adb.prepare_unicode); log("한글 입력용 키보드 활성화")
        for i,code in enumerate(codes,1):
            if control.safe_stop.is_set(): break
            if shot().size != tuple(profile.size): raise RuntimeError('화면 해상도 변경: 좌표를 다시 설정하세요.')
            on_begin(code); log(f'[{i}/{len(codes)}] {code}: 입력 시도')
            act(adb.tap,profile.click_point('input')); wait('focus_wait')
            if profile.clear: act(adb.clear_text)
            act(adb.unicode_text if unicode_needed else adb.text,code); wait('input_wait')
            if profile.use_input_confirm:
                act(adb.tap,profile.click_point('input_confirm')); wait('focus_wait')
            if profile.hide_keyboard: act(adb.back); wait('focus_wait')
            act(adb.tap,profile.click_point('submit')); wait('result_wait')
            outcome=None
            if profile.use_confirm:
                if profile.references:
                    for attempt in range(profile.result_retries):
                        frame=shot()
                        if frame.size!=tuple(profile.size): raise RuntimeError('결과 확인 중 해상도 변경: 자동 중지')
                        outcome=classify_result(frame,profile)
                        if outcome: break
                        if attempt<profile.result_retries-1: control.wait(.5)
                    if not outcome:
                        raise RuntimeError(f'{code}: 미등록/불명확 팝업. 클릭하지 않고 중지합니다. 성공 {stats["success"]}, 중복 {stats["duplicate"]}, 무효 {stats["invalid"]}')
                    _,btn,label=RESULTS[outcome]
                    stats[outcome]+=1; log(f'{code}: {label} (문구 및 버튼 이미지 일치)')
                    act(adb.tap,profile.click_point(btn)); wait('confirm_wait')
                    after=shot()
                    if after.size!=tuple(profile.size) or classify_result(after,profile) is not None:
                        raise RuntimeError('확인 후에도 팝업이 남아 있거나 해상도가 변경되었습니다. 자동 중지합니다.')
                else:
                    if profile.result_reference:
                        frame=shot()
                        if frame.size!=tuple(profile.size) or not result_matches(frame,profile.points['confirm'],profile.result_reference):
                            raise RuntimeError(f'{code}: 등록 결과 확인 버튼이 기준 이미지와 다릅니다. 화면을 직접 확인하세요.')
                    act(adb.tap,profile.click_point('confirm')); wait('confirm_wait')
            on_finish(code,outcome or "unverified"); count+=1; progress(count,len(codes))
            if control.safe_stop.is_set(): break
            if not outcome: log(f'{code}: 제출 동작 완료 (등록 성공 여부 미검증)')
        log(f'{"안전 정지" if control.safe_stop.is_set() else "작업 완료"}: {count}개 처리. 성공 {stats["success"]}, 중복 {stats["duplicate"]}, 무효 {stats["invalid"]}. 이미지 판정이며 실제 보상 수량은 확인하지 않습니다.')
    except Cancelled:
        log(f'중지됨: 완료된 제출 동작 {count}개. 진행 중 쿠폰은 직접 확인하세요.')

    finally:
        if old_ime is not None:
            adb.restore_ime(old_ime); log("기존 키보드 복원 완료")
