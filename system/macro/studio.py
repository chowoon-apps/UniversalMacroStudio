"""Generic list-oriented workflow and v0.4 profile migration."""
import copy, hashlib, json, time, re, random
from pathlib import Path
from .coupons import Cancelled, RESULTS, message_score, result_matches
from .workflow import image_find

LABELS={'click':'좌표 클릭','double':'더블 클릭','hold':'길게 누르기','swipe':'스와이프','text':'문자 입력','clear':'문자 지우기','wait':'시간 대기','back':'뒤로 가기','home':'홈 화면','image_click':'이미지 클릭','image_wait':'이미지 대기','image_gone':'이미지 사라짐 대기','image_branch':'이미지 조건 분기','set':'변수 저장','if':'값 비교 분기','goto':'단계 이동','result':'결과 이미지 분기','record':'결과 기록','stop':'작업 종료'}
DEFAULTS={'click':{'x':0,'y':0,'delay':0},'double':{'x':0,'y':0,'delay':0},'hold':{'x':0,'y':0,'ms':700,'delay':0},'swipe':{'x':0,'y':0,'x2':0,'y2':0,'ms':350,'delay':0},'text':{'value':'$현재항목','clear':True},'wait':{'seconds':1.0},'image_click':{'image':'','timeout':5.0},'image_wait':{'image':'','timeout':5.0},'image_gone':{'image':'','timeout':5.0},'image_branch':{'image':'','timeout':3.0,'yes':1,'no':2},'set':{'name':'값','value':''},'if':{'left':'$값','compare':'==','right':'','yes':1,'no':2},'goto':{'step':1},'record':{'value':'완료'},'result':{'cases':[],'timeout':5.0,'delay':.7}}
FIELDS={'x':'X 좌표','y':'Y 좌표','x2':'끝 X 좌표','y2':'끝 Y 좌표','delay':'동작 후 대기 (초)','ms':'누르는 시간 (밀리초)','value':'입력 내용 / 값','clear':'기존 문자 지우기','seconds':'대기 시간 (초)','image':'등록 이미지','timeout':'최대 검색 시간 (초)','yes':'일치 시 이동 단계','no':'불일치 시 이동 단계','name':'변수 이름','left':'비교할 값','right':'기준 값','compare':'비교 방식','step':'이동 단계','region':'클릭 허용 영역','cases':'결과별 이미지 설정'}
LABELS.update(call_group='그룹 호출',app_restart='앱 재시작 / 복구',app_launch='앱 실행',app_close='앱 종료',player_restart='앱플레이어 재실행',android_reboot='안드로이드 재부팅')
DEFAULTS.update(call_group={'target':'next'},app_restart={'package':'','restart_delay':3.0,'seconds':5.0,'target':'next'})
DEFAULTS.update(app_launch={'package':'','seconds':15.0,'target':'next'},app_close={'package':'','target':'next'},player_restart={'manager':'','instance':0,'boot_timeout':120.0,'package':'','seconds':15.0,'target':'next'},android_reboot={'boot_timeout':120.0,'package':'','seconds':15.0,'target':'next'})
FIELDS.update(target='완료 후 실행 그룹',package='앱 패키지 이름 (게임 선택)',restart_delay='앱 종료 후 대기 (초)',manager='MuMu 관리 도구 (자동: 빈칸)',instance='MuMu 인스턴스 번호',boot_timeout='최대 부팅 대기 (초)')
LABELS['set']='값 저장'
LABELS['ocr']='문자·숫자 인식'
DEFAULTS['ocr']={'name':'인식값','ocr_mode':'숫자만','ocr_language':'한글+영문','digits':0,'confidence':80.0,'attempts':3,'on_failure':'정지','ocr_region':None}
FIELDS.update(ocr_mode='인식 종류',ocr_language='언어 (숫자는 영문 엔진)',digits='숫자 자릿수 (0: 제한 없음)',confidence='최소 신뢰도 (%)',attempts='최대 시도 횟수',on_failure='인식 실패 시',ocr_region='인식 화면 영역')
FIELDS['name']='저장할 값 이름'
DEFAULTS['image_click']['random_inside']=True
FIELDS['random_inside']='인식 이미지 크기 안에서 자동 분산 클릭'
LABELS['call']='다른 매크로 실행'
DEFAULTS['call']={'path':'','repeat':1,'on_error':'중지'}
FIELDS.update({'path':'매크로 파일','repeat':'실행 횟수','on_error':'오류 발생 시','rx':'가로 범위 (±px)','ry':'세로 범위 (±px)'})
for k in ('click','double','hold'):
    DEFAULTS[k].update(rx=0,ry=0)

COMPARE_LABELS={'==':'같다','!=':'같지 않다','>':'초과 (크다)','<':'미만 (작다)','>=':'이상 (크거나 같다)','<=':'이하 (작거나 같다)','contains':'포함한다','not_contains':'포함하지 않는다'}
def compare_values(l,r,cmp):
    if cmp=='==':return str(l)==str(r)
    if cmp=='!=':return str(l)!=str(r)
    if cmp=='contains':return str(r) in str(l)
    if cmp=='not_contains':return str(r) not in str(l)
    if cmp not in ('>','<','>=','<='):raise ValueError('비교 방식 오류')
    try:
        from decimal import Decimal
        a,b=Decimal(str(l).replace(',','')),Decimal(str(r).replace(',',''))
        if not a.is_finite() or not b.is_finite():raise ValueError('유한한 숫자 필요')
    except Exception as e:raise ValueError('숫자 비교에는 숫자 값이 필요합니다.') from e
    return {'>':a>b,'<':a<b,'>=':a>=b,'<=':a<=b}[cmp]

def click_region(a,size):
    x,y=int(a['x']),int(a['y']); rx,ry=int(a.get('rx',0)),int(a.get('ry',0))
    if rx<0 or ry<0:raise ValueError('범위는 0 이상이어야 합니다.')
    if not 0<=x<size[0] or not 0<=y<size[1]:raise ValueError('화면 밖 좌표')
    if 'rx' not in a and 'ry' not in a:return a.get('region')
    if x-rx<0 or y-ry<0 or x+rx>=size[0] or y+ry>=size[1]:raise ValueError('클릭 범위가 화면 밖입니다.')
    return [x-rx,y-ry,x+rx,y+ry] if rx or ry else None

def step(op,**args):return {'op':op,'args':args}
def convert_profile(p):
    p.validate(); p.validate_results()
    if not p.use_confirm:raise ValueError('성공·중복·무효 판정이 설정된 v0.3/0.4 프로필을 사용하세요.')
    def click(k):
        x,y=p.points[k]; a={'x':x,'y':y,'delay':0}
        if k in p.click_regions:a['region']=p.click_regions[k]
        return step('click',**a)
    s=[click('input'),step('wait',seconds=p.focus_wait),step('text',value='$현재항목',clear=p.clear),step('wait',seconds=p.input_wait)]
    if p.use_input_confirm:s += [click('input_confirm'),step('wait',seconds=p.focus_wait)]
    if p.hide_keyboard:s += [step('back'),step('wait',seconds=p.focus_wait)]
    s += [click('submit'),step('wait',seconds=p.result_wait)]
    cases=[]
    for outcome,(msg,btn,label) in RESULTS.items():
        cases.append({'label':label,'message_point':p.points[msg],'message_png':p.references[msg],'button_point':p.points[btn],'button_png':p.references[btn],'region':p.click_regions.get(btn)})
    s += [step('result',cases=cases,timeout=max(.5,p.result_retries*.5),delay=p.confirm_wait)]
    return {'name':p.name+' - 쿠폰 등록','size':list(p.size),'steps':s,'images':{},'list_mode':True,'items':'','limit':p.max_seconds or 1800}

def journal_key(doc,serial,items):
    return hashlib.sha256(json.dumps([doc['project_id'],serial] if doc.get('project_id') else [doc.get('name'),serial,items],ensure_ascii=False).encode()).hexdigest()

def run_studio(adb,doc,items,ctl,log,frame=lambda im:None,on_begin=lambda k:None,on_finish=lambda k,r:None,start=0,test=False,_ctx=None,_stack=(),group=None,finish_action=False):
    from .v09core import validate
    validate(doc)
    size=tuple(doc['size']); steps=doc['steps']; images=doc.get('images',{}); limit=float(doc.get('limit',1800)); old=None; variables={}; calls=0
    if len(size)!=2 or not steps or not 0<=start<len(steps) or not 1<=limit<=86400:raise ValueError('해상도, 명령어 또는 실행 제한 오류')
    root=_ctx is None
    if root:
        _ctx={'calls':0};ctl.deadline=time.monotonic()+limit
    previous_deadline=ctl.deadline
    local_deadline=min(ctl.deadline,time.monotonic()+limit)
    if len(_stack)>5:raise ValueError('하위 매크로 최대 깊이 5 초과')
    if not root:ctl.deadline=local_deadline
    def shot():
        ctl.checkpoint(); im=adb.screenshot(); frame(im)
        if im.size!=size:raise RuntimeError('내부 해상도 변경 — 작업 중지. 좌표와 이미지를 다시 검증하세요.')
        return im
    def pt(x,y):
        x,y=int(x),int(y)
        if not 0<=x<size[0] or not 0<=y<size[1]:raise ValueError('화면 밖 좌표')
        return [x,y]
    def tap(p,region=None):
        p=pt(*p)
        if region:
            a,b,c,d=map(int,region);pt(a,b);pt(c,d)
            if not a<=p[0]<=c or not b<=p[1]<=d:raise ValueError('기준 좌표가 클릭 범위 밖')
            p=[random.randint(a,c),random.randint(b,d)]
        ctl.checkpoint();adb.tap(p)
    def get(v):
        if isinstance(v,str) and v.startswith('$'):
            if v[1:] not in variables:raise ValueError('정의되지 않은 변수: '+v)
            return variables[v[1:]]
        return v
    def wait(t):
        t=float(get(t))*float(ctl.wait_values.get('scale',1));
        if not 0<=t<=600:raise ValueError('대기 시간 범위 오류')
        ctl.wait(t)
    callstack=[]; stop_frame=None
    def goto(v):
        if v=='next':return i+1
        if isinstance(v,str) and v.startswith('group:'):
            gid=v[6:];ids=[n for n,s in enumerate(steps) if s.get('group')==gid]
            if not ids:return i+1
            if gid in [x[1] for x in callstack] or len(callstack)>=16:raise ValueError('순환 그룹 호출 또는 최대 깊이 초과')
            callstack.append((i+1,gid,ids[-1]+1));return ids[0]
        n=int(v)-1
        if callstack and steps[n].get('group')!=callstack[-1][1]:raise ValueError('호출 그룹 밖 단계 이동은 지원하지 않습니다.')
        if not 0<=n<len(steps):raise ValueError('분기 대상 단계 오류')
        return n
    def classify(im,cases):
        matches=[]
        for c in cases:
            if message_score(im,c['message_point'],c['message_png'])>=.78 and result_matches(im,c['button_point'],c['button_png']):matches.append(c)
        return matches[0] if len(matches)==1 else None
    try:
        shot()
        # Switch IME before the input dialog is opened, not in the middle of typing.
        numeric_names={s.get('args',{}).get('name') for s in steps if s['op']=='ocr' and s.get('args',{}).get('ocr_mode')=='숫자만' and s.get('args',{}).get('digits',0)>0}
        if any(s['op']=='text' and s.get('enabled',True) and (not re.fullmatch(r'[A-Za-z0-9_-]{1,64}',str(s.get('args',{}).get('value',''))) and not (str(s.get('args',{}).get('value','')).startswith('$') and str(s.get('args',{}).get('value',''))[1:] in numeric_names)) for s in steps):
            old=adb.prepare_unicode()
        for item in items:
            if root and ctl.safe_stop.is_set():break
            variables={'현재항목':item}; outcome='완료'; i=start; callstack.clear(); stop_frame=None; on_begin(item)
            if group:
                ids=[n for n,s in enumerate(steps) if s.get('group')==group]
                if not ids:raise ValueError('빈 그룹입니다.')
                callstack.append((len(steps),group,ids[-1]+1));i=start if start in ids else ids[0]
            while i<len(steps) or callstack:
                if callstack and i==callstack[-1][2]:
                    returned=callstack.pop();i=returned[0]
                    if root and stop_frame is not None and stop_frame[0] is returned and ctl.stop_after==stop_frame[1]:
                        ctl.reached_stop=True;log(f'{stop_frame[1]+1}번 명령어 및 호출 그룹 완료 — 정지');return
                    if test and not callstack:return
                    continue
                if i>=len(steps):break
                gid=steps[i].get('group')
                if not test and doc.get('groups',{}).get(gid,{}).get('branch_only') and (not callstack or callstack[-1][1]!=gid):
                    i+=1;continue
                ctl.checkpoint(); _ctx['calls']+=1
                if time.monotonic()>=local_deadline:raise RuntimeError('하위 작업 실행 시간 초과')
                if _ctx['calls']>20000:raise RuntimeError('최대 동작 수 초과')
                s=steps[i];op=s['op'];a=dict(s.get('args',{}));a.update({k:v for (idx,k),v in [(key,val) for key,val in ctl.wait_values.items() if isinstance(key,tuple)] if idx==i and root});nxt=i+1
                if not s.get('enabled',True):i=nxt;continue
                if s.get('breakpoint'):ctl.paused.set()
                depth_before=len(callstack)
                if root:log('@@'+json.dumps({'index':i,'state':'실행 중','values':variables},ensure_ascii=False))
                ctl.checkpoint()
                log(f'{item} · {i+1}단계 {s.get("title") or LABELS[op]}')
                if op in ('click','double','hold','swipe'):
                    shot();p=pt(a['x'],a['y'])
                    if op in ('click','double','hold'):
                        region=click_region(a,size)
                        if region:
                            x,y,x2,y2=map(int,region);pt(x,y);pt(x2,y2)
                            if not x<=p[0]<=x2 or not y<=p[1]<=y2:raise ValueError('기준 좌표가 범위 밖')
                            p=[random.randint(x,x2),random.randint(y,y2)]
                        if op=='hold':adb.swipe(p,p,int(a.get('ms',700)))
                        else:
                            tap(p)
                            if op=='double':wait(.12);tap(p)
                    else:adb.swipe(p,pt(a['x2'],a['y2']),int(a.get('ms',350)))
                    wait(a.get('delay',0))
                elif op=='wait':wait(a['seconds'])
                elif op=='text':
                    shot();v=str(get(a['value']))
                    if len(v)>64:raise ValueError('문자 입력은 64자 이하로 제한됩니다.')
                    if not v:raise ValueError('입력할 값이 비어 있습니다.')
                    if old is None and not re.fullmatch(r'[A-Za-z0-9_-]{1,64}',v):old=adb.prepare_unicode()
                    ctl.checkpoint()
                    if a.get('clear'):adb.clear_text()
                    ctl.checkpoint()
                    if old is not None:adb.unicode_text(v)
                    else:adb.text(v)
                elif op=='clear':shot();adb.clear_text()
                elif op=='back':shot();adb.back()
                elif op=='home':shot();adb.home()
                elif op.startswith('image_'):
                    end=time.monotonic()+float(a.get('timeout',5));match=None
                    while True:
                        match,score=image_find(shot(),images[a['image']]); ok=(not match if op=='image_gone' else bool(match))
                        if ok or time.monotonic()>=end:break
                        ctl.wait(.2)
                    log(f'이미지 일치율 {score:.1%}')
                    if op=='image_branch':nxt=goto(a['yes'] if match else a['no'])
                    elif not ok:raise RuntimeError('이미지 조건 불일치: '+a['image'])
                    elif op=='image_click':tap([(match[0]+match[2])//2,(match[1]+match[3])//2],match if a.get('random_inside',False) else None)
                elif op=='result':
                    end=time.monotonic()+float(a.get('timeout',5)); found=None
                    while True:
                        found=classify(shot(),a['cases'])
                        if found or time.monotonic()>=end:break
                        ctl.wait(.25)
                    if not found:raise RuntimeError('알 수 없는 결과 팝업 — 클릭하지 않고 정지')
                    tap(found['button_point'],found.get('region'));wait(a.get('delay',.7))
                    if classify(shot(),a['cases']):raise RuntimeError('결과 팝업이 남아 있습니다.')
                    outcome=found['label'];log(f'{item}: {outcome}')
                elif op=='record':outcome=str(get(a['value']))
                elif op=='ocr':
                    from .ocr14 import read_screen, Unreadable
                    variables.pop(a['name'],None) # Never reuse a previous reading on failure.
                    for attempt in range(a['attempts']):
                        ctl.checkpoint()
                        try:
                            value,score=read_screen(shot(),a,ctl.checkpoint)
                        except Unreadable as exc:
                            log(f'OCR {attempt+1}/{a["attempts"]} 실패: {exc}')
                            if attempt+1<a['attempts']:ctl.wait(.3);continue
                            if a.get('on_failure','정지')=='건너뛰기':break
                            raise RuntimeError('문자·숫자 인식 실패 — 입력하지 않고 정지') from exc
                        ctl.checkpoint();variables[a['name']]=value;log(f'OCR 저장: {a["name"]} ({score:.1f}% 신뢰도)');break
                elif op=='set':variables[a['name']]=get(a['value'])
                elif op=='if':
                    ok=compare_values(get(a['left']),get(a['right']),a['compare'])
                    nxt=goto(a['yes'] if ok else a['no'])
                elif op=='goto':nxt=goto(a['step'])
                elif op=='call_group':nxt=goto(a['target'])
                elif op=='app_restart':
                    if hasattr(adb,'close_app'):
                        adb.close_app(a['package']);ctl.wait(float(a.get('restart_delay',3)));ctl.checkpoint();adb.launch_app(a['package'])
                    else:adb.restart_app(a['package'])
                    wait(a.get('seconds',5));shot();nxt=goto(a.get('target','next'))
                elif op in ('app_launch','app_close','player_restart','android_reboot'):
                    ctl.checkpoint()
                    if op=='app_launch':adb.launch_app(a['package'])
                    elif op=='app_close':adb.close_app(a['package'])
                    else:
                        from .restart13 import restart_device
                        restart_device(adb,a,ctl,log,player=op=='player_restart')
                        if a.get('package'):ctl.checkpoint();adb.launch_app(a['package'])
                    if op!='app_close':wait(a.get('seconds',0));shot()
                    nxt=goto(a.get('target','next'))
                elif op=='call':
                    path=Path(a['path']).expanduser().resolve()
                    if str(path) in _stack:raise RuntimeError('순환 매크로 호출 차단')
                    repeats=int(a.get('repeat',1))
                    if not 1<=repeats<=100:raise ValueError('실행 횟수 1~100')
                    child=json.loads(path.read_text(encoding='utf-8-sig'))
                    if tuple(child.get('size') or ())!=size:raise ValueError('연결 매크로 해상도 불일치')
                    child_items=list(dict.fromkeys(x.strip() for x in child.get('items','').splitlines() if x.strip())) if child.get('list_mode') else [item]
                    if not child_items:raise ValueError('연결 매크로 목록이 비어 있습니다.')
                    try:
                        for rep in range(repeats):
                            ctl.checkpoint();log(f'하위 매크로 시작: {path.name} ({rep+1}/{repeats})')
                            run_studio(adb,child,child_items,ctl,log,frame,_ctx=_ctx,_stack=(*_stack,str(path)))
                        log('하위 매크로 완료: '+path.name)
                    except Cancelled:raise
                    except Exception as exc:
                        if a.get('on_error')!='건너뛰기':raise
                        log('하위 작업 오류 후 건너뛰기: '+str(exc))
                elif op=='stop':log('작업 종료 명령');return
                else:raise ValueError('지원되지 않는 명령: '+op)
                if root:log('@@'+json.dumps({'index':i,'state':'완료','values':variables},ensure_ascii=False))
                if ctl.stop.is_set():raise Cancelled()
                if root and ctl.stop_after==i:
                    if len(callstack)>depth_before:stop_frame=(callstack[-1],i)
                    else:
                        ctl.reached_stop=True;log(f'{i+1}번 명령어 완료 — 정지');return
                if getattr(ctl,'single_step',False):ctl.single_step=False;ctl.paused.set()
                if test and not callstack: return
                i=nxt
            on_finish(item,outcome);start=0
        if root and finish_action and not ctl.safe_stop.is_set():
            mode=doc.get('finish_mode','아무것도 하지 않음')
            if mode in ('게임 종료','게임 재실행'):
                ctl.checkpoint();adb.close_app(doc['finish_package']);log('정상 완료 후 게임 종료')
                if mode=='게임 재실행':ctl.wait(3);adb.launch_app(doc['finish_package']);log('정상 완료 후 게임 재실행')
    except Cancelled:
        if not root:raise
        log('작업 중지 또는 제한 시간 도달. 처리 중 항목을 확인하세요.')
    except Exception:
        if root and 'i' in locals():log('@@'+json.dumps({'index':i,'state':'실패','values':variables},ensure_ascii=False))
        raise
    finally:
        try:
            if old is not None:adb.restore_ime(old)
        finally:
            ctl.deadline=previous_deadline if not root else ctl.deadline
            if root and ctl.stop_after is not None and not ctl.reached_stop and not ctl.stop.is_set():log('지정한 정지 위치에 도달하지 못했습니다.')
