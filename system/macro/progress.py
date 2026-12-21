"""Crash-safe local coupon journal. Pending actions are never silently replayed."""
import hashlib, json, os, threading
from pathlib import Path
class Journal:
    def __init__(self,path):
        self.path=Path(path); self.lock=threading.RLock()
    def read(self):
        if not self.path.exists(): return {}
        return json.loads(self.path.read_text(encoding='utf-8'))
    def write(self,data):
        self.path.parent.mkdir(parents=True,exist_ok=True)
        tmp=self.path.with_suffix('.tmp')
        with tmp.open('w',encoding='utf-8') as f:
            json.dump(data,f,ensure_ascii=False,indent=2); f.flush(); os.fsync(f.fileno())
        os.replace(tmp,self.path)
    @staticmethod
    def key(profile,serial,codes):
        return hashlib.sha256(json.dumps([profile,serial,codes],ensure_ascii=False).encode()).hexdigest()
    def begin(self,key,code):
        with self.lock:
            d=self.read(); r=d.setdefault(key,{'done':{},'pending':None}); r['pending']=code; self.write(d)
    def finish(self,key,code,outcome):
        with self.lock:
            d=self.read(); r=d.setdefault(key,{'done':{},'pending':None}); r['done'][code]=outcome; r['pending']=None; self.write(d)
    def state(self,key):
        with self.lock:return self.read().get(key,{'done':{},'pending':None})
    def reset(self,key):
        with self.lock:
            d=self.read(); d.pop(key,None); self.write(d)
    def clear_pending(self,key):
        with self.lock:
            d=self.read(); d[key]['pending']=None; self.write(d)
