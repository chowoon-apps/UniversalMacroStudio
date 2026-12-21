import copy, json, uuid, tkinter as tk
from tkinter import ttk, messagebox, simpledialog
from .organize import relocate, group_indices
from .studio import LABELS
from .v09core import validate, used_images
from .style11 import apply, Hints
from .version import VERSION

def enhance09(Base):
    class Studio9(Base):
        def __init__(self,root):
            self.view='main';self.active_branch=None;self.results09={}
            root.option_add('*Font',('맑은 고딕',10))
            style=ttk.Style(root);style.theme_use('clam')
            style.configure('.',background='#f3f5fa',foreground='#24324b',font=('맑은 고딕',10))
            style.configure('TButton',padding=(9,6),background='#e6ecf8',borderwidth=0)
            style.map('TButton',background=[('active','#d3dff5')])
            apply(root,style);self.hints=Hints(root)
            super().__init__(root);root.title('Universal Macro Studio v'+VERSION)
            for w in root.pack_slaves()[0].winfo_children():
                if isinstance(w,ttk.Label) and 'Universal Macro' in str(w.cget('text')):w.configure(text='Universal Macro Studio  '+VERSION)
            root.after(100,self.debug_tick)
        def build(self):
            super().build();parent=self.steps.master;tabs=parent.master
            tabs.tab(parent,text='명령어 편집')
            self.outer_tabs=tabs;self.image_tab=self.assets.master
            tabs.tab(self.items.frame.master,text='실행 설정')
            toolbar=self.ops.master
            self.ops.unbind('<<ComboboxSelected>>')  # choose a command, then explicitly add
            for w in toolbar.winfo_children():
                if isinstance(w,ttk.Button):
                    label=w.cget('text')
                    if label=='추가':w.configure(style='Accent.TButton');self.hints.add(w,'선택한 종류의 명령어를 추가합니다.')
                    elif label=='되돌리기':self.hints.add(w,'마지막 편집 취소 (Ctrl+Z)')
                    elif label=='다시 실행':w.configure(text='되돌리기 취소');self.hints.add(w,'취소한 편집을 복원합니다 (Ctrl+Y). 매크로를 실행하지 않습니다.')
            self.hints.add(self.ops,'명령어 종류를 선택하고 추가를 누르세요.')
            self.tools_btn=self.btn(toolbar,'도구 ▾',self.tools_menu,False,side='left',padx=(5,0));self.hints.add(self.tools_btn,'설정 검사, 한 단계 실행, 이미지 관리 등')
            inner=ttk.Notebook(parent);inner.pack(fill='both',expand=True,before=self.steps)
            main=ttk.Frame(inner);branch=ttk.Frame(inner);inner.add(main,text='메인 명령어');inner.add(branch,text='분기 작업')
            self.branch_placeholder=branch;self.main_tab=main;self.tabs09=inner
            self.branch_row=ttk.Frame(branch,padding=(3,4));self.branch_row.pack(fill='x')
            ttk.Label(self.branch_row,text='분기 그룹').pack(side='left',padx=(0,5))
            self.branch_var=tk.StringVar();self.branch_box=ttk.Combobox(self.branch_row,textvariable=self.branch_var,state='readonly',width=19);self.branch_box.pack(side='left',fill='x',expand=True);self.branch_box.bind('<<ComboboxSelected>>',self.choose_branch)
            self.new_branch_btn=self.btn(self.branch_row,'분기 그룹 추가',self.new_branch,side='left',padx=(5,0));self.hints.add(self.new_branch_btn,'조건에 따라 호출할 별도 작업 그룹을 만듭니다.')
            self.hints.add(self.branch_box,'편집할 분기 그룹을 선택합니다.')
            self.steps.pack_forget();self.steps.pack(in_=main,fill='both',expand=True)
            inner.bind('<<NotebookTabChanged>>',self.change_tab)
            tabs.bind('<<NotebookTabChanged>>',self.outer_changed,add='+')
            self.steps.configure(bg='#ffffff',selectbackground='#3b66c4',selectforeground='white',borderwidth=0,highlightthickness=1,highlightbackground='#d8e0ed',font=('맑은 고딕',11))
            row=ttk.Frame(parent);row.pack(fill='x');self.debug_var=tk.StringVar(value='실행 전 · 저장값 없음');ttk.Label(row,textvariable=self.debug_var,wraplength=600).pack(anchor='w')
            self.follow=tk.BooleanVar(value=True);ttk.Checkbutton(row,text='실행 위치 따라가기',variable=self.follow).pack(anchor='w')
            self.btn(self.assets.master,'미사용 이미지 정리',self.clean_images,side='bottom')
            self.steps.bind('<Control-Shift-G>',lambda e:self.extract_selected())
            self.drop_line=tk.Frame(self.steps,bg='#3977ed',height=2)
            self.start_btn.configure(text='처음부터 실행',style='Accent.TButton')
            self.from_btn=self.btn(self.start_btn.master,'선택 위치부터 실행',lambda:self.run('from'),side='left',after=self.start_btn,padx=(4,0))
            self.hints.add(self.from_btn,'선택한 명령어부터 실행합니다. 목록 반복에서는 첫 항목만 테스트하며 진행 기록을 변경하지 않습니다.')
            self.hints.add(self.start_btn,'메인 명령어 처음부터 실행합니다. 목록 반복은 남은 항목을 처리합니다.')
            self.safe_btn.destroy();self.safe_btn=self.btn(self.items.frame.master,'현재 목록 항목 완료 후 정지',self.safe,False,side='bottom',anchor='w',pady=4);self.safe_btn.configure(state='disabled')
            self.until_btn=self.btn(self.start_btn.master,'선택 위치까지 실행',self.until,False,side='left',after=self.from_btn,padx=(4,0));self.hints.add(self.until_btn,'실행 전: 처음부터 선택한 명령어 완료까지 실행. 실행 중: 선택한 명령어 완료 후 정지 예약.')
            self.hints.add(self.stop_btn,'실행을 완전히 종료합니다. 게임 또는 앱플레이어는 종료하지 않습니다.')
            self.root.bind('<F10>',lambda e:self.until())
            self.stop_notice=tk.StringVar(value='');ttk.Label(parent,textvariable=self.stop_notice,foreground='#a23b3b').pack(anchor='w')
            self.finish_mode=tk.StringVar(value='아무것도 하지 않음');self.finish_package=tk.StringVar(value='');settings=self.items.frame.master
            finish=ttk.LabelFrame(settings,text='전체 정상 완료 후 동작',padding=4);finish.pack(fill='x',before=self.safe_btn)
            cb=ttk.Combobox(finish,textvariable=self.finish_mode,state='readonly',values=['아무것도 하지 않음','게임 종료','게임 재실행'],width=22);cb.pack(side='left');self.lock.append(cb)
            entry=ttk.Entry(finish,textvariable=self.finish_package,width=22);entry.pack(side='left',fill='x',expand=True);self.lock.append(entry)
            self.btn(finish,'현재 앱 감지',self.detect_finish_app,side='left')
            self.finish_box=cb
            
            for w in self.project_box.master.winfo_children():
                if isinstance(w,ttk.Button) and w.cget('text')=='프로젝트 저장':
                    w.configure(text='저장');self.hints.add(w,'편집은 자동 저장됩니다. 목록·실행 설정 변경을 즉시 저장하려면 누르세요.')

        def outer_changed(self,e=None):
            if self.outer_tabs.select()!=str(self.image_tab):self.outer_tabs.hide(self.image_tab)
        def open_images(self):
            if self.busy:return
            self.outer_tabs.add(self.image_tab);self.outer_tabs.select(self.image_tab)
        def tools_menu(self):
            m=tk.Menu(self.root,tearoff=False);idle=not self.busy;sel=bool(self.steps.raw());parked=bool(self.ctl and self.ctl.parked.is_set())
            m.add_command(label='이미지 관리',command=self.open_images,state='normal' if idle else 'disabled')
            m.add_command(label='정지 예약 취소',command=self.cancel_stop,state='normal' if self.ctl and self.ctl.stop_after is not None else 'disabled')
            m.add_separator();m.add_command(label='설정 오류 검사',command=self.check,state='normal' if idle else 'disabled')
            m.add_command(label='자동 일시정지 지정/해제',command=self.breakpoint,state='normal' if idle and sel else 'disabled')
            m.add_command(label='한 단계 실행' if parked else '선택 명령어 테스트',command=self.next_step,state='normal' if parked or (idle and sel and not self.steps.header()) else 'disabled')
            m.add_separator();m.add_command(label='업데이트 확인',command=self.check_update,state='normal' if idle else 'disabled')
            try:m.tk_popup(self.tools_btn.winfo_rootx(),self.tools_btn.winfo_rooty()+self.tools_btn.winfo_height())
            finally:m.grab_release()
        def set_busy(self,b,run=False):
            super().set_busy(b,run)
            if hasattr(self,'branch_box'):self.branch_box.configure(state='readonly')
            if hasattr(self,'finish_box'):self.finish_box.configure(state='disabled' if b else 'readonly')
            if hasattr(self,'until_btn'):self.until_btn.configure(state='normal' if run or not b else 'disabled',text='선택 위치에서 정지' if run else '선택 위치까지 실행')
            if hasattr(self,'stop_notice'):
                if not b:self.stop_notice.set('')
                elif run and self.ctl and self.ctl.stop_after is not None:self.stop_notice.set(f'{self.ctl.stop_after+1}번 완료 후 정지 예정')

        def until(self):
            if not self.busy:self.run('until');return
            if not self.ctl:return
            ids=self.selected_ids()
            if len(ids)!=1 or self.steps.header() or not self.doc['steps'][ids[0]].get('enabled',True):messagebox.showinfo('정지 위치','사용 중인 개별 명령어 하나를 선택하세요.',parent=self.root);return
            self.ctl.stop_after=ids[0];self.follow.set(False);self.stop_notice.set(f'{ids[0]+1}번 완료 후 정지 예정');self.log(self.stop_notice.get());self.refresh(ids[0])
        def check_update(self):
            from .update_ui import check
            check(self)
        def cancel_stop(self):
            if self.ctl:self.ctl.stop_after=None;self.stop_notice.set('정지 예약 취소');self.refresh()
        def change_tab(self,e=None):
            selected=self.tabs09.select()
            view='branch' if selected==str(self.branch_placeholder) else 'main'
            selection=self.steps.curselection() if view==self.view else ()
            self.view=view
            self.steps.pack_forget();self.steps.pack(in_=self.root.nametowidget(selected),fill='both',expand=True)
            self.steps.lift()
            self.refresh(selection[0] if selection else None)
        def choose_branch(self,e=None):
            value=self.branch_var.get();self.active_branch=self.branch_map.get(value)
            self.view='branch';self.refresh()
        def refresh(self,i=None):
            super().refresh(i)
            if not hasattr(self,'branch_box'):return
            self.branch_map={m['name']+' · '+g[:6]:g for g,m in self.doc.get('groups',{}).items() if m.get('branch_only')}
            self.branch_box['values']=list(self.branch_map)
            if self.view=='branch' and (not self.active_branch or self.active_branch not in self.branch_map.values()):self.active_branch=next((g for g in self.branch_map.values() if g),None)
            self.branch_var.set(next((n for n,g in self.branch_map.items() if g==self.active_branch),'그룹을 추가하세요') if self.view=='branch' else '')
            mapping=self.steps.mapping[:];kept=[]
            for n,(kind,j,g) in reversed(list(enumerate(mapping))):
                branch=self.doc.get('groups',{}).get(g,{}).get('branch_only',False)
                if (self.view=='main' and branch) or (self.view=='branch' and (not self.active_branch or g!=self.active_branch)):self.steps.delete(n)
                else:kept.append((kind,j,g))
            self.steps.mapping=list(reversed(kept))
            for n,(kind,j,g) in enumerate(self.steps.mapping):
                state=self.results09.get(j)
                if state:self.steps.itemconfig(n,background='#d7efe5' if state=='완료' else '#f9d9df' if state=='실패' else '#fff0bc')
                if self.doc['steps'][j].get('breakpoint'):self.steps.itemconfig(n,foreground='#b53b5c')
                if kind=='step' and self.ctl and self.ctl.stop_after==j:self.steps.itemconfig(n,foreground='#a12535',background='#ffe1e1')
            tk.Listbox.selection_clear(self.steps,0,'end')
            if i is not None:self.steps.selection_set(i);self.show_step()
            if not self.steps.curselection() and not self.busy:self.detail.set('명령어를 선택하거나 추가하세요.')
        def load_doc(self,d):
            self.results09.clear();self.active_branch=None;self.view='main'
            super().load_doc(d)
            if hasattr(self,'tabs09'):self.tabs09.select(self.main_tab)
            if hasattr(self,'finish_mode'):self.finish_mode.set(d.get('finish_mode','아무것도 하지 않음'));self.finish_package.set(d.get('finish_package',''))
        def collect(self):
            d=super().collect()
            if hasattr(self,'finish_mode'):d.update(finish_mode=self.finish_mode.get(),finish_package=self.finish_package.get().strip())
            return d
        def detect_finish_app(self):
            try:self.finish_package.set(self.target().foreground_package())
            except Exception as e:messagebox.showerror('현재 앱 감지',str(e),parent=self.root)
        def new_branch(self):
            if self.busy:return
            name=simpledialog.askstring('새 분기 그룹','그룹 이름',parent=self.root)
            if not name or not name.strip():return
            self.snapshot();g=uuid.uuid4().hex;self.doc.setdefault('groups',{})[g]={'name':name.strip(),'branch_only':True,'collapsed':False};self.active_branch=g;self.view='branch';self.tabs09.select(self.branch_placeholder);self.refresh();self.save_project()
        def add(self):
            if self.busy:return
            if self.view=='branch' and not self.active_branch:
                self.new_branch()
                if not self.active_branch:return
            before=len(self.doc['steps']);super().add()
            if self.view=='branch' and len(self.doc['steps'])>before:
                ids=group_indices(self.doc,self.active_branch);boundary=ids[-1]+1 if ids else before
                pos=relocate(self.doc,[before],boundary,self.active_branch);self.refresh(pos);self.save_project()
        def extract_selected(self):
            if self.busy:return
            ids=[i for i in self.selected_ids() if self.doc['steps'][i].get('group')]
            if not ids or self.steps.header():return
            try:
                before=copy.deepcopy(self.collect());pos=relocate(self.doc,ids,len(self.doc['steps']),None)
                self.undo_stack.append(before);self.redo_stack.clear();self.view='main';self.active_branch=None;self.tabs09.select(self.main_tab);self.refresh(pos);self.save_project()
            except Exception as e:messagebox.showerror('그룹에서 꺼내기',str(e),parent=self.root)
        def mouse_up(self,e):
            self.drop_line.place_forget()
            d=self.drag_state
            if d and not self.busy and abs(e.y-d[1])+abs(e.x-d[0])>=7:
                last=self.steps.bbox(self.steps.size()-1) if self.steps.size() else None
                if e.x<45 or (last and e.y>last[1]+last[3]):
                    self.drag_state=None;self.steps.configure(cursor='');self.snapshot();pos=relocate(self.doc,d[2],len(self.doc['steps']),None,d[3]);self.view='main';self.active_branch=None;self.tabs09.select(self.main_tab);self.refresh(pos);self.save_project();return 'break'
            return super().mouse_up(e)
        def mouse_drag(self,e):
            result=super().mouse_drag(e)
            if self.drag_state and self.steps.size():
                b=self.steps.bbox(self.steps.nearest(e.y))
                if b:self.drop_line.place(x=0,y=b[1] if e.y<b[1]+b[3]/2 else b[1]+b[3],relwidth=1,height=2);self.drop_line.lift()
            return result
        def breakpoint(self):
            if self.busy or not self.selected_ids():return
            ids=self.selected_ids();self.snapshot()
            for i in ids:self.doc['steps'][i]['breakpoint']=not self.doc['steps'][i].get('breakpoint',False)
            self.refresh(ids[0]);self.save_project()
        def next_step(self):
            if self.ctl and self.ctl.parked.is_set():self.ctl.single_step=True;self.ctl.paused.clear();self.pause_btn.configure(text='일시정지')
            elif not self.busy:self.run('test')
        def check(self):
            try:validate(self.collect());messagebox.showinfo('설정 검사','그룹 연결·이미지 참조·시간 범위 검사 통과. 실제 화면 및 ADB 연결은 실행 시 확인합니다.')
            except Exception as e:messagebox.showerror('설정 검사',str(e))
        def run(self,mode):
            if self.busy:return
            self.results09.clear()
            try:validate(self.collect())
            except Exception as e:messagebox.showerror('실행 전 검사',str(e));return
            super().run(mode)
        def run_group(self):
            if self.busy:return
            g=self.selected_group() or self.active_branch
            if not g:return
            try:
                from .studio import run_studio
                from .coupons import Control
                d=copy.deepcopy(self.collect());validate(d);a=self.target();ctl=Control();ctl.wait_values={'scale':float(self.scale.get())}
                if not messagebox.askyesno('그룹 실행','선택한 그룹을 실제 기기에서 실행할까요?',parent=self.root):return
                self.ctl=ctl;self.group_running=True
                self.task(lambda:run_studio(a,d,['그룹 테스트'],ctl,lambda s:self.q.put(('log',s)),lambda im:self.q.put(('frame',im)),group=g),run=True)
            except Exception as e:messagebox.showerror('그룹 실행',str(e))
        def clean_images(self):
            if self.busy:return
            unused=set(self.doc['images'])-used_images(self.doc)
            if unused and messagebox.askyesno('이미지 정리','사용하지 않는 이미지 '+str(len(unused))+'개를 정리할까요? 되돌리기가 가능합니다.'):
                self.snapshot()
                for k in unused:del self.doc['images'][k]
                self.refresh();self.save_project()
            elif not unused:messagebox.showinfo('이미지 정리','미사용 이미지가 없습니다.')
        def log(self,s):
            if isinstance(s,str) and s.startswith('@@'):
                event=json.loads(s[2:]);i=event['index'];self.results09[i]=event['state'];self.debug_var.set(f'{i+1}단계 · {event["state"]} · 저장값: '+json.dumps(event['values'],ensure_ascii=False))
                if self.follow.get() and i<len(self.doc['steps']):
                    g=self.doc['steps'][i].get('group');self.active_branch=g if self.doc.get('groups',{}).get(g,{}).get('branch_only') else None;self.view='branch' if self.active_branch else 'main'
                    self.tabs09.select(self.branch_placeholder if self.active_branch else self.main_tab)
                    if g:self.doc['groups'][g]['collapsed']=False
                    self.refresh(i)
                    for n,(kind,j,_) in enumerate(self.steps.mapping):
                        if kind=='step' and j==i:self.steps.itemconfig(n,background='#d7efe5' if event['state']=='완료' else '#f9d9df' if event['state']=='실패' else '#fff0bc')
                return
            super().log(s)
        def debug_tick(self):
            if self.ctl and self.ctl.parked.is_set():self.pause_btn.configure(text='계속 실행');self.scale_entry.configure(state='normal');self.time_btn.configure(state='normal');self.status.set('일시정지 · 한 단계 또는 계속 실행')
            self.root.after(100,self.debug_tick)
    return Studio9
