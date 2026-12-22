using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace UMS
{
    /// <summary>시험용 가짜 기기. 실제 기기에는 아무것도 보내지 않습니다.</summary>
    public class FakeDevice : IDevice
    {
        public string Serial { get; set; }
        public readonly List<string> Actions = new List<string>(); public Func<int, Frame> Screen; public int Shots;
        public FakeDevice() { Serial = "fake"; Screen = n => Frame.Solid(80, 80, Color.White); }
        void Add(string s) { lock (Actions) Actions.Add(s); }
        public Frame Screenshot() { return Screen(Shots++); }
        public void Tap(int x, int y) { Add("tap " + x + " " + y); }
        public void Swipe(int x, int y, int x2, int y2, int ms) { Add("swipe " + x + " " + y + " " + x2 + " " + y2 + " " + ms); }
        public void Text(string s) { Add("text " + s); }
        public void ClearText() { Add("clear"); }
        public void Back() { Add("back"); }
        public void Home() { Add("home"); }
        public string PrepareUnicode() { Add("ime on"); return "old"; }
        public void UnicodeText(string s) { Add("utext " + s); }
        public void RestoreIme(string old) { Add("ime off"); }
        public void CloseApp(string p) { Add("close " + p); }
        public void LaunchApp(string p) { Add("launch " + p); }
        public virtual void Restart(JObj a, Control c, Action<string> log, bool player) { Add(player ? "player" : "reboot"); }
    }

    /// <summary>Python 버전과 같은 입력을 넣어 결과를 비교하기 위한 통로(tests/parity.py가 사용).</summary>
    static class Parity
    {
        public static void Run(string input, string output)
        {
            var o = new List<object>();
            foreach (JObj c in (List<object>)Json.Parse(File.ReadAllText(input)))
            {
                object r;
                try { r = One(c); }
                catch (Unreadable) { r = "ERR"; }
                catch (UserError) { r = "ERR"; }
                o.Add(r);
            }
            Json.Save(output, o);
        }
        static object One(JObj c)
        {
            switch (c.Str("kind"))
            {
                case "json": return Json.Write(c["value"], c.Bool("indent"));
                case "key": return Spec.JournalKey(c.Obj("doc"), c.Str("serial"), c.Arr("items").Cast<string>().ToList());
                case "validate": Spec.Validate(c.Obj("doc")); return "ok";
                case "compare": return Spec.CompareValues(c.Str("l"), c.Str("r"), c.Str("cmp"));
                case "normalize": return Ocr.Normalize(c.Str("raw"), c.Str("mode"), c.Int("digits"));
                case "find": { var m = Finder.Find(Frame.FromBase64(c.Str("frame")), c.Obj("spec")); return JObj.Of("box", m.Found ? Py.List(m.Box) : null, "score", m.Score); }
                case "message": return Coupon.MessageScore(Frame.FromBase64(c.Str("frame")), Py.Ints(c["point"]), c.Str("ref"));
                case "button": return Coupon.ButtonMatches(Frame.FromBase64(c.Str("frame")), Py.Ints(c["point"]), c.Str("ref"));
                case "ocr": { double s; return Ocr.Read(Frame.FromBase64(c.Str("frame")), c.Obj("args"), () => { }, out s); }
                case "relocate": { var d = c.Obj("doc"); Organize.Relocate(d, Py.Ints(c["ids"]), c.Int("boundary"), c["group"] as string, c.Bool("whole")); return d["steps"]; }
                case "delete": { var d = c.Obj("doc"); Organize.Delete(d, Py.Ints(c["ids"])); return d["steps"]; }
                case "duplicate": { var d = c.Obj("doc"); Organize.Duplicate(d, Py.Ints(c["ids"]), c.Int("boundary"), c["group"] as string); return d["steps"]; }
                case "run":
                    {
                        var dev = new FakeDevice(); int from = c.Int("from", 0), until = c.Int("until", 9999);
                        dev.Screen = n => { var f = Frame.Solid(80, 80, Color.White); if (n >= from && n < until) { f.Fill(12, 15, 7, 5, Color.Red); f.Fill(14, 16, 2, 2, Color.Blue); } return f; };
                        var ctl = new Control(); if (c["stop_after"] != null) ctl.StopAfter = c.Int("stop_after"); var ev = new List<object>(); var fin = new List<object>(); string err = null;
                        try
                        {
                            Engine.Run(dev, c.Obj("doc"), c.Arr("items").Cast<string>().ToList(), ctl, new RunOptions
                            {
                                Start = c.Int("start"), Test = c.Bool("test"), Group = c["group"] as string, FinishAction = c.Bool("finish"),
                                OnStep = e => ev.Add(e.Index + " " + e.State + " " + string.Join(",", e.Values.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value))),
                                OnFinish = (x, r) => fin.Add(x + "=" + r)
                            });
                        }
                        catch (UserError) { err = "ERR"; }
                        return JObj.Of("actions", dev.Actions.Cast<object>().ToList(), "events", ev, "finished", fin, "error", err, "reached", ctl.ReachedStop);
                    }
            }
            throw new InvalidOperationException(c.Str("kind"));
        }
    }
}
