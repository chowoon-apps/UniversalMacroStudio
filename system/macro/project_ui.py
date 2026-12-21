import copy, json, queue, threading, uuid, tkinter as tk
from pathlib import Path
from tkinter import ttk, simpledialog, messagebox, filedialog
from tkinter.scrolledtext import ScrolledText
from PIL import Image, ImageGrab
from .organize import group_steps, ungroup, group_indices, rows, subset, move_group
from .ocr_import import extract_lines, recognize
from .helptext import HELP
from .studio import LABELS, run_studio, journal_key
from .coupons import Control

class GroupList(tk.Listbox):
    def __init__(self,*a,**kw):super().__init__(*a,**kw);self.mapping=[]
    def raw(self):return tuple(super().curselection())
    def curselection(self):return tuple(self.mapping[i][1] for i in self.raw() if i<len(self.mapping))
    def selection_set(self,i,last=None):
        for n,(kind,j,g) in enumerate(self.mapping):
            if j==i and (kind=='step' or not any(k=='step' and q==i for k,q,_ in self.mapping)):
                super().selection_set(n);self.see(n);break
    def header(self):
        a=self.raw();return self.mapping[a[0]] if len(a)==1 and self.mapping[a[0]][0]=='group' else None

# subclass preserves the tested v0.6 runner, connections and editor.
def make_studio(Base,DATA,blank,atomic):
    class Studio7(Base):
        def __init__(self,root):
            self.projects={};self.current=None;self.project_var=tk.StringVar();self.project_file=DATA/'projects.json';super().__init__(root)
            self.root.title('Universal Macro Studio v0.7')
        def build(self):
            super().build();r=self.root
            for w in r.pack_slaves()[0].winfo_children():
                if isinstance(w,ttk.Label) and 'v0.6' in str(w.cget('text')):w.configure(text='Universal Macro Studio v0.7')
            old=self.steps;parent=old.master;before=parent.pack_slaves()[2];old.destroy();self.steps=GroupList(parent,font=('Segoe UI',10),exportselection=False,selectmode='extended');self.steps.pack(fill='both',expand=True,pady=5,before=before);self.steps.bind('<<ListboxSelect>>',lambda e:self.show_step());self.steps.bind('<Double-1>',self.on_double);self.steps.bind('<Button-3>',self.on_right);self.steps.bind('<F2>',lambda e:self.rename_step());self.steps.bind('<Control-g>',lambda e:self.make_group());self.steps.bind('<Delete>',lambda e:self.change('delete'))
            gbar=ttk.Frame(parent);gbar.pack(fill='x',before=self.steps)
            for t,f in [('선택 구간 묶기',self.make_group),('그룹 해제',self.remove_group),('접기/펼치기',self.fold),('이름 변경',self.rename_step),('그룹만 실행',self.run_group)]:self.btn(gbar,t,f,side='left',padx=1)
            self.btn(gbar,'그룹 사용/해제',self.toggle_group,side='left',padx=1)
            # Move project selector above existing macro editing area.
            bar=ttk.Frame(r,padding=(10,3));panes=next(w for w in r.pack_slaves() if isinstance(w,ttk.Panedwindow));bar.pack(fill='x',before=panes);ttk.Label(bar,text='최상위 프로젝트').pack(side='left');self.project_box=ttk.Combobox(bar,textvariable=self.project_var,state='readonly',width=28);self.project_box.pack(side='left',padx=5);self.project_box.bind('<<ComboboxSelected>>',lambda e:self.switch_project());self.lock.append(self.project_box)
            for t,f in [('새 프로젝트',self.new_project),('프로젝트 이름 변경',self.rename_project),('프로젝트 저장',self.save_project),('명령어 도움말',self.all_help)]:self.btn(bar,t,f,side='left',padx=2)
            ls=self.items.frame.master;ocr=ttk.Frame(ls);ocr.pack(fill='x',before=self.items.frame);self.btn(ocr,'이미지에서 목록 가져오기',self.ocr_dialog,side='left');self.btn(ocr,'결과 기록 보기',self.results,side='left');self.btn(ocr,'실패 항목 재시도 준비',self.retry,side='left')
            # images are managed in command settings; keep backing widgets for compatibility.
            tabs=parent.master
            for tab in tabs.tabs():
                if tabs.tab(tab,'text')=='이미지 관리':tabs.hide(tab)
        def set_busy(self,b,run=False):
            super().set_busy(b,run)
            if not b:self.group_running=False
            if hasattr(self,'project_box'):self.project_box.configure(state='disabled' if b else 'readonly')
        def refresh(self,i=None):
            self.steps.delete(0,'end');self.steps.mapping=list(rows(self.doc))
            for n,(kind,j,g) in enumerate(self.steps.mapping):
                s=self.doc['steps'][j];a=s.get('args',{})
                if kind=='group':
                    m=self.doc['groups'][g];ids=group_indices(self.doc,g);self.steps.insert('end',f'{"▶" if m.get("collapsed") else "▼"} [{m["name"]}]  {ids[0]+1}~{ids[-1]+1}번');self.steps.itemconfig(n,background='#e3ebf7',foreground='#234267')
                else:
                    summary=', '.join(str(a[k]) for k in ('x','y','image','seconds','value','path') if k in a);title=s.get('title') or LABELS[s['op']];self.steps.insert('end',f'{"    " if g else ""}{j+1:02} {"사용" if s.get("enabled",True) else "해제"} {title}  [{LABELS[s["op"]]}] {summary}')
            if i is not None and 0<=i<len(self.doc['steps']):self.steps.selection_set(i);self.show_step()
            self.assets.delete(0,'end')
            for k in self.doc['images']:self.assets.insert('end',k)
            self.render()
        def selected_group(self):
            sel=self.steps.curselection();return self.doc['steps'][sel[0]].get('group') if sel else None
        def make_group(self):
            if self.busy:return
            ids=self.steps.curselection()
            if not ids:return
            name=simpledialog.askstring('그룹 만들기','그룹 이름',parent=self.root)
            if name:
                try:group_steps(self.doc,ids,name.strip());self.refresh(ids[0]);self.save_project()
                except Exception as e:messagebox.showerror('그룹',str(e))
        def remove_group(self):
            g=self.selected_group()
            if self.busy or not g:return
            i=self.steps.curselection()[0];ungroup(self.doc,g);self.refresh(i);self.save_project()
        def fold(self):
            g=self.selected_group()
            if not g:return
            m=self.doc['groups'][g];m['collapsed']=not m.get('collapsed');self.refresh(group_indices(self.doc,g)[0])
        def rename_step(self):
            if self.busy or not self.steps.curselection():return
            i=self.steps.curselection()[0];s=self.doc['steps'][i];h=self.steps.header();obj=self.doc['groups'][h[2]] if h else s;k='name' if h else 'title';v=simpledialog.askstring('이름 변경','표시 이름',initialvalue=obj.get(k,LABELS[s['op']]),parent=self.root)
            if v is not None:obj[k]=v.strip() or LABELS[s['op']];self.refresh(i);self.save_project()
        def on_double(self,e):
            if self.steps.header():self.fold()
            else:self.edit()
        def on_right(self,e):
            if self.busy or not self.steps.mapping:return
            i=self.steps.nearest(e.y);tk.Listbox.selection_clear(self.steps,0,'end');tk.Listbox.selection_set(self.steps,i)
            if self.steps.header():self.rename_step()
            else:self.edit()
        def add(self):
            if self.busy:return
            op=next(k for k,v in LABELS.items() if v==self.op.get());d=self.dialog(op)
            if d is not None:self.doc['steps'].append({'op':op,'title':d.pop('_title',''),'args':d});self.refresh(len(self.doc['steps'])-1);self.save_project()
        def edit(self):
            if self.busy or not self.steps.curselection():return
            if self.steps.header():self.rename_step();return
            i=self.steps.curselection()[0];s=self.doc['steps'][i];args={**s.get('args',{})}
            if s['op']!='result':args['_title']=s.get('title','')
            d=self.dialog(s['op'],args)
            if d is not None:s['title']=d.pop('_title',s.get('title',''));s['args']=d;self.refresh(i);self.save_project()
        def change(self,mode):
            if self.busy or not self.steps.curselection():return
            if self.steps.header():
                if mode in (-1,1):
                    try:self.refresh(move_group(self.doc,self.steps.header()[2],mode));self.save_project()
                    except Exception as e:messagebox.showerror('그룹 이동',str(e))
                else:messagebox.showinfo('그룹','그룹은 접기/펼치기, 이름 변경, 그룹 사용/해제를 이용하세요.')
                return
            i=self.steps.curselection()[0];s=self.doc['steps'];g=s[i].get('group')
            if mode in (-1,1) and 0<=i+mode<len(s) and g!=s[i+mode].get('group'):messagebox.showinfo('그룹','그룹 경계를 넘기려면 그룹을 먼저 해제하세요.');return
            super().change(mode);self.save_project()
        def toggle_group(self):
            if self.busy:return
            g=self.selected_group()
            if not g:return
            ids=group_indices(self.doc,g);value=not all(self.doc['steps'][i].get('enabled',True) for i in ids)
            for i in ids:self.doc['steps'][i]['enabled']=value
            self.refresh(ids[0]);self.save_project()
        def run_group(self):
            if self.busy:return
            g=self.selected_group()
            if not g:return
            try:
                d=subset(self.collect(),group_indices(self.doc,g));a=self.target();item=self.listing()[0] if self.listmode.get() and self.listing() else '그룹 테스트';ctl=Control();ctl.wait_values={'scale':float(self.scale.get())}
                if not messagebox.askyesno('그룹 실행',f'{self.doc["groups"][g]["name"]}만 실제 실행합니다. 대상 화면을 확인했나요?'):return
                self.group_running=True;self.ctl=ctl;self.task(lambda:run_studio(a,d,[item],ctl,lambda s:self.q.put(('log',s)),lambda im:self.q.put(('frame',im))),run=True)
            except Exception as e:messagebox.showerror('그룹 실행',str(e))
        def change_time(self):
            # Group runs use a temporary subset; avoid applying global indices to it.
            if getattr(self,'group_running',False):return
            super().change_time()
        def save_project(self):
            if not self.current:return
            try:
                self.projects[self.current]=copy.deepcopy(self.collect());data={'current':self.current,'projects':self.projects}
                if self.project_file.exists():
                    old=json.loads(self.project_file.read_text(encoding='utf-8'))
                    if old!=data:atomic(self.project_file.with_suffix('.bak.json'),old)
                atomic(self.project_file,data);self.project_var.set(self.current);self.project_box['values']=list(self.projects)
            except Exception as e:self.log('프로젝트 저장 오류: '+str(e))
        def switch_project(self):
            n=self.project_var.get()
            if self.busy or n==self.current or n not in self.projects:return
            self.save_project();self.current=n;self.load_doc(copy.deepcopy(self.projects[n]));self.project_var.set(n);self.save_project()
        def new_project(self):
            if self.busy:return
            n=simpledialog.askstring('새 프로젝트','게임 또는 프로그램 이름',parent=self.root)
            if not n or not n.strip():return
            n=n.strip()
            if n in self.projects:messagebox.showerror('프로젝트','이미 존재하는 이름');return
            self.save_project();self.current=n;d=blank();d['name']=n;d['project_id']=uuid.uuid4().hex;self.load_doc(d);self.save_project()
        def rename_project(self):
            if not self.current:return
            n=simpledialog.askstring('프로젝트 이름','새 이름',initialvalue=self.current,parent=self.root)
            if not n or not n.strip() or n.strip() in self.projects:return
            self.projects.pop(self.current,None);self.current=n.strip();self.save_project()
        def persist(self):super().persist();self.save_project()
        def restore(self):
            super().restore()
            try:
                if self.project_file.exists():
                    data=json.loads(self.project_file.read_text(encoding='utf-8'));self.projects=data['projects'];self.current=data['current'];self.load_doc(copy.deepcopy(self.projects[self.current]))
                else:self.current=self.name.get();self.doc.setdefault('project_id',uuid.uuid4().hex)
                self.save_project()
            except Exception as e:self.log('프로젝트 복원 오류: '+str(e))
        def load_doc(self,d):
            super().load_doc(d);self.doc.setdefault('project_id',uuid.uuid4().hex)
        def load(self):super().load();self.save_project()
        def migrate(self):super().migrate();self.save_project()
        def append(self):super().append();self.save_project()
        def new(self):self.new_project()
        def all_help(self):
            w=tk.Toplevel(self.root);w.title('명령어 사용법');w.transient(self.root);t=ScrolledText(w,width=70,height=24,wrap='word');t.pack(fill='both',expand=True);t.insert('end','\n\n'.join(LABELS[k]+'\n'+v for k,v in HELP.items()));t.configure(state='disabled')
        def results(self):
            try:state=self.journal.state(journal_key(self.collect(),self.serial.get(),self.listing()));w=tk.Toplevel(self.root);w.title('목록 실행 결과');w.transient(self.root);t=ScrolledText(w,width=65,height=20);t.pack(fill='both',expand=True)
            except Exception as e:messagebox.showerror('기록',str(e));return
            for item in self.listing():t.insert('end',f'{item} : {state["done"].get(item,"처리 중" if state["pending"]==item else "미처리")}\n')
            t.configure(state='disabled')
        def retry(self):
            if self.busy:return
            key=journal_key(self.collect(),self.serial.get(),self.listing());state=self.journal.state(key);failed=[x for x,v in state['done'].items() if any(k in v for k in ('실패','무효','유효하지','오류'))]
            if not failed:messagebox.showinfo('재시도','실패로 기록된 항목이 없습니다.');return
            if messagebox.askyesno('실패 재시도','실패 항목 기록만 지웁니다. 다음 실행에서 실패 및 미처리 항목을 실행합니다. 성공·중복은 유지합니다.'):
                with self.journal.lock:
                    data=self.journal.read()
                    for x in failed:data[key]['done'].pop(x,None)
                    self.journal.write(data)
                self.log('실패 항목 재시도 준비 완료')
        def ocr_dialog(self):
            w=tk.Toplevel(self.root);w.title('이미지에서 문자 목록 가져오기');w.transient(self.root);w.grab_set();mode=tk.StringVar(value='colon');status=tk.StringVar(value='이미지를 선택하거나 Win+Shift+S로 캡처 후 붙여넣으세요.');q=queue.Queue();active=[False]
            ttk.Label(w,textvariable=status,wraplength=520).pack(fill='x',padx=10,pady=5);r=ttk.Frame(w);r.pack(fill='x',padx=10);ttk.Radiobutton(r,text='콜론 앞 쿠폰 코드',variable=mode,value='colon').pack(side='left');ttk.Radiobutton(r,text='전체 줄',variable=mode,value='all').pack(side='left');t=ScrolledText(w,width=66,height=18);t.pack(fill='both',expand=True,padx=10,pady=5)
            def start(im):
                if active[0]:return
                active[0]=True;status.set('문자 인식 중…');m=mode.get()
                def worker():
                    try:q.put((True,extract_lines(recognize(im),m)))
                    except Exception as e:q.put((False,str(e)))
                threading.Thread(target=worker,daemon=True).start()
            def file():
                p=filedialog.askopenfilename(parent=w,filetypes=[('이미지','*.png *.jpg *.jpeg *.bmp *.webp')])
                if p:
                    try:
                        with Image.open(p) as im:start(im.copy())
                    except Exception as e:status.set(str(e))
            def paste():
                try:
                    im=ImageGrab.grabclipboard()
                    if isinstance(im,Image.Image):start(im)
                    elif isinstance(im,list) and im:
                        with Image.open(im[0]) as f:start(f.copy())
                    else:status.set('클립보드에 이미지가 없습니다.')
                except Exception as e:status.set(str(e))
            def poll():
                try:
                    ok,v=q.get_nowait();active[0]=False
                    if ok:t.insert('end','\n'.join(v)+'\n');status.set(f'{len(v)}줄 추출 · 오인식 여부를 수정 후 적용하세요.')
                    else:status.set(v)
                except queue.Empty:pass
                w.after(100,poll)
            def apply():
                if active[0]:return
                old=self.items.get('1.0','end-1c');lines=list(dict.fromkeys(x.strip() for x in (old+'\n'+t.get('1.0','end-1c')).splitlines() if x.strip()));self.items.delete('1.0','end');self.items.insert('1.0','\n'.join(lines));self.listmode.set(True);self.save_project();w.destroy()
            r=ttk.Frame(w);r.pack(fill='x',padx=10,pady=5);ttk.Button(r,text='이미지 파일',command=file).pack(side='left');ttk.Button(r,text='캡처 붙여넣기',command=paste).pack(side='left');ttk.Button(r,text='검토 후 목록 추가',command=apply).pack(side='right');w.after(100,poll)
    return Studio7
