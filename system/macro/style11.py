"""Stable notebook geometry, DPI-aware checkbox images and button hints."""
import tkinter as tk
from tkinter import ttk
from PIL import Image, ImageDraw, ImageTk

def apply(root, style):
    pad=(12,7,12,7)
    style.configure('TNotebook.Tab',padding=pad,background='#e6ecf8',foreground='#334155',borderwidth=1)
    style.map('TNotebook.Tab',padding=[('selected',pad),('!selected',pad)],expand=[('selected',(0,0,0,0)),('!selected',(0,0,0,0))],background=[('selected','#285ebc'),('active','#dbe6fa'),('!selected','#e6ecf8')],foreground=[('selected','#ffffff'),('!selected','#334155')],lightcolor=[('selected','#285ebc'),('!selected','#e6ecf8')])
    style.layout('TNotebook.Tab',[('Notebook.tab',{'sticky':'nswe','children':[('Notebook.padding',{'side':'top','sticky':'nswe','children':[('Notebook.label',{'side':'top','sticky':''})]})]})])
    style.configure('TButton',padding=(9,6),background='#e6ecf8',foreground='#24324b')
    style.map('TButton',background=[('disabled','#eef1f6'),('pressed','#bacdee'),('active','#d3dff5')],foreground=[('disabled','#929baa'),('!disabled','#24324b')])
    style.configure('Accent.TButton',background='#285ebc',foreground='white')
    style.map('Accent.TButton',background=[('disabled','#d8e0ed'),('pressed','#1d4691'),('active','#3470d0')],foreground=[('disabled','#8793a4'),('!disabled','#ffffff')])
    style.configure('TCombobox',fieldbackground='#ffffff',background='#ffffff',foreground='#24324b',selectbackground='#285ebc',selectforeground='#ffffff',arrowcolor='#334155')
    style.map('TCombobox',fieldbackground=[('disabled','#e9edf3'),('readonly','#ffffff')],background=[('disabled','#e9edf3'),('readonly','#ffffff'),('active','#ffffff')],foreground=[('disabled','#929baa'),('readonly','#24324b')],selectbackground=[('readonly','#ffffff')],selectforeground=[('readonly','#24324b')])
    size=max(15,min(32,round(17*float(root.tk.call('tk','scaling'))/(96/72))))
    def icon(on,disabled=False,alternate=False):
        im=Image.new('RGBA',(size*3,size*3),(0,0,0,0));d=ImageDraw.Draw(im);z=size*3
        fill=('#9ca9b9' if disabled else '#285ebc') if on or alternate else '#ffffff'
        d.rounded_rectangle((2,2,z-3,z-3),radius=max(3,z//7),fill=fill,outline='#a6b3c5' if disabled or not on else '#285ebc',width=max(2,z//15))
        if alternate:d.line((z*.25,z*.5,z*.75,z*.5),fill='white',width=max(3,z//9))
        elif on:d.line([(z*.22,z*.49),(z*.43,z*.7),(z*.79,z*.29)],fill='white',width=max(3,z//9),joint='curve')
        return ImageTk.PhotoImage(im.resize((size,size),Image.Resampling.LANCZOS),master=root)
    off,on,off_d,on_d,alt,alt_d=[icon(*args) for args in [(False,),(True,),(False,True),(True,True),(False,False,True),(False,True,True)]]
    root._check_images11=(off,on,off_d,on_d,alt,alt_d)
    style.element_create('UMS11.Check.indicator','image',off,('disabled','alternate',alt_d),('disabled','selected',on_d),('disabled',off_d),('alternate',alt),('selected',on),sticky='w',padding=(0,0,6,0))
    style.layout('TCheckbutton',[('Checkbutton.padding',{'sticky':'nswe','children':[('UMS11.Check.indicator',{'side':'left','sticky':'w'}),('Checkbutton.focus',{'side':'left','sticky':'w','children':[('Checkbutton.label',{'sticky':'nswe'})]})]})])
    style.configure('TCheckbutton',padding=(2,3));style.map('TCheckbutton',foreground=[('disabled','#929baa')])

class Hints:
    def __init__(self,root):self.root=root;self.pending=None;self.tip=None
    def add(self,w,text):
        w.bind('<Enter>',lambda e:self.schedule(w,text),add='+');w.bind('<Leave>',lambda e:self.hide(),add='+');w.bind('<ButtonPress>',lambda e:self.hide(),add='+');w.bind('<Destroy>',lambda e:self.hide(),add='+')
    def schedule(self,w,text):
        self.hide();self.pending=self.root.after(650,lambda:self.show(w,text))
    def show(self,w,text):
        self.pending=None
        if not w.winfo_exists():return
        self.tip=tk.Toplevel(self.root);self.tip.wm_overrideredirect(True);self.tip._placed08=True
        tk.Label(self.tip,text=text,justify='left',bg='#24324b',fg='white',padx=9,pady=6,wraplength=340).pack();self.tip.update_idletasks()
        x=min(w.winfo_rootx(),w.winfo_screenwidth()-self.tip.winfo_reqwidth()-5);y=w.winfo_rooty()+w.winfo_height()+4
        self.tip.geometry(f'+{max(0,x)}+{max(0,y)}')
    def hide(self):
        if self.pending is not None:self.root.after_cancel(self.pending);self.pending=None
        if self.tip is not None:
            if self.tip.winfo_exists():self.tip.destroy()
            self.tip=None
