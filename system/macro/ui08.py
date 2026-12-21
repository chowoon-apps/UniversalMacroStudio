"""Compact project editor: checkbox rows, context menus and transactional drag/drop."""
import copy,json,uuid,tkinter as tk
from pathlib import Path
from tkinter import ttk,messagebox,filedialog
from .organize import rows,group_indices,relocate,delete_indices,duplicate_indices
from .studio import LABELS
from .windowing import install

def enhance(Base,blank):
    class Studio8(Base):
        def __init__(self,root):
            self.undo_stack=[];self.redo_stack=[];self.clip=None;self.drag_state=None
            super().__init__(root);root.title('Universal Macro Studio v0.8');install(root)
        def build(self):
            super().build();r=self.root
            for w in r.pack_slaves()[0].winfo_children():
                if isinstance(w,ttk.Label) and 'Universal Macro' in str(w.cget('text')):w.configure(text='Universal Macro Studio v0.8')
            def remove(w):
                for c in w.winfo_children():
                    if c in self.lock:self.lock.remove(c)
                if w in self.lock:self.lock.remove(w)
                w.destroy()
            toolbar=self.ops.master;parent=self.steps.master
            for w in list(toolbar.winfo_children()):
                if isinstance(w,ttk.Button) and w.cget('text')!='추가':remove(w)
            for w in list(parent.pack_slaves()):
                if isinstance(w,ttk.Frame) and w!=toolbar:remove(w)
            self.btn(toolbar,'되돌리기',self.undo,side='left',padx=2);self.btn(toolbar,'다시 실행',self.redo,side='left',padx=2)
            for event,fn in [('<Button-1>',self.mouse_down),('<B1-Motion>',self.mouse_drag),('<ButtonRelease-1>',self.mouse_up),('<Button-3>',self.on_right),('<space>',lambda e:self.toggle_selected()),('<Delete>',lambda e:self.delete_selected()),('<Control-c>',lambda e:self.copy_selected()),('<Control-v>',lambda e:self.paste_selected()),('<Control-d>',lambda e:self.duplicate()),('<Control-z>',lambda e:self.undo()),('<Control-y>',lambda e:self.redo())]:self.steps.bind(event,fn)
            # Project selector replaces the old independent macro name field.
            oldbar=r.pack_slaves()[2];remove(oldbar);bar=self.project_box.master
            for w in bar.winfo_children():
                if isinstance(w,ttk.Label):w.configure(text='프로젝트')
                elif isinstance(w,ttk.Button) and w.cget('text')=='프로젝트 이름 변경':w.configure(text='이름 변경')
            self.btn(bar,'가져오기',self.import_menu,side='left',padx=2);self.btn(bar,'내보내기',self.save,side='left',padx=2);self.btn(bar,'프로젝트 삭제',self.delete_project,side='left',padx=2)
            self.set_busy(False)
        def refresh(self,i=None):
            super().refresh(i)
            # Replace '사용/해제' text with clickable checkbox glyphs. All rows use same hit column.
            self.steps.delete(0,'end');self.steps.mapping=list(rows(self.doc))
            for n,(kind,j,g) in enumerate(self.steps.mapping):
                s=self.doc['steps'][j];a=s.get('args',{})
                if kind=='group':
                    m=self.doc['groups'][g];ids=group_indices(self.doc,g);count=sum(self.doc['steps'][k].get('enabled',True) for k in ids);chk='☑' if count==len(ids) else '☐' if not count else '◩'
                    self.steps.insert('end',f'{chk}  {"▶" if m.get("collapsed") else "▼"} {m["name"]}  {ids[0]+1}~{ids[-1]+1}번');self.steps.itemconfig(n,background='#e3ebf7',foreground='#234267' if count else '#888888')
                else:
                    title=s.get('title') or LABELS[s['op']];summary=', '.join(str(a[k]) for k in ('x','y','image','seconds','value','name') if k in a);active=s.get('enabled',True)
                    self.steps.insert('end',f'{"☑" if active else "☐"}  {"    " if g else ""}{j+1:02} {title} [{LABELS[s["op"]]}] {summary}');self.steps.itemconfig(n,foreground='#20252d' if active else '#888888')
            if i is not None and 0<=i<len(self.doc['steps']):self.steps.selection_set(i);self.show_step()
        def selected_ids(self):
            ids=[]
            for raw in self.steps.raw():
                k,i,g=self.steps.mapping[raw];ids.extend(group_indices(self.doc,g) if k=='group' else [i])
            return sorted(set(ids))
        def snapshot(self):
            self.undo_stack.append(copy.deepcopy(self.collect()));self.undo_stack=self.undo_stack[-40:];self.redo_stack.clear()
        def undo(self):
            if not self.busy and self.undo_stack:
                self.redo_stack.append(copy.deepcopy(self.collect()));self.load_doc(self.undo_stack.pop());self.save_project()
            return 'break'
        def redo(self):
            if not self.busy and self.redo_stack:
                self.undo_stack.append(copy.deepcopy(self.collect()));self.load_doc(self.redo_stack.pop());self.save_project()
            return 'break'
        def toggle_selected(self,raw=None):
            if self.busy:return 'break'
            if raw is not None:
                k,i,g=self.steps.mapping[raw];ids=group_indices(self.doc,g) if k=='group' else [i]
            else:ids=self.selected_ids()
            if ids:
                self.snapshot();v=not all(self.doc['steps'][i].get('enabled',True) for i in ids)
                for i in ids:self.doc['steps'][i]['enabled']=v
                self.refresh(ids[0]);self.save_project()
            return 'break'
        def mouse_down(self,e):
            self.drag_state=None
            if self.busy or not self.steps.mapping:return
            raw=self.steps.nearest(e.y);b=self.steps.bbox(raw)
            if not b or not b[1]<=e.y<b[1]+b[3]:return
            if e.x<23:return self.toggle_selected(raw)
            k,i,g=self.steps.mapping[raw]
            if k=='group' and e.x<45:
                self.doc['groups'][g]['collapsed']=not self.doc['groups'][g].get('collapsed');self.refresh();self.save_project();return 'break'
            ids=self.selected_ids() if raw in self.steps.raw() else (group_indices(self.doc,g) if k=='group' else [i]);whole=k=='group'
            self.drag_state=(e.x,e.y,ids,whole,raw)
            if raw in self.steps.raw() and len(ids)>1 and not (e.state&5):return 'break'
        def mouse_drag(self,e):
            if not self.drag_state or self.busy:return 'break'
            x,y,ids,whole,raw=self.drag_state
            if abs(e.y-y)+abs(e.x-x)<7:return 'break'
            if e.y<18:self.steps.yview_scroll(-1,'units')
            if e.y>self.steps.winfo_height()-18:self.steps.yview_scroll(1,'units')
            target=self.steps.nearest(e.y);self.steps.configure(cursor='fleur');tk.Listbox.selection_clear(self.steps,0,'end');tk.Listbox.selection_set(self.steps,target)
            k,i,g=self.steps.mapping[target];b=self.steps.bbox(target);frac=(e.y-b[1])/max(1,b[3]) if b else .5
            self.detail.set(('그룹 안으로 이동' if k=='group' and .25<=frac<=.75 and not whole else '위에 삽입' if frac<.5 else '아래에 삽입')+f' · {i+1}번');return 'break'
        def mouse_up(self,e):
            d=self.drag_state;self.drag_state=None;self.steps.configure(cursor='')
            if not d or self.busy:return
            x,y,ids,whole,raw=d
            if abs(e.y-y)+abs(e.x-x)<7:return
            if not self.steps.mapping:return 'break'
            target=self.steps.nearest(e.y);k,i,g=self.steps.mapping[target];b=self.steps.bbox(target);frac=(e.y-b[1])/max(1,b[3]) if b else .5
            if whole and g:
                members=group_indices(self.doc,g);boundary=members[0] if frac<.5 else members[-1]+1;dest=None
            elif k=='group':
                members=group_indices(self.doc,g)
                if frac<.25:boundary=members[0];dest=None
                elif frac>.75:boundary=members[-1]+1;dest=None
                else:boundary=members[-1]+1;dest=g
            else:boundary=i+int(frac>=.5);dest=g
            try:
                before=copy.deepcopy(self.collect())
                if e.state&4:pos=duplicate_indices(self.doc,ids,boundary,dest,whole)
                else:pos=relocate(self.doc,ids,boundary,dest,whole)
                self.undo_stack.append(before);self.redo_stack.clear();self.refresh(pos);self.save_project()
            except Exception as ex:messagebox.showerror('이동',str(ex),parent=self.root);self.refresh(ids[0])
            return 'break'
        def copy_selected(self):
            if not self.busy:
                ids=self.selected_ids()
                if ids:self.clip=(self.current,copy.deepcopy(self.doc),ids,bool(self.steps.header()));self.log(f'{len(ids)}개 명령어 복사')
            return 'break'
        def paste_selected(self):
            if self.busy or not self.clip:return 'break'
            project,source,ids,whole=self.clip
            if project!=self.current or source['steps']!=self.doc['steps']:messagebox.showinfo('붙여넣기','프로젝트 또는 명령어가 변경됐습니다. 다시 복사하세요.',parent=self.root);return 'break'
            return self.duplicate(ids,whole)
        def duplicate(self,ids=None,whole=None):
            if self.busy:return 'break'
            ids=self.selected_ids() if ids is None else ids;whole=bool(self.steps.header()) if whole is None else whole
            if not ids:return 'break'
            selected=self.selected_ids();boundary=selected[-1]+1 if selected else len(self.doc['steps']);group=self.doc['steps'][selected[-1]].get('group') if selected else None
            if whole and group:boundary=group_indices(self.doc,group)[-1]+1
            try:
                before=copy.deepcopy(self.collect());pos=duplicate_indices(self.doc,ids,boundary,group,whole);self.undo_stack.append(before);self.redo_stack.clear();self.refresh(pos);self.save_project()
            except Exception as ex:messagebox.showerror('복제',str(ex),parent=self.root)
            return 'break'
        def delete_selected(self):
            if self.busy:return 'break'
            ids=self.selected_ids()
            if not ids or not messagebox.askyesno('삭제',f'{len(ids)}개 명령어를 삭제할까요?',parent=self.root):return 'break'
            try:
                before=copy.deepcopy(self.collect());delete_indices(self.doc,ids);self.undo_stack.append(before);self.redo_stack.clear();self.refresh(min(ids[0],len(self.doc['steps'])-1));self.save_project()
            except Exception as ex:messagebox.showerror('삭제',str(ex),parent=self.root)
            return 'break'
        def on_right(self,e):
            if not self.steps.mapping:return
            i=self.steps.nearest(e.y)
            if self.busy:
                if not self.ctl:return
                tk.Listbox.selection_clear(self.steps,0,'end');tk.Listbox.selection_set(self.steps,i);menu=tk.Menu(self.root,tearoff=False);menu.add_command(label='여기 완료 후 정지',command=self.until);menu.add_command(label='정지 예약 취소',command=self.cancel_stop)
                try:menu.tk_popup(e.x_root,e.y_root)
                finally:menu.grab_release()
                return
            if i not in self.steps.raw():tk.Listbox.selection_clear(self.steps,0,'end');tk.Listbox.selection_set(self.steps,i)
            menu=tk.Menu(self.root,tearoff=False);h=self.steps.header()
            for t,f in [('이름 변경',self.rename_step),('복사',self.copy_selected),('붙여넣기',self.paste_selected),('복제',self.duplicate)]:menu.add_command(label=t,command=f)
            menu.add_separator()
            if h:
                menu.add_command(label='그룹만 실행',command=self.run_group);menu.add_command(label='그룹 해제 (명령어 유지)',command=self.remove_group);menu.add_command(label='접기/펼치기',command=self.fold)
            else:
                menu.add_command(label='수정',command=self.edit);menu.add_command(label='선택 구간 묶기',command=self.make_group);menu.add_command(label='선택 명령어만 테스트',command=lambda:self.run('test'))
            menu.add_command(label='여기부터 실행',command=lambda:self.run('from'));menu.add_command(label='여기까지 실행',command=lambda:self.run('until'));menu.add_command(label='선택한 시작~끝 실행',command=lambda:self.run('range'));menu.add_separator();menu.add_command(label='삭제',command=self.delete_selected)
            if hasattr(self,'extract_selected') and not h and any(self.doc['steps'][j].get('group') for j in self.selected_ids()):menu.add_command(label='그룹에서 꺼내기',command=self.extract_selected)
            if hasattr(self,'breakpoint'):
                menu.add_separator();menu.add_command(label='자동 일시정지 지정/해제',command=self.breakpoint)
                menu.add_command(label='설정 오류 검사',command=self.check)
            try:menu.tk_popup(e.x_root,e.y_root)
            finally:menu.grab_release()
        def save_project(self):
            if self.current:self.name.set(self.current)
            super().save_project()
        def switch_project(self):
            if self.project_var.get()!=self.current:self.undo_stack.clear();self.redo_stack.clear()
            super().switch_project()
        def new_project(self):
            super().new_project();self.undo_stack.clear();self.redo_stack.clear()
        def add(self):
            if self.busy:return
            before=copy.deepcopy(self.collect());n=len(self.doc['steps']);super().add()
            if len(self.doc['steps'])!=n:self.undo_stack.append(before);self.redo_stack.clear()
        def edit(self):
            if self.busy:return
            before=copy.deepcopy(self.collect());super().edit()
            if before!=self.doc:self.undo_stack.append(before);self.redo_stack.clear()
        def rename_step(self):
            if not self.busy:self.snapshot()
            super().rename_step()
        def make_group(self):
            if not self.busy:self.snapshot()
            super().make_group()
        def remove_group(self):
            if not self.busy:self.snapshot()
            super().remove_group()
        def import_project(self):
            if self.busy:return
            p=filedialog.askopenfilename(parent=self.root,filetypes=[('JSON','*.json')])
            if not p:return
            try:
                raw=json.loads(Path(p).read_text(encoding='utf-8-sig'));self.save_project();incoming=raw.get('projects')
                if incoming is None:
                    d=raw.get('doc',raw)
                    if 'steps' not in d and ('profile' in raw or ('points' in d and 'size' in d)):
                        from .coupons import Profile
                        from .studio import convert_profile
                        prof=Profile(**raw.get('profile',d));prof.size=tuple(prof.size);d=convert_profile(prof);d['items']=raw.get('codes','')
                    incoming={d.get('name','가져온 프로젝트'):d}
                if not incoming:raise ValueError('프로젝트 없음')
                for name,d in incoming.items():
                    if not isinstance(d.get('steps'),list) or any(s['op'] not in LABELS for s in d['steps']):raise ValueError('지원하지 않는 프로젝트')
                for name,d in incoming.items():
                    n=name;i=2
                    while n in self.projects:n=f'{name} ({i})';i+=1
                    new=copy.deepcopy(d)
                    if any(p.get('project_id')==new.get('project_id') for p in self.projects.values()):new['project_id']=uuid.uuid4().hex
                    self.projects[n]=new
                self.current=n;self.load_doc(copy.deepcopy(self.projects[n]));self.undo_stack.clear();self.redo_stack.clear();self.save_project()
            except Exception as ex:messagebox.showerror('가져오기',str(ex),parent=self.root)
        def append(self):
            if self.busy:return
            from .workflow import append_workflow
            p=filedialog.askopenfilename(parent=self.root,filetypes=[('매크로 JSON','*.json')])
            if not p:return
            try:
                d=json.loads(Path(p).read_text(encoding='utf-8-sig'));d=d.get('doc',d)
                if d.get('list_mode'):raise ValueError('목록 반복 작업은 독립 실행하세요.')
                if self.doc['size'] and tuple(self.doc['size'])!=tuple(d['size']):raise ValueError('해상도가 다릅니다.')
                if any(s['op'] not in LABELS for s in d['steps']):raise ValueError('알 수 없는 명령어')
                groups=copy.deepcopy(self.doc.get('groups',{}));remap={}
                for gid,m in d.get('groups',{}).items():
                    new=uuid.uuid4().hex;remap[gid]=new;groups[new]=m
                for s in d['steps']:
                    g=s.pop('group',None)
                    if g in remap:s['group']=remap[g]
                    for key in ('yes','no','target'):
                        v=s.get('args',{}).get(key)
                        if isinstance(v,str) and v.startswith('group:') and v[6:] in remap:s['args'][key]='group:'+remap[v[6:]]
                steps,images=append_workflow(self.doc['steps'],self.doc['images'],d)
                self.snapshot();self.doc.update(steps=steps,images=images,groups=groups,size=d['size']);self.refresh();self.save_project()
            except Exception as ex:messagebox.showerror('명령어 합치기',str(ex),parent=self.root)
        def import_menu(self):
            menu=tk.Menu(self.root,tearoff=False)
            for t,f in [('프로젝트 가져오기',self.import_project),('현재 프로젝트에 명령어 추가',self.append)]:menu.add_command(label=t,command=f)
            try:menu.tk_popup(self.root.winfo_pointerx(),self.root.winfo_pointery())
            finally:menu.grab_release()
        def delete_project(self):
            if self.busy or not self.current:return
            if not messagebox.askyesno('프로젝트 삭제',f'{self.current} 프로젝트를 삭제할까요?',parent=self.root):return
            self.projects.pop(self.current,None);self.current=next(iter(self.projects),'새 프로젝트');self.load_doc(copy.deepcopy(self.projects.get(self.current,blank())));self.undo_stack.clear();self.redo_stack.clear();self.save_project()
    return Studio8
