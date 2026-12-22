using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    /// <summary>켜져 있는 앱플레이어 찾기. 이 PC에서 실제로 열려 있는 포트만 확인하고, 다른 컴퓨터에는 접속하지 않습니다.</summary>
    static class Finder2
    {
        /// <summary>앱플레이어들이 ADB용으로 쓰는 포트만 골라냅니다.</summary>
        public static List<int> Candidates(IEnumerable<int> open)
        {
            return open.Distinct().Where(p => p == 7555 || (p >= 16384 && p <= 17408 && (p - 16384) % 32 == 0) || (p >= 5555 && p <= 5755 && p % 2 == 1) || p == 62001 || (p >= 62025 && p <= 62060) || (p >= 21503 && p <= 21603 && (p - 21503) % 10 == 0))
                .OrderBy(p => p >= 16384 && p <= 17408 ? 0 : 1).ThenBy(p => p).Take(12).ToList();
        }
        static IEnumerable<int> OpenPorts() { try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).ToList(); } catch (NetworkInformationException) { return new int[0]; } }

        static readonly string[] names = { "mumu", "dnplayer", "ldplayer", "hd-player", "nox", "memu" };
        /// <summary>켜져 있는 앱플레이어의 폴더에서 ADB 실행 파일을 찾습니다.</summary>
        public static string RunningAdb()
        {
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (!names.Any(n => p.ProcessName.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) continue; string f = Near(Path.GetDirectoryName(p.MainModule.FileName)); if (f != null) return f; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { } // 권한이 없거나 막 꺼진 프로그램
            return "";
        }
        public static string Near(string dir)
        {
            for (int up = 0; dir != null && up < 3; up++, dir = Path.GetDirectoryName(dir))
                foreach (var s in new[] { "", "shell", "nx_main" }) foreach (var n in new[] { "adb.exe", "HD-Adb.exe", "nox_adb.exe" }) { string f = Path.Combine(dir, s, n); if (File.Exists(f)) return f; }
            return null;
        }
        /// <summary>[이름, 상태] 목록. 자동으로 잡힌 기기가 없을 때만 열린 포트와 저장된 주소로 접속을 시도합니다.</summary>
        public static List<string[]> Devices(Adb a, string endpoint, bool connect, Action<string> log)
        {
            var l = a.Devices(); Func<bool> any = () => l.Any(x => x[1] == "device"); Action<string> go = ep => { try { string r = a.Connect(ep); if (connect) log(r); } catch (UserError e) { if (connect) log(e.Message); } };
            if (connect) { go(endpoint); l = a.Devices(); }
            if (!any()) { foreach (int p in Candidates(OpenPorts())) go("127.0.0.1:" + p); l = a.Devices(); }
            return l;
        }
    }

    /// <summary>처음 쓰는 사람을 위한 예제. 위치나 이미지를 정하지 않은 명령어는 '설정 필요' 상태라 실행되지 않습니다.</summary>
    static class Templates
    {
        public static readonly string[][] All =
        {
            new[] { "coupon", "쿠폰 여러 개 입력하기", "코드 목록을 한 줄씩 넣으며 반복합니다. 입력칸과 버튼 위치만 정하면 됩니다." },
            new[] { "reward", "버튼이 보일 때마다 누르기", "보상 버튼 같은 이미지가 나타나면 누르고, 없으면 기다렸다가 다시 봅니다." },
            new[] { "daily", "게임 켜고 정해진 일 하기", "앱을 실행하고, 시작 화면을 기다린 뒤 버튼을 누르고, 끝나면 앱을 닫습니다." },
        };
        static JObj S(string op, string title, bool todo, params object[] a)
        {
            var d = Spec.Defaults(op); var o = JObj.Of(a); foreach (var k in o.Keys) d[k] = o[k]; if (todo && d.Has("x")) { d["x"] = -1L; d["y"] = -1L; } // 혹시 실행되더라도 화면 밖 좌표라 눌리지 않음
            var s = JObj.Of("op", op, "title", title, "args", d); if (todo) s["todo"] = true; return s;
        }
        static JObj In(JObj s, string g) { s["group"] = g; return s; }
        public static JObj Make(string id)
        {
            var d = Spec.Blank(All.First(x => x[0] == id)[1]); string g = Guid.NewGuid().ToString("N"); List<object> s;
            if (id == "coupon")
            {
                d["list_mode"] = true; s = new List<object> { S("click", "쿠폰 입력칸 누르기", true, "delay", .7), S("text", "쿠폰 코드 넣기", false), S("wait", "", false, "seconds", .5), S("click", "확인 버튼 누르기", true, "delay", 2.0), S("click", "결과 창 닫기", true, "delay", 1.0) };
            }
            else if (id == "reward")
            {
                d.Obj("groups")[g] = JObj.Of("name", "버튼 누르기", "branch_only", true, "collapsed", false);
                s = new List<object> { S("image_branch", "버튼이 보이나요?", true, "timeout", 1.0, "yes", "group:" + g, "no", "next"), S("wait", "잠시 기다리기", false, "seconds", 5.0), S("goto", "처음으로", false, "step", 1), In(S("image_click", "보이는 버튼 누르기", true, "timeout", 3.0), g), In(S("wait", "", false, "seconds", 1.0), g) };
            }
            else s = new List<object> { S("app_launch", "게임 켜기", true), S("image_wait", "시작 화면 기다리기", true, "timeout", 60.0), S("image_click", "시작 버튼 누르기", true, "timeout", 10.0), S("wait", "", false, "seconds", 5.0), S("app_close", "게임 닫기", true) };
            d["steps"] = s; return d;
        }
    }

    /// <summary>다른 해상도에서 만든 매크로를 지금 화면 크기에 맞춥니다.</summary>
    static class Rescale
    {
        public static bool SameShape(int[] a, int[] b) { double x = (double)b[0] / a[0], y = (double)b[1] / a[1]; return Math.Abs(x / y - 1) < .01; }
        public static JObj Run(JObj doc, int w, int h)
        {
            var from = Spec.Size(doc); if (from == null) throw new UserError("기준 해상도가 없는 매크로입니다."); if (!SameShape(from, new[] { w, h })) throw new UserError("화면 비율이 달라 자동으로 맞출 수 없습니다. 앱플레이어 해상도를 " + from[0] + "×" + from[1] + "로 바꾸거나 위치를 다시 지정하세요.");
            double x = (double)w / from[0], y = (double)h / from[1]; var d = doc.Clone(); d["size"] = Py.List(w, h); Func<double, double, int, int> at = (v, k, max) => Math.Max(0, Math.Min(max - 1, (int)Math.Floor((v + .5) * k)));
            Func<object, bool, object> box = (o, open) => { var b = Py.Ints(o); if (b == null || b.Length != 4) return o; if (open) return Py.List((int)Math.Floor(b[0] * x), (int)Math.Floor(b[1] * y), Math.Min(w, (int)Math.Ceiling(b[2] * x)), Math.Min(h, (int)Math.Ceiling(b[3] * y))); return Py.List(at(b[0], x, w), at(b[1], y, h), at(b[2], x, w), at(b[3], y, h)); };
            foreach (var s in Spec.Steps(d))
            {
                if (s.Bool("todo")) continue; var a = Spec.Args(s);
                foreach (var k in new[] { "x", "x2" }) if (a.Has(k)) a[k] = at(a.Int(k), x, w); foreach (var k in new[] { "y", "y2" }) if (a.Has(k)) a[k] = at(a.Int(k), y, h);
                if (a.Has("rx")) a["rx"] = Math.Max(0, Math.Min((int)(a.Int("rx") * x), Math.Min(a.Int("x"), w - 1 - a.Int("x")))); if (a.Has("ry")) a["ry"] = Math.Max(0, Math.Min((int)(a.Int("ry") * y), Math.Min(a.Int("y"), h - 1 - a.Int("y"))));
                foreach (var k in new[] { "region", "ocr_region" }) if (a[k] != null) a[k] = box(a[k], false);
                foreach (var c in (a.Arr("cases") ?? new List<object>()).OfType<JObj>()) { foreach (var k in new[] { "message_point", "button_point" }) { var p = Py.Ints(c[k]); if (p != null) c[k] = Py.List(at(p[0], x, w), at(p[1], y, h)); } if (c["region"] != null) c["region"] = box(c["region"], false); }
            }
            foreach (var n in d.Obj("images").Keys)
            {
                var i = d.Obj("images").Obj(n); var f = Frame.FromBase64(i.Str("png")); int nw = Math.Max(3, (int)Math.Round(f.W * x)), nh = Math.Max(3, (int)Math.Round(f.H * y)); i["png"] = new Frame(nw, nh, Resample.Run(f.Px, f.W, f.H, 3, nw, nh, Resample.Kind.Bicubic)).ToBase64(); if (i["search"] != null) i["search"] = box(i["search"], true);
            }
            return d;
        }
    }

    /// <summary>처음 실행할 때 나오는 도우미: 연결 확인 → 시작 방법 고르기.</summary>
    class StartGuide : Form
    {
        readonly MainForm app; readonly ScreenView view = new ScreenView { Dock = DockStyle.Fill, Hint = "앱플레이어를 켜고 기다려 주세요." }; readonly Label state = Ui.Text("", false, 560), head = Ui.Text(""); readonly ComboBox devices = Ui.Combo(new string[0], null); readonly System.Windows.Forms.Panel page = new System.Windows.Forms.Panel { Dock = DockStyle.Fill }; Button next, again; readonly List<RadioButton> picks = new List<RadioButton>(); bool filling;
        public string Choice; public int Page = 1; public bool Working;
        public StartGuide(MainForm app)
        {
            this.app = app; Text = "시작 도우미"; Font = Ui.Font; BackColor = Ui.Back; ForeColor = Ui.Ink; AutoScaleMode = AutoScaleMode.None; ShowInTaskbar = MinimizeBox = MaximizeBox = ShowIcon = false; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; ClientSize = new Size(Ui.S(620), Ui.S(560));
            var t = Ui.Table(new RowStyle(), new RowStyle(SizeType.Percent, 100), new RowStyle()); t.Padding = new Padding(Ui.S(20), Ui.S(14), Ui.S(20), Ui.S(14)); head.Font = Ui.Title; t.Controls.Add(head); t.Controls.Add(page); var foot = Ui.Row(); next = Ui.Btn("다음", Next, true); var later = Ui.Btn("나중에 하기", Close); next.MinimumSize = later.MinimumSize = new Size(Ui.S(110), Ui.S(34)); foot.Controls.Add(next); foot.Controls.Add(later); t.Controls.Add(foot); Controls.Add(t); CancelButton = later; later.DialogResult = DialogResult.Cancel; First(); Shown += (s, e) => Find();
        }
        void First()
        {
            head.Text = "1. 앱플레이어 연결"; var t = Ui.Table(new RowStyle(), new RowStyle(), new RowStyle(SizeType.Percent, 100)); t.Controls.Add(state); var r = Ui.Row(); devices.Width = Ui.S(220); devices.SelectedIndexChanged += (s, e) => { if (!filling && devices.SelectedItem != null) { app.UseDevice((string)devices.SelectedItem); Look(); } }; r.Controls.Add(devices); again = Ui.Btn("다시 찾기", Find); r.Controls.Add(again); r.Controls.Add(Ui.Btn("직접 설정…", () => { app.ConnectSettings(this); Find(); })); t.Controls.Add(r); view.Margin = new Padding(0, Ui.S(8), 0, Ui.S(8)); t.Controls.Add(view); page.Controls.Add(t);
        }
        void Find()
        {
            if (Working || Page != 1) return; Working = true; again.Enabled = false; state.Text = "켜져 있는 앱플레이어를 찾는 중입니다…";
            app.FindDevices((l, error) =>
            {
                Working = false; if (IsDisposed || Page != 1) return; again.Enabled = true; filling = true; devices.Items.Clear(); devices.Items.AddRange(l.Cast<object>().ToArray()); filling = false;
                if (l.Count == 0) { view.Frame = null; state.Text = error ?? "찾지 못했습니다. 앱플레이어를 켜고 완전히 뜬 다음 [다시 찾기]를 누르세요. 연결하지 않고 [다음]으로 넘어가도 됩니다."; return; }
                devices.SelectedIndex = Math.Max(0, l.IndexOf(app.DeviceName)); if (l.Count > 1) state.Text = "여러 개가 켜져 있습니다. 매크로를 쓸 화면을 고르세요.";
            });
        }
        void Look()
        {
            IDevice d; try { d = app.Device(); } catch (UserError e) { state.Text = e.Message; return; } Working = true; state.Text = "화면을 가져오는 중입니다…";
            Task.Run(() => d.Screenshot()).ContinueWith(t => app.Post(() => { Working = false; if (IsDisposed) return; if (t.IsFaulted) { view.Frame = null; state.Text = "연결은 되었지만 화면을 가져오지 못했습니다. " + MainForm.Why(t.Exception); return; } view.Frame = t.Result; app.ShowFrame(t.Result); state.Text = "연결되었습니다 (" + t.Result.W + "×" + t.Result.H + "). 아래 화면이 맞으면 [다음]을 누르세요."; }));
        }
        void Next()
        {
            if (Page == 2) { Choice = (string)picks.First(p => p.Checked).Tag; DialogResult = DialogResult.OK; if (!Modal) Close(); return; }
            Page = 2; head.Text = "2. 무엇부터 할까요?"; next.Text = "시작하기"; page.Controls.Clear(); var s = Ui.Stack(); s.Dock = DockStyle.Fill; Action<string, string, string> add = (id, name, help) => { var r = new RadioButton { Text = name, Font = Ui.Bold, AutoSize = true, Tag = id, Checked = picks.Count == 0, Margin = new Padding(0, Ui.S(10), 0, 0), UseMnemonic = false }; picks.Add(r); s.Controls.Add(r); var l = Ui.Text(help, true, 540); l.Margin = new Padding(Ui.S(20), Ui.S(1), 0, 0); s.Controls.Add(l); };
            foreach (var x in Templates.All) add(x[0], "예제: " + x[1], x[2]); add("blank", "빈 매크로로 시작", "명령어를 처음부터 하나씩 추가합니다."); add("file", "받은 매크로 파일 가져오기", "다른 사람이 내보낸 .json 파일을 엽니다."); add("old", "이전 버전(Python) 데이터 가져오기", "예전 폴더의 프로젝트, 이미지, 진행 기록을 복사합니다."); page.Controls.Add(s);
        }
        public void TestNext() { Next(); }
        public void TestPick(string id) { picks.First(p => (string)p.Tag == id).Checked = true; }
        public string StateText { get { return state.Text; } }
    }

    partial class MainForm
    {
        public string DeviceName { get { return Serial; } }
        public void UseDevice(string s) { if (!deviceBox.Items.Contains(s)) deviceBox.Items.Add(s); deviceBox.SelectedItem = s; }
        public Func<List<string>> FindHook; // 시험용
        /// <summary>알림창 없이 기기를 찾아 결과만 돌려줍니다.</summary>
        public void FindDevices(Action<List<string>, string> done)
        {
            if (adbPath == "" || !File.Exists(adbPath)) { adbPath = Adb.Find(AppInfo.Dir); } string path = adbPath, ep = endpoint; var hook = FindHook;
            Task.Run(() => { if (hook != null) return hook(); if (path == "") { path = Finder2.RunningAdb(); if (path == "") throw new UserError("앱플레이어의 adb.exe를 찾지 못했습니다. 앱플레이어를 켠 뒤 [다시 찾기]를 누르거나 [직접 설정…]에서 지정하세요."); } return Finder2.Devices(new Adb(path), ep, false, Log).Where(x => x[1] == "device").Select(x => x[0]).ToList(); })
                .ContinueWith(t => Post(() => { if (path != "") adbPath = path; if (t.IsFaulted) done(new List<string>(), Why(t.Exception)); else done(t.Result, null); }));
        }
        public void Guide()
        {
            if (busy) return; string choice; using (var g = new StartGuide(this)) { PauseLive(() => g.ShowDialog(this)); choice = g.Choice; } Store.Session["guide"] = true; Try("저장", Persist); if (choice != null) StartWith(choice);
        }
        public void StartWith(string id)
        {
            if (id == "file") { ImportProject(); return; } if (id == "old") { ImportOld(); return; } if (id == "blank") { if (!Store.IsFresh) NewProject(); return; }
            var d = Templates.Make(id); SaveDoc(); bool fresh = Store.IsFresh; string first = Store.Current, n = Store.FreeName(d.Str("name")); d["name"] = n; Store.Projects[n] = d; if (fresh) Store.Projects.Remove(first); OpenProject(n); Log("예제를 만들었습니다. 빨간 글씨로 표시된 명령어를 두 번 눌러 하나씩 설정하세요.");
        }
        void TemplateItems(ToolStripItemCollection m) { foreach (var x in Templates.All) { string id = x[0]; Ui.Item(m, x[1], () => StartWith(id)).ToolTipText = x[2]; } }

        // ── 해상도 맞추기 ──
        void FitSize()
        {
            var s = Spec.Size(Doc); if (s == null) { Ui.Info(this, "화면 크기 맞추기", "아직 기준 해상도가 없는 프로젝트입니다. 맞출 것이 없습니다."); return; } if (LastFrame == null) { Ui.Info(this, "화면 크기 맞추기", "[화면 가져오기]를 먼저 누르세요."); return; } var f = LastFrame; if (s[0] == f.W && s[1] == f.H) { Ui.Info(this, "화면 크기 맞추기", "지금 화면과 크기가 같습니다."); return; }
            Try("화면 크기 맞추기", () => { var d = Rescale.Run(Collect(), f.W, f.H); if (!Ui.Ask(this, "화면 크기 맞추기", "좌표와 이미지를 " + s[0] + "×" + s[1] + "에서 " + f.W + "×" + f.H + "에 맞게 바꿉니다.\n\n이미지는 크기를 바꾸면 조금 흐려져 일치율이 낮아질 수 있습니다. 바꾼 뒤 [이미지] 탭의 [지금 화면에서 찾아보기]로 확인하고, 잘 안 되면 다시 찍으세요.\n\n바꿀까요? [되돌리기]로 되돌릴 수 있습니다.")) return; Edit(() => { foreach (var k in new[] { "size", "steps", "images" }) Doc[k] = d[k]; }); Log("화면 크기에 맞췄습니다: " + f.W + "×" + f.H); });
        }

        // ── 진단 ──
        /// <summary>문제를 알릴 때 붙여 넣을 수 있는 상태 정보. 화면 그림, 목록 내용, 프로젝트 이름은 넣지 않습니다.</summary>
        static string Diagnose(string path, string serial, int[] size)
        {
            var l = new List<string>(); Action<bool, string, string> add = (ok, t, bad) => l.Add((ok ? "✔ " : "✖ ") + t + (ok ? "" : "\r\n     → " + bad)); bool adb = File.Exists(path); add(adb, "ADB 실행 파일" + (adb ? ": " + path : ""), "[연결 설정…]에서 앱플레이어의 adb.exe를 지정하세요.");
            if (adb && serial != "")
                try
                {
                    var a = new Adb(path, serial); var f = a.Screenshot(); var w = Stopwatch.StartNew(); for (int i = 0; i < 3; i++) a.Screenshot(); add(true, "앱플레이어 연결: " + serial + " · 화면 " + f.W + "×" + f.H, ""); add(true, "화면 한 장 가져오기 평균 " + w.ElapsedMilliseconds / 3 + "ms (" + a.CaptureMode + ")", ""); add(size == null || (size[0] == f.W && size[1] == f.H), "프로젝트 기준 해상도" + (size == null ? " 없음" : " " + size[0] + "×" + size[1]), "지금 화면과 다릅니다. [실행 설정] 탭의 [지금 화면 크기에 맞추기…]를 쓰세요.");
                    try { add(a.HasKeyboard(), "한글 입력용 ADBKeyBoard", "한글을 입력할 때만 필요합니다. [도구] → [한글 키보드 설치…]"); } catch (UserError e) { add(false, "한글 입력용 ADBKeyBoard", e.Message); }
                }
                catch (UserError e) { add(false, "앱플레이어 연결: " + serial, e.Message); }
            else add(false, "앱플레이어 연결", "앱플레이어를 켜고 [기기 찾기]를 누르세요.");
            add(Ocr.FindExe() != null, "글자 인식용 Tesseract OCR", "[문자·숫자 인식]을 쓸 때만 필요합니다. github.com/UB-Mannheim/tesseract/wiki 에서 설치하고, 설치할 때 Korean 언어를 고르세요."); l.Add("\r\n" + AppInfo.Title + " · " + Environment.OSVersion.Version + " · 배율 " + Math.Round(Ui.Scale * 100) + "%"); return string.Join("\r\n", l);
        }
        void ReadyCheck()
        {
            string serial = Serial, path = adbPath; var size = Spec.Size(Doc); Work(() => Diagnose(path, serial, size), r =>
            {
                if (Ui.SayHook != null) { Ui.Info(this, "준비 상태", r); return; } using (var f = Ui.Dialog("준비 상태", 620, 400)) { var p = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(14)) }; var t = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Text = r, BackColor = Ui.Panel, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, TabStop = false }; var b = Ui.Row(); b.Dock = DockStyle.Bottom; b.Controls.Add(Ui.Btn("내용 복사", () => { try { Clipboard.SetText(r); } catch (System.Runtime.InteropServices.ExternalException) { Ui.Info(f, "복사", "다른 프로그램이 클립보드를 쓰고 있습니다. 다시 눌러 주세요."); } }, true)); b.Controls.Add(Ui.Btn("닫기", f.Close)); p.Controls.Add(t); p.Controls.Add(b); f.Controls.Add(p); f.ShowDialog(this); }
            });
        }
        void Shortcut()
        {
            Try("바로 가기", () =>
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppInfo.Label + ".lnk"); MakeShortcut(f, AppInfo.Exe); Ui.Info(this, "바로 가기", "바탕 화면에 바로 가기를 만들었습니다. 프로그램 폴더를 옮기면 다시 만들어 주세요.");
            });
        }
        public static void MakeShortcut(string file, string target)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell"); if (type == null) throw new UserError("이 PC에서는 바로 가기를 만들 수 없습니다."); object shell = Activator.CreateInstance(type);
            try { object s = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { file }); var st = s.GetType(); st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, s, new object[] { target }); st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, s, new object[] { Path.GetDirectoryName(target) }); st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, s, null); }
            catch (System.Reflection.TargetInvocationException e) { throw new UserError("바로 가기를 만들지 못했습니다: " + (e.InnerException ?? e).Message, e); }
        }
    }
}
