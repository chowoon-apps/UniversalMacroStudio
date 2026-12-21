"""Validation without device I/O; v0.8 JSON stays intact."""
import math, re

def validate(doc):
    from .studio import LABELS
    steps=doc.get('steps',[]);groups=doc.get('groups',{})
    if doc.get('finish_mode') in ('게임 종료','게임 재실행') and not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+',doc.get('finish_package','')):raise ValueError('완료 후 동작의 게임 패키지를 지정하세요.')
    for gid in groups:
        ids=[i for i,s in enumerate(steps) if s.get('group')==gid]
        if ids and ids!=list(range(ids[0],ids[-1]+1)):raise ValueError('그룹은 연속 구간이어야 합니다.')
    def target(v):
        if v=='next':return
        if isinstance(v,str) and v.startswith('group:'):
            if v[6:] not in groups:raise ValueError('연결된 그룹이 없습니다.')
        elif not 1<=int(v)<=len(steps):raise ValueError('이동 단계가 없습니다.')
    for i,s in enumerate(steps):
        try:
            op=s['op'];a=s.get('args',{})
            if op not in LABELS:raise ValueError('지원하지 않는 명령')
            if s.get('group') and s['group'] not in groups:raise ValueError('그룹 정보 없음')
            if op.startswith('image_') and a.get('image') not in doc.get('images',{}):raise ValueError('등록 이미지 없음')
            for k in ('seconds','delay','timeout','restart_delay','boot_timeout'):
                if k in a and (not math.isfinite(float(a[k])) or not 0<=float(a[k])<=600):raise ValueError('시간은 0~600초')
            if 'ms' in a and not 1<=float(a['ms'])<=60000:raise ValueError('누르는 시간은 0.001~60초')
            for k in (('yes','no') if op in ('if','image_branch') else ('step',) if op=='goto' else ('target',) if op in ('call_group','app_restart','app_launch','app_close','player_restart','android_reboot') else ()):target(a.get(k,'next'))
            if op=='ocr':
                from .ocr14 import validate_ocr
                validate_ocr(a,doc.get('size'))
            if op=='set' and not a.get('name','').strip():raise ValueError('저장할 값 이름 필요')
            if (op in ('app_restart','app_launch','app_close') or (op in ('player_restart','android_reboot') and a.get('package'))) and not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+',a.get('package','')):raise ValueError('앱 패키지 이름 오류')
            if op=='player_restart' and (not str(a.get('instance',0)).isdigit() or not 0<=int(a.get('instance',0))<=999):raise ValueError('MuMu 인스턴스 번호 오류')
            if op in ('player_restart','android_reboot') and not 5<=float(a.get('boot_timeout',120))<=600:raise ValueError('부팅 대기 시간은 5~600초')
        except (ValueError,TypeError,KeyError) as e:raise ValueError(f'{i+1}단계: {e}') from e
    graph={g:set() for g in groups}
    for s in steps:
        g=s.get('group')
        if g in graph:
            for k in ('yes','no','target'):
                v=s.get('args',{}).get(k)
                if isinstance(v,str) and v.startswith('group:'):graph[g].add(v[6:])
    def visit(g,path):
        if g in path:raise ValueError('순환 그룹 호출: '+groups[g]['name'])
        for child in graph[g]:visit(child,path|{g})
    for g in graph:visit(g,set())
    return True

def used_images(doc):
    return {s.get('args',{}).get('image') for s in doc.get('steps',[])}
