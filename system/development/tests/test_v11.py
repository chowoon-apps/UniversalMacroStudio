"""UI regression tests. Run on a real or virtual Tk display; no real device."""
import sys, unittest, tempfile, copy, tkinter as tk
from pathlib import Path
from tkinter import ttk
from unittest.mock import patch
BASE=Path(__file__).resolve().parents[2];sys.path.insert(0,str(BASE))
import main
from macro.project_ui import make_studio
from macro.ui08 import enhance
from macro.ui09 import enhance09
from macro.studio import LABELS

class UI(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        main.DATA=Path(self.tmp.name);self.root=tk.Tk();self.addCleanup(self.destroy_root)
        cls=enhance09(enhance(make_studio(main.Studio.__mro__[3],main.DATA,main.blank,main.atomic),main.blank));self.app=cls(self.root);self.root.update()
    def destroy_root(self):
        for timer in self.root.tk.call('after','info'):self.root.after_cancel(timer)
        self.root.destroy()
    def select(self,tab):self.app.tabs09.select(tab);self.root.update()
    def fixture(self):
        a=self.app;a.doc['groups']={'normal':{'name':'일반'},'b':{'name':'성공','branch_only':True},'c':{'name':'실패','branch_only':True}};a.doc['steps']=[{'op':'wait','args':{'seconds':0},'group':g} for g in ('normal','b','c')];a.refresh();self.root.update()
    def test_toolbar_and_branch_visibility(self):
        a=self.app;self.assertEqual([w.cget('text') for w in a.ops.master.winfo_children() if isinstance(w,ttk.Button)],['추가','되돌리기','되돌리기 취소','도구 ▾']);self.assertFalse(a.branch_row.winfo_ismapped());self.assertEqual(a.outer_tabs.tab(a.image_tab,'state'),'hidden')
        self.fixture();self.select(a.branch_placeholder);self.assertTrue(a.branch_row.winfo_ismapped());self.assertEqual(len(a.branch_box['values']),2);self.assertNotIn('메인 명령어',a.branch_box['values']);self.assertTrue(all(g=='b' for _,_,g in a.steps.mapping));a.branch_box.current(1);a.branch_box.event_generate('<<ComboboxSelected>>');self.root.update();self.assertTrue(all(g=='c' for _,_,g in a.steps.mapping));self.select(a.main_tab);self.assertFalse(a.branch_row.winfo_ismapped());self.assertTrue(all(g=='normal' for _,_,g in a.steps.mapping))
    def test_new_branch_add_and_extract(self):
        a=self.app;self.select(a.branch_placeholder)
        with patch('macro.ui09.simpledialog.askstring',return_value='테스트 분기'):a.new_branch_btn.invoke()
        self.root.update();gid=a.active_branch;self.assertTrue(a.doc['groups'][gid]['branch_only']);a.op.set(LABELS['wait']);a.dialog=lambda op:{'seconds':0};a.add();self.root.update();self.assertEqual(a.doc['steps'][0]['group'],gid);self.assertEqual(a.steps.curselection(),(0,));a.extract_selected();self.root.update();self.assertNotIn('group',a.doc['steps'][0]);self.assertIn(gid,a.doc['groups']);self.assertEqual(a.view,'main')
    def test_dropdown_explicit_add_and_image_access(self):
        a=self.app;a.dialog=lambda op:self.fail('selection must not open dialog');a.ops.current(1);a.ops.event_generate('<<ComboboxSelected>>');self.root.update();self.assertEqual(len(a.doc['steps']),0)
        a.open_images();self.root.update();self.assertEqual(a.outer_tabs.select(),str(a.image_tab));a.outer_tabs.select(a.steps.master);self.root.update();self.assertEqual(a.outer_tabs.tab(a.image_tab,'state'),'hidden')
    def test_selected_tab_geometry_stable(self):
        a=self.app;n=a.tabs09
        def bounds():
            self.root.update();out=[]
            for k in range(2):
                hits=[]
                for x in range(0,260):
                    for y in range(0,45):
                        try:
                            if n.index(f'@{x},{y}')==k:hits.append((x,y))
                        except tk.TclError:pass
                self.assertTrue(hits);out.append((min(x for x,y in hits),min(y for x,y in hits),max(x for x,y in hits),max(y for x,y in hits)))
            return out
        self.select(a.main_tab);first=bounds();self.select(a.branch_placeholder);self.assertEqual(first,bounds())
        style=ttk.Style(self.root);self.assertEqual(style.lookup('TNotebook.Tab','foreground',('selected',)),'#ffffff')
    def test_checkbox_and_tool_menu(self):
        a=self.app;v=tk.BooleanVar(self.root,value=False);c=ttk.Checkbutton(self.root,variable=v);c.pack();self.root.update();c.invoke();self.assertTrue(v.get());self.assertTrue(c.instate(['selected']));c.invoke();self.assertFalse(v.get());self.assertIn('UMS11.Check.indicator',ttk.Style(self.root).element_names());self.assertEqual(len(self.root._check_images11),6)
        self.fixture();a.steps.selection_set(0);labels={}
        def capture(menu,*args):
            labels.update({menu.entrycget(i,'label'):menu.entrycget(i,'state') for i in range(menu.index('end')+1) if menu.type(i)=='command'})
        with patch.object(tk.Menu,'tk_popup',capture):a.tools_menu()
        self.assertIn('설정 오류 검사',labels);self.assertIn('자동 일시정지 지정/해제',labels);self.assertEqual(labels['선택 명령어 테스트'],'normal')
        a.breakpoint();self.assertTrue(a.doc['steps'][0]['breakpoint']);a.breakpoint();self.assertFalse(a.doc['steps'][0]['breakpoint'])
if __name__=='__main__':unittest.main(verbosity=2)
