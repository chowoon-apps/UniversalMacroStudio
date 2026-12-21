from __future__ import annotations
import base64, copy, io, json, queue, threading, time, tkinter as tk
from pathlib import Path
from tkinter import ttk, filedialog, messagebox, simpledialog
from tkinter.scrolledtext import ScrolledText
from PIL import Image, ImageTk
from macro.adb import Adb, find_adb
from macro.coupons import Control, Profile
from macro.progress import Journal
from macro.studio import LABELS,DEFAULTS,FIELDS,convert_profile,journal_key,run_studio
from macro.workflow import image_find
BASE=Path(__file__).resolve().parent.parent; DATA=BASE/'data'; DATA.mkdir(exist_ok=True)

def blank():return {'name':'새 매크로','size':None,'steps':[],'images':{},'list_mode':False,'items':'','limit':1800}
def atomic(path,data):
    path=Path(path);tmp=path.with_suffix('.tmp');tmp.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8');tmp.replace(path)

class Studio:
    def __init__(self,root):
        self.root=root;root.title('Universal Macro Studio v0.6');root.geometry('1300x830');root.minsize(1000,680)
        self.doc=blank();self.q=queue.Queue();self.busy=False;self.ctl=None;self.im=None;self.photo=None;self.geom=None;self.mark=None;self.drag=None;self.preview_pending=False;self.lock=[];self.journal=Journal(DATA/'studio_progress.json');self.path=None
        self.adb=tk.StringVar(value=find_adb());self.serial=tk.StringVar();self.endpoint=tk.StringVar(value='127.0.0.1:16384');self.name=tk.StringVar(value='새 매크로');self.listmode=tk.BooleanVar();self.limit=tk.StringVar(value='1800');self.scale=tk.StringVar(value='1.0');self.live=tk.BooleanVar(value=False);self.status=tk.StringVar(value='대기');self.coords=tk.StringVar(value='화면 좌표: —');self.res=tk.StringVar(value='기준 해상도: —');self.progress=tk.StringVar(value='진행 기록 없음');self.op=tk.StringVar(value=LABELS['click']);self.overlay=tk.BooleanVar(value=True)
        self.build();self.restore();root.after(70,self.poll);root.after(800,self.tick);root.protocol('WM_DELETE_WINDOW',self.close);root.bind('<F8>',lambda e:self.pause());root.bind('<F9>',lambda e:self.stop());root.bind('<F10>',lambda e:self.until() if hasattr(self,'until') else self.safe())
    def btn(self,parent,label,fn,lock=True,**kw):
        w=ttk.Button(parent,text=label,command=fn);w.pack(**kw)
        if lock:self.lock.append(w)
        return w
    def build(self):
        r=self.root;bar=ttk.Frame(r,padding=8);bar.pack(fill='x');ttk.Label(bar,text='Universal Macro Studio  v0.6',font=('Segoe UI',17,'bold')).pack(side='left');ttk.Label(bar,textvariable=self.status).pack(side='right')
        c=ttk.LabelFrame(r,text='ADB 기기 연결',padding=5);c.pack(fill='x',padx=10);row=ttk.Frame(c);row.pack(fill='x');ttk.Label(row,text='ADB 경로').pack(side='left');e=ttk.Entry(row,textvariable=self.adb);e.pack(side='left',fill='x',expand=True,padx=4);self.lock.append(e);self.btn(row,'찾기',self.browse,side='left');self.btn(row,'한글 키보드 설치',self.install,side='left')
        row=ttk.Frame(c);row.pack(fill='x',pady=3);ttk.Entry(row,textvariable=self.endpoint,width=22).pack(side='left');self.btn(row,'수동 연결',lambda:self.discover(True),side='left');self.btn(row,'기기 검색',self.discover,side='left');self.devices=ttk.Combobox(row,textvariable=self.serial,state='readonly',width=26);self.devices.pack(side='left',padx=4);self.lock.append(self.devices);self.btn(row,'화면 캡처',self.capture,side='left');ttk.Label(row,textvariable=self.res).pack(side='right')
        bar=ttk.Frame(r,padding=(10,6));bar.pack(fill='x');ttk.Label(bar,text='매크로 이름').pack(side='left');e=ttk.Entry(bar,textvariable=self.name,width=26);e.pack(side='left');self.lock.append(e)
        for label,fn in [('새 매크로',self.new),('열기',self.load),('저장',self.save),('기존 쿠폰 가져오기',self.migrate),('명령어 합치기',self.append)]:self.btn(bar,label,fn,side='left',padx=2)
        panes=ttk.Panedwindow(r,orient='horizontal');panes.pack(fill='both',expand=True,padx=10);left=ttk.Frame(panes);right=ttk.Frame(panes);panes.add(left,weight=2);panes.add(right,weight=3)
        row=ttk.Frame(left);row.pack(fill='x');ttk.Checkbutton(row,text='실시간 캡처',variable=self.live).pack(side='left');ttk.Checkbutton(row,text='선택 좌표 표시',variable=self.overlay,command=self.render).pack(side='left');ttk.Label(left,textvariable=self.coords).pack(anchor='w');self.canvas=tk.Canvas(left,bg='#222933',highlightthickness=0);self.canvas.pack(fill='both',expand=True);self.canvas.bind('<Configure>',lambda e:self.render());self.canvas.bind('<Motion>',self.motion);self.canvas.bind('<Button-1>',self.main_pick)
        tabs=ttk.Notebook(right);tabs.pack(fill='both',expand=True);f=ttk.Frame(tabs,padding=5);tabs.add(f,text='명령어 편집');img=ttk.Frame(tabs,padding=5);tabs.add(img,text='이미지 관리');ls=ttk.Frame(tabs,padding=5);tabs.add(ls,text='목록 / 실행 설정')
        row=ttk.Frame(f);row.pack(fill='x');self.ops=ttk.Combobox(row,textvariable=self.op,values=[v for k,v in LABELS.items() if k!='result'],state='readonly',width=21);self.ops.pack(side='left');self.ops.bind('<<ComboboxSelected>>',lambda e:self.add());self.lock.append(self.ops);self.btn(row,'추가',self.add,side='left');self.btn(row,'수정',self.edit,side='left');self.btn(row,'삭제',lambda:self.change('delete'),side='left');self.btn(row,'복제',lambda:self.change('copy'),side='left');self.btn(row,'↑',lambda:self.change(-1),side='left');self.btn(row,'↓',lambda:self.change(1),side='left');self.btn(row,'사용/해제',lambda:self.change('toggle'),side='left')
        self.steps=tk.Listbox(f,font=('Segoe UI',10),exportselection=False);self.steps.pack(fill='both',expand=True,pady=5);self.steps.bind('<<ListboxSelect>>',lambda e:self.show_step());self.steps.bind('<Double-1>',lambda e:self.edit());self.detail=tk.StringVar(value='명령어를 선택하거나 추가하세요.');ttk.Label(f,textvariable=self.detail,wraplength=560).pack(fill='x',pady=3);row=ttk.Frame(f);row.pack(fill='x');self.btn(row,'선택 동작 테스트',lambda:self.run('test'),side='left');self.btn(row,'선택부터 실행',lambda:self.run('from'),side='left')
        self.assets=tk.Listbox(img,height=9,exportselection=False);self.assets.pack(fill='both',expand=True);self.assets.bind('<<ListboxSelect>>',lambda e:self.asset_preview());self.assetlabel=ttk.Label(img,text='등록 이미지 미리보기');self.assetlabel.pack(pady=5);row=ttk.Frame(img);row.pack(fill='x');self.btn(row,'화면에서 등록',self.add_asset,side='left');self.btn(row,'인식 테스트 / 정확도',self.test_asset,side='left');self.btn(row,'삭제',self.del_asset,side='left')
        chk=ttk.Checkbutton(ls,text='목록 반복: 한 줄씩 현재항목 변수에 넣어 전체 명령 실행',variable=self.listmode);chk.pack(anchor='w');self.lock.append(chk);ttk.Label(ls,text='문자 입력에서 $현재항목 을 사용하세요. 목록의 중복 줄은 한 번만 처리합니다.').pack(anchor='w');self.items=ScrolledText(ls,height=8);self.items.pack(fill='both',expand=True);self.lock.append(self.items);row=ttk.Frame(ls);row.pack(fill='x');ttk.Label(row,text='최대 실행 초').pack(side='left');e=ttk.Entry(row,textvariable=self.limit,width=8);e.pack(side='left');self.lock.append(e);self.btn(row,'목록 진행 초기화',self.reset,side='left');ttk.Label(ls,textvariable=self.progress,wraplength=550).pack(anchor='w',pady=8)
        bottom=ttk.Frame(r,padding=(10,5));bottom.pack(fill='x');self.start_btn=self.btn(bottom,'시작 / 남은 목록 실행',lambda:self.run('all'),side='left');self.pause_btn=self.btn(bottom,'일시정지',self.pause,False,side='left');self.stop_btn=self.btn(bottom,'정지',self.stop,False,side='left');self.safe_btn=self.btn(bottom,'현재 항목 후 정지',self.safe,False,side='left');ttk.Label(bottom,text='대기시간 배율').pack(side='left',padx=(12,2));self.scale_entry=ttk.Entry(bottom,textvariable=self.scale,width=6);self.scale_entry.pack(side='left');ttk.Label(bottom,text='(일시정지 후 변경 가능)').pack(side='left');self.time_btn=self.btn(bottom,'선택 시간 변경',self.change_time,False,side='left');ttk.Label(bottom,textvariable=self.progress).pack(side='right');self.logbox=ScrolledText(r,height=5,state='disabled',font=('Segoe UI',9));self.logbox.pack(fill='x',padx=10,pady=(0,8));self.set_busy(False)
    def log(self,s):self.logbox.configure(state='normal');self.logbox.insert('end',time.strftime('%H:%M:%S ') + str(s)+'\n');self.logbox.see('end');self.logbox.configure(state='disabled')
    def target(self):return Adb(self.adb.get(),self.serial.get())
    def set_busy(self,b,run=False):
        self.busy=b
        for w in self.lock:w.configure(state='disabled' if b else 'readonly' if w in (self.devices,self.ops) else 'normal')
        for w in (self.pause_btn,self.stop_btn,self.safe_btn):w.configure(state='normal' if run else 'disabled')
        self.time_btn.configure(state='disabled');self.scale_entry.configure(state='disabled' if b else 'normal');self.pause_btn.configure(text='일시정지');self.status.set('실행 중' if run else 'ADB 작업 중' if b else '대기');self.render()
    def task(self,fn,run=False):
        if self.busy:return
        self.set_busy(True,run)
        def worker():
            try:fn()
            except Exception as e:self.q.put(('error',str(e)))
            finally:self.q.put(('done',None))
        threading.Thread(target=worker,daemon=True).start()
    def poll(self):
        while True:
            try:k,v=self.q.get_nowait()
            except queue.Empty:break
            if k=='log':self.log(v)
            elif k=='error':
                self.log('오류: '+v)
                if self.im and self.ctl:
                    folder=DATA/'errors';folder.mkdir(exist_ok=True);self.im.save(folder/(time.strftime('%Y%m%d-%H%M%S')+'.png'))
                messagebox.showerror('오류',v)
            elif k=='done':self.ctl=None;self.set_busy(False)
            elif k=='frame':self.im=v;self.render()
            elif k=='preview':
                self.preview_pending=False
                if v is not None and not self.busy:self.im=v;self.render()
            elif k=='devices':
                rows,p=v;available=[s for s,state in rows if state=='device'];self.devices['values']=available;old=self.serial.get();self.serial.set(p if p in available else old if old in available else available[0] if len(available)==1 else '');self.log(str(rows))
            elif k=='progress':self.progress.set(v)
            elif k=='reconnected':
                self.serial.set(v);self.devices['values']=list(dict.fromkeys([*self.devices['values'],v]));self.log('ADB 재연결 대상: '+v)
        if self.ctl and self.ctl.parked.is_set() and self.pause_btn.cget('text')=='정지 대기':self.pause_btn.configure(text='계속 실행');self.scale_entry.configure(state='normal');self.time_btn.configure(state='normal');self.status.set('일시정지')
        self.root.after(70,self.poll)
    def browse(self):
        p=filedialog.askopenfilename(filetypes=[('ADB','*.exe'),('모든 파일','*')]);
        if p:self.adb.set(p)
    def install(self):
        p=filedialog.askopenfilename(filetypes=[('APK','*.apk')]);
        if p:
            a=self.target();self.task(lambda:self.q.put(('log',a.install_keyboard(p))))
    def discover(self,connect=False):
        try:a=Adb(self.adb.get());ep=self.endpoint.get()
        except Exception as e:messagebox.showerror('ADB',str(e));return
        def work():
            if connect:self.q.put(('log',a.connect(ep)))
            self.q.put(('devices',(a.devices(),ep if connect else None)))
        self.task(work)
    def capture(self):
        try:a=self.target();self.task(lambda:self.q.put(('frame',a.screenshot())))
        except Exception as e:messagebox.showerror('ADB',str(e))
    def tick(self):
        if self.live.get() and not self.busy and not self.preview_pending and self.serial.get():
            try:a=self.target();self.preview_pending=True
            except Exception:a=None
            if a:
                def work():
                    try:im=a.screenshot()
                    except Exception:im=None
                    self.q.put(('preview',im))
                threading.Thread(target=work,daemon=True).start()
        self.root.after(800,self.tick)
    def render(self):
        c=self.canvas;c.delete('all');self.geom=None
        if not self.im:c.create_text(c.winfo_width()/2,c.winfo_height()/2,text='기기 검색 후 화면 캡처를 누르세요.',fill='white');return
        w,h=self.im.size;cw,ch=max(1,c.winfo_width()),max(1,c.winfo_height());s=min(cw/w,ch/h);dw,dh=max(1,round(w*s)),max(1,round(h*s));ox,oy=(cw-dw)//2,(ch-dh)//2;self.photo=ImageTk.PhotoImage(self.im.resize((dw,dh)));c.create_image(ox,oy,image=self.photo,anchor='nw');self.geom=(ox,oy,dw,dh);self.res.set(f'캡처 {w}×{h} / 기준 {self.doc["size"] or "미설정"}')
        if self.mark and self.overlay.get() and not self.busy and (not self.doc['size'] or tuple(self.doc['size'])==self.im.size):
            x,y=self.mark;xx=ox+(x+.5)*dw/w;yy=oy+(y+.5)*dh/h;c.create_oval(xx-7,yy-7,xx+7,yy+7,outline='#7effb1',width=2)
    def pos(self,x,y):
        if not self.geom:return None
        a,b,w,h=self.geom
        if not a<=x<a+w or not b<=y<b+h:return None
        return [int((x-a)*self.im.width/w),int((y-b)*self.im.height/h)]
    def motion(self,e):
        p=self.pos(e.x,e.y);self.coords.set(f'화면 좌표: X {p[0]} / Y {p[1]}' if p else '화면 좌표: —')
    def main_pick(self,e):
        p=self.pos(e.x,e.y)
        if p and not self.busy:self.mark=p;self.render();self.log(f'좌표 선택 {p} (명령 추가 시 자동 입력)')
    def select_image_area(self,mode='point'):
        if not self.im:raise ValueError('먼저 화면 캡처를 누르세요.')
        if self.doc['size'] and tuple(self.doc['size'])!=self.im.size:raise ValueError('기준 해상도와 캡처 해상도가 다릅니다. 기존 좌표를 검증하거나 새 매크로를 만드세요.')
        self.live.set(False);im=self.im.copy();self.selection_image=im;win=tk.Toplevel(self.root);win.title('화면에서 '+('좌표 클릭' if mode=='point' else '영역 드래그'));win.transient(self.root);oldgrab=self.root.grab_current();win.grab_set();s=min(850/im.width, min(700,self.root.winfo_screenheight()-140)/im.height,1);w,h=max(1,int(im.width*s)),max(1,int(im.height*s));pic=ImageTk.PhotoImage(im.resize((w,h)));can=tk.Canvas(win,width=w,height=h,highlightthickness=0);can.pack();can.create_image(0,0,image=pic,anchor='nw');result=[];start=[];rect=[None];info=tk.StringVar(value='클릭 또는 드래그 후 자동 적용');ttk.Label(win,textvariable=info).pack()
        def p(e):return [max(0,min(im.width-1,int(e.x*im.width/w))),max(0,min(im.height-1,int(e.y*im.height/h)))]
        def down(e):
            if mode=='point':result.append(p(e));win.destroy()
            else:start[:]=[e.x,e.y];rect[0]=can.create_rectangle(e.x,e.y,e.x,e.y,outline='#ffdd55',width=2)
        def motion(e):
            info.set(str(p(e)))
            if start and rect[0]:can.coords(rect[0],*start,e.x,e.y)
        def up(e):
            if mode=='point' or not start:return
            a=[max(0,min(im.width-1,int(start[0]*im.width/w))),max(0,min(im.height-1,int(start[1]*im.height/h)))];b=p(e);r=[min(a[0],b[0]),min(a[1],b[1]),max(a[0],b[0]),max(a[1],b[1])]
            if r[2]-r[0]<2 or r[3]-r[1]<2:info.set('영역이 너무 작습니다. 다시 드래그하세요.');start.clear();return
            result.append(r);win.destroy()
        can.bind('<Button-1>',down);can.bind('<Motion>',motion);can.bind('<B1-Motion>',motion);can.bind('<ButtonRelease-1>',up);win.wait_window()
        if oldgrab and oldgrab.winfo_exists():oldgrab.grab_set()
        if result:self.doc['size']=list(im.size);return result[0]
        return None
    def register_asset(self,parent=None):
        r=self.select_image_area('region')
        if not r:return None
        name=simpledialog.askstring('이미지 이름','등록할 이름',parent=parent or self.root)
        if not name:return None
        if name in self.doc['images'] and not messagebox.askyesno('이미지 교체',name+' 이미지를 교체할까요?',parent=parent or self.root):return None
        b=io.BytesIO();self.selection_image.crop((r[0],r[1],r[2]+1,r[3]+1)).save(b,format='PNG');self.doc['images'][name]={'png':base64.b64encode(b.getvalue()).decode(),'threshold':.90};self.refresh();return name
    def add_asset(self):
        if self.busy:return
        try:self.register_asset()
        except Exception as e:messagebox.showerror('이미지',str(e))
    def asset_preview(self):
        sel=self.assets.curselection()
        if not sel:return
        k=list(self.doc['images'])[sel[0]];im=Image.open(io.BytesIO(base64.b64decode(self.doc['images'][k]['png'])));im.thumbnail((350,160));self.assetphoto=ImageTk.PhotoImage(im);self.assetlabel.configure(image=self.assetphoto,text='')
    def test_asset(self):
        if not self.assets.curselection() or not self.im:return
        k=list(self.doc['images'])[self.assets.curselection()[0]];spec=self.doc['images'][k];v=simpledialog.askfloat('인식 정확도','일치율 (%)',initialvalue=spec.get('threshold',.9)*100,minvalue=50,maxvalue=100)
        if v is not None:
            spec['threshold']=v/100;r,s=image_find(self.im,spec);messagebox.showinfo('인식 결과',f'일치율 {s:.1%}\n발견 위치: {r or "미발견"}');self.refresh()
    def del_asset(self):
        if not self.assets.curselection():return
        k=list(self.doc['images'])[self.assets.curselection()[0]]
        if any(s.get('args',{}).get('image')==k for s in self.doc['steps']):messagebox.showwarning('삭제','명령어에서 사용 중인 이미지입니다.');return
        del self.doc['images'][k];self.refresh()
    def dialog(self,op,args=None):
        if op!='result':
            from macro.editor import Editor
            before=set(self.root.winfo_children());oldlive=self.live.get()
            try:return Editor(self,op,args).result
            except Exception as e:
                for w in set(self.root.winfo_children())-before:
                    if isinstance(w,tk.Toplevel):w.destroy()
                self.live.set(oldlive);self.log('설정창 오류: '+str(e));messagebox.showerror('설정창 오류',str(e),parent=self.root);return None
        return self.legacy_dialog(op,args)
    def legacy_dialog(self,op,args=None):
        d=copy.deepcopy(DEFAULTS.get(op,{}));d.update(copy.deepcopy(args or {}));win=tk.Toplevel(self.root);win.title(LABELS[op]);win.transient(self.root);win.grab_set();entries={};out=[];row=0
        if op=='result':ttk.Label(win,text='이전 쿠폰 프로필에서 가져온 결과 판정입니다.\n문구·버튼 이미지가 모두 일치해야 확인을 클릭합니다.').grid(row=row,columnspan=3,padx=10,pady=8);row+=1
        for k,v in d.items():
            if k in ('cases','region'):continue
            ttk.Label(win,text=FIELDS.get(k,k)).grid(row=row,column=0,sticky='w',padx=8,pady=5);var=tk.BooleanVar(value=v) if isinstance(v,bool) else tk.StringVar(value=str(v));entries[k]=(var,v)
            if isinstance(v,bool):ttk.Checkbutton(win,variable=var).grid(row=row,column=1,sticky='w')
            elif k=='image':
                combo=ttk.Combobox(win,textvariable=var,values=list(self.doc['images']),state='readonly',width=28);combo.grid(row=row,column=1,padx=8)
                def reg():
                    try:
                        n=self.register_asset(win)
                        if n:combo['values']=list(self.doc['images']);var_img=entries['image'][0];var_img.set(n)
                    except Exception as e:messagebox.showerror('등록',str(e),parent=win)
                ttk.Button(win,text='화면에서 이미지 등록',command=reg).grid(row=row,column=2,padx=5)
            elif k=='compare':ttk.Combobox(win,textvariable=var,values=['==','!=','>','<'],state='readonly').grid(row=row,column=1)
            else:ttk.Entry(win,textvariable=var,width=28).grid(row=row,column=1,padx=8)
            row+=1
        def pick(keys,mode='point'):
            try:
                p=self.select_image_area(mode)
                if p:
                    if mode=='region':d['region']=p;region_text.set(str(p))
                    else:
                        for k,n in zip(keys,p):entries[k][0].set(str(n))
                        if mode=='point':self.mark=p;self.render()
            except Exception as e:messagebox.showerror('좌표',str(e),parent=win)
        if 'x' in entries:
            if args is None and self.mark:
                entries['x'][0].set(str(self.mark[0]));entries['y'][0].set(str(self.mark[1]))
            ttk.Button(win,text='화면에서 시작 좌표 지정',command=lambda:pick(('x','y'))).grid(row=row,columnspan=3,pady=4);row+=1
            if 'x2' in entries:ttk.Button(win,text='화면에서 끝 좌표 지정',command=lambda:pick(('x2','y2'))).grid(row=row,columnspan=3,pady=4);row+=1
        if op=='click':
            region_text=tk.StringVar(value=str(d.get('region','고정 클릭')));ttk.Label(win,textvariable=region_text).grid(row=row,columnspan=3);row+=1;ttk.Button(win,text='버튼 내부 범위 드래그',command=lambda:pick((), 'region')).grid(row=row,column=0,columnspan=2);ttk.Button(win,text='범위 해제',command=lambda:(d.pop('region',None),region_text.set('고정 클릭'))).grid(row=row,column=2);row+=1
        if op=='text':ttk.Label(win,text='목록의 현재 값: $현재항목 · 한글은 ADBKeyBoard 필요').grid(row=row,columnspan=3,pady=5);row+=1
        def accept():
            try:
                for k,(v,orig) in entries.items():d[k]=bool(v.get()) if isinstance(orig,bool) else float(v.get()) if k in ('delay','seconds','timeout') else int(v.get()) if isinstance(orig,int) else float(v.get()) if isinstance(orig,float) else v.get()
                if 'image' in d and d['image'] not in self.doc['images']:raise ValueError('등록된 이미지를 선택하세요.')
                if op=='result' and not d['cases']:raise ValueError('기존 쿠폰 프로필 가져오기를 사용하거나 일반 이미지 조건 분기를 사용하세요.')
                if 'region' in d:
                    a,b,c,e=d['region'];
                    if not a<=d['x']<=c or not b<=d['y']<=e:raise ValueError('기준 좌표가 클릭 범위 안에 있어야 합니다.')
                if not self.doc['size'] and self.im:self.doc['size']=list(self.im.size)
                out.append(d);win.destroy()
            except Exception as e:messagebox.showerror('설정',str(e),parent=win)
        ttk.Button(win,text='저장',command=accept).grid(row=row,columnspan=3,pady=12);win.wait_window();return out[0] if out else None
    def add(self):
        if self.busy:return
        op=next(k for k,v in LABELS.items() if v==self.op.get());d=self.dialog(op)
        if d is not None:self.doc['steps'].append({'op':op,'args':d});self.refresh(len(self.doc['steps'])-1)
    def edit(self):
        if self.busy or not self.steps.curselection():return
        i=self.steps.curselection()[0];s=self.doc['steps'][i];d=self.dialog(s['op'],s.get('args'))
        if d is not None:s['args']=d;self.refresh(i)
    def change(self,mode):
        if self.busy or not self.steps.curselection():return
        i=self.steps.curselection()[0];steps=self.doc['steps']
        if mode in ('delete','copy',-1,1) and any(s['op'] in ('goto','if','image_branch') for s in steps) and not messagebox.askyesno('분기 번호 확인','순서 변경 후 분기 단계 번호를 직접 검토해야 합니다. 계속할까요?'):return
        if mode=='delete':steps.pop(i);i=min(i,len(steps)-1)
        elif mode=='copy':steps.insert(i+1,copy.deepcopy(steps[i]));i+=1
        elif mode=='toggle':steps[i]['enabled']=not steps[i].get('enabled',True)
        elif 0<=i+mode<len(steps):steps[i],steps[i+mode]=steps[i+mode],steps[i];i+=mode
        self.refresh(i)
    def show_step(self):
        if not self.steps.curselection():return
        s=self.doc['steps'][self.steps.curselection()[0]];a=s.get('args',{});self.detail.set(LABELS[s['op']]+' · '+ ' / '.join(f'{FIELDS.get(k,k)}: {v}' for k,v in a.items() if k!='cases'));self.mark=[a['x'],a['y']] if 'x'in a else None;self.render()
    def refresh(self,i=None):
        self.steps.delete(0,'end')
        for n,s in enumerate(self.doc['steps'],1):
            a=s.get('args',{});summary=', '.join(str(a[k]) for k in ('x','y','image','seconds','value','path') if k in a);self.steps.insert('end',f'{n:02}  {"사용" if s.get("enabled",True) else "해제"}  {LABELS[s["op"]]}  {summary}')
        if i is not None and i>=0:self.steps.selection_set(i);self.show_step()
        self.assets.delete(0,'end')
        for k in self.doc['images']:self.assets.insert('end',k)
        self.render()
    def collect(self):self.doc.update(name=self.name.get(),list_mode=self.listmode.get(),items=self.items.get('1.0','end-1c'),limit=float(self.limit.get()));return self.doc
    def load_doc(self,d):
        d=d.get('doc',d)
        if not isinstance(d.get('steps'),list) or any(s['op'] not in LABELS for s in d['steps']):raise ValueError('지원하지 않는 작업 파일')
        self.doc=blank();self.doc.update(d);self.name.set(self.doc['name']);self.listmode.set(self.doc['list_mode']);self.limit.set(str(self.doc['limit']));self.items.delete('1.0','end');self.items.insert('1.0',self.doc['items']);self.mark=None;self.refresh()
    def new(self):
        if messagebox.askyesno('새 매크로','저장하지 않은 편집 내용을 버리고 새로 만들까요?'):self.path=None;self.load_doc(blank())
    def save(self):
        p=filedialog.asksaveasfilename(defaultextension='.json',initialfile=self.name.get()+'.json',filetypes=[('매크로 파일','*.json')]);
        if p:
            try:atomic(p,self.collect());self.path=p;self.log('매크로 저장 완료 (이미지 포함)')
            except Exception as e:messagebox.showerror('저장',str(e))
    def load(self):
        p=filedialog.askopenfilename(filetypes=[('매크로 파일','*.json')]);
        if p:
            try:self.load_doc(json.loads(Path(p).read_text(encoding='utf-8-sig')));self.path=p
            except Exception as e:messagebox.showerror('열기',str(e))
    def migrate(self):
        p=filedialog.askopenfilename(title='v0.3/0.4 쿠폰 프로필 또는 data/session.json 선택',filetypes=[('JSON','*.json')]);
        if not p:return
        try:
            d=json.loads(Path(p).read_text(encoding='utf-8-sig'));prof=Profile(**d.get('profile',d));prof.size=tuple(prof.size);new=convert_profile(prof);new['items']=d.get('codes','');self.load_doc(new);self.path=None;self.adb.set(d.get('adb',self.adb.get()));self.serial.set(d.get('serial',self.serial.get()));self.endpoint.set(d.get('endpoint',self.endpoint.get()));self.log('쿠폰 매크로 변환 완료. 이전 진행 기록은 이전하지 않습니다. 같은 계정인지 확인하세요.')
        except Exception as e:messagebox.showerror('가져오기',str(e))
    def append(self):
        from macro.workflow import append_workflow
        p=filedialog.askopenfilename(filetypes=[('매크로 파일','*.json')]);
        if not p:return
        try:
            d=json.loads(Path(p).read_text(encoding='utf-8-sig'))
            if d.get('list_mode'):raise ValueError('목록 반복 작업은 독립 실행하세요. 중첩 목록 연결은 아직 지원하지 않습니다.')
            if any(s['op'] not in LABELS for s in d['steps']):raise ValueError('알 수 없는 명령어')
            if self.doc['size'] and tuple(self.doc['size'])!=tuple(d['size']):raise ValueError('해상도가 다릅니다.')
            self.doc['steps'],self.doc['images']=append_workflow(self.doc['steps'],self.doc['images'],d);self.doc['size']=d['size'];self.refresh()
        except Exception as e:messagebox.showerror('연결',str(e))
    def listing(self):return list(dict.fromkeys(x.strip() for x in self.items.get('1.0','end-1c').splitlines() if x.strip()))
    def reset(self):
        if self.busy:return
        if messagebox.askyesno('초기화','이 목록의 실행 기록을 삭제할까요? 새 계정에 사용하세요.'):
            self.journal.reset(journal_key(self.collect(),self.serial.get(),self.listing()));self.progress.set('기록 초기화')
    def run(self,mode):
        if self.busy:return
        try:
            d=copy.deepcopy(self.collect());a=self.target();sel=self.steps.curselection();start=sel[0] if mode in ('from','test','range') and sel else 0
            if not d['steps'] or not d['size']:raise ValueError('명령어와 기준 해상도를 설정하세요.')
            if mode=='range' and len(sel)!=2:raise ValueError('시작과 끝 두 명령어를 선택하세요.')
            if mode not in ('all','range') and len(sel)!=1:raise ValueError('테스트 또는 시작할 명령어 하나를 선택하세요.')
            group=None
            if mode in ('from','range'):
                gid=d['steps'][start].get('group')
                if d.get('groups',{}).get(gid,{}).get('branch_only') or (gid and hasattr(self.steps,'header') and self.steps.header()):group=gid
            if mode=='test' and hasattr(self.steps,'header') and self.steps.header():raise ValueError('개별 명령어를 선택하세요.')
            if mode=='test' and not d['steps'][start].get('enabled',True):raise ValueError('해제된 명령어는 테스트할 수 없습니다.')
            sc=float(self.scale.get());
            if not .1<=sc<=10:raise ValueError('배율은 0.1~10')
            all_items=self.listing() if d['list_mode'] else ['일반 작업'];items=all_items[:];key=journal_key(d,a.serial,all_items);use=d['list_mode'] and mode=='all'
            if not items:raise ValueError('목록을 입력하세요.')
            if use:
                state=self.journal.state(key)
                if state['pending']:
                    if not messagebox.askyesno('미완료 항목',f"{state['pending']} 처리 중 중단되었습니다. 실제 게임 화면을 직접 확인하고 시작 화면으로 복귀했을 때만 재시도하세요."):return
                    self.journal.clear_pending(key)
                items=[x for x in all_items if x not in state['done']]
                if not items:raise ValueError('남은 항목이 없습니다. 새 계정은 기록 초기화를 사용하세요.')
            elif mode!='all':items=items[:1]
            detail=('메인 처음부터' if mode=='all' else f'{start+1}번 명령어'+('만 테스트' if mode=='test' else '부터 실행'))
            if mode in ('until','range'):
                if any(self.steps.mapping[k][0]!='step' for k in self.steps.raw()) or not d['steps'][sel[-1]].get('enabled',True):raise ValueError('사용 중인 개별 명령어를 종료 위치로 선택하세요.')
                detail=f'{start+1}번부터 {sel[-1]+1}번 완료까지 실행 (조건 분기 시 경로 변경 가능)'
                if mode=='range' and group and d['steps'][sel[-1]].get('group')!=group:raise ValueError('같은 분기 그룹 안에서 시작과 끝을 선택하세요.')
            if group:detail+=' (선택 그룹 내부에서만 실행)'
            if mode in ('from','test','range'):detail+='\n이전 명령어의 저장값과 초기 설정은 실행되지 않습니다.'
            if mode!='all' and d['list_mode']:detail+=f'\n목록 첫 항목({items[0]})만 사용하며 진행 기록은 변경하지 않습니다.'
            if not messagebox.askyesno('실행 확인',f'대상: {a.serial}\n{detail}\n작업 {len(items)}개. 올바른 계정 및 화면인지 확인하세요. 결제·계정 삭제는 수동으로만 진행하세요. 실행할까요?'):return
            ctl=Control();ctl.wait_values={'scale':sc};self.ctl=ctl
            if mode in ('until','range'):ctl.stop_after=sel[-1]
            self.persist()
            def begin(x):
                if use:self.journal.begin(key,x)
            def finish(x,out):
                if use:
                    self.journal.finish(key,x,out);done=self.journal.state(key)['done'];counts=' / '.join(f'{k} {list(done.values()).count(k)}' for k in sorted(set(done.values())));self.q.put(('progress',f'{len(done)}/{len(all_items)} 처리 · {counts}'));self.q.put(('log',f'{x}: {out} 기록 저장'))
                else:self.q.put(('progress','작업 '+out))
            initial_serial=a.serial
            def execute():
                def report(s):
                    self.q.put(('log',s))
                    if s=='안드로이드 부팅 및 ADB 캡처 확인' and a.serial!=initial_serial:self.q.put(('reconnected',a.serial))
                run_studio(a,d,items,ctl,report,lambda im:self.q.put(('frame',im)),begin,finish,start,mode=='test',group=group,finish_action=mode=='all')
            self.task(execute,run=True)
        except Exception as e:messagebox.showerror('실행',str(e))
    def pause(self):
        if not self.ctl:return
        if self.ctl.paused.is_set():
            if not self.ctl.parked.is_set():return
            try:
                v=float(self.scale.get());
                if not .1<=v<=10:raise ValueError('배율은 0.1~10')
                self.ctl.wait_values={**self.ctl.wait_values,'scale':v};self.ctl.paused.clear();self.time_btn.configure(state='disabled');self.pause_btn.configure(text='일시정지');self.scale_entry.configure(state='disabled');self.status.set('실행 중')
            except Exception as e:messagebox.showerror('시간',str(e))
        else:self.ctl.paused.set();self.pause_btn.configure(text='정지 대기')
    def change_time(self):
        if not self.ctl or not self.ctl.parked.is_set() or not self.steps.curselection():return
        i=self.steps.curselection()[0];a=self.doc['steps'][i].get('args',{});keys=[k for k in ('seconds','delay','timeout') if k in a]
        if not keys:messagebox.showinfo('시간 변경','대기 또는 검색 시간이 포함된 명령을 선택하세요.');return
        for k in keys:
            v=simpledialog.askfloat('시간 변경',FIELDS[k],initialvalue=float(a[k]),minvalue=0,maxvalue=600)
            if v is not None:a[k]=v;self.ctl.wait_values={**self.ctl.wait_values,(i,k):v}
        self.refresh(i);self.persist();self.log('변경한 시간은 해당 명령의 다음 실행부터 적용됩니다.')
    def stop(self):
        if self.ctl:self.ctl.stop.set();self.log('정지 요청 — 현재 전달된 기기 명령 이후 실행 종료')
    def safe(self):
        if self.ctl:self.ctl.safe_stop.set();self.ctl.paused.clear();self.time_btn.configure(state='disabled');self.scale_entry.configure(state='disabled');self.log('현재 목록 항목 완료 후 정지 요청')
    def persist(self):
        atomic(DATA/'studio_session.json',{'doc':self.collect(),'adb':self.adb.get(),'serial':self.serial.get(),'endpoint':self.endpoint.get(),'scale':self.scale.get()})
    def restore(self):
        try:
            p=DATA/'studio_session.json'
            if p.exists():
                d=json.loads(p.read_text(encoding='utf-8'));self.load_doc(d['doc']);self.adb.set(d['adb']);self.serial.set(d['serial']);self.endpoint.set(d['endpoint']);self.scale.set(d.get('scale','1.0'))
        except Exception as e:self.log('복원 실패: '+str(e))
    def close(self):
        if self.busy:self.stop();messagebox.showinfo('종료','작업 종료 후 다시 닫으세요.');return
        try:self.persist()
        except Exception as e:self.log('저장 오류: '+str(e))
        self.root.destroy()
from macro.project_ui import make_studio
Studio=make_studio(Studio,DATA,blank,atomic)
from macro.ui08 import enhance
Studio=enhance(Studio,blank)
from macro.ui09 import enhance09
Studio=enhance09(Studio)
if __name__=='__main__':
    root=tk.Tk();Studio(root)
    from macro.updater import signal_ready
    root.after(300,lambda:signal_ready(DATA))  # 업데이트 후 새 버전이 정상 시작되었음을 알림
    root.mainloop()
