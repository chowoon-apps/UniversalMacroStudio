import unittest, tkinter as tk, shutil, threading, time
from unittest.mock import patch
from PIL import Image, ImageDraw, ImageFont
from test_v09 import Fake, doc, step
from macro.studio import run_studio, DEFAULTS, LABELS
from macro.ocr14 import normalize, read_screen, validate_ocr, Unreadable
from macro.coupons import Control
from macro.editor import Editor, text_entry
from macro.v09core import validate

def args(**kw):return {**DEFAULTS['ocr'],'ocr_region':[0,0,79,79],'name':'인식값','digits':6,**kw}
class OCRTests(unittest.TestCase):
    def test_normalization(self):
        self.assertEqual(normalize('００１２３４','number',6),'001234');self.assertEqual(normalize('328,500','number',0),'328500')
        for text in ('12X456','12345','12.345','1,23,456',''):
            with self.assertRaises(Unreadable):normalize(text,'number',6)
    def test_region_and_options(self):
        validate_ocr(args(),(80,80))
        for kw in ({'ocr_region':[0,0,80,80]},{'digits':65},{'attempts':0},{'name':'현재항목'},{'confidence':101}):
            with self.assertRaises(ValueError):validate_ocr(args(**kw),(80,80))
    def test_numeric_saved_value_plain_adb(self):
        a=Fake();a.text=lambda v:a.actions.append(('plain',v));a.clear_text=lambda:a.actions.append(('clear',))
        d=doc([step('ocr',**args()),step('text',value='$인식값',clear=True)])
        with patch('macro.ocr14.read_screen',return_value=('001234',94.0)):
            run_studio(a,d,['x'],Control(),lambda _:None)
        self.assertEqual(a.actions,[('clear',),('plain','001234')])
    def test_ocr_retry_and_branch(self):
        a=Fake();d=doc([step('ocr',**args()),step('if',left='$인식값',right='100000',compare='>=',yes='group:b',no='next'),step('wait',seconds=0),step('click',x=5,y=5)])
        d['groups']={'b':{'name':'성공','branch_only':True}};d['steps'][3]['group']='b'
        with patch('macro.ocr14.read_screen',side_effect=[Unreadable('test'),('328500',92.0)]) as read:
            run_studio(a,d,['x'],Control(),lambda _:None);self.assertEqual(read.call_count,2)
        self.assertEqual(a.actions,[('tap',[5,5])])
    def test_failed_ocr_never_reuses_previous(self):
        a=Fake();a.text=lambda v:self.fail('stale value');a.clear_text=lambda:self.fail('must not clear')
        for behavior in ('정지','건너뛰기'):
            d=doc([step('set',name='인식값',value='123456'),step('ocr',**args(attempts=1,on_failure=behavior)),step('text',value='$인식값',clear=True)])
            with patch('macro.ocr14.read_screen',side_effect=Unreadable('test')):
                with self.assertRaises((RuntimeError,ValueError)):run_studio(a,d,['x'],Control(),lambda _:None)
    def test_real_local_ocr(self):
        if not shutil.which('tesseract'):self.skipTest('Tesseract unavailable')
        im=Image.new('RGB',(350,100),'#444451');font=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf',46) if __import__('os').path.exists('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf') else ImageFont.load_default(size=46)
        ImageDraw.Draw(im).text((30,12),'001234',font=font,fill='white');v,score=read_screen(im,args(ocr_region=[0,0,349,99],confidence=60));self.assertEqual(v,'001234');self.assertGreaterEqual(score,60)
    def test_ocr_editor_values_and_cursor(self):
        root=tk.Tk();root.withdraw()
        try:
            e=Editor.__new__(Editor);e.op='ocr';e.d=args();e.entries={k:(tk.StringVar(root,value=str(v)),v) for k,v in e.d.items() if k!='ocr_region'};e.im=Image.new('RGB',(80,80));e.fresh=True;e.crop=(1,2,55,60);self.assertEqual(e.values()['ocr_region'],[1,2,55,60])
            field=text_entry(root);field.insert(0,'가나다');field.icursor(1);field.insert('insert','라');self.assertEqual(field.get(),'가라나다');self.assertEqual(field.index('insert'),2)
        finally:root.destroy()
    def test_ocr_dialog_and_saved_choice(self):
        from types import SimpleNamespace
        root=tk.Tk();root.withdraw()
        try:
            app=SimpleNamespace(root=root,doc={'images':{},'size':[80,80],'steps':[step('ocr',**args())]},live=tk.BooleanVar(root,value=False),target=lambda:Fake())
            with patch.object(tk.Toplevel,'wait_window',return_value=None),patch.object(Editor,'request'),patch.object(Editor,'place_near'):
                e=Editor(app,'ocr',None);self.assertIn('ocr_mode',e.entries);self.assertTrue(hasattr(e,'testbtn'));e.close()
                e=Editor(app,'text',None);combos=[w for w in e.scroll.winfo_children() for w in w.winfo_children() if isinstance(w,tk.ttk.Combobox)];self.assertTrue(any('저장값: 인식값' in c.cget('values') for c in combos));e.close()
        finally:
            for timer in root.tk.call('after','info'):root.after_cancel(timer)
            root.destroy()
