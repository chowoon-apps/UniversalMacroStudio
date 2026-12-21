import base64,copy,io,json,tempfile,tkinter as tk,unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
from tkinter import ttk
from PIL import Image
from test_v09 import Fake,doc,step
import test_v11
from macro.editor import Editor
from macro.studio import run_studio
from macro.coupons import Control

class Regression(unittest.TestCase):
    def test_main_start_selected(self):
        d=doc([step('click',x=i,y=i) for i in (1,2,3)])
        a=Fake();run_studio(a,d,['x'],Control(),lambda _:None,start=1);self.assertEqual(a.actions,[('tap',[2,2]),('tap',[3,3])])
    def test_branch_start_selected_only(self):
        d=doc([step('click',x=i,y=i) for i in (1,2,3,4)]);d['groups']={'b':{'name':'분기','branch_only':True}}
        for s in d['steps'][1:3]:s['group']='b'
        a=Fake();run_studio(a,d,['x'],Control(),lambda _:None,start=2,group='b');self.assertEqual(a.actions,[('tap',[3,3])])
    def test_selected_missing_value(self):
        d=doc([step('set',name='값',value='x'),step('text',value='$값')]);a=Fake()
        with self.assertRaisesRegex(ValueError,'정의되지 않은 변수'):run_studio(a,d,['x'],Control(),lambda _:None,start=1)
    def test_recapture_and_shared_isolation(self):
        for count in (0,1,2):
            with self.subTest(count=count):
                e=Editor.__new__(Editor);e.op='image_click';e.original={'image':'이미지_1'} if count else {};e.assets={'이미지_1':{'png':'original','threshold':.91}} if count else {};e.app=SimpleNamespace(doc={'steps':[step('image_click',image='이미지_1') for _ in range(count)],'images':copy.deepcopy(e.assets)});e.capture_name=None
                e.im=Image.new('RGB',(80,80),'red');e.point=lambda _: (8,9);e.image_name=Var('이미지_1' if count else '');e.threshold=Var('91');e.entries={'image':(Var('이미지_1' if count else ''),'')};e.combo={};e.show_asset=lambda:None;e.live=Var(False);e.toggle=lambda:None;e.draw=lambda:None
                for _ in range(3):e.drag=(3,4);e.up(None)
                name=e.entries['image'][0].get();self.assertEqual(name,'이미지_2' if count==2 else '이미지_1');self.assertEqual(len(e.assets),2 if count==2 else 1)
                self.assertEqual(e.assets[name]['threshold'],.91);self.assertEqual(Image.open(io.BytesIO(base64.b64decode(e.assets[name]['png']))).size,(6,6))
                if count==2:self.assertEqual(e.assets['이미지_1']['png'],'original')
                self.assertEqual(e.app.doc['images'],{'이미지_1':{'png':'original','threshold':.91}} if count else {})
    def test_save_only_selected_asset(self):
        e=Editor.__new__(Editor);e.op='image_click';e.assets={'old':{'png':'draft'},'chosen':{'png':'new'},'unused':{'png':'discard'}};e.app=SimpleNamespace(doc={'images':{'old':{'png':'original'}},'size':[80,80]});e.values=lambda:{'image':'chosen'};e.im=Image.new('RGB',(80,80));e.list_text=None;e.titlevar=Var('');e.close=lambda:None
        e.save();self.assertEqual(e.app.doc['images'],{'old':{'png':'original'},'chosen':{'png':'new'}})
    def test_project_bar_and_run_buttons(self):
        ui=test_v11.UI();ui.setUp()
        try:
            a=ui.app;labels=[w.cget('text') for w in a.project_box.master.winfo_children() if isinstance(w,ttk.Button)];self.assertNotIn('기타',labels);self.assertIn('프로젝트 삭제',labels);self.assertIn('가져오기',labels)
            options={}
            def capture(menu,*args):options.update({menu.entrycget(i,'label'):True for i in range(menu.index('end')+1) if menu.type(i)=='command'})
            with patch.object(tk.Menu,'tk_popup',capture):a.import_menu()
            self.assertEqual(set(options),{'프로젝트 가져오기','현재 프로젝트에 명령어 추가'})
            self.assertEqual(ttk.Style(ui.root).lookup('TCombobox','selectbackground',('readonly',)),'#ffffff')
            a.doc.update(size=[80,80],steps=[step('click',x=i,y=i) for i in (1,2,3)]);a.refresh(1);a.target=lambda:SimpleNamespace(serial='fake');received=[];a.task=lambda fn,run=False:fn()
            with patch('main.messagebox.askyesno',return_value=True),patch('main.run_studio',side_effect=lambda *args,**kwargs:received.append((args[8],kwargs.get('group')))):
                a.from_btn.invoke();a.start_btn.invoke()
            self.assertEqual(received,[(1,None),(0,None)])
        finally:ui.doCleanups()

class Var:
    def __init__(self,v):self.v=v
    def get(self):return self.v
    def set(self,v):self.v=v
