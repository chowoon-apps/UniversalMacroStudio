import sys,copy,unittest,threading,time,json,tempfile
from pathlib import Path
BASE=Path(__file__).resolve().parents[2];sys.path.insert(0,str(BASE))
from macro.studio import run_studio
from macro.coupons import Control
from macro.organize import relocate
from macro.v09core import validate
from PIL import Image
def step(op,**a):return {'op':op,'args':a}
def doc(steps):return {'name':'검증','size':[80,80],'steps':steps,'images':{},'groups':{},'limit':10}
class Fake:
 def __init__(self):self.actions=[]
 def screenshot(self):return Image.new('RGB',(80,80),'white')
 def tap(self,p):self.actions.append(('tap',p))
 def swipe(self,a,b,t):self.actions.append(('swipe',t))
 def prepare_unicode(self):self.actions.append(('ime','prepare'));return 'old'
 def restore_ime(self,v):self.actions.append(('ime','restore'))
 def unicode_text(self,v):self.actions.append(('text',v))
 def restart_app(self,p):self.actions.append(('restart',p))
class Tests(unittest.TestCase):
 def run_doc(self,d,ctl=None):
  a=Fake();logs=[];run_studio(a,d,['한글'],ctl or Control(),logs.append);return a,logs
 def test_legacy_swipe(self):
  a,_=self.run_doc(doc([step('swipe',x=1,y=1,x2=4,y2=4,ms=350)]));self.assertEqual(a.actions,[('swipe',350)])
 def test_branch_returns_shares_values_skips_sequential(self):
  d=doc([step('call_group',target='group:b'),step('text',value='$값'),step('set',name='값',value='성공')]);d['steps'][2]['group']='b';d['groups']={'b':{'name':'성공','branch_only':True}}
  a,logs=self.run_doc(d);self.assertIn(('text','성공'),a.actions);self.assertEqual(len([x for x in logs if '단계 값 저장' in x]),1)
 def test_nested(self):
  d=doc([step('call_group',target='group:b'),step('text',value='$값'),step('call_group',target='group:c'),step('set',name='값',value='중첩')]);d['groups']={g:{'name':g,'branch_only':True} for g in ('b','c')};d['steps'][2]['group']='b';d['steps'][3]['group']='c'
  a,_=self.run_doc(d);self.assertIn(('text','중첩'),a.actions)
 def test_cycle(self):
  d=doc([step('call_group',target='group:b')]);d['groups']={'b':{'name':'b'}};d['steps'][0]['group']='b'
  with self.assertRaisesRegex(ValueError,'순환'):validate(d)
 def test_missing_target(self):
  with self.assertRaises(ValueError):validate(doc([step('call_group',target='group:no')]))
 def test_nan(self):
  with self.assertRaises(ValueError):validate(doc([step('wait',seconds=float('nan'))]))
 def test_move_out_keeps_empty_group_and_reference(self):
  d=doc([step('call_group',target='group:b'),step('wait',seconds=0)]);d['steps'][1]['group']='b';d['groups']={'b':{'name':'b'}};relocate(d,[1],2,None)
  self.assertIn('b',d['groups']);self.assertNotIn('group',d['steps'][1]);validate(d)
 def test_legacy_branch_remap(self):
  d=doc([step('goto',step=2),step('wait',seconds=0),step('wait',seconds=0)]);relocate(d,[1],3);self.assertEqual(d['steps'][0]['args']['step'],3)
 def test_restart_recovery(self):
  d=doc([step('app_restart',package='com.example.app',seconds=0,target='group:r'),step('wait',seconds=0)]);d['groups']={'r':{'name':'복구','branch_only':True}};d['steps'][1]['group']='r';a,_=self.run_doc(d);self.assertEqual(a.actions,[('restart','com.example.app')])
 def test_breakpoint_step_stop(self):
  d=doc([step('wait',seconds=0),step('wait',seconds=0)]);d['steps'][0]['breakpoint']=True;c=Control();logs=[];t=threading.Thread(target=lambda:run_studio(Fake(),d,['x'],c,logs.append));t.start()
  self.assertTrue(c.parked.wait(2));c.single_step=True;c.paused.clear()
  end=time.monotonic()+2
  while time.monotonic()<end and not any('"state": "완료"' in x for x in logs):time.sleep(.01)
  self.assertTrue(c.parked.wait(2));c.stop.set();t.join(2);self.assertFalse(t.is_alive())
 def test_image_original_dimensions(self):
  import base64,io
  from macro.workflow import image_find
  im=Image.new('RGB',(7,5),'red');buf=io.BytesIO();im.save(buf,format='PNG');frame=Image.new('RGB',(80,80),'white');frame.paste(im,(12,15));r,score=image_find(frame,{'png':base64.b64encode(buf.getvalue()).decode(),'threshold':.99});self.assertEqual(r,(12,15,18,19))
 def test_group_only_call(self):
  d=doc([step('swipe',x=1,y=1,x2=2,y2=2,ms=500),step('wait',seconds=0)]);d['steps'][1]['group']='b';d['groups']={'b':{'name':'분기','branch_only':True}};a=Fake();run_studio(a,d,['x'],Control(),lambda s:None,group='b');self.assertEqual(a.actions,[])
 def test_selected_branch_step(self):
  d=doc([step('swipe',x=1,y=1,x2=2,y2=2,ms=500)]);d['steps'][0]['group']='b';d['groups']={'b':{'name':'분기','branch_only':True}};a=Fake();run_studio(a,d,['x'],Control(),lambda s:None,test=True);self.assertEqual(a.actions,[('swipe',500)])
 def test_empty_group_returns(self):
  d=doc([step('call_group',target='group:b'),step('wait',seconds=0)]);d['groups']={'b':{'name':'빈 그룹','branch_only':True}};self.run_doc(d)
 def test_failure_event(self):
  logs=[]
  with self.assertRaises(ValueError):run_studio(Fake(),doc([step('text',value='$없는값')]),['x'],Control(),logs.append)
  self.assertTrue(any('실패' in x for x in logs))
 def test_package_validation_no_command(self):
  from macro.adb import Adb
  a=Adb('placeholder');a.run=lambda *a,**k:self.fail('ADB must not run')
  with self.assertRaises(ValueError):a.restart_app('com.app;input tap 1 1')
 def test_editor_swipe_and_group_values(self):
  from macro.editor import Editor
  import tkinter as tk
  root=tk.Tk();root.withdraw()
  try:
   e=Editor.__new__(Editor);e.op='swipe';e.d={'x':1,'y':1,'x2':10,'y2':10,'ms':.35};e.entries={k:(tk.StringVar(root,value=str(v)),v) for k,v in e.d.items()};e.im=Image.new('RGB',(80,80));e.fresh=True;e.has_start=e.has_end=True;e.next_point=0
   self.assertEqual(e.values()['ms'],350);e.entries['ms'][0].set('1.25');self.assertEqual(e.values()['ms'],1250)
   e.op='call_group';e.d={'target':'next'};e.group_choices={'성공':'group:b'};e.entries={'target':(tk.StringVar(root,value='성공'),'next')};self.assertEqual(e.values()['target'],'group:b')
  finally:root.destroy()
 def test_image_replace_and_retune_no_duplicates(self):
  import tkinter as tk,base64,io
  from unittest.mock import patch
  from macro.editor import Editor
  root=tk.Tk();root.withdraw()
  try:
   e=Editor.__new__(Editor);e.op='image_click';e.win=root;e.drag=(3,4);e.end=None;e.point=lambda event:(8,9);e.im=Image.new('RGB',(80,80),'red');e.image_name=tk.StringVar(root,value='same');e.threshold=tk.StringVar(root,value='93');e.assets={'same':{'png':'old','threshold':.9}};e.combo={};e.entries={'image':(tk.StringVar(root,value='same'),'same')};e.show_asset=lambda:None;e.live=tk.BooleanVar(root,value=False);e.toggle=lambda:None;e.draw=lambda:None
   with patch('macro.editor.messagebox.askyesno',return_value=True):e.up(None)
   self.assertEqual(len(e.assets),1);im=Image.open(io.BytesIO(base64.b64decode(e.assets['same']['png'])));self.assertEqual(im.size,(6,6));e.asset_settings();e.asset_settings();self.assertEqual(len(e.assets),1);self.assertEqual(e.assets['same']['threshold'],.93)
  finally:root.destroy()
 def test_windows_tk_app_and_editors(self):
  import tkinter as tk
  import main
  from macro.editor import Editor
  with tempfile.TemporaryDirectory() as temp:
   # Change globals used by the factory too, preserving all real user data.
   from macro.project_ui import make_studio
   from macro.ui08 import enhance
   from macro.ui09 import enhance09
   base=main.Studio.__mro__[3]
   main.DATA=Path(temp);cls=enhance09(enhance(make_studio(base,Path(temp),main.blank,main.atomic),main.blank))
   root=tk.Tk();root.withdraw();app=cls(root);root.update();app.doc=doc([step('wait',seconds=0)]);app.refresh();root.update()
   app.doc['groups']={'b':{'name':'분기','branch_only':True}};app.doc['steps'].append({'op':'wait','args':{'seconds':0},'group':'b'});app.active_branch=None;app.tabs09.select(app.branch_placeholder);root.update();self.assertEqual(app.view,'branch');self.assertEqual(app.steps.winfo_manager(),'pack');self.assertTrue(all(g=='b' for _,_,g in app.steps.mapping));self.assertEqual(len(app.steps.mapping),2)
   app.tabs09.select(app.main_tab);root.update();self.assertEqual(app.view,'main');self.assertEqual(len(app.steps.mapping),1)
   app.target=lambda:Fake()
   for op in ('text','set','if','call_group','app_restart','swipe','image_click'):
    def cancel():
     for w in root.winfo_children():
      if isinstance(w,tk.Toplevel):w.event_generate('<Escape>');w.destroy() if w.winfo_exists() else None
    root.after(180,cancel)
    Editor(app,op,None)
   for timer in root.tk.call('after','info'):root.after_cancel(timer)
   root.destroy()
if __name__=='__main__':unittest.main(verbosity=2)


