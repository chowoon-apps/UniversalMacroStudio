"""Place actual top-level windows, never Tk's inner child HWND."""
import tkinter as tk

def place(win, root, width=None, height=None):
    if not win.winfo_exists():return
    win.update_idletasks()
    rw,rh=max(1,root.winfo_width()),max(1,root.winfo_height())
    w=min(width or max(win.winfo_reqwidth(),win.winfo_width()),max(1,rw-24))
    h=min(height or max(win.winfo_reqheight(),win.winfo_height()),max(1,rh-60))
    # Tk geometry controls client dimensions. The remaining margin covers borders/title.
    win.geometry(f'{w}x{h}')
    x=root.winfo_rootx()+max(0,(rw-w)//2); y=root.winfo_rooty()+max(0,(rh-h)//2)
    if win.tk.call('tk','windowingsystem')=='win32':
        try:
            import ctypes
            from ctypes import wintypes
            u=ctypes.windll.user32
            u.GetAncestor.argtypes=[wintypes.HWND,wintypes.UINT];u.GetAncestor.restype=wintypes.HWND
            u.SetWindowPos.argtypes=[wintypes.HWND,wintypes.HWND,ctypes.c_int,ctypes.c_int,ctypes.c_int,ctypes.c_int,wintypes.UINT]
            hwnd=u.GetAncestor(win.winfo_id(),2)
            if hwnd and u.SetWindowPos(hwnd,None,x,y,0,0,0x0001|0x0004|0x0010):return
        except Exception:pass
    win.geometry(f'{w}x{h}+{max(0,x)}+{max(0,y)}')

def install(root):
    def mapped(e):
        w=e.widget
        if isinstance(w,tk.Toplevel) and not getattr(w,'_placed08',False):
            w._placed08=True
            root.after_idle(lambda:place(w,root) if w.winfo_exists() else None)
    root.bind_all('<Map>',mapped,add='+')
