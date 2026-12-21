"""One-window live command configuration. All Tk work stays on the UI thread."""
import base64, copy, io, json, queue, threading, time, tkinter as tk
from .helptext import HELP
from .windowing import place
from .studio import COMPARE_LABELS, compare_values
from pathlib import Path
from tkinter import ttk, filedialog, messagebox
from tkinter.scrolledtext import ScrolledText
from PIL import Image, ImageTk
from .studio import LABELS, DEFAULTS, FIELDS, click_region, run_studio
from .coupons import Control
from .workflow import image_find

POINTS={'click','double','hold','swipe'}
VISUAL=POINTS|{'image_click','image_wait','image_gone','image_branch','ocr'}

def text_entry(parent, **kwargs):
    # Classic Tk entry on Windows avoids themed entry selection/focus drawing.
    # Do not reposition the cursor or rewrite the variable during typing.
    if parent.tk.call('tk','windowingsystem')=='win32':
        return tk.Entry(parent, background='white', foreground='#24324b', insertbackground='#24324b', relief='solid', borderwidth=1, highlightthickness=1, highlightcolor='#285ebc', highlightbackground='#aeb9ca', **kwargs)
    return ttk.Entry(parent,**kwargs)

def fit(size, canvas):
    w,h=size; cw,ch=canvas; scale=min(cw/w,ch/h)
    dw,dh=max(1,round(w*scale)),max(1,round(h*scale))
    return ((cw-dw)//2,(ch-dh)//2,dw,dh)
def pixel(x,y,geom,size):
    ox,oy,dw,dh=geom; w,h=size
    if not ox<=x<ox+dw or not oy<=y<oy+dh:return None
    return (min(w-1,int((x-ox)*w/dw)),min(h-1,int((y-oy)*h/dh)))
def migrate_range(a):
    if 'region' not in a or 'rx' in a:return a
    x,y=a['x'],a['y']; l,t,r,b=a['region']
    # Preserve old region exactly until user explicitly changes the symmetric range.
    a['rx']=max(0,min(x-l,r-x));a['ry']=max(0,min(y-t,b-y));return a

def resize_box(box,dx,dy,mode,size):
    l,t,r,b=box;w,h=size
    if mode=='move':
        dx=max(-l,min(w-1-r,dx));dy=max(-t,min(h-1-b,dy));return l+dx,t+dy,r+dx,b+dy
    if 'l' in mode:l=max(0,min(r-2,l+dx))
    if 'r' in mode:r=min(w-1,max(l+2,r+dx))
    if 't' in mode:t=max(0,min(b-2,t+dy))
    if 'b' in mode:b=min(h-1,max(t+2,b+dy))
    return l,t,r,b

class Editor:
    def __init__(self,app,op,args):
        self.app=app;self.op=op;self.original=copy.deepcopy(args or {});self.title_value=self.original.pop('_title','');self.d=copy.deepcopy(DEFAULTS.get(op,{}));self.d.update(self.original)
        if op in POINTS-{'swipe'} and 'region' in self.original and 'rx' not in self.original:
            self.d.update(migrate_range(copy.deepcopy(self.original)))
        if op=='swipe':self.d['ms']=float(self.d.get('ms',350))/1000
        if args is None and op in ('if','image_branch'):self.d.update(yes='next',no='next')
        if args is not None and op=='image_click' and 'random_inside' not in args:self.d['random_inside']=False
        self.assets=copy.deepcopy(app.doc['images']);self.capture_name=None;self.im=None;self.geom=None;self.photo=None;self.preview_photo=None;self.drag=None;self.end=None;self.next_point=0;self.q=queue.Queue();self.pending=False;self.testing=False;self.closed=False;self.result=None;self.entries={};self.crop=None;self.crop_source=None;self.crop_initial=None;self.crop_drag=None;self.crop_geom=None;self.testctl=None;self.fresh=False;self.list_text=None
        self.win=tk.Toplevel(app.root);self.win.withdraw();self.win._placed08=True;self.win.title(LABELS[op]);self.win.transient(app.root);self.win.grab_set();self.win.protocol('WM_DELETE_WINDOW',self.close);self.win.bind('<Escape>',lambda e:self.close());self.live=tk.BooleanVar(value=True);self.info=tk.StringVar(value='실시간 캡처 연결 중…');self.cursor=tk.StringVar(value='좌표: —');self.image_name=tk.StringVar(value='');self.threshold=tk.StringVar(value='90');self.match=None;self.match_status=None;self.result_text=tk.StringVar(value='테스트 전');self.action_text=tk.StringVar(value='');self.range_changed=False;self.zoom=tk.StringVar(value='100%');self.generation=0;self.has_start=bool(args);self.has_end=bool(args)
        f=ttk.Frame(self.win,padding=8);f.pack(fill='both',expand=True);left=ttk.Frame(f)
        # Reserve settings width before allocating the preview; scroll settings independently.
        shell=ttk.Frame(f);shell.pack(side='right',fill='y' if op in VISUAL else 'both',expand=op not in VISUAL)
        footer=ttk.Frame(shell);footer.pack(side='bottom',fill='x')
        sc=tk.Canvas(shell,width=380 if op in VISUAL else 460,height=1,highlightthickness=0);sc.pack(side='left',fill='both',expand=True)
        sb=ttk.Scrollbar(shell,orient='vertical',command=sc.yview);sb.pack(side='right',fill='y');sc.configure(yscrollcommand=sb.set)
        right=ttk.Frame(sc,padding=4);rid=sc.create_window((0,0),window=right,anchor='nw');right.columnconfigure(1,weight=1)
        right.bind('<Configure>',lambda e:sc.configure(scrollregion=sc.bbox('all')));sc.bind('<Configure>',lambda e:sc.itemconfigure(rid,width=e.width))
        self.scroll=sc
        if op in VISUAL:
            left.pack(side='left',fill='both',expand=True,padx=(0,10));ttk.Label(left,textvariable=self.info).pack(anchor='w');bar=ttk.Frame(left);bar.pack(fill='x');ttk.Checkbutton(bar,text='실시간 갱신',variable=self.live,command=self.toggle).pack(side='left');ttk.Button(bar,text='한 장 갱신',command=lambda:self.request(True)).pack(side='left');ttk.Label(bar,textvariable=self.cursor).pack(side='right');ttk.Combobox(bar,textvariable=self.zoom,values=['100%','125%','150%','200%'],state='readonly',width=6).pack(side='left');self.zoom.trace_add('write',lambda *a:self.draw());area=ttk.Frame(left);area.pack(fill='both',expand=True);area.rowconfigure(0,weight=1);area.columnconfigure(0,weight=1);self.canvas=tk.Canvas(area,bg='#232832',highlightthickness=0,width=1,height=1);self.canvas.grid(row=0,column=0,sticky='nsew');sx=ttk.Scrollbar(area,orient='horizontal',command=self.canvas.xview);sy=ttk.Scrollbar(area,orient='vertical',command=self.canvas.yview);sx.grid(row=1,column=0,sticky='ew');sy.grid(row=0,column=1,sticky='ns');self.canvas.configure(xscrollcommand=sx.set,yscrollcommand=sy.set);self.canvas.bind('<Configure>',lambda e:self.draw());self.canvas.bind('<Motion>',self.motion);self.canvas.bind('<Button-1>',self.down);self.canvas.bind('<B1-Motion>',self.motion);self.canvas.bind('<ButtonRelease-1>',self.up)
        ttk.Label(right,text=LABELS[op],font=('Segoe UI',14,'bold')).grid(row=0,columnspan=3,sticky='w',pady=(0,8));row=1
        self.titlevar=tk.StringVar(value=self.title_value);ttk.Label(right,text='명령어 이름').grid(row=row,column=0,sticky='w');text_entry(right,textvariable=self.titlevar,width=16).grid(row=row,column=1,sticky='ew');row+=1
        ttk.Label(right,text=HELP.get(op,''),wraplength=330).grid(row=row,columnspan=3,sticky='w',pady=4);row+=1
        if op in POINTS:ttk.Label(right,text='스와이프: 두 번 클릭 또는 한 번 드래그' if op=='swipe' else '화면을 클릭하면 기준 좌표가 입력됩니다.\n가로·세로 0은 고정 클릭입니다.',wraplength=290).grid(row=row,columnspan=3,sticky='w');row+=1
        for k,v in self.d.items():
            if k in ('region','cases','ocr_region'):continue
            var=tk.BooleanVar(value=v) if isinstance(v,bool) else tk.StringVar(value=COMPARE_LABELS.get(v,v) if k=='compare' else str(v));self.entries[k]=(var,v);ttk.Label(right,text=('스와이프 시간 (초)' if k=='ms' and op=='swipe' else FIELDS.get(k,k))).grid(row=row,column=0,sticky='w',pady=4)
            if isinstance(v,bool):ttk.Checkbutton(right,variable=var).grid(row=row,column=1,sticky='w')
            elif k in ('yes','no','target'):
                choices={'다음 명령어':'next',**{m['name']+' · '+g[:6]:'group:'+g for g,m in app.doc.get('groups',{}).items()}}
                self.group_choices=choices
                var.set(next((label for label,code in choices.items() if code==v),str(v)))
                ttk.Combobox(right,textvariable=var,values=list(choices),width=22).grid(row=row,column=1,sticky='ew')
            elif k=='step':
                choices=[f'{i+1:02d} · {s.get("title") or LABELS[s["op"]]}' for i,s in enumerate(app.doc['steps'])]
                if args is None:choices.append(f'{len(app.doc["steps"])+1:02d} · 새 명령어 (현재 추가 중)')
                # Permit forward references by explicit number, validated before execution.
                if 1<=int(v)<=len(choices):var.set(choices[int(v)-1])
                ttk.Combobox(right,textvariable=var,values=choices,width=16).grid(row=row,column=1,sticky='ew')
            elif k=='value' and op in ('text','set'):
                choices={'직접 입력':None,'목록의 현재 항목':'$현재항목',**{'저장값: '+s['args']['name']:'$'+s['args']['name'] for s in app.doc['steps'] if s['op'] in ('set','ocr') and s.get('args',{}).get('name')}}
                text_entry(right,textvariable=var,width=16).grid(row=row,column=1,sticky='ew')
                row+=1;mode=tk.StringVar(value=next((label for label,code in choices.items() if code==v),'직접 입력'))
                combo=ttk.Combobox(right,textvariable=mode,values=list(choices),state='readonly');combo.grid(row=row,column=1,sticky='ew')
                combo.bind('<<ComboboxSelected>>',lambda e,var=var,mode=mode,choices=choices:var.set(choices[mode.get()] or ''))
            elif k=='left' and op=='if':
                choices=['$현재항목']+list(dict.fromkeys('$'+s['args']['name'] for s in app.doc['steps'] if s['op'] in ('set','ocr') and s.get('args',{}).get('name')))
                ttk.Combobox(right,textvariable=var,values=choices,width=16).grid(row=row,column=1,sticky='ew')
            elif k in ('ocr_mode','ocr_language','on_failure'):
                vals={'ocr_mode':['숫자만','문자만','문자와 숫자'],'ocr_language':['한글+영문','영문'],'on_failure':['정지','건너뛰기']}[k];ttk.Combobox(right,textvariable=var,values=vals,state='readonly',width=18).grid(row=row,column=1,sticky='ew')
            elif k in ('image','compare','on_error'):
                values=list(self.assets) if k=='image' else list(COMPARE_LABELS.values()) if k=='compare' else ['중지','건너뛰기'];widget=ttk.Combobox(right,textvariable=var,values=values,state='readonly',width=19);widget.grid(row=row,column=1,sticky='ew');
                if k=='image':self.combo=widget;widget.bind('<<ComboboxSelected>>',lambda e:self.select_asset())
            else:
                text_entry(right,textvariable=var,width=16).grid(row=row,column=1,sticky='ew')
                if k=='path':ttk.Button(right,text='찾기',command=self.pick_file).grid(row=row,column=2)
                if k=='manager':ttk.Button(right,text='찾기',command=lambda:self.pick_manager()).grid(row=row,column=2)
                if k=='package':
                    row+=1;apps=ttk.Frame(right);apps.grid(row=row,columnspan=3,sticky='ew');ttk.Button(apps,text='현재 앱 감지',command=self.current_app).pack(side='left');ttk.Button(apps,text='설치된 앱 선택',command=self.choose_app).pack(side='left')
            if k in ('x','y','x2','y2','rx','ry'):var.trace_add('write',lambda *a,k=k:self.changed(k))
            row+=1
        if op=='swipe':ttk.Button(right,text='시작·끝 다시 지정',command=self.reset_swipe).grid(row=row,columnspan=3,sticky='ew');row+=1
        if op.startswith('image_'):
            ttk.Label(right,text='영역을 다시 드래그하면 현재 이미지가 교체됩니다. 공유 중인 이미지는 별도 복사합니다.',wraplength=290).grid(row=row,columnspan=3,sticky='w');row+=1
            ttk.Label(right,text='이미지 이름').grid(row=row,column=0,sticky='w');text_entry(right,textvariable=self.image_name,width=22).grid(row=row,column=1);row+=1
            ttk.Label(right,text='일치율 (%)').grid(row=row,column=0,sticky='w');text_entry(right,textvariable=self.threshold,width=8).grid(row=row,column=1,sticky='w');row+=1
            self.preview=tk.Canvas(right,width=320,height=155,bg='#e1e6ee',highlightthickness=0);self.preview.grid(row=row,columnspan=3,pady=6,sticky='ew');row+=1
            self.preview.bind('<Configure>',lambda e:self.draw_crop_preview());self.preview.bind('<Button-1>',self.crop_down);self.preview.bind('<B1-Motion>',self.crop_move);self.preview.bind('<ButtonRelease-1>',self.crop_up)
            self.crop_size=tk.StringVar(value='새 캡처 후 테두리 크기 조절');ttk.Label(right,textvariable=self.crop_size,wraplength=320).grid(row=row,columnspan=3,sticky='w');row+=1
            ttk.Button(right,text='영역 초기화',command=self.crop_reset).grid(row=row,columnspan=3,sticky='ew');row+=1
            ttk.Button(right,text='이미지 인식 테스트 (클릭 안 함)',command=self.test_image).grid(row=row,columnspan=3,sticky='ew');row+=1;self.result_label=ttk.Label(right,textvariable=self.result_text,wraplength=300);self.result_label.grid(row=row,columnspan=3,sticky='w');row+=1;self.show_asset();self.threshold.trace_add('write',lambda *a:self.invalidate_test())
        if op=='ocr':
            self.crop=tuple(self.d['ocr_region']) if self.d.get('ocr_region') else None
            self.crop_initial=self.crop
            self.crop_size=tk.StringVar(value='왼쪽 화면에서 인식 영역을 드래그하세요.')
            self.preview=tk.Canvas(right,width=320,height=155,bg='#e1e6ee',highlightthickness=0);self.preview.grid(row=row,columnspan=3,pady=6,sticky='ew');row+=1
            self.preview.bind('<Configure>',lambda e:self.draw_crop_preview());self.preview.bind('<Button-1>',self.crop_down);self.preview.bind('<B1-Motion>',self.crop_move);self.preview.bind('<ButtonRelease-1>',self.crop_up)
            ttk.Label(right,textvariable=self.crop_size,wraplength=320).grid(row=row,columnspan=3,sticky='w');row+=1
            ttk.Button(right,text='영역 초기화',command=self.crop_reset).grid(row=row,columnspan=3,sticky='ew');row+=1
            self.testbtn=ttk.Button(right,text='문자·숫자 인식 테스트 (클릭 안 함)',command=self.test_ocr);self.testbtn.grid(row=row,columnspan=3,sticky='ew');row+=1
            ttk.Label(right,textvariable=self.result_text,wraplength=320).grid(row=row,columnspan=3,sticky='w');row+=1
        if op=='call':ttk.Label(right,text='저장된 JSON을 실행한 뒤 다음 명령으로 복귀합니다.\n파일을 이동하면 경로를 다시 지정하세요.\n최대 중첩 5단계, 1~100회 반복.',wraplength=420).grid(row=row,columnspan=3,sticky='w');row+=1
        if op in POINTS or op=='image_click':self.testbtn=ttk.Button(right,text='실제 동작 테스트',command=self.test_action);self.testbtn.grid(row=row,columnspan=3,sticky='ew',pady=6);row+=1;ttk.Label(right,textvariable=self.action_text,wraplength=300).grid(row=row,columnspan=3,sticky='w');row+=1
        if op=='text':
            ttk.Label(right,text='직접 입력 또는 $변수 · 한글은 ADBKeyBoard 필요',wraplength=300).grid(row=row,columnspan=3);row+=1
            ttk.Button(right,text='목록 순차 입력 설정',command=self.configure_list).grid(row=row,columnspan=3,sticky='ew');row+=1
        if op=='if':
            msg=tk.StringVar(); self.compare_preview=msg
            def update(*_):
                msg.set(f'{self.entries["left"][0].get()} 값이 {self.entries["right"][0].get()} 기준으로 {self.entries["compare"][0].get()} 조건이면 → {self.entries["yes"][0].get()} / 아니면 → {self.entries["no"][0].get()}')
            for k in ('left','right','compare','yes','no'):self.entries[k][0].trace_add('write',update)
            update();ttk.Label(right,textvariable=msg,wraplength=330).grid(row=row,columnspan=3,sticky='w',pady=6);row+=1
            testmsg=tk.StringVar(value='')
            def compare_test():
                try:
                    sample={s['args']['name']:s['args']['value'] for s in app.doc['steps'] if s['op']=='set' and s.get('args',{}).get('name')}
                    def resolve(v):
                        if not v.startswith('$'):return v
                        if v[1:] not in sample or str(sample[v[1:]]).startswith('$'):raise ValueError('실행 중에 정해지는 값입니다. 먼저 직접 숫자 또는 문자로 시험하세요.')
                        return sample[v[1:]]
                    code=next(k for k,v in COMPARE_LABELS.items() if v==self.entries['compare'][0].get());yes=compare_values(resolve(self.entries['left'][0].get()),resolve(self.entries['right'][0].get()),code)
                    testmsg.set('예시 값 비교: '+('조건 만족' if yes else '조건 불만족')+' → '+self.entries['yes' if yes else 'no'][0].get()+' (실제 실행값과 다를 수 있음)')
                except Exception as e:testmsg.set(str(e))
            ttk.Button(right,text='비교 테스트 (실행 안 함)',command=compare_test).grid(row=row,columnspan=3,sticky='ew');row+=1;ttk.Label(right,textvariable=testmsg,wraplength=330).grid(row=row,columnspan=3,sticky='w')
        self.savebtn=ttk.Button(footer,text='저장',command=self.save);self.savebtn.pack(side='left',fill='x',expand=True,pady=5);ttk.Button(footer,text='취소',command=self.close).pack(side='left',fill='x',expand=True,pady=5)
        self.oldlive=app.live.get();app.live.set(False)
        if op in VISUAL:self.request(True);self.win.after(70,self.poll)
        self.win.update_idletasks();self.win.deiconify();self.place_near();self.win.wait_window()
    def toggle(self):
        if self.live.get():self.request(True)
        else:
            self.generation+=1
            if self.im:self.info.set(f'{self.im.width} × {self.im.height} · 화면 고정')
    def request(self,force=False):
        if self.closed or self.pending or self.testing or (not force and not self.live.get()) or self.drag is not None or self.crop_drag is not None:return
        try:a=self.app.target()
        except Exception as e:self.info.set(str(e));return
        self.pending=True;generation=self.generation
        def work():
            try:self.q.put(('frame',(generation,a.screenshot())))
            except Exception as e:self.q.put(('error',(generation,str(e))))
        threading.Thread(target=work,daemon=True).start()
    def poll(self):
        if self.closed:return
        while True:
            try:k,v=self.q.get_nowait()
            except queue.Empty:break
            if k=='ocr_tested':
                self.testing=False;self.testctl=None;self.savebtn.configure(state='normal');self.testbtn.configure(state='normal');self.result_text.set(v);continue
            if k=='tested':
                self.testing=False;self.testctl=None;self.savebtn.configure(state='normal');self.testbtn.configure(state='normal');self.action_text.set(v);self.request(True);continue
            self.pending=False
            generation,v=v
            if generation!=self.generation:continue
            if k=='frame':
                if self.drag is not None or self.crop_drag is not None:continue
                if self.app.doc['size'] and tuple(self.app.doc['size'])!=v.size:self.fresh=False;self.info.set('해상도 변경: 기준 해상도와 다릅니다.');self.live.set(False);continue
                self.im=v;self.fresh=True;
                if self.op=='ocr' and self.crop and not self.crop_drag:self.crop_source=v;self.draw_crop_preview()
                self.match=None;self.match_status=None;self.result_text.set('새 화면 · 테스트 필요');self.info.set(f'{v.width} × {v.height} · '+('실시간 캡처' if self.live.get() else '화면 고정'));self.draw()
            else:self.fresh=False;self.info.set('캡처 실패: '+v);self.live.set(False)
        if self.live.get() and not self.pending and not self.testing and self.drag is None:
            import time
            now=time.monotonic()
            if now-getattr(self,'last',0)>=.45:self.last=now;self.request()
        self.win.after(70,self.poll)
    def changed(self,k):
        if k in ('rx','ry','x','y'):self.range_changed=True
        if k in ('x','y'):self.has_start=True
        if k in ('x2','y2'):self.has_end=True
        self.draw()
    def val(self,k):return int(self.entries[k][0].get())
    def setv(self,k,v):self.entries[k][0].set(str(v))
    def draw(self):
        if not hasattr(self,'canvas') or not self.im:return
        c=self.canvas;c.delete('all');self.geom=fit(self.im.size,(max(1,c.winfo_width()),max(1,c.winfo_height())));ox,oy,dw,dh=self.geom;w,h=self.im.size;z=int(self.zoom.get().rstrip('%'))/100;dw,dh=max(1,round(dw*z)),max(1,round(dh*z));ox=max(0,(c.winfo_width()-dw)//2);oy=max(0,(c.winfo_height()-dh)//2);self.geom=(ox,oy,dw,dh);c.configure(scrollregion=(0,0,max(c.winfo_width(),ox+dw),max(c.winfo_height(),oy+dh)));self.photo=ImageTk.PhotoImage(self.im.resize((dw,dh)));c.create_image(ox,oy,image=self.photo,anchor='nw')
        def p(x,y):return ox+(x+.5)*dw/w,oy+(y+.5)*dh/h
        def mark(x,y,color,label):
            xx,yy=p(x,y);c.create_oval(xx-5,yy-5,xx+5,yy+5,outline=color,width=2);c.create_text(xx+8,yy-10,text=label,anchor='w',fill=color)
        try:
            if self.op in POINTS and self.has_start:
                x,y=self.val('x'),self.val('y');mark(x,y,'#64ffaf','시작' if self.op=='swipe' else '기준')
                if self.op=='swipe':
                    if self.has_end and self.next_point==0:
                        x2,y2=self.val('x2'),self.val('y2');c.create_line(*p(x,y),*p(x2,y2),arrow='last',fill='#ffdf55',width=2);mark(x2,y2,'#ff7777','끝')
                else:
                    rx,ry=self.val('rx'),self.val('ry')
                    if rx or ry:c.create_rectangle(*p(x-rx,y-ry),*p(x+rx,y+ry),outline='#ffdf55',dash=(4,3),width=2)
            if self.drag and self.end:
                if self.op=='swipe':c.create_line(*p(*self.drag),*p(*self.end),arrow='last',fill='#ffdf55',width=2)
                else:c.create_rectangle(*p(*self.drag),*p(*self.end),outline='#ffdf55',width=2)
            if self.crop and (self.op=='ocr' or not self.crop_source or self.im is self.crop_source):c.create_rectangle(*p(*self.crop[:2]),*p(*self.crop[2:]),outline='#ffdf55',width=2)
            if self.match:c.create_rectangle(*p(*self.match[:2]),*p(*self.match[2:]),outline='#64ffaf' if self.match_status else '#ff5959',width=3)
        except (ValueError,KeyError):pass
    def point(self,e):return pixel(self.canvas.canvasx(e.x),self.canvas.canvasy(e.y),self.geom,self.im.size) if self.geom and self.im and self.fresh else None
    def down(self,e):
        p=self.point(e)
        if p is None or self.testing:return
        if self.op in POINTS-{'swipe'}:self.setv('x',p[0]);self.setv('y',p[1]);self.draw();return
        self.drag=p;self.end=p
    def motion(self,e):
        p=self.point(e);self.cursor.set(f'X {p[0]} / Y {p[1]}' if p else '좌표: —')
        if self.drag is not None and p is not None:self.end=p;self.draw()
    def up(self,e):
        if self.drag is None:return
        a=self.drag;b=self.point(e);self.drag=None;self.end=None
        if b is None:self.draw();return
        if self.op=='swipe':
            if a!=b:self.setv('x',a[0]);self.setv('y',a[1]);self.setv('x2',b[0]);self.setv('y2',b[1]);self.next_point=0
            elif self.next_point==0:self.setv('x',a[0]);self.setv('y',a[1]);self.next_point=1
            else:self.setv('x2',b[0]);self.setv('y2',b[1]);self.next_point=0
        else:
            x,y=map(min,zip(a,b));x2,y2=map(max,zip(a,b))
            if x2-x<2 or y2-y<2:self.info.set('이미지 영역이 너무 작습니다.');return
            self.crop=(x,y,x2,y2);self.crop_source=self.im;self.crop_initial=self.crop
            if self.op=='ocr':
                self.live.set(False);self.toggle();self.apply_crop();self.draw();return
            current=self.entries['image'][0].get();requested=self.image_name.get().strip()
            name=self.capture_name if getattr(self,'capture_name',None)==current else None
            if not name:
                if current in self.assets and not self.shared_asset(current):name=current
                elif current in self.assets:name=self.unique_asset()
                elif requested and requested not in self.assets:name=requested
                else:name=self.unique_asset()
            old=self.assets.get(current,{});threshold=old.get('threshold',.9)
            try:
                t=float(self.threshold.get())/100
                if .5<=t<=1:threshold=t
            except (ValueError,TypeError):pass
            buf=io.BytesIO();self.im.crop((x,y,x2+1,y2+1)).save(buf,format='PNG')
            self.assets[name]={'png':base64.b64encode(buf.getvalue()).decode(),'threshold':threshold};self.capture_name=name
            self.combo['values']=list(self.assets);self.setv('image',name);self.show_asset();self.live.set(False);self.toggle()
        self.draw()
    def reset_swipe(self):self.next_point=0;self.setv('x',0);self.setv('y',0);self.setv('x2',0);self.setv('y2',0);self.has_start=False;self.has_end=False;self.draw()
    def show_asset(self):
        self.invalidate_test();name=self.entries['image'][0].get();spec=self.assets.get(name)
        if not spec:
            if hasattr(self,'preview'):self.preview.delete('all');self.preview.create_text(160,70,text='등록 이미지 없음')
            return
        im=Image.open(io.BytesIO(base64.b64decode(spec['png'])));self.result_text.set(f'원본 {im.width} × {im.height}px · 인식 및 클릭 범위 자동 적용');self.image_name.set(name);self.threshold.set(str(round(spec.get('threshold',.9)*100,1)))
        self.draw_crop_preview()
    def draw_crop_preview(self):
        if not hasattr(self,'preview'):return
        c=self.preview;c.delete('all');ocr=getattr(self,'op',None)=='ocr'
        if ocr:
            if not self.crop_source or not self.crop:return
            spec=None
        else:
            name=self.entries['image'][0].get();spec=self.assets.get(name)
            if not spec:return
        w,h=max(160,c.winfo_width()),max(120,c.winfo_height())
        source=getattr(self,'crop_source',None);box=self.crop if source else None
        if source is None or box is None:
            source=Image.open(io.BytesIO(base64.b64decode(spec['png']))).copy();box=(0,0,source.width-1,source.height-1);editable=False
        else:editable=True
        x,y,r,b=box;pad=max(18,round(max(r-x+1,b-y+1)*.4));l,t,rr,bb=max(0,x-pad),max(0,y-pad),min(source.width,r+pad+1),min(source.height,b+pad+1)
        if getattr(self,'crop_drag',None) and self.crop_geom:l,t,rr,bb=self.crop_geom[:4]
        geom=fit((rr-l,bb-t),(w,h));ox,oy,dw,dh=geom;self.crop_geom=(l,t,rr,bb,ox,oy,dw,dh)
        self.preview_photo=ImageTk.PhotoImage(source.crop((l,t,rr,bb)).resize((dw,dh)));c.create_image(ox,oy,image=self.preview_photo,anchor='nw')
        sx,sy=dw/(rr-l),dh/(bb-t);x0,y0=ox+(x-l)*sx,oy+(y-t)*sy;x1,y1=ox+(r+1-l)*sx,oy+(b+1-t)*sy
        c.create_rectangle(x0,y0,x1,y1,outline='#32a0ff',width=2)
        if editable:
            for xx,yy in ((x0,y0),(x1,y0),(x0,y1),(x1,y1),((x0+x1)/2,y0),((x0+x1)/2,y1),(x0,(y0+y1)/2),(x1,(y0+y1)/2)):
                c.create_rectangle(xx-3,yy-3,xx+3,yy+3,fill='white',outline='#285ebc')
        self.crop_size.set(f'{r-x+1} × {b-y+1} px · '+('테두리 조절 / 내부 이동' if editable else '확장하려면 새로 캡처하세요.'))
    def crop_pixel(self,e):
        l,t,r,b,ox,oy,dw,dh=self.crop_geom;return round(l+(e.x-ox)*(r-l)/dw),round(t+(e.y-oy)*(b-t)/dh)
    def crop_down(self,e):
        if self.testing or not self.crop_source or not self.crop_geom:return
        x,y,r,b=self.crop;px,py=self.crop_pixel(e);l,t,rr,bb,ox,oy,dw,dh=self.crop_geom
        sx,sy=dw/(rr-l),dh/(bb-t);dx,dy=6/sx,6/sy
        if not x-dx<=px<=r+1+dx or not y-dy<=py<=b+1+dy:return
        horizontal='l' if abs(px-x)<=dx else 'r' if abs(px-r-1)<=dx else ''
        vertical='t' if abs(py-y)<=dy else 'b' if abs(py-b-1)<=dy else ''
        self.crop_drag=(self.crop,px,py,horizontal+vertical or 'move')
        if getattr(self,'op',None)=='ocr':self.live.set(False);self.toggle()
    def crop_move(self,e):
        if not self.crop_drag:return
        box,px,py,mode=self.crop_drag;nx,ny=self.crop_pixel(e);self.crop=resize_box(box,nx-px,ny-py,mode,self.crop_source.size);self.draw_crop_preview()
    def crop_up(self,e):
        if not self.crop_drag:return
        self.crop_move(e);self.crop_drag=None;self.apply_crop()
    def crop_reset(self):
        if self.crop_source and self.crop_initial:self.crop=self.crop_initial;self.apply_crop()
    def apply_crop(self):
        if getattr(self,'op',None)=='ocr':self.result_text.set('영역 변경 · 테스트 필요');self.draw_crop_preview();self.draw();return
        x,y,r,b=self.crop;name=self.entries['image'][0].get();buf=io.BytesIO();self.crop_source.crop((x,y,r+1,b+1)).save(buf,format='PNG');self.assets[name]['png']=base64.b64encode(buf.getvalue()).decode();self.invalidate_test();self.draw_crop_preview()
    def pick_manager(self):
        p=filedialog.askopenfilename(parent=self.win,filetypes=[('MuMu 관리 도구','*.exe')]);
        if p:self.setv('manager',p)
    def current_app(self):
        try:self.setv('package',self.app.target().foreground_package())
        except Exception as e:messagebox.showerror('현재 앱',str(e),parent=self.win)
    def choose_app(self):
        try:packages=self.app.target().installed_packages()
        except Exception as e:messagebox.showerror('앱 목록',str(e),parent=self.win);return
        w=tk.Toplevel(self.win);w.title('설치된 앱 선택');w.transient(self.win);w.grab_set();lb=tk.Listbox(w,width=48,height=14);lb.pack(fill='both',expand=True)
        for package in packages:lb.insert('end',package)
        def close():w.destroy();self.win.grab_set()
        def apply():
            if lb.curselection():self.setv('package',lb.get(lb.curselection()[0]));close()
        ttk.Button(w,text='선택',command=apply).pack();lb.bind('<Double-1>',lambda e:apply());w.protocol('WM_DELETE_WINDOW',close)

    def unique_asset(self):
        n=1
        while f'이미지_{n}' in self.assets:n+=1
        return f'이미지_{n}'
    def shared_asset(self,name):
        # The edited command owns one reference; a new command owns none.
        app=getattr(self,'app',None)
        if app is None:return False
        refs=sum(s.get('args',{}).get('image')==name for s in app.doc.get('steps',[]))
        return refs>(1 if self.original.get('image')==name else 0)
    def select_asset(self):
        self.capture_name=None;self.crop_source=None;self.crop_initial=None;self.crop=None;self.show_asset()
    def asset_settings(self):
        name=self.entries['image'][0].get();spec=self.assets.get(name)
        if not spec:raise ValueError('이미지를 선택 또는 등록하세요.')
        t=float(self.threshold.get());new=self.image_name.get().strip() or name
        if not 50<=t<=100:raise ValueError('일치율은 50~100%')
        if new!=name or (self.shared_asset(name) and t/100!=spec.get('threshold',.9)):
            if new==name or new in self.assets:new=self.unique_asset()
            self.assets[new]={**spec,'threshold':t/100};self.combo['values']=list(self.assets);self.setv('image',new);self.show_asset();self.capture_name=new;name=new
        else:spec['threshold']=t/100
        return name
    def configure_list(self):
        w=tk.Toplevel(self.win);w.title('목록 순차 입력');w.transient(self.win);w.grab_set();ttk.Label(w,text='한 줄에 하나씩 입력합니다. 목록 모드는 전체 프로젝트 명령을 반복합니다.',wraplength=450).pack(padx=10,pady=6);t=ScrolledText(w,width=56,height=12);t.pack(padx=10,pady=5);t.insert('1.0',self.list_text if self.list_text is not None else self.app.items.get('1.0','end-1c'))
        def close():w.destroy();self.win.grab_set()
        def apply():
            self.list_text='\n'.join(dict.fromkeys(x.strip() for x in t.get('1.0','end-1c').splitlines() if x.strip()));self.setv('value','$현재항목');close()
        ttk.Button(w,text='적용',command=apply).pack(pady=5);w.protocol('WM_DELETE_WINDOW',close)
    def place_near(self):
        place(self.win,self.app.root,1040 if self.op in VISUAL else 500,740 if self.op in VISUAL else min(590,max(300,self.scroll.bbox('all')[3]+65 if self.scroll.bbox('all') else 360)))
    def invalidate_test(self):
        self.match=None;self.match_status=None;self.result_text.set('테스트 전 / 설정 변경');self.draw()
    def test_image(self):
        if self.testing:return
        try:
            name=self.asset_settings();self.live.set(False);self.toggle();a=self.app.target();t=time.monotonic();im=a.screenshot()
            if self.app.doc['size'] and tuple(self.app.doc['size'])!=im.size:raise ValueError('기준 해상도 불일치')
            self.im=im;self.fresh=True;spec=self.assets[name];candidate,score=image_find(im,{**spec,'threshold':-1});self.match_status=bool(candidate and score>=spec.get('threshold',.9));self.match=candidate
            self.result_text.set(f"{'인식 성공' if self.match_status else '인식 실패'} · {score:.1%} / 기준 {spec.get('threshold',.9):.0%} · {time.monotonic()-t:.2f}초");self.result_label.configure(foreground='#16713c' if self.match_status else '#b91c1c');self.draw()
        except Exception as e:self.match=None;self.match_status=None;self.result_text.set('테스트 오류: '+str(e));self.draw()
    def pick_file(self):
        p=filedialog.askopenfilename(parent=self.win,filetypes=[('매크로 JSON','*.json')]);
        if p:self.setv('path',p)
    def values(self):
        d=copy.deepcopy(self.d)
        for k,(v,orig) in self.entries.items():
            raw=v.get()
            if k=='compare':d[k]=next((code for code,label in COMPARE_LABELS.items() if label==raw),raw)
            elif k in ('yes','no','target') and raw in self.group_choices:d[k]=self.group_choices[raw]
            elif k in ('yes','no','step'):
                d[k]=int(str(raw).split('·')[0].strip())
                if d[k]<1:raise ValueError('이동 단계는 1 이상이어야 합니다.')
            else:d[k]=bool(raw) if isinstance(orig,bool) else int(raw) if isinstance(orig,int) else float(raw) if isinstance(orig,float) else raw
        if self.op=='swipe':d['ms']=round(float(d['ms'])*1000)
        if self.op in VISUAL:
            if not self.fresh or not self.im:raise ValueError('현재 기기 화면을 먼저 캡처하세요.')
            if self.op in POINTS:
                if not self.has_start:raise ValueError('화면에서 기준 좌표를 지정하세요.')
                if self.op=='swipe':
                    if not self.has_end:raise ValueError('끝 좌표를 지정하세요.')
                    if self.next_point==1:raise ValueError('끝 좌표를 지정하세요.')
                    if (d['x'],d['y'])==(d['x2'],d['y2']):raise ValueError('시작점과 끝점이 같습니다.')
                    for x,y in [(d['x'],d['y']),(d['x2'],d['y2'])]:
                        if not 0<=x<self.im.width or not 0<=y<self.im.height:raise ValueError('화면 밖 좌표')
                else:
                    if 'region' in self.original and 'rx' not in self.original and not self.range_changed:
                        d.pop('rx',None);d.pop('ry',None)
                    else:d.pop('region',None)
                    click_region(d,self.im.size)
            elif self.op=='ocr':
                from .ocr14 import validate_ocr
                d['ocr_region']=list(self.crop) if self.crop else None;validate_ocr(d,self.im.size)
            else:d['image']=self.asset_settings()
        if self.op=='if' and d['compare'] not in COMPARE_LABELS:raise ValueError('비교 조건을 선택하세요.')
        if self.op=='call':
            p=Path(d['path']);child=json.loads(p.read_text(encoding='utf-8-sig'))
            if not child.get('steps') or not child.get('size'):raise ValueError('저장된 실행 가능한 매크로를 선택하세요.')
            if self.app.doc['size'] and tuple(self.app.doc['size'])!=tuple(child['size']):raise ValueError('기준 해상도 불일치')
            if not 1<=d['repeat']<=100:raise ValueError('실행 횟수 1~100')
            d['path']=str(p.resolve())
        for k in ('delay','seconds','timeout','boot_timeout','restart_delay'):
            if k in d and not 0<=float(d[k])<=600:raise ValueError('시간은 0~600초')
        if 'ms' in d and not 1<=d['ms']<=60000:raise ValueError('누르는 시간 1~60000ms')
        return d
    def test_ocr(self):
        if self.testing or self.pending:return
        try:
            from .ocr14 import read_screen
            d=self.values();a=self.app.target();size=self.im.size
            self.testing=True;self.live.set(False);self.toggle();self.testctl=Control();ctl=self.testctl
            self.savebtn.configure(state='disabled');self.testbtn.configure(state='disabled');self.result_text.set('OCR 인식 중…')
            def work():
                try:
                    im=a.screenshot()
                    if im.size!=size:raise ValueError('해상도가 변경되었습니다.')
                    value,score=read_screen(im,d,ctl.checkpoint);msg=f'인식 결과: {value} · 신뢰도 {score:.1f}%'
                except Exception as e:msg='인식 실패: '+str(e)
                self.q.put(('ocr_tested',msg))
            threading.Thread(target=work,daemon=True).start()
        except Exception as e:self.result_text.set('테스트 실패: '+str(e))
    def test_action(self):
        if self.testing or self.pending:return
        try:
            d=self.values();a=self.app.target()
            if not messagebox.askyesno('실제 클릭 확인','선택 기기에 실제 동작을 실행합니다. 올바른 화면인지 확인했나요?',parent=self.win):return
            self.testing=True;self.action_text.set('실제 동작 테스트 중…');self.live.set(False);self.toggle();self.savebtn.configure(state='disabled');self.testbtn.configure(state='disabled');self.testctl=Control();doc={'name':'테스트','size':list(self.im.size),'steps':[{'op':self.op,'args':d}],'images':copy.deepcopy(self.assets),'limit':60};ctl=self.testctl
            def work():
                try:run_studio(a,doc,['테스트'],ctl,lambda s:None,test=True);msg='테스트 실행 종료 (실제 게임 결과 확인 필요)'
                except Exception as e:msg='테스트 실패: '+str(e)
                self.q.put(('tested',msg))
            threading.Thread(target=work,daemon=True).start()
        except Exception as e:messagebox.showerror('테스트',str(e),parent=self.win)
    def save(self):
        try:
            d=self.values()
            # Only commit the selected asset; abandoned captures or edits stay local.
            selected=d.get('image')
            if selected:
                assets=copy.deepcopy(self.app.doc['images']);assets[selected]=copy.deepcopy(self.assets[selected]);self.app.doc['images']=assets
            if self.op in VISUAL:self.app.doc['size']=list(self.im.size)
            elif self.op=='call' and not self.app.doc['size']:self.app.doc['size']=json.loads(Path(d['path']).read_text(encoding='utf-8-sig'))['size']
            elif not self.app.doc['size'] and self.app.im:self.app.doc['size']=list(self.app.im.size)
            if self.list_text is not None:
                self.app.items.delete('1.0','end');self.app.items.insert('1.0',self.list_text);self.app.listmode.set(True)
            d['_title']=self.titlevar.get().strip();self.result=d;self.close()
        except Exception as e:messagebox.showerror('설정',str(e),parent=self.win)
    def close(self):
        if self.testing:
            self.testctl.stop.set();self.info.set('테스트 정지 요청: 종료 후 다시 닫으세요.');return
        self.closed=True;self.app.live.set(self.oldlive);self.win.destroy()
