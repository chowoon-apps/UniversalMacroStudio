"""Windowed entry point with persistent startup diagnostics."""
import sys,runpy,traceback
from pathlib import Path
base=Path(__file__).resolve().parent
folder=base.parent/'data';folder.mkdir(exist_ok=True)
with (folder/'startup.log').open('a',encoding='utf-8',buffering=1) as stream:
    sys.stdout=sys.stderr=stream
    try:runpy.run_path(str(base/'main.py'),run_name='__main__')
    except Exception:
        traceback.print_exc()
        import tkinter as tk
        from tkinter import messagebox
        root=tk.Tk();root.withdraw();messagebox.showerror('실행 오류','data/startup.log 파일에서 오류 내용을 확인하세요.');root.destroy()
