"""Python 0.15와 C# 버전에 같은 입력을 넣어 결과를 비교합니다.
사용: python tests/parity.py <C# 실행 파일 명령...>   (예: mono p.exe  또는  UniversalMacroStudio.exe --parity)"""
import base64, copy, io, json, random, subprocess, sys, tempfile, threading, time
from pathlib import Path
from unittest.mock import patch
ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'system'))
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from macro import coupons, organize, ocr14, workflow
from macro.studio import run_studio, compare_values, journal_key, DEFAULTS
from macro.v09core import validate
from macro.coupons import Control

R = random.Random(int(time.time()) if '--random' in sys.argv else 20261222)
cmd = [a for a in sys.argv[1:] if a != '--random']
def png(im):
    b = io.BytesIO(); im.save(b, format='PNG'); return base64.b64encode(b.getvalue()).decode()
def patch_image():
    im = Image.new('RGB', (7, 5), 'red'); im.paste((0, 0, 255), (2, 1, 4, 3)); return im
PATCH = png(patch_image()); OTHER = png(Image.effect_noise((9, 9), 80).convert('RGB'))
cases, expected = [], []
def add(case, fn, tol=0):
    try: r = fn()
    except (ValueError, RuntimeError, KeyError, TypeError, ArithmeticError): r = 'ERR'
    cases.append(case); expected.append((r, tol))

# 1) 무작위 매크로 실행
class Fake:
    def __init__(s, a, b): s.actions = []; s.n = 0; s.a = a; s.b = b
    def screenshot(s):
        im = Image.new('RGB', (80, 80), 'white')
        if s.a <= s.n < s.b: im.paste(patch_image(), (12, 15))
        s.n += 1; return im
    def tap(s, p): s.actions.append(f'tap {p[0]} {p[1]}')
    def swipe(s, a, b, t): s.actions.append(f'swipe {a[0]} {a[1]} {b[0]} {b[1]} {t}')
    def text(s, v): s.actions.append('text ' + v)
    def clear_text(s): s.actions.append('clear')
    def back(s): s.actions.append('back')
    def home(s): s.actions.append('home')
    def prepare_unicode(s): s.actions.append('ime on'); return 'old'
    def restore_ime(s, v): s.actions.append('ime off')
    def unicode_text(s, v): s.actions.append('utext ' + v)
    def close_app(s, p): s.actions.append('close ' + p)
    def launch_app(s, p): s.actions.append('launch ' + p)

def rand_doc(valid=True):
    n = R.randint(1, 9); gids = ['a', 'b', 'c'][:R.randint(0, 3)]; member = [None] * n; pos = 0
    for g in gids:
        s = R.randint(pos, n); e = R.randint(s, min(n, s + 3))
        for i in range(s, e): member[i] = g
        pos = e
    names = ['값', 'b', '없음']
    def dest():
        return R.choice(['next', 'next', *['group:' + g for g in gids], R.randint(1, n), R.randint(1, n)] if valid else ['next', 'group:x', 0, n + 1, R.randint(1, n)])
    def val(): return R.choice(['abc', '12', '한글', '1,200', '$값', '$b', '$현재항목', '7.50'])
    steps = []
    for i in range(n):
        op = R.choice(['click', 'double', 'hold', 'swipe', 'text', 'clear', 'wait', 'back', 'home', 'image_click', 'image_wait', 'image_gone', 'image_branch', 'set', 'set', 'if', 'goto', 'record', 'stop', 'call_group', 'call_group', 'app_close', 'app_launch', 'app_restart'])
        a = {}
        if op in ('click', 'double', 'hold'): a = {'x': R.randint(0, 82 if R.random() < .1 else 79), 'y': R.randint(0, 79), 'delay': 0}
        if op == 'hold': a['ms'] = R.randint(1, 900)
        if op == 'swipe': a = {'x': R.randint(0, 79), 'y': R.randint(0, 79), 'x2': R.randint(0, 79), 'y2': R.randint(0, 79), 'ms': R.randint(1, 900), 'delay': 0}
        if op == 'text': a = {'value': val(), 'clear': R.random() < .5}
        if op == 'wait': a = {'seconds': 0}
        if op.startswith('image_'): a = {'image': R.choice(['있음', '있음', '다름']), 'timeout': 0}
        if op == 'image_branch': a.update(yes=dest(), no=dest())
        if op == 'set': a = {'name': R.choice(names[:2]), 'value': val()}
        if op == 'if': a = {'left': val(), 'right': val(), 'compare': R.choice(['==', '!=', '>', '<', '>=', '<=', 'contains', 'not_contains']), 'yes': dest(), 'no': dest()}
        if op == 'goto': a = {'step': R.randint(1, n)}
        if op == 'record': a = {'value': val()}
        if op == 'call_group': a = {'target': dest()}
        if op.startswith('app_'): a = {'package': R.choice(['com.a.b', 'com.a.b', 'bad' if not valid else 'x.y']), 'seconds': 0, 'restart_delay': 0, 'target': dest()}
        s = {'op': op, 'args': a}
        if member[i]: s['group'] = member[i]
        if R.random() < .1: s['enabled'] = False
        steps.append(s)
    d = {'name': '시험', 'size': [80, 80], 'steps': steps, 'images': {'있음': {'png': PATCH, 'threshold': .95}, '다름': {'png': OTHER, 'threshold': .95}},
         'groups': {g: {'name': g, 'branch_only': R.random() < .5} for g in gids}, 'limit': 30}
    if R.random() < .2: d.update(finish_mode=R.choice(['게임 종료', '아무것도 하지 않음']), finish_package='com.end.app')
    return d

def run_case():
    d = rand_doc(); a, b = R.choice([(0, 9999), (0, 9999), (99999, 0), (R.randint(0, 4), R.randint(4, 12))])
    items = R.choice([['한글'], ['A1'], ['A1', 'B2']]); n = len(d['steps']); start = R.choice([0, 0, R.randint(0, n - 1)]); test = R.random() < .15
    group = d['steps'][start].get('group') if R.random() < .3 else None; stop = R.randint(0, n - 1) if R.random() < .3 else None; finish = R.random() < .5
    # 끝나지 않는 매크로는 양쪽 모두 최대 동작 수에서 오류가 나므로 여기서는 제외
    case = dict(kind='run', doc=copy.deepcopy(d), items=items, start=start, test=test, group=group, finish=finish, stop_after=stop, **{'from': a, 'until': b})
    f = Fake(a, b); ctl = Control(); ctl.stop_after = stop; ev = []; fin = []; err = None; count = [0]
    class Loop(Exception): pass
    def log(s):
        if s.startswith('@@'):
            e = json.loads(s[2:]); count[0] += 1
            if count[0] > 400: raise Loop()
            ev.append(f"{e['index']} {e['state']} " + ','.join(f'{k}={v}' for k, v in sorted(e['values'].items())))
    try: run_studio(f, d, items, ctl, log, on_finish=lambda x, r: fin.append(f'{x}={r}'), start=start, test=test, group=group, finish_action=finish)
    except Loop: return
    except (ValueError, RuntimeError, KeyError): err = 'ERR'
    cases.append(case); expected.append((dict(actions=f.actions, events=ev, finished=fin, error=err, reached=ctl.reached_stop), 'run'))
while len(cases) < 2500: run_case()
runs = len(cases)

# 2) 설정 검사, 이동·복제·삭제
for _ in range(1500):
    d = rand_doc(R.random() < .5); add(dict(kind='validate', doc=copy.deepcopy(d)), lambda: 'ok' if validate(d) else 'ERR')
for _ in range(1500):
    d = rand_doc(); n = len(d['steps']); ids = sorted(R.sample(range(n), R.randint(1, n))); b = R.randint(0, n); g = R.choice([None, *d['groups']]); whole = False
    if R.random() < .3 and d['steps'][ids[0]].get('group'): ids = organize.group_indices(d, d['steps'][ids[0]]['group']); whole = True; g = None
    k = R.choice(['relocate', 'delete', 'duplicate']); case = dict(kind=k, doc=copy.deepcopy(d), ids=ids, boundary=b, group=g, whole=whole)
    def go():
        if k == 'relocate': organize.relocate(d, ids, b, g, whole)
        elif k == 'delete': organize.delete_indices(d, ids)
        else: organize.duplicate_indices(d, ids, b, g)
        return d['steps']
    add(case, go)

# 3) 값 비교, OCR 후처리, JSON, 진행 기록 열쇠
vals = ['1', '01', '1.0', '1,000', '999', '-5', '', 'abc', '가나', '1e3', ' 7 ', '10']
for l in vals:
    for r in vals:
        for c in ['==', '!=', '>', '<', '>=', '<=', 'contains', 'not_contains']: add(dict(kind='compare', l=l, r=r, cmp=c), lambda: compare_values(l, r, c))
for raw in ['００１２３４', '328,500', '12X456', '1,23,456', '-1.5', '12 34', '', '가나다', '가1', '!!', 'ABC 12', '1.', '٣٤']:
    for mode, m in ocr14.MODES.items():
        for dg in (0, 6): add(dict(kind='normalize', raw=raw, mode=mode, digits=dg), lambda: ocr14.normalize(raw, m, dg))
for v in [{'a': 1, 'b': [1.0, .1, 1e-7, 1e22, True, None, '한\n"\\글\x01'], 'c': {}, 'd': []}, 123456789012, 0.9, 1/3]:
    add(dict(kind='json', value=v, indent=True), lambda: json.dumps(v, ensure_ascii=False, indent=2)); add(dict(kind='json', value=v, indent=False), lambda: json.dumps(v, ensure_ascii=False))
for d in [{'project_id': 'abc', 'name': 'x'}, {'name': '이름 "따옴표"'}, {'project_id': '', 'name': 'n'}]:
    add(dict(kind='key', doc=d, serial='127.0.0.1:16384', items=['가', 'b']), lambda: journal_key(d, '127.0.0.1:16384', ['가', 'b']))

# 4) 이미지 찾기 (OpenCV와 비교)
def scene(w, h):
    a = np.array(Image.effect_noise((w // 8 + 1, h // 8 + 1), 90).convert('RGB').resize((w, h), Image.Resampling.BICUBIC)).astype(int)
    im = Image.fromarray(np.clip(a + np.array([R.randint(-60, 60) for _ in range(3)]), 0, 255).astype('uint8')); dr = ImageDraw.Draw(im)
    for _ in range(12):
        x, y = R.randint(0, w - 5), R.randint(0, h - 5); dr.rectangle((x, y, x + R.randint(5, w // 3), y + R.randint(5, h // 6)), fill=tuple(R.randint(0, 255) for _ in range(3)))
    return im
for k in range(60):
    w, h = R.choice([(80, 80), (270, 480), (540, 960), (333, 517)]); im = scene(w, h); tw, th = R.randint(3, w // 2), R.randint(3, h // 3); x, y = R.randint(0, w - tw), R.randint(0, h - th)
    t = im.crop((x, y, x + tw, y + th))
    if k % 3 == 1: t = Image.fromarray(np.clip(np.array(t).astype(int) + np.random.default_rng(k).integers(-25, 26, (th, tw, 3)), 0, 255).astype('uint8'))
    if k % 3 == 2: t = scene(max(tw, 48), max(th, 48)).crop((0, 0, tw, th))
    spec = {'png': png(t), 'threshold': .9}
    if k % 5 == 0: spec['search'] = [max(0, x - 9), max(0, y - 9), min(w, x + tw + 9), min(h, y + th + 9)]
    def go():
        r, s = workflow.image_find(im, spec); return dict(box=list(r) if r else None, score=float(s))
    add(dict(kind='find', frame=png(im), spec=spec), go, 'find')

# 5) 예전 쿠폰 결과 판정
for k in range(40):
    im = scene(270, 480); dr = ImageDraw.Draw(im); p = [R.randint(80, 190), R.randint(30, 440)]
    dr.rectangle((p[0] - 70, p[1] - 8, p[0] + 70, p[1] + 8), fill=(30, 30, 40)); dr.text((p[0] - 40, p[1] - 6), 'Reward sent ' + str(k % 3), fill='white')
    ref = coupons.encode_message(im, p); btn = coupons.encode_reference(im, p); q = [p[0] + R.randint(-2, 2), p[1] + R.randint(-1, 1)]
    add(dict(kind='message', frame=png(im), point=q, ref=ref), lambda: coupons.message_score(im, q, ref), .02)
    add(dict(kind='button', frame=png(im), point=q, ref=btn), lambda: coupons.result_matches(im, q, btn))

# 6) 실제 Tesseract 숫자 인식
font = next((f for f in ['/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 'C:/Windows/Fonts/arialbd.ttf'] if Path(f).exists()), None)
if ocr14.shutil.which('tesseract') and font:
    for text, size, fg, bg in [('001234', 26, 'white', '#203050'), ('328,500', 18, 'black', 'white'), ('98765', 40, '#ffe070', '#402010'), ('1024', 22, 'white', '#a03030')]:
        im = Image.new('RGB', (300, 100), bg); ImageDraw.Draw(im).text((20, 30), text, fill=fg, font=ImageFont.truetype(font, size))
        a = {**DEFAULTS['ocr'], 'ocr_region': [10, 20, 250, 85], 'confidence': 30.0}
        add(dict(kind='ocr', frame=png(im), args=a), lambda: ocr14.read_screen(im, a)[0])

with tempfile.TemporaryDirectory() as td:
    i, o = Path(td) / 'in.json', Path(td) / 'out.json'; i.write_text(json.dumps(cases, ensure_ascii=False), encoding='utf-8')
    t = time.time(); subprocess.run([*cmd, str(i), str(o)], check=True); took = time.time() - t; got = json.loads(o.read_text(encoding='utf-8'))
bad, kinds = [], {}
for c, (e, tol), g in zip(cases, expected, got):
    k = c['kind']; kinds[k] = kinds.get(k, 0) + 1
    if tol == 'find':
        # 점수가 사실상 같은 두 위치는 어느 쪽이든 맞는 것으로 봄
        ok = abs(e['score'] - g['score']) < 2e-3 and (e['box'] == g['box'] or abs(e['score'] - .9) < 2e-3)
    elif tol and not isinstance(tol, str): ok = abs(e - g) <= tol
    else: ok = e == g
    if not ok: bad.append((k, c, e, g))
print('비교', len(cases), kinds, f'C# {took:.1f}초')
print('실행 비교 중 정상 종료', sum(e[0]['error'] is None for e in expected[:runs]), '/ 오류 종료', sum(e[0]['error'] is not None for e in expected[:runs]))
for k, c, e, g in bad[:6]:
    c = {q: (v if len(str(v)) < 1800 else str(v)[:1800]) for q, v in c.items() if q not in ('frame', 'ref')}
    print('다름', k, json.dumps(c, ensure_ascii=False)[:2200], '\n  Python:', str(e)[:900], '\n  C#    :', str(g)[:900])
print('결과: ' + ('모두 같음' if not bad else f'{len(bad)}건 다름')); sys.exit(bool(bad))
