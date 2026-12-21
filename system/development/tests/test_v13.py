import unittest, threading, time, copy, io, base64, tkinter as tk
from unittest.mock import patch
from types import SimpleNamespace
from PIL import Image
from test_v09 import Fake, doc, step
from macro.studio import run_studio
from macro.coupons import Control
from macro.editor import resize_box, Editor
from macro.restart13 import restart_device
import test_v11

class NewTests(unittest.TestCase):
    def test_stop_after_command(self):
        a=Fake();c=Control();c.stop_after=1;logs=[];finished=[]
        run_studio(a,doc([step('click',x=i,y=i) for i in (1,2,3)]),['x','y'],c,logs.append,on_finish=lambda *v:finished.append(v))
        self.assertEqual(a.actions,[('tap',[1,1]),('tap',[2,2])]);self.assertTrue(c.reached_stop);self.assertEqual(finished,[])
    def test_stop_after_call_return(self):
        a=Fake();c=Control();c.stop_after=0;d=doc([step('call_group',target='group:b'),step('click',x=3,y=3),step('click',x=1,y=1),step('click',x=2,y=2)]);d['groups']={'b':{'name':'호출','branch_only':True}}
        for x in d['steps'][2:]:x['group']='b'
        run_studio(a,d,['x'],c,lambda _:None);self.assertTrue(c.reached_stop);self.assertEqual(a.actions,[('tap',[1,1]),('tap',[2,2])])
    def test_unreached_stop_target(self):
        c=Control();c.stop_after=1;d=doc([step('goto',step=3),step('wait',seconds=0),step('wait',seconds=0)]);logs=[];run_studio(Fake(),d,['x'],c,logs.append);self.assertFalse(c.reached_stop);self.assertTrue(any('도달하지' in x for x in logs))
    def test_resize_bounds_and_original_pixels(self):
        self.assertEqual(resize_box((10,10,30,30),-50,-50,'lt',(80,80)),(0,0,30,30));self.assertEqual(resize_box((10,10,30,30),100,100,'move',(80,80)),(59,59,79,79));self.assertEqual(resize_box((10,10,30,30),-100,-100,'rb',(80,80)),(10,10,12,12))
        e=Editor.__new__(Editor);e.crop_source=Image.new('RGB',(80,80),'red');e.crop_source.putpixel((8,9),(0,0,255));e.crop=(5,5,12,13);e.entries={'image':(SimpleNamespace(get=lambda:'a'),'')};e.assets={'a':{'png':'','threshold':.9}};e.invalidate_test=lambda:None;e.draw_crop_preview=lambda:None;e.apply_crop();out=Image.open(io.BytesIO(base64.b64decode(e.assets['a']['png'])));self.assertEqual(out.size,(8,9));self.assertEqual(out.getpixel((3,4)),(0,0,255))
    def test_mumu_mock_reconnect(self):
        class C(Control):
            def wait(self,s):self.checkpoint()
        adb=SimpleNamespace(serial='127.0.0.1:1234',connect=lambda s:None,run=lambda *a,**k:'1',screenshot=lambda:Image.new('RGB',(80,80)))
        infos=[{'adb_port':1234},{'is_process_started':False},{'adb_port':2345}];commands=[]
        with patch('macro.restart13.manager_path',return_value='manager'),patch('macro.restart13.info',side_effect=infos),patch('macro.restart13.cli',side_effect=lambda *a:commands.append(a)):
            restart_device(adb,{'instance':2},C(),lambda _:None,player=True)
        self.assertEqual(commands,[('manager','control','--vmindex',2,'shutdown'),('manager','control','--vmindex',2,'launch')]);self.assertEqual(adb.serial,'127.0.0.1:2345')
    def test_mumu_mismatch_never_shutdown(self):
        with patch('macro.restart13.manager_path',return_value='manager'),patch('macro.restart13.info',return_value={'adb_port':1234}),patch('macro.restart13.same_device',return_value=False),patch('macro.restart13.cli') as cli:
            with self.assertRaisesRegex(RuntimeError,'일치'):restart_device(SimpleNamespace(serial='other'),{},Control(),lambda _:None,player=True)
            cli.assert_not_called()
    def test_normal_finish_only(self):
        a=Fake();a.close_app=lambda p:a.actions.append(('close',p));d=doc([step('wait',seconds=0)]);d.update(finish_mode='게임 종료',finish_package='com.example.app')
        run_studio(a,d,['x'],Control(),lambda _:None,finish_action=True);self.assertEqual(a.actions,[('close','com.example.app')]);a.actions.clear();c=Control();c.stop_after=0
        run_studio(a,d,['x'],c,lambda _:None,finish_action=True);self.assertEqual(a.actions,[])
    def test_ui_until_and_reserve(self):
        ui=test_v11.UI();ui.setUp()
        try:
            a=ui.app;a.doc.update(size=[80,80],steps=[step('wait',seconds=0) for _ in range(3)]);a.refresh(1);a.target=lambda:SimpleNamespace(serial='fake');a.task=lambda fn,run=False:fn();seen=[]
            with patch('main.messagebox.askyesno',return_value=True),patch('main.run_studio',side_effect=lambda *args,**kw:seen.append((args[8],args[3].stop_after))):a.until_btn.invoke()
            self.assertEqual(seen,[(0,1)]);self.assertEqual(a.stop_btn.cget('text'),'정지');a.busy=True;a.ctl=Control();a.refresh(2);a.until();self.assertEqual(a.ctl.stop_after,2);a.cancel_stop();self.assertIsNone(a.ctl.stop_after)
        finally:ui.doCleanups()
