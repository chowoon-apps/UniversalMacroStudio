using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    /// <summary>주 화면. 기기 작업은 뒤에서 하고 화면은 한 타이머에서만 갱신합니다.</summary>
    partial class MainForm : Form
    {
        public readonly Store Store; public JObj Doc; public Frame LastFrame; public Func<IDevice> DeviceHook;
        string adbPath, endpoint; bool busy, running, loading, livePending; Control ctl; IDevice runDevice;
        readonly List<JObj> undo = new List<JObj>(), redo = new List<JObj>(); JObj clipDoc; List<int> clipIds; bool clipWhole;
        readonly Dictionary<int, string> states = new Dictionary<int, string>(); bool branchView; string branch;
        readonly ConcurrentQueue<Action> posts = new ConcurrentQueue<Action>(); readonly ConcurrentQueue<string> logs = new ConcurrentQueue<string>(); Frame nextFrame; readonly Timer pump = new Timer { Interval = 50 };
        DateTime lastLive;

        ComboBox projectBox, deviceBox, branchBox, finishBox; CheckBox live, showMark, follow, listMode; Label status, sizeLabel, coord, detail, progress, stopNote, imageInfo, valuesLabel; ScreenView screen; public StepList List; TabControl tabs;
        Button mainBtn, branchBtn, newGroupBtn, addBtn, undoBtn, redoBtn, startBtn, fromBtn, untilBtn, pauseBtn, stopBtn, safeBtn, timeBtn; TextBox itemsBox, finishApp, logBox; NumericUpDown limitBox, scaleBox; ListBox imageList; CropView imageView; readonly List<System.Windows.Forms.Control> idleOnly = new List<System.Windows.Forms.Control>(); TableLayoutPanel root;

        public MainForm(Store store)
        {
            Store = store; Text = AppInfo.Title; Font = Ui.Font; BackColor = Ui.Back; ForeColor = Ui.Ink; AutoScaleMode = AutoScaleMode.None; KeyPreview = true; StartPosition = FormStartPosition.CenterScreen;
            var area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(area.Width - Ui.S(30), Ui.S(1240)), Math.Min(area.Height - Ui.S(50), Ui.S(820))); MinimumSize = new Size(Math.Min(area.Width, Ui.S(980)), Math.Min(area.Height, Ui.S(620)));
            using (var b = Ui.Icon(64)) Icon = System.Drawing.Icon.FromHandle(b.GetHicon());
            var s = store.Session; adbPath = s.Str("adb"); if (adbPath == "" || !File.Exists(adbPath)) { string f = Adb.Find(AppInfo.Dir); if (f != "") adbPath = f; } endpoint = s.Str("endpoint", "127.0.0.1:16384");
            Build(); deviceBox.Items.Clear(); if (s.Str("serial") != "") { deviceBox.Items.Add(s.Str("serial")); deviceBox.SelectedIndex = 0; } double sc; if (double.TryParse(s.Str("scale", "1.0"), System.Globalization.NumberStyles.Float, Py.Inv, out sc) && sc >= .1 && sc <= 10) scaleBox.Value = (decimal)sc;
            LoadDoc(store.Open(store.Current)); RefreshProjects(); SetBusy(false, false); pump.Tick += (o, e) => Pump(); pump.Start(); if (store.LoadError != null) Log(store.LoadError);
            KeyDown += Keys_; FormClosing += OnClose;
        }

        // ── 화면 구성 ──
        T Idle<T>(T c) where T : System.Windows.Forms.Control { idleOnly.Add(c); return c; }
        static System.Windows.Forms.Panel Card() { return new System.Windows.Forms.Panel { Dock = DockStyle.Fill, BackColor = Ui.Panel, Padding = new Padding(Ui.S(10)), Margin = new Padding(Ui.S(4)) }; }
        void Build()
        {
            root = Ui.Table(new RowStyle(), new RowStyle(), new RowStyle(SizeType.Percent, 100), new RowStyle(), new RowStyle(SizeType.Absolute, Ui.S(96))); root.Padding = new Padding(Ui.S(10), Ui.S(6), Ui.S(10), Ui.S(8));
            Controls.Add(root); var tip = new ToolTip();
            // 1) 프로젝트
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty }; top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var p = Ui.Row(); p.Controls.Add(Bold(Ui.Text("프로젝트"))); projectBox = Idle(Ui.Combo(new string[0], null)); projectBox.Width = Ui.S(230); projectBox.SelectedIndexChanged += (s, e) => { if (!loading) Switch(projectBox.SelectedItem as string); }; p.Controls.Add(projectBox);
            p.Controls.Add(Idle(MenuBtn("새로 만들기", m => { Ui.Item(m, "빈 매크로…", NewProject); m.Add(new ToolStripSeparator()); TemplateItems(m); }))); p.Controls.Add(Idle(Ui.Btn("이름 변경", RenameProject))); p.Controls.Add(Idle(MenuBtn("가져오기", m => { Ui.Item(m, "프로젝트 파일 가져오기…", ImportProject); Ui.Item(m, "다른 매크로의 명령어를 끝에 추가…", AppendFile); m.Add(new ToolStripSeparator()); Ui.Item(m, "이전 버전(Python) 데이터 가져오기…", ImportOld); }))); p.Controls.Add(Idle(Ui.Btn("내보내기", Export))); p.Controls.Add(Idle(Ui.Btn("삭제", DeleteProject)));
            status = Ui.Text("대기"); status.Font = Ui.Bold; status.Anchor = AnchorStyles.Right; top.Controls.Add(p, 0, 0); top.Controls.Add(status, 1, 0); root.Controls.Add(top);
            // 2) 기기
            var d = Ui.Row(); d.Controls.Add(Bold(Ui.Text("앱플레이어"))); deviceBox = Idle(Ui.Combo(new string[0], null)); deviceBox.Width = Ui.S(190); d.Controls.Add(deviceBox); var find = Idle(Ui.Btn("기기 찾기", () => Discover(false))); d.Controls.Add(find); tip.SetToolTip(find, "켜져 있는 앱플레이어를 찾습니다."); d.Controls.Add(Idle(Ui.Btn("화면 가져오기", Grab)));
            live = Ui.Check("실시간 화면", false); d.Controls.Add(live); showMark = Ui.Check("선택 위치 표시", true, () => screen.Invalidate()); d.Controls.Add(showMark); d.Controls.Add(Idle(Ui.Btn("연결 설정…", ConnectSettings))); sizeLabel = Ui.Text("", true); d.Controls.Add(sizeLabel); root.Controls.Add(d);
            // 3) 가운데
            var split = new SplitContainer { Dock = DockStyle.Fill, Width = Ui.S(1200), Height = Ui.S(500), Panel1MinSize = Ui.S(240), Panel2MinSize = Ui.S(480), SplitterDistance = Ui.S(400), SplitterWidth = Ui.S(6), Margin = new Padding(0, Ui.S(4), 0, 0), FixedPanel = FixedPanel.Panel1 }; root.Controls.Add(split);
            screen = new ScreenView { Dock = DockStyle.Fill, Hint = "1. MuMu 같은 앱플레이어를 켜세요.\r\n2. [기기 찾기]를 누르세요.\r\n3. [화면 가져오기]를 누르면 여기에 보입니다.", Overlay = DrawOverlay, Hover = q => coord.Text = q == null ? "" : "X " + q.Value.X + " / Y " + q.Value.Y }; coord = Ui.Text("", true); coord.Dock = DockStyle.Bottom; coord.AutoSize = false; coord.Height = Ui.S(24); split.Panel1.Controls.Add(screen); split.Panel1.Controls.Add(coord);
            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(Ui.S(14), Ui.S(5)) }; split.Panel2.Controls.Add(tabs); BuildSteps(tip); BuildList(); BuildSettings(); BuildImages();
            // 4) 실행
            var run = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, Ui.S(4), 0, Ui.S(2)) }; Ui.Center(run); startBtn = Ui.Btn("▶ 처음부터 실행", () => Run("all"), true); fromBtn = Ui.Btn("선택 위치부터", () => Run("from")); untilBtn = Ui.Btn("선택 위치까지", Until); pauseBtn = Ui.Btn("일시정지 (F8)", Pause); stopBtn = Ui.Btn("정지 (F9)", Stop_); foreach (var b in new[] { startBtn, fromBtn, untilBtn, pauseBtn, stopBtn }) run.Controls.Add(b);
            tip.SetToolTip(fromBtn, "고른 명령어부터 실행합니다. 목록 반복에서는 첫 항목만 쓰고 진행 기록을 바꾸지 않습니다."); tip.SetToolTip(untilBtn, "실행 전: 처음부터 고른 명령어까지 실행합니다. 실행 중: 고른 명령어까지 하고 멈춥니다 (F10)."); tip.SetToolTip(stopBtn, "매크로를 끝냅니다. 게임이나 앱플레이어는 끄지 않습니다.");
            run.Controls.Add(Ui.Text("  대기 시간 배율")); scaleBox = new NumericUpDown { Minimum = .1m, Maximum = 10, DecimalPlaces = 1, Increment = .1m, Value = 1, Width = Ui.S(60), Margin = new Padding(0, 0, Ui.S(8), 0) }; run.Controls.Add(scaleBox); timeBtn = Ui.Btn("선택 명령어 시간 변경", ChangeTime); tip.SetToolTip(timeBtn, "일시정지한 동안 고른 명령어의 시간을 바꿉니다."); run.Controls.Add(timeBtn); progress = Ui.Text("", true); run.Controls.Add(progress); root.Controls.Add(run);
            logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Ui.Panel, ForeColor = Ui.Soft, BorderStyle = BorderStyle.FixedSingle, Font = Ui.Small, Margin = Padding.Empty }; root.Controls.Add(logBox);
        }
        static Label Bold(Label l) { l.Font = Ui.Bold; l.Margin = new Padding(0, Ui.S(4), Ui.S(8), Ui.S(4)); return l; }
        Button MenuBtn(string t, Action<ToolStripItemCollection> fill) { Button b = null; b = Ui.Btn(t + " ▾", () => { var m = Ui.Menu(); fill(m.Items); m.Show(b, new Point(0, b.Height)); }); return b; }
        TabPage Tab(string t) { var p = new TabPage(t) { BackColor = Ui.Panel, Padding = new Padding(Ui.S(10)) }; tabs.TabPages.Add(p); return p; }
        void BuildSteps(ToolTip tip)
        {
            var page = Tab("명령어"); var t = Ui.Table(new RowStyle(), new RowStyle(), new RowStyle(SizeType.Percent, 100), new RowStyle()); page.Controls.Add(t);
            var bar = Ui.Row(); addBtn = Idle(Ui.Btn("+ 명령어 추가 ▾", () => AddMenu(addBtn, new Point(0, addBtn.Height)), true)); bar.Controls.Add(addBtn); undoBtn = Ui.Btn("되돌리기", () => Undo(undo, redo)); redoBtn = Ui.Btn("다시 적용", () => Undo(redo, undo)); tip.SetToolTip(undoBtn, "마지막 편집을 취소합니다 (Ctrl+Z)"); tip.SetToolTip(redoBtn, "취소한 편집을 다시 적용합니다 (Ctrl+Y)"); bar.Controls.Add(undoBtn); bar.Controls.Add(redoBtn); Button tool = null; tool = Ui.Btn("도구 ▾", () => ToolMenu().Show(tool, new Point(0, tool.Height))); bar.Controls.Add(tool); follow = Ui.Check("실행 위치 따라가기", true); bar.Controls.Add(follow); t.Controls.Add(bar);
            var v = Ui.Row(); mainBtn = Ui.Btn("메인 명령어", () => View(false)); branchBtn = Ui.Btn("분기 작업", () => View(true)); v.Controls.Add(mainBtn); v.Controls.Add(branchBtn); branchBox = Ui.Combo(new string[0], null); branchBox.SelectedIndexChanged += (s, e) => { if (loading || branchBox.SelectedIndex < 0) return; branch = BranchIds()[branchBox.SelectedIndex]; RefreshList(); }; v.Controls.Add(branchBox); newGroupBtn = Idle(Ui.Btn("분기 그룹 추가", NewBranch)); tip.SetToolTip(newGroupBtn, "조건이 맞을 때만 실행할 명령어 묶음을 만듭니다."); v.Controls.Add(newGroupBtn); t.Controls.Add(v);
            var frame = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Ui.Line, Margin = new Padding(0, Ui.S(4), 0, Ui.S(4)) }; List = new StepList { Dock = DockStyle.Fill, StateOf = i => { string x; return states.TryGetValue(i, out x) ? x : null; }, StopAt = () => ctl == null ? -1 : ctl.StopAfter }; frame.Controls.Add(List); t.Controls.Add(frame);
            List.Toggle = r => { if (!busy) Edit(() => ToggleIds(r.IsGroup ? Organize.Members(Doc, r.Group) : new List<int> { r.Index })); }; List.Fold = Fold; List.Open = r => EditStep(r.Index); List.Context = StepMenu; List.PickChanged = ShowPick;
            List.Drop = (ids, whole, at, g, copy) => { if (!busy) Edit(() => { int pos = copy ? Organize.Duplicate(Doc, ids, at, g, whole) : Organize.Relocate(Doc, ids, at, g, whole); pickAfter = Enumerable.Range(pos, ids.Count).ToList(); }); };
            var foot = Ui.Stack(); foot.Dock = DockStyle.Fill; detail = Ui.Text("", true, 700); stopNote = Ui.Text(""); stopNote.ForeColor = Ui.Danger; valuesLabel = Ui.Text("", true, 700); foot.Controls.Add(detail); foot.Controls.Add(stopNote); foot.Controls.Add(valuesLabel); stopNote.Visible = valuesLabel.Visible = false; t.Controls.Add(foot); t.SizeChanged += (s, e) => { detail.MaximumSize = valuesLabel.MaximumSize = new Size(Math.Max(100, t.Width - Ui.S(8)), 0); };
        }
        void BuildList()
        {
            var page = Tab("목록 반복"); var t = Ui.Table(new RowStyle(), new RowStyle(), new RowStyle(), new RowStyle(SizeType.Percent, 100)); page.Controls.Add(t);
            listMode = Idle(Ui.Check("목록을 한 줄씩 넣으며 전체 명령어 반복하기", false)); listMode.Font = Ui.Bold; t.Controls.Add(listMode); t.Controls.Add(Ui.Text("쿠폰 코드처럼 여러 개를 차례로 처리할 때 씁니다. [문자 입력] 명령어에서 [목록의 현재 항목]을 고르세요. 같은 줄은 한 번만 처리합니다.", true, 720));
            var b = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty }; b.Controls.Add(Idle(Ui.Btn("그림에서 목록 읽기…", OcrList))); b.Controls.Add(Ui.Btn("진행 결과 보기", ShowResults)); b.Controls.Add(Idle(Ui.Btn("실패한 항목 다시 하기", Retry))); b.Controls.Add(Idle(Ui.Btn("진행 기록 초기화", ResetJournal))); safeBtn = Ui.Btn("지금 항목까지만 하고 정지", () => { if (ctl != null) { ctl.SafeStop = true; ctl.Paused = false; Log("지금 항목을 마친 뒤 정지합니다."); } }); b.Controls.Add(safeBtn); t.Controls.Add(b);
            itemsBox = Idle(new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, MaxLength = 0 }); t.Controls.Add(itemsBox);
        }
        void BuildSettings()
        {
            var page = Tab("실행 설정"); var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 }; page.Controls.Add(t); t.Controls.Add(Ui.Text("최대 실행 시간 (초)")); limitBox = Idle(new NumericUpDown { Minimum = 1, Maximum = 86400, Width = Ui.S(110), Margin = new Padding(0, Ui.S(3), 0, Ui.S(3)) }); t.Controls.Add(limitBox); t.Controls.Add(new Label { AutoSize = true }); t.Controls.Add(Ui.Text("이 시간이 지나면 자동으로 멈춥니다. 1800초는 30분입니다. 일시정지한 시간도 포함됩니다.", true, 380));
            t.Controls.Add(Ui.Text("모두 정상으로 끝나면")); finishBox = Idle(Ui.Combo(new[] { "아무것도 하지 않음", "게임 종료", "게임 재실행" }, "아무것도 하지 않음")); t.Controls.Add(finishBox); t.Controls.Add(Ui.Text("대상 앱")); var r = Ui.Row(); finishApp = Idle(Ui.Box("")); finishApp.Width = Ui.S(230); r.Controls.Add(finishApp); t.Controls.Add(r); t.Controls.Add(new Label { AutoSize = true }); r = Ui.Row(); r.Controls.Add(Idle(Ui.Btn("지금 켜진 앱", () => Adb1(this, a => a.ForegroundPackage(), x => finishApp.Text = x)))); r.Controls.Add(Idle(Ui.Btn("설치된 앱에서 고르기", () => PickPackage(this, x => finishApp.Text = x)))); t.Controls.Add(r);
            t.Controls.Add(Ui.Text("기준 해상도")); r = Ui.Row(); r.Controls.Add(Idle(Ui.Btn("지금 화면 크기에 맞추기…", FitSize))); r.Controls.Add(Idle(Ui.Btn("기준 해상도 초기화…", () => { if (Doc["size"] != null && Ui.Ask(this, "기준 해상도 초기화", "다음에 저장하는 화면을 새 기준으로 삼습니다. 이미 만든 좌표와 이미지는 맞지 않을 수 있어 다시 지정해야 합니다. 초기화할까요?", true)) Edit(() => Doc["size"] = null); }))); t.Controls.Add(r);
        }
        void BuildImages()
        {
            var page = Tab("이미지"); var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); t.RowStyles.Add(new RowStyle()); page.Controls.Add(t);
            imageList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, DisplayMember = "" }; imageList.SelectedIndexChanged += (s, e) => ShowImage(); t.Controls.Add(imageList, 0, 0); var r = Ui.Stack(); r.Dock = DockStyle.Fill; imageView = new CropView { Width = Ui.S(330), Height = Ui.S(230) }; r.Controls.Add(imageView); imageInfo = Ui.Text("", true, 330); r.Controls.Add(imageInfo); t.Controls.Add(r, 1, 0);
            var b = Ui.Row(); b.Controls.Add(Idle(Ui.Btn("지금 화면에서 찾아보기", FindImage))); b.Controls.Add(Idle(Ui.Btn("이름 변경", RenameImage))); b.Controls.Add(Idle(Ui.Btn("삭제", DeleteImage))); b.Controls.Add(Idle(Ui.Btn("안 쓰는 이미지 정리", CleanImages))); t.Controls.Add(b, 0, 1); t.SetColumnSpan(b, 2);
        }

        // ── 공통 ──
        public void Post(Action a) { posts.Enqueue(a); }
        public static string Why(Exception e) { while (e is AggregateException && e.InnerException != null) e = e.InnerException; return e is UserError ? e.Message : e.Message + " (" + e.GetType().Name + ")"; }
        public void Log(string s) { logs.Enqueue(DateTime.Now.ToString("HH:mm:ss ") + s); }
        void Pump()
        {
            Action a; for (int i = 0; i < 200 && posts.TryDequeue(out a); i++) a(); if (IsDisposed) return;
            var f = System.Threading.Interlocked.Exchange(ref nextFrame, null); if (f != null) ShowFrame(f);
            if (!logs.IsEmpty) { var sb = new System.Text.StringBuilder(); string s; while (logs.TryDequeue(out s)) sb.Append(s).Append("\r\n"); if (logBox.TextLength > 200000) logBox.Text = logBox.Text.Substring(logBox.TextLength - 100000); logBox.AppendText(sb.ToString()); }
            if (running && ctl != null) { bool parked = ctl.Parked; string pt = !ctl.Paused ? "일시정지 (F8)" : parked ? "▶ 계속 (F8)" : "멈추는 중…"; if (pauseBtn.Text != pt) { pauseBtn.Text = pt; status.Text = parked ? "일시정지" : "실행 중"; timeBtn.Enabled = scaleBox.Enabled = parked; } }
            if (live.Checked && !busy && !livePending && Serial != "" && (DateTime.Now - lastLive).TotalMilliseconds > 500 && OwnedForms.Length == 0)
            {
                IDevice d; try { d = Device(); } catch (UserError) { return; }
                livePending = true; Task.Run(() => d.Screenshot()).ContinueWith(t => Post(() => { livePending = false; lastLive = DateTime.Now; if (t.IsFaulted) { live.Checked = false; Log("실시간 화면을 멈췄습니다: " + Why(t.Exception)); } else if (!busy) ShowFrame(t.Result); }));
            }
        }
        string Serial { get { return deviceBox.SelectedItem as string ?? ""; } }
        public IDevice Device() { if (DeviceHook != null) return DeviceHook(); if (Serial == "") throw new UserError("[기기 찾기]를 눌러 앱플레이어를 먼저 연결하세요."); return new Adb(adbPath, Serial); }
        public void ShowFrame(Frame f) { LastFrame = f; screen.Frame = f; SizeText(); }
        void SizeText() { var s = Spec.Size(Doc); bool same = s != null && (LastFrame == null || (s[0] == LastFrame.W && s[1] == LastFrame.H)); sizeLabel.Text = same ? "기준 " + s[0] + "×" + s[1] : LastFrame == null ? "" : "화면 " + LastFrame.W + "×" + LastFrame.H + (s == null ? "" : " ≠ 기준 " + s[0] + "×" + s[1]); sizeLabel.ForeColor = s != null && LastFrame != null && (s[0] != LastFrame.W || s[1] != LastFrame.H) ? Ui.Danger : Ui.Soft; }
        void DrawOverlay(Graphics g, ScreenView v)
        {
            if (!showMark.Checked || running || LastFrame == null) return; var s = Spec.Size(Doc); if (s != null && (s[0] != LastFrame.W || s[1] != LastFrame.H)) return; var ids = List.PickedSteps(); if (ids.Count != 1 || ids[0] >= Doc.Arr("steps").Count) return; var st = Spec.Steps(Doc)[ids[0]]; var a = Spec.Args(st);
            if (a["ocr_region"] != null) v.Box(g, Py.Ints(a["ocr_region"]), Color.FromArgb(255, 214, 64)); if (!a.Has("x")) return; v.Mark(g, a.Int("x"), a.Int("y"), Color.FromArgb(90, 240, 160), (ids[0] + 1) + "번"); if (a.Has("x2")) v.Mark(g, a.Int("x2"), a.Int("y2"), Color.FromArgb(255, 110, 110), "끝"); if (a.Int("rx") + a.Int("ry") > 0) v.Box(g, new[] { a.Int("x") - a.Int("rx"), a.Int("y") - a.Int("ry"), a.Int("x") + a.Int("rx"), a.Int("y") + a.Int("ry") }, Color.FromArgb(255, 214, 64), true);
        }
        void SetBusy(bool b, bool run)
        {
            busy = b; running = run; foreach (var c in idleOnly) c.Enabled = !b; startBtn.Enabled = fromBtn.Enabled = !b; untilBtn.Enabled = run || !b; untilBtn.Text = run ? "선택 위치에서 정지" : "선택 위치까지"; pauseBtn.Enabled = stopBtn.Enabled = safeBtn.Enabled = run; pauseBtn.Text = "일시정지 (F8)"; timeBtn.Enabled = false; scaleBox.Enabled = !b; status.Text = run ? "실행 중" : b ? "기기 작업 중" : "대기"; status.ForeColor = b ? Ui.Accent : Ui.Soft; List.Locked = b; UndoState(); if (!run) { stopNote.Visible = false; }
            Hotkeys(run);
        }
        void UndoState() { undoBtn.Enabled = !busy && undo.Count > 0; redoBtn.Enabled = !busy && redo.Count > 0; }
        /// <summary>기기 작업을 뒤에서 하고 결과를 화면 스레드로 돌려줍니다.</summary>
        void Work<T>(Func<T> job, Action<T> done, IWin32Window owner = null)
        {
            if (busy) return; SetBusy(true, false); Task.Run(job).ContinueWith(t => Post(() => { SetBusy(false, false); if (t.IsFaulted) { Log("오류: " + Why(t.Exception)); Ui.Error(owner ?? this, "기기 작업", Why(t.Exception)); } else done(t.Result); }));
        }
        public void Adb1<T>(Form owner, Func<Adb, T> job, Action<T> done)
        {
            Adb a; try { if (Serial == "") throw new UserError("[기기 찾기]를 눌러 앱플레이어를 먼저 연결하세요."); a = new Adb(adbPath, Serial); } catch (UserError e) { Ui.Error(owner, "기기", e.Message); return; }
            owner.UseWaitCursor = true; Task.Run(() => job(a)).ContinueWith(t => Post(() => { if (owner.IsDisposed) return; owner.UseWaitCursor = false; if (t.IsFaulted) Ui.Error(owner, "기기", Why(t.Exception)); else done(t.Result); }));
        }
        public void PickPackage(Form owner, Action<string> done)
        {
            Adb1(owner, a => a.Packages(), l =>
            {
                using (var f = Ui.Dialog("설치된 앱 고르기", 420, 460))
                {
                    var b = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false }; var q = Ui.Box(""); q.Dock = DockStyle.Top; Action fill = () => { b.Items.Clear(); b.Items.AddRange(l.Where(x => x.IndexOf(q.Text, StringComparison.OrdinalIgnoreCase) >= 0).Cast<object>().ToArray()); if (b.Items.Count > 0) b.SelectedIndex = 0; }; q.TextChanged += (s, e) => fill(); fill();
                    var foot = Ui.OkCancel(f, "선택", () => b.SelectedItem != null); foot.Dock = DockStyle.Bottom; b.DoubleClick += (s, e) => { if (b.SelectedItem != null) f.DialogResult = DialogResult.OK; }; var p = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(12)) }; var h = Ui.Text("이름 일부를 입력하면 걸러집니다.", true); h.Dock = DockStyle.Top; p.Controls.Add(b); p.Controls.Add(q); p.Controls.Add(h); p.Controls.Add(foot); f.Controls.Add(p); if (f.ShowDialog(owner) == DialogResult.OK) done((string)b.SelectedItem);
                }
            });
        }

        // ── 연결 ──
        public void AutoStart()
        {
            if (Store.IsFresh) FirstRun();
            if (Store.IsFresh && !Store.Session.Bool("guide")) { Guide(); return; }
            if (adbPath == "") adbPath = Finder2.RunningAdb();
            if (adbPath != "") Discover(false, true); else Log("앱플레이어의 adb.exe를 자동으로 찾지 못했습니다. [연결 설정…]에서 지정하세요.");
        }
        void FirstRun()
        {
            // 옆 폴더에 이전 버전이 있으면 바로 제안하고, 없으면 묻지 않음
            try
            {
                string up = Path.GetDirectoryName(AppInfo.Dir); if (up == null) return;
                var c = Directory.GetDirectories(up).Where(d => { string n = Path.GetFileName(d); return n.StartsWith("Universal_Macro_Studio", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, "data", "projects.json")); }).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "data", "projects.json"))).FirstOrDefault();
                if (c != null && Ui.Ask(this, "이전 버전 데이터", "옆 폴더에서 이전 버전의 매크로를 찾았습니다.\n\n" + c + "\n\n프로젝트, 이미지, 진행 기록을 복사해 올까요? 원본은 바뀌지 않습니다.")) ImportFrom(c);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log("이전 버전 확인 생략: " + e.Message); }
        }
        void Discover(bool connect, bool quiet = false)
        {
            if (adbPath == "" || !File.Exists(adbPath)) { string near = Adb.Find(AppInfo.Dir); adbPath = near != "" ? near : Finder2.RunningAdb(); }
            Adb a; try { a = new Adb(adbPath); } catch (UserError e) { if (!quiet) Ui.Error(this, "기기 찾기", e.Message); return; } string ep = endpoint;
            Func<List<string[]>> job = () => Finder2.Devices(a, ep, connect, Log);
            Action<List<string[]>> done = l =>
            {
                string old = Serial; var ok = l.Where(x => x[1] == "device").Select(x => x[0]).ToList(); deviceBox.Items.Clear(); deviceBox.Items.AddRange(ok.Cast<object>().ToArray()); int at = ok.IndexOf(connect ? ep : old); if (at < 0) at = ok.IndexOf(old); if (at < 0 && ok.Count == 1) at = 0; deviceBox.SelectedIndex = at;
                foreach (var x in l.Where(x => x[1] != "device")) Log(x[0] + ": " + (x[1] == "offline" ? "응답 없음" : x[1] == "unauthorized" ? "기기에서 USB 디버깅 허용이 필요합니다" : x[1]));
                if (ok.Count == 0) { Log("켜져 있는 앱플레이어를 찾지 못했습니다."); if (!quiet) Ui.Info(this, "기기 찾기", "켜져 있는 앱플레이어를 찾지 못했습니다.\n\n1. 앱플레이어를 켰는지 확인하세요.\n2. 앱플레이어 설정에서 ADB 디버깅이 켜져 있는지 확인하세요.\n3. 그래도 안 되면 [연결 설정…]에서 주소(포트)를 확인하세요."); }
                else { Log("연결된 기기: " + string.Join(", ", ok)); if (at < 0) Log("기기가 여러 개입니다. 사용할 기기를 고르세요."); else if (LastFrame == null) Grab(); }
            };
            if (quiet) Task.Run(job).ContinueWith(t => Post(() => { if (t.IsFaulted) Log("기기 찾기: " + Why(t.Exception)); else if (!busy) done(t.Result); })); else Work(job, done);
        }
        void Grab() { IDevice d; try { d = Device(); } catch (UserError e) { Ui.Error(this, "화면 가져오기", e.Message); return; } Work(() => d.Screenshot(), ShowFrame); }
        void ConnectSettings() { ConnectSettings(this); }
        public void ConnectSettings(Form owner)
        {
            using (var f = Ui.Dialog("연결 설정", 560, 0))
            {
                var p = Ui.Stack(); p.Padding = new Padding(Ui.S(16)); p.Controls.Add(Ui.Text("ADB 실행 파일 (앱플레이어 폴더의 adb.exe)")); var r = Ui.Row(); var path = Ui.Box(adbPath); path.Width = Ui.S(420); r.Controls.Add(path); r.Controls.Add(Ui.Btn("찾기", () => { using (var o = new OpenFileDialog { Filter = "ADB (adb.exe)|adb.exe|실행 파일|*.exe" }) if (o.ShowDialog(f) == DialogResult.OK) path.Text = o.FileName; })); p.Controls.Add(r);
                p.Controls.Add(Ui.Text("연결 주소 (자동으로 못 찾을 때 사용)")); var ep = Ui.Box(endpoint); p.Controls.Add(ep); p.Controls.Add(Ui.Text("MuMu의 첫 번째 창은 보통 127.0.0.1:16384이고, 창마다 번호가 다릅니다.", true, 500)); p.Controls.Add(Ui.OkCancel(f, "저장하고 연결")); f.Controls.Add(p); f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                if (f.ShowDialog(owner) == DialogResult.OK) { adbPath = path.Text.Trim().Trim('"'); endpoint = ep.Text.Trim(); Persist(); if (owner == this) Discover(true); }
            }
        }

        // ── 전역 단축키: 실행 중에는 게임 창을 보고 있어도 F8/F9가 듣도록 등록 ──
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        readonly HashSet<int> hot = new HashSet<int>();
        void Hotkeys(bool on)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || !IsHandleCreated) return;
            if (on) { foreach (var k in new[] { Keys.F8, Keys.F9 }) if (!hot.Contains((int)k)) { if (RegisterHotKey(Handle, (int)k, 0, (uint)k)) hot.Add((int)k); else Log(k + "를 다른 프로그램이 쓰고 있어, 이 창을 선택했을 때만 동작합니다."); } }
            else { foreach (int k in hot) UnregisterHotKey(Handle, k); hot.Clear(); }
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312) { int k = m.WParam.ToInt32(); if (k == (int)Keys.F8) Pause(); else if (k == (int)Keys.F9) Stop_(); } base.WndProc(ref m); }
        void Keys_(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F8) { Pause(); e.Handled = true; } else if (e.KeyCode == Keys.F9) { Stop_(); e.Handled = true; } else if (e.KeyCode == Keys.F10) { Until(); e.Handled = true; }
            if (!List.Focused || busy) return; bool c = e.Control; var k = e.KeyCode; e.Handled = true;
            if (c && k == Keys.Z) Undo(undo, redo); else if (c && k == Keys.Y) Undo(redo, undo); else if (c && k == Keys.C) CopySteps(); else if (c && k == Keys.V) PasteSteps(); else if (c && k == Keys.D) Duplicate(); else if (c && k == Keys.A) { for (int i = 0; i < List.Items.Count; i++) List.SetSelected(i, true); } else if (c && k == Keys.G && !e.Shift) MakeGroup(); else if (c && k == Keys.G) TakeOut();
            else if (k == Keys.Delete) DeleteSteps(); else if (k == Keys.F2) Rename(); else if (k == Keys.Space) { var ids = List.Picked(); if (ids.Count > 0) Edit(() => ToggleIds(ids)); } else if (k == Keys.Enter) { var h = List.Header; if (h != null) Fold(h.Value); else if (List.PickedSteps().Count == 1) EditStep(List.PickedSteps()[0]); } else { e.Handled = false; return; }
            e.SuppressKeyPress = true;
        }
        void OnClose(object s, FormClosingEventArgs e)
        {
            if (running) { e.Cancel = true; if (Ui.Ask(this, "종료", "매크로가 실행 중입니다. 정지하고 끝낼까요?")) { quit = true; Stop_(); } return; }
            if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            try { Persist(); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { if (!Ui.Ask(this, "저장 실패", "저장하지 못했습니다: " + x.Message + "\n그래도 끝낼까요?", true)) { e.Cancel = true; return; } }
            pump.Stop(); Hotkeys(false);
        }
        bool quit;
    }
}
