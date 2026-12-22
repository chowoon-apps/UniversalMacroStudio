using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace UMS
{
    public sealed class Cancelled : Exception { }

    /// <summary>실행 중 일시정지·정지·예약을 화면과 엔진이 함께 쓰는 곳.</summary>
    public sealed class Control
    {
        public readonly ManualResetEventSlim Stop = new ManualResetEventSlim(false);
        public volatile bool Paused, Parked, SafeStop, SingleStep, ReachedStop, TimedOut;
        volatile int stopAfter = -1;
        public int StopAfter { get { return stopAfter; } set { stopAfter = value; } }
        long scale = BitConverter.DoubleToInt64Bits(1.0);
        public double Scale { get { return BitConverter.Int64BitsToDouble(Interlocked.Read(ref scale)); } set { Interlocked.Exchange(ref scale, BitConverter.DoubleToInt64Bits(value)); } }
        readonly Dictionary<string, double> times = new Dictionary<string, double>();
        public void SetTime(int index, string key, double v) { lock (times) times[index + "/" + key] = v; }
        public void ApplyTimes(int index, JObj args) { lock (times) foreach (var k in new[] { "seconds", "delay", "timeout" }) { double v; if (times.TryGetValue(index + "/" + k, out v)) args[k] = v; } }
        readonly Stopwatch clock = Stopwatch.StartNew(); internal double Deadline = double.MaxValue;
        internal double Now { get { return clock.Elapsed.TotalSeconds; } }

        public void Checkpoint()
        {
            try { while (Paused) { Parked = true; if (Stop.Wait(80)) throw new Cancelled(); } }
            finally { Parked = false; }
            if (Stop.IsSet) throw new Cancelled();
            if (Now >= Deadline) { TimedOut = true; throw new Cancelled(); }
        }
        public void Wait(double seconds)
        {
            while (seconds > 0)
            {
                Checkpoint(); double step = Math.Min(.08, seconds); var w = Stopwatch.StartNew();
                if (Stop.Wait(Math.Max(1, (int)(step * 1000)))) throw new Cancelled();
                seconds -= Math.Max(step, w.Elapsed.TotalSeconds);
            }
            Checkpoint();
        }
    }

    public sealed class StepEvent { public int Index; public string State; public Dictionary<string, string> Values; }
    public enum RunResult { Completed, StopCommand, StopTarget, Cancelled, SafeStopped, Single }

    public sealed class RunOptions
    {
        public int Start; public bool Test, FinishAction; public string Group;
        public Action<string> Log = s => { }; public Action<Frame> OnFrame = f => { }; public Action<StepEvent> OnStep = e => { };
        public Action<string> OnBegin = s => { }; public Action<string, string> OnFinish = (a, b) => { };
        public Random Random = new Random(Guid.NewGuid().GetHashCode()); // 시각으로 만들면 잇달아 실행할 때 같은 위치가 나옴
    }

    /// <summary>매크로 실행 엔진. Python 0.15의 run_studio와 같은 순서로 동작합니다.</summary>
    public static class Engine
    {
        sealed class Shared { public int Calls; }
        sealed class Call { public int Return, End; public string Group; }

        public static RunResult Run(IDevice dev, JObj doc, List<string> items, Control ctl, RunOptions opt) { return new Session(dev, doc, ctl, opt, null, new List<string>()).Run(items); }

        sealed class Session
        {
            readonly IDevice dev; readonly JObj doc, images; readonly Control ctl; readonly RunOptions opt; readonly Shared shared; readonly List<string> stack; readonly bool root;
            readonly List<JObj> steps; readonly int w, h; readonly double limit; double localDeadline; string oldIme;
            Dictionary<string, string> vars = new Dictionary<string, string>(); readonly List<Call> calls = new List<Call>(); int i;

            public Session(IDevice d, JObj doc, Control ctl, RunOptions opt, Shared shared, List<string> stack)
            {
                Spec.Validate(doc); dev = d; this.doc = doc; this.ctl = ctl; this.opt = opt; this.stack = stack; root = shared == null; this.shared = shared ?? new Shared();
                steps = Spec.Steps(doc); images = doc.Obj("images") ?? new JObj(); var size = Spec.Size(doc); limit = doc.Dbl("limit", 1800);
                if (size == null || steps.Count == 0 || opt.Start < 0 || opt.Start >= steps.Count || !(limit >= 1 && limit <= 86400)) throw new UserError("기준 해상도, 명령어 또는 최대 실행 시간을 확인하세요.");
                w = size[0]; h = size[1];
                if (stack.Count > 5) throw new UserError("다른 매크로를 5단계보다 깊게 이어 부를 수 없습니다.");
            }

            Frame Shot()
            {
                ctl.Checkpoint(); var f = dev.Screenshot(); opt.OnFrame(f);
                if (f.W != w || f.H != h) throw new UserError("화면 해상도가 바뀌어 멈췄습니다. 기준 " + w + "×" + h + ", 현재 " + f.W + "×" + f.H + ". [실행 설정] 탭의 [지금 화면 크기에 맞추기…]를 쓰거나 앱플레이어 해상도를 되돌리세요.");
                return f;
            }
            int[] Pt(int x, int y) { if (x < 0 || x >= w || y < 0 || y >= h) throw new UserError("화면 밖 좌표"); return new[] { x, y }; }
            int[] Pick(int[] p, int[] r)
            {
                p = Pt(p[0], p[1]); if (r == null) return p;
                Pt(r[0], r[1]); Pt(r[2], r[3]);
                if (p[0] < r[0] || p[0] > r[2] || p[1] < r[1] || p[1] > r[3]) throw new UserError("기준 좌표가 클릭 범위 밖");
                return new[] { opt.Random.Next(r[0], r[2] + 1), opt.Random.Next(r[1], r[3] + 1) };
            }
            void Tap(int[] p, int[] region) { p = Pick(p, region); ctl.Checkpoint(); dev.Tap(p[0], p[1]); }
            string Get(object v)
            {
                string s = v as string;
                if (s == null || !s.StartsWith("$")) return Py.Str(v);
                string r; if (vars.TryGetValue(s.Substring(1), out r)) return r;
                throw new UserError("아직 저장되지 않은 값입니다: " + s.Substring(1));
            }
            void WaitFor(object v)
            {
                double t = Py.Float(v is string ? Get(v) : v);
                if (!(t >= 0 && t <= 600)) throw new UserError("대기 시간은 0~600초여야 합니다.");
                ctl.Wait(t * ctl.Scale);
            }
            int Goto(object v)
            {
                if (Spec.IsNext(v)) return i + 1;
                string g = Spec.GroupRef(v);
                if (g != null)
                {
                    int first = steps.FindIndex(s => Spec.Group(s) == g); if (first < 0) return i + 1;
                    if (calls.Any(c => c.Group == g) || calls.Count >= 16) throw new UserError("순환 그룹 호출 또는 최대 깊이 초과");
                    calls.Add(new Call { Return = i + 1, Group = g, End = steps.FindLastIndex(s => Spec.Group(s) == g) + 1 }); return first;
                }
                int n = Py.Int(v) - 1;
                if (n < 0 || n >= steps.Count) throw new UserError("이동할 단계가 없습니다: " + (n + 1) + "번");
                if (calls.Count > 0 && Spec.Group(steps[n]) != calls[calls.Count - 1].Group) throw new UserError("호출한 그룹 밖의 단계로는 이동할 수 없습니다.");
                return n;
            }
            void Event(string state) { if (root) opt.OnStep(new StepEvent { Index = i, State = state, Values = new Dictionary<string, string>(vars) }); }

            bool NeedsIme()
            {
                var numeric = new HashSet<string>(steps.Where(s => s.Str("op") == "ocr" && Spec.Args(s).Str("ocr_mode") == "숫자만" && Spec.Args(s).Int("digits") > 0).Select(s => Spec.Args(s).Str("name")));
                return steps.Any(s => { if (s.Str("op") != "text" || !s.Bool("enabled", true)) return false; string v = Spec.Args(s).Str("value"); return !Spec.PlainText.IsMatch(v) && !(v.StartsWith("$") && numeric.Contains(v.Substring(1))); });
            }

            public RunResult Run(List<string> items)
            {
                double previous = ctl.Deadline;
                if (root) ctl.Deadline = ctl.Now + limit;
                localDeadline = Math.Min(ctl.Deadline, ctl.Now + limit); ctl.Deadline = localDeadline;
                try
                {
                    Shot();
                    if (NeedsIme()) oldIme = dev.PrepareUnicode(); // 입력 도중에 키보드가 바뀌지 않도록 미리 전환
                    int start = opt.Start;
                    foreach (var item in items)
                    {
                        if (root && ctl.SafeStop) return RunResult.SafeStopped;
                        string outcome; var end = RunItem(item, start, out outcome);
                        if (end != null) return end.Value;
                        opt.OnFinish(item, outcome); start = 0;
                    }
                    if (root && opt.FinishAction && !ctl.SafeStop)
                    {
                        string mode = doc.Str("finish_mode");
                        if (mode == "게임 종료" || mode == "게임 재실행")
                        {
                            ctl.Checkpoint(); dev.CloseApp(doc.Str("finish_package")); opt.Log("정상 완료 후 게임 종료");
                            if (mode == "게임 재실행") { ctl.Wait(3); dev.LaunchApp(doc.Str("finish_package")); opt.Log("정상 완료 후 게임 재실행"); }
                        }
                    }
                    return RunResult.Completed;
                }
                catch (Cancelled)
                {
                    if (!root) throw;
                    opt.Log(ctl.TimedOut ? "최대 실행 시간이 되어 멈췄습니다. 처리 중이던 항목을 확인하세요." : "정지했습니다. 처리 중이던 항목을 확인하세요."); return RunResult.Cancelled;
                }
                catch (Exception) { Event("실패"); throw; }
                finally
                {
                    try { if (oldIme != null) dev.RestoreIme(oldIme); }
                    finally
                    {
                        if (!root) ctl.Deadline = previous;
                        else if (ctl.StopAfter >= 0 && !ctl.ReachedStop && !ctl.Stop.IsSet) opt.Log("지정한 정지 위치에 도달하지 못했습니다.");
                    }
                }
            }

            RunResult? RunItem(string item, int start, out string outcome)
            {
                vars = new Dictionary<string, string> { { "현재항목", item } }; outcome = "완료"; i = start; calls.Clear(); Call stopFrame = null; int stopIndex = -1; opt.OnBegin(item);
                if (opt.Group != null)
                {
                    int first = steps.FindIndex(s => Spec.Group(s) == opt.Group), last = steps.FindLastIndex(s => Spec.Group(s) == opt.Group);
                    if (first < 0) throw new UserError("빈 그룹입니다.");
                    calls.Add(new Call { Return = steps.Count, Group = opt.Group, End = last + 1 }); i = start >= first && start <= last ? start : first;
                }
                while (i < steps.Count || calls.Count > 0)
                {
                    if (calls.Count > 0 && i == calls[calls.Count - 1].End)
                    {
                        var back = calls[calls.Count - 1]; calls.RemoveAt(calls.Count - 1); i = back.Return;
                        if (root && stopFrame == back && ctl.StopAfter == stopIndex) { ctl.ReachedStop = true; opt.Log((stopIndex + 1) + "번 명령어와 호출한 그룹까지 마치고 정지"); return RunResult.StopTarget; }
                        if (opt.Test && calls.Count == 0) return RunResult.Single;
                        continue;
                    }
                    if (i >= steps.Count) break;
                    var s = steps[i]; string gid = Spec.Group(s);
                    if (!opt.Test && Spec.BranchOnly(doc, gid) && (calls.Count == 0 || calls[calls.Count - 1].Group != gid)) { i++; continue; }
                    ctl.Checkpoint();
                    if (++shared.Calls > 20000) throw new UserError("한 번에 실행할 수 있는 최대 동작 수(20,000)를 넘었습니다.");
                    if (!s.Bool("enabled", true)) { i++; continue; }
                    var a = Spec.Args(s).Clone(); if (root) ctl.ApplyTimes(i, a);
                    if (s.Bool("breakpoint")) ctl.Paused = true;
                    int depth = calls.Count; Event("실행 중"); ctl.Checkpoint();
                    string op = s.Str("op"); opt.Log(item + " · " + (i + 1) + "단계 " + Spec.TitleOf(s)); int next = i + 1;
                    if (op == "stop") { opt.Log("작업 종료 명령"); return RunResult.StopCommand; }
                    next = Execute(op, a, item, ref outcome);
                    Event("완료");
                    if (ctl.Stop.IsSet) throw new Cancelled();
                    if (root && ctl.StopAfter == i)
                    {
                        if (calls.Count > depth) { stopFrame = calls[calls.Count - 1]; stopIndex = i; }
                        else { ctl.ReachedStop = true; opt.Log((i + 1) + "번 명령어까지 마치고 정지"); return RunResult.StopTarget; }
                    }
                    if (ctl.SingleStep) { ctl.SingleStep = false; ctl.Paused = true; }
                    if (opt.Test && calls.Count == 0) return RunResult.Single;
                    i = next;
                }
                return null;
            }

            int Execute(string op, JObj a, string item, ref string outcome)
            {
                switch (op)
                {
                    case "click": case "double": case "hold":
                        {
                            Shot(); var p = Pick(new[] { a.Int("x"), a.Int("y") }, Spec.ClickRegion(a, w, h)); ctl.Checkpoint();
                            if (op == "hold") dev.Swipe(p[0], p[1], p[0], p[1], a.Int("ms", 700));
                            else { dev.Tap(p[0], p[1]); if (op == "double") { ctl.Wait(.12); dev.Tap(p[0], p[1]); } }
                            WaitFor(a["delay"] ?? 0L); break;
                        }
                    case "swipe":
                        {
                            Shot(); var p = Pt(a.Int("x"), a.Int("y")); var q = Pt(a.Int("x2"), a.Int("y2")); dev.Swipe(p[0], p[1], q[0], q[1], a.Int("ms", 350)); WaitFor(a["delay"] ?? 0L); break;
                        }
                    case "wait": WaitFor(a["seconds"]); break;
                    case "text":
                        {
                            Shot(); string v = Get(a["value"]);
                            if (v.Length > 64) throw new UserError("문자 입력은 64자까지 됩니다.");
                            if (v == "") throw new UserError("입력할 값이 비어 있습니다.");
                            if (oldIme == null && !Spec.PlainText.IsMatch(v)) oldIme = dev.PrepareUnicode();
                            ctl.Checkpoint(); if (a.Bool("clear")) dev.ClearText();
                            ctl.Checkpoint(); if (oldIme != null) dev.UnicodeText(v); else dev.Text(v); break;
                        }
                    case "clear": Shot(); dev.ClearText(); break;
                    case "back": Shot(); dev.Back(); break;
                    case "home": Shot(); dev.Home(); break;
                    case "image_click": case "image_wait": case "image_gone": case "image_branch":
                        {
                            double end = ctl.Now + a.Dbl("timeout", 5); Match m; bool ok; var spec = images.Obj(a.Str("image"));
                            while (true) { m = Finder.Find(Shot(), spec); ok = op == "image_gone" ? !m.Found : m.Found; if (ok || ctl.Now >= end) break; ctl.Wait(.2); }
                            opt.Log("이미지 일치율 " + (m.Score * 100).ToString("0.0", Py.Inv) + "%");
                            if (op == "image_branch") return Goto(m.Found ? a["yes"] : a["no"]);
                            if (!ok) throw new UserError(op == "image_gone" ? "이미지가 사라지지 않았습니다: " + a.Str("image") : "이미지를 찾지 못했습니다: " + a.Str("image"));
                            if (op == "image_click") Tap(new[] { (m.Box[0] + m.Box[2]) / 2, (m.Box[1] + m.Box[3]) / 2 }, a.Bool("random_inside") ? m.Box : null);
                            break;
                        }
                    case "result":
                        {
                            double end = ctl.Now + a.Dbl("timeout", 5); JObj found; var cases = a.Arr("cases") ?? new List<object>();
                            while (true) { found = Coupon.Classify(Shot(), cases); if (found != null || ctl.Now >= end) break; ctl.Wait(.25); }
                            if (found == null) throw new UserError("알 수 없는 결과 팝업이라 누르지 않고 멈췄습니다.");
                            Tap(Py.Ints(found["button_point"]), Py.Ints(found["region"])); WaitFor(a["delay"] ?? .7);
                            if (Coupon.Classify(Shot(), cases) != null) throw new UserError("결과 팝업이 닫히지 않았습니다.");
                            outcome = found.Str("label"); opt.Log(item + ": " + outcome); break;
                        }
                    case "record": outcome = Get(a["value"]); break;
                    case "ocr":
                        {
                            string name = a.Str("name"); vars.Remove(name); int n = a.Int("attempts", 3); // 실패했을 때 예전 값을 쓰지 않도록 먼저 지움
                            for (int k = 1; k <= n; k++)
                            {
                                ctl.Checkpoint();
                                try { double sc; string v = Ocr.Read(Shot(), a, ctl.Checkpoint, out sc); vars[name] = v; opt.Log("읽은 값 저장: " + name + " (신뢰도 " + sc.ToString("0.0", Py.Inv) + "%)"); break; }
                                catch (Unreadable e)
                                {
                                    opt.Log("문자 인식 " + k + "/" + n + " 실패: " + e.Message);
                                    if (k < n) { ctl.Wait(.3); continue; }
                                    if (a.Str("on_failure", "정지") != "건너뛰기") throw new UserError("문자·숫자를 읽지 못해 입력하지 않고 멈췄습니다.", e);
                                }
                            }
                            break;
                        }
                    case "set": vars[a.Str("name")] = Get(a["value"]); break;
                    case "if": return Goto(Spec.CompareValues(Get(a["left"]), Get(a["right"]), a.Str("compare")) ? a["yes"] : a["no"]);
                    case "goto": return Goto(a["step"]);
                    case "call_group": return Goto(a["target"]);
                    case "app_restart":
                        dev.CloseApp(a.Str("package")); ctl.Wait(a.Dbl("restart_delay", 3)); ctl.Checkpoint(); dev.LaunchApp(a.Str("package"));
                        WaitFor(a["seconds"] ?? 5L); Shot(); return Goto(a["target"] ?? "next");
                    case "app_launch": case "app_close": case "player_restart": case "android_reboot":
                        ctl.Checkpoint();
                        if (op == "app_launch") dev.LaunchApp(a.Str("package"));
                        else if (op == "app_close") dev.CloseApp(a.Str("package"));
                        else { dev.Restart(a, ctl, opt.Log, op == "player_restart"); if (a.Str("package") != "") { ctl.Checkpoint(); dev.LaunchApp(a.Str("package")); } }
                        if (op != "app_close") { WaitFor(a["seconds"] ?? 0L); Shot(); }
                        return Goto(a["target"] ?? "next");
                    case "call": CallFile(a, item); break;
                    default: throw new UserError("지원하지 않는 명령: " + op);
                }
                return i + 1;
            }

            void CallFile(JObj a, string item)
            {
                string path = Path.GetFullPath(a.Str("path")), name = Path.GetFileName(path);
                if (stack.Contains(path, StringComparer.OrdinalIgnoreCase)) throw new UserError("매크로가 서로를 끝없이 부르고 있어 멈췄습니다: " + name);
                int repeat = a.Int("repeat", 1); if (repeat < 1 || repeat > 100) throw new UserError("실행 횟수는 1~100");
                if (!File.Exists(path)) throw new UserError("매크로 파일이 없습니다: " + path);
                var child = Json.Load(path); var size = Spec.Size(child);
                if (size == null || size[0] != w || size[1] != h) throw new UserError("연결한 매크로의 기준 해상도가 다릅니다: " + name);
                var list = child.Bool("list_mode") ? Spec.Lines(child.Str("items")) : new List<string> { item };
                if (list.Count == 0) throw new UserError("연결한 매크로의 목록이 비어 있습니다: " + name);
                try
                {
                    for (int k = 1; k <= repeat; k++)
                    {
                        ctl.Checkpoint(); opt.Log("연결 매크로 시작: " + name + " (" + k + "/" + repeat + ")");
                        new Session(dev, child, ctl, new RunOptions { Log = opt.Log, OnFrame = opt.OnFrame, Random = opt.Random }, shared, stack.Concat(new[] { path }).ToList()).Run(list);
                    }
                    opt.Log("연결 매크로 완료: " + name);
                }
                catch (Cancelled) { throw; }
                catch (Exception e) { if (a.Str("on_error") != "건너뛰기") throw; opt.Log("연결 매크로 오류 후 건너뛰기: " + e.Message); }
            }
        }
    }
}
