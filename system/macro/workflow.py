"""Bounded generic workflow; no destructive account/payment actions are built in."""
import base64, io, time, random, re
from PIL import Image
from .coupons import Cancelled

def image_find(frame, spec):
    import cv2, numpy as np
    with Image.open(io.BytesIO(base64.b64decode(spec['png']))) as im: template=np.asarray(im.convert('RGB'))
    x,y,x2,y2=spec.get('search',[0,0,frame.width,frame.height]); x,y=max(0,x),max(0,y); x2,y2=min(frame.width,x2),min(frame.height,y2)
    src=np.asarray(frame.convert('RGB'))[y:y2,x:x2]; h,w=template.shape[:2]
    if h>src.shape[0] or w>src.shape[1] or h<3 or w<3:return None,0.
    # SQDIFF handles constant-color templates without false perfect correlations.
    res=cv2.matchTemplate(src,template,cv2.TM_SQDIFF_NORMED); lo,_,pos,_=cv2.minMaxLoc(res); score=1-float(lo)
    return ((x+pos[0],y+pos[1],x+pos[0]+w-1,y+pos[1]+h-1) if score>=float(spec.get('threshold',.90)) else None),score

def run_workflow(adb, steps, images, size, ctl, log, on_frame=lambda im:None, start=0, loops=1, limit=300):
    if not size or not 1<=loops<=1000 or not 1<=limit<=86400 or not 0<=start<len(steps):raise ValueError('작업 범위 또는 반복/시간 제한 오류')
    ctl.deadline=time.monotonic()+limit; old=None; calls=0; variables={}
    def shot():
        ctl.checkpoint(); im=adb.screenshot(); on_frame(im)
        if im.size!=tuple(size):raise RuntimeError('해상도 변경: 작업 정지')
        return im
    def pt(x,y):
        x,y=int(x),int(y)
        if not 0<=x<size[0] or not 0<=y<size[1]:raise ValueError('화면 밖 좌표')
        return [x,y]
    def get(v):return variables.get(v[1:], '') if isinstance(v,str) and v.startswith('$') else v
    def goto(n):
        n=int(n)-1
        if not 0<=n<len(steps):raise ValueError('이동할 단계 번호 오류')
        return n
    try:
        shot()
        for rep in range(loops):
            i=start if rep==0 else 0
            while i<len(steps):
                ctl.checkpoint()
                if ctl.safe_stop.is_set():return
                calls+=1
                if calls>10000:raise RuntimeError('최대 10000동작 제한')
                s=steps[i]; op=s['op']; a=s.get('args',{}); nxt=i+1
                if not s.get('enabled',True):i=nxt;continue
                log(f'반복 {rep+1}/{loops} · 단계 {i+1}: {op}')
                if op in ('click','double','hold','swipe'):
                    shot(); p=pt(a['x'],a['y'])
                    if op=='click':
                        if 'region' in a:
                            x,y,x2,y2=a['region']; pt(x,y);pt(x2,y2)
                            if not x<=p[0]<=x2 or not y<=p[1]<=y2:raise ValueError('기준 좌표가 범위 밖')
                            p=[random.randint(x,x2),random.randint(y,y2)]
                        adb.tap(p)
                    elif op=='double':adb.tap(p);ctl.wait(.12);adb.tap(p)
                    elif op=='hold':adb.swipe(p,p,int(a.get('ms',700)))
                    else:adb.swipe(p,pt(a['x2'],a['y2']),int(a.get('ms',350)))
                elif op=='wait':ctl.wait(float(get(a['seconds'])))
                elif op=='text':
                    value=str(get(a['value']));
                    if a.get('clear'):adb.clear_text()
                    if re.fullmatch(r'[A-Za-z0-9_-]{1,64}',value):adb.text(value)
                    else:
                        if old is None:old=adb.prepare_unicode()
                        adb.unicode_text(value)
                elif op=='back':adb.back()
                elif op=='home':adb.home()
                elif op in ('image_click','image_wait','image_branch'):
                    spec=images[a['image']]; end=time.monotonic()+float(a.get('timeout',5)); match=None
                    while True:
                        match,score=image_find(shot(),spec)
                        if match or time.monotonic()>=end:break
                        ctl.wait(.3)
                    log(f'이미지 {a["image"]}: {score:.3f}')
                    if op=='image_branch':nxt=goto(a['yes'] if match else a['no'])
                    elif not match:raise RuntimeError('이미지 미발견: '+a['image'])
                    elif op=='image_click':adb.tap([(match[0]+match[2])//2,(match[1]+match[3])//2])
                elif op=='set':variables[a['name']]=get(a['value'])
                elif op=='if':
                    l,r=get(a['left']),get(a['right']); cmp=a.get('compare','==')
                    if cmp=='==':ok=l==r
                    elif cmp=='!=':ok=l!=r
                    elif cmp=='>':ok=float(l)>float(r)
                    elif cmp=='<':ok=float(l)<float(r)
                    else:raise ValueError('비교 연산자 오류')
                    nxt=goto(a['yes'] if ok else a['no'])
                elif op=='goto':nxt=goto(a['step'])
                elif op=='stop':return
                else:raise ValueError('지원하지 않는 동작: '+op)
                i=nxt
    except Cancelled:log('범용 작업 정지')
    finally:
        if old is not None:adb.restore_ime(old)

def append_workflow(steps,images,other):
    import copy
    out=copy.deepcopy(steps); assets=copy.deepcopy(images); offset=len(out); names={}
    for name,spec in other['images'].items():
        new=name; i=2
        while new in assets:new=f'{name}_{i}';i+=1
        names[name]=new; assets[new]=copy.deepcopy(spec)
    for s in copy.deepcopy(other['steps']):
        a=s.get('args',{}); op=s['op']
        if op.startswith('image_'):a['image']=names[a['image']]
        if op in ('if','image_branch'):
            for k in ('yes','no'):
                if isinstance(a[k],str) and (a[k]=='next' or a[k].startswith('group:')):continue
                if not 1<=int(a[k])<=len(other['steps']):raise ValueError('원본 분기 단계 번호 오류')
                a[k]=int(a[k])+offset
        if op=='goto':
            if not 1<=int(a['step'])<=len(other['steps']):raise ValueError('원본 이동 단계 번호 오류')
            a['step']=int(a['step'])+offset
        out.append(s)
    return out,assets
