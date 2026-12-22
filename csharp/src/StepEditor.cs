using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    /// <summary>명령어 하나의 설정 창. 저장을 누르기 전에는 프로젝트를 바꾸지 않습니다.</summary>
    class StepEditor : Form
    {
        static readonly HashSet<string> Points = new HashSet<string> { "click", "double", "hold", "swipe" };
        static bool IsImage(string op) { return op.StartsWith("image_"); }
        static bool Visual(string op) { return Points.Contains(op) || IsImage(op) || op == "ocr"; }

        readonly MainForm app; readonly string op; readonly JObj original, args, assets; readonly bool isNew;
        readonly Dictionary<string, Func<object>> read = new Dictionary<string, Func<object>>(); readonly Dictionary<string, System.Windows.Forms.Control> inputs = new Dictionary<string, System.Windows.Forms.Control>();
        readonly Label status = Ui.Text("", true), hoverText = Ui.Text("", true), result = Ui.Text("", true, 330), cropText = Ui.Text("", true, 330); readonly TextBox title = Ui.Box(""), imageName = Ui.Box(""); readonly NumericUpDown match = new NumericUpDown { Minimum = 50, Maximum = 100, DecimalPlaces = 1, Value = 90 };
        CheckBox live; ComboBox imageBox; CropView crop; Button save, tryBtn, actBtn; readonly Timer timer = new Timer { Interval = 120 };
        Frame shot; Point? dragFrom, dragTo; bool pending, closing, hasStart, hasEnd, wantEnd, rangeChanged, filling; int generation; DateTime last; string captured; int[] firstCrop, foundBox; bool foundOk; Control testCtl; string listText;
        public ScreenView Screen; public JObj ResultArgs; public string ResultTitle;

        public StepEditor(MainForm app, string op, JObj step)
        {
            this.app = app; this.op = op; isNew = step == null; original = step == null ? new JObj() : Spec.Args(step).Clone(); args = Spec.Defaults(op); foreach (var k in original.Keys) args[k] = Json.Clone(original[k]);
            if (!isNew && op == "image_click" && !original.Has("random_inside")) args["random_inside"] = false; // 예전 명령은 가운데 클릭 유지
            if (op != "swipe" && Points.Contains(op) && original.Has("region") && !original.Has("rx")) { var r = Py.Ints(original["region"]); int x = args.Int("x"), y = args.Int("y"); args["rx"] = (long)Math.Max(0, Math.Min(x - r[0], r[2] - x)); args["ry"] = (long)Math.Max(0, Math.Min(y - r[1], r[3] - y)); }
            assets = app.Doc.Obj("images").Clone(); bool todo = !isNew && step.Bool("todo"); hasStart = hasEnd = !isNew && !todo; if (todo && args.Has("x")) args["x"] = args["y"] = 0L;
            Text = (isNew ? "명령어 추가 - " : "명령어 수정 - ") + Spec.Labels[op]; Font = Ui.Font; BackColor = Ui.Back; ForeColor = Ui.Ink; AutoScaleMode = AutoScaleMode.None; ShowInTaskbar = false; MinimizeBox = false; ShowIcon = false; KeyPreview = true; StartPosition = FormStartPosition.CenterParent;
            var area = System.Windows.Forms.Screen.FromControl(app).WorkingArea; bool v = Visual(op); ClientSize = new Size(Math.Min(area.Width - Ui.S(40), Ui.S(v ? 1040 : 520)), Math.Min(area.Height - Ui.S(80), Ui.S(v ? 740 : 560))); MinimumSize = new Size(Ui.S(v ? 760 : 420), Ui.S(360));
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            Build(v, step); if (v) { timer.Tick += (s, e) => Tick(); timer.Start(); Shown += (s, e) => Request(true); if (app.LastFrame != null) SetFrame(app.LastFrame, false); }
            FormClosing += (s, e) => { if (testCtl != null) { testCtl.Stop.Set(); status.Text = "테스트를 멈추는 중입니다. 잠시 후 다시 닫아 주세요."; e.Cancel = true; return; } closing = true; timer.Stop(); };
        }

        // ── 화면 구성 ──
        TableLayoutPanel form; int row;
        void Line(string label, System.Windows.Forms.Control c, System.Windows.Forms.Control extra = null)
        {
            var l = Ui.Text(label); l.Anchor = AnchorStyles.Left; form.Controls.Add(l, 0, row); if (!(c is CheckBox)) { c.Anchor = AnchorStyles.Left | AnchorStyles.Right; } form.Controls.Add(c, 1, row);
            if (extra != null) form.Controls.Add(extra, 2, row); else form.SetColumnSpan(c, 2); row++;
        }
        void Wide(System.Windows.Forms.Control c, bool fill = false) { if (fill) c.Anchor = AnchorStyles.Left | AnchorStyles.Right; form.Controls.Add(c, 0, row); form.SetColumnSpan(c, 3); row++; }
        void Build(bool visual, JObj step)
        {
            var side = new System.Windows.Forms.Panel { Dock = visual ? DockStyle.Right : DockStyle.Fill, Width = Ui.S(390), BackColor = Ui.Panel }; var scroll = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(Ui.S(16), Ui.S(10), Ui.S(8), Ui.S(10)) };
            form = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(0, 0, Ui.S(12), 0) }; form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(Ui.S(12), Ui.S(8), Ui.S(12), Ui.S(8)), BackColor = Ui.Back }; save = Ui.Btn("저장", Save, true); var cancel = Ui.Btn("취소", Close); save.MinimumSize = cancel.MinimumSize = new Size(Ui.S(110), Ui.S(34)); foot.Controls.Add(save); foot.Controls.Add(cancel);
            scroll.Controls.Add(form); side.Controls.Add(scroll); side.Controls.Add(foot);
            if (visual)
            {
                var left = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(10)) }; Screen = new ScreenView { Dock = DockStyle.Fill, Hint = "기기 화면을 가져오는 중입니다…", Overlay = Draw, Down = Down, Move2 = p => { if (dragFrom != null) { dragTo = p; Screen.Invalidate(); } }, Up = Up, Hover = p => hoverText.Text = p == null ? "" : "X " + p.Value.X + " / Y " + p.Value.Y };
                var bar = Ui.Row(); bar.Dock = DockStyle.Top; live = Ui.Check("실시간 화면", true, () => { if (live.Checked) Request(true); else generation++; }); bar.Controls.Add(live); bar.Controls.Add(Ui.Btn("한 장 새로 찍기", () => Request(true))); bar.Controls.Add(status); bar.Controls.Add(hoverText);
                var tip = Ui.Text("마우스 휠: 확대 · 오른쪽 버튼으로 끌기: 화면 이동", true); tip.Dock = DockStyle.Bottom; left.Controls.Add(Screen); left.Controls.Add(bar); left.Controls.Add(tip); Controls.Add(left);
            }
            Controls.Add(side);
            var head = Ui.Text(Spec.Labels[op]); head.Font = Ui.Title; Wide(head); Wide(Ui.Text(Spec.Help[op], true, visual ? 335 : 460));
            title.Text = step == null ? "" : step["title"] as string ?? ""; Line("표시 이름 (선택)", title);
            foreach (var k in args.Keys.ToList()) if (k != "region" && k != "cases" && k != "ocr_region") Field(k);
            if (op == "result") Wide(Ui.Text("판정 이미지는 예전 쿠폰 매크로에서 가져온 것을 그대로 씁니다. 문구와 버튼이 모두 맞을 때만 누릅니다.", true, 460));
            if (op == "swipe") Wide(Ui.Btn("시작·끝 다시 지정", () => { hasStart = hasEnd = wantEnd = false; SetNum("x", 0); SetNum("y", 0); SetNum("x2", 0); SetNum("y2", 0); hasStart = hasEnd = false; Screen.Invalidate(); }));
            if (IsImage(op) || op == "ocr")
            {
                if (op != "ocr") { Line("이미지 이름", imageName); match.Margin = new Padding(0, Ui.S(3), 0, Ui.S(3)); Line("일치율 기준 (%)", match); match.ValueChanged += (s, e) => { if (!filling) ClearFound(); }; }
                crop = new CropView { Height = Ui.S(140), Margin = new Padding(0, Ui.S(8), 0, Ui.S(2)), Dragging = () => { live.Checked = false; }, Changed = CropChanged }; Wide(crop, true); Wide(cropText);
                Wide(Ui.Text(op == "ocr" ? "왼쪽 화면에서 읽을 부분을 끌어 지정하세요." : "왼쪽 화면에서 끌면 이 명령어의 이미지가 새로 바뀝니다. 다른 명령어와 함께 쓰는 이미지는 따로 복사됩니다.", true, 335));
                
                var tr = Ui.Row(); tryBtn = Ui.Btn("인식 테스트 (누르지 않음)", () => { if (op == "ocr") TestOcr(); else TestImage(); }); tr.Controls.Add(tryBtn); tr.Controls.Add(Ui.Btn("영역 처음으로", () => { if (firstCrop != null) { crop.Box = (int[])firstCrop.Clone(); crop.Reload(); CropChanged(); } })); Wide(tr); Wide(result);
                if (op == "ocr") { crop.Box = Py.Ints(args["ocr_region"]); firstCrop = crop.Box; CropLabel(); } else ShowAsset();
            }
            if (Points.Contains(op) || op == "image_click") { actBtn = Ui.Btn("실제로 눌러 보기", TestAction); Wide(actBtn); if (op != "image_click") Wide(result); }
            if (op == "text") Wide(Ui.Btn("목록을 한 줄씩 입력하도록 설정…", EditList));
            if (op == "if") { Wide(Ui.Btn("예시 값으로 비교해 보기", TestCompare)); Wide(result); }
            if (op == "call") Wide(Ui.Text("파일을 옮기면 다시 지정해야 합니다.", true, 460));
        }
        void Field(string k)
        {
            object v = args[k]; string label = Spec.Fields.ContainsKey(k) ? Spec.Fields[k] : k; if (k == "ms" && op == "swipe") label = "미는 시간 (초)"; if (k == "value" && op == "text") label = "입력할 내용"; if (k == "value" && op == "record") label = "남길 결과";
            if (k == "yes") label = op == "if" ? "조건이 맞으면" : "이미지가 있으면"; if (k == "no") label = op == "if" ? "조건이 아니면" : "이미지가 없으면"; if (k == "target" && op == "call_group") label = "실행할 그룹";
            if (v is bool) { var c = Ui.Check(label, (bool)v); read[k] = () => c.Checked; inputs[k] = c; Wide(c); return; }
            if (k == "yes" || k == "no" || k == "target")
            {
                var map = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("다음 명령어로", "next") }; foreach (var g in Spec.Groups(app.Doc).Keys) { string n = "그룹: " + Spec.Groups(app.Doc).Obj(g).Str("name"); if (map.Any(m => m.Key == n)) n += " (" + g.Substring(0, Math.Min(4, g.Length)) + ")"; map.Add(new KeyValuePair<string, object>(n, "group:" + g)); }
                if (!(v is string) || map.All(m => (string)m.Value != (string)v)) map.Add(new KeyValuePair<string, object>(Spec.GroupRef(v) != null ? "(없어진 그룹)" : Py.Str(v) + "번 단계로", v));
                var c = Ui.Combo(map.Select(m => m.Key), map.First(m => Json.Same(m.Value, v)).Key); read[k] = () => map[c.SelectedIndex].Value; inputs[k] = c; Line(label, c); return;
            }
            if (k == "step")
            {
                var l = Spec.Steps(app.Doc).Select((s, i) => (i + 1).ToString("00") + " · " + Spec.TitleOf(s)).ToList(); if (isNew) l.Add((l.Count + 1).ToString("00") + " · (지금 추가하는 명령어)"); int n = Py.Int(v);
                var c = Ui.Combo(l, n >= 1 && n <= l.Count ? l[n - 1] : l.FirstOrDefault()); read[k] = () => (long)(c.SelectedIndex + 1); inputs[k] = c; Line(label, c); return;
            }
            string[] fixedList = k == "ocr_mode" ? Ocr.Modes : k == "ocr_language" ? new[] { "한글+영문", "영문" } : k == "on_failure" ? new[] { "정지", "건너뛰기" } : k == "on_error" ? new[] { "중지", "건너뛰기" } : null;
            if (fixedList != null) { var c = Ui.Combo(fixedList, Py.Str(v)); read[k] = () => c.SelectedItem as string ?? fixedList[0]; inputs[k] = c; Line(label, c); return; }
            if (k == "compare") { var c = Ui.Combo(Spec.Compare.Select(x => x[1]), (Spec.Compare.FirstOrDefault(x => x[0] == Py.Str(v)) ?? Spec.Compare[0])[1]); read[k] = () => Spec.Compare[c.SelectedIndex][0]; inputs[k] = c; Line(label, c); return; }
            if (k == "image") { imageBox = Ui.Combo(assets.Keys, Py.Str(v)); read[k] = () => imageBox.SelectedItem as string ?? ""; inputs[k] = imageBox; imageBox.SelectedIndexChanged += (s, e) => { if (filling) return; captured = null; firstCrop = null; crop.Source = null; crop.Box = null; ShowAsset(); }; Line(label, imageBox); return; }
            if (k == "value" || k == "left" || k == "right")
            {
                // 저장된 값은 $이름으로 기록되지만 화면에서는 [이름]으로 보여 줌
                var names = new List<string> { "현재항목" }; names.AddRange(Spec.Steps(app.Doc).Where(s => s.Str("op") == "set" || s.Str("op") == "ocr").Select(s => Spec.Args(s).Str("name")).Where(n => n != "" && n != "현재항목").Distinct());
                string t = Py.Str(v); if (t.StartsWith("$") && !names.Contains(t.Substring(1))) names.Add(t.Substring(1)); Func<string, string> show = n => n == "현재항목" ? "[목록의 현재 항목]" : "[저장값: " + n + "]";
                var c = Ui.Combo(names.Select(show), t.StartsWith("$") ? show(t.Substring(1)) : t, true); read[k] = () => { string x = c.Text; int i = names.FindIndex(n => show(n) == x); return i >= 0 ? "$" + names[i] : x; }; inputs[k] = c; Line(label, c); return;
            }
            if (v is long || v is double)
            {
                bool sec = k == "ms"; var n = new NumericUpDown { Minimum = 0, Maximum = 100000, Margin = new Padding(0, Ui.S(3), 0, Ui.S(3)), DecimalPlaces = sec || k == "delay" || k == "seconds" || k == "timeout" || k == "restart_delay" || k == "boot_timeout" ? 2 : k == "confidence" ? 1 : 0 };
                if (k == "delay" || k == "seconds" || k == "timeout" || k == "restart_delay" || k == "boot_timeout") { n.Maximum = 600; n.Increment = .5m; } if (sec) { n.Maximum = 60; n.Minimum = .01m; n.Increment = .05m; } if (k == "digits") n.Maximum = 64; if (k == "attempts") { n.Minimum = 1; n.Maximum = 5; } if (k == "repeat") { n.Minimum = 1; n.Maximum = 100; } if (k == "instance") n.Maximum = 999; if (k == "confidence") n.Maximum = 100; if (k == "boot_timeout") n.Minimum = 5;
                decimal d = (decimal)(Py.Float(v) / (sec ? 1000 : 1)); n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, d)); bool whole = v is long && n.DecimalPlaces == 0, touched = false; n.ValueChanged += (s, e) => touched = true; n.TextChanged += (s, e) => touched = true;
                read[k] = () => !touched ? v : sec ? (object)(long)Math.Round(n.Value * 1000) : whole ? (object)(long)n.Value : (double)n.Value; inputs[k] = n;
                if (k == "x" || k == "y" || k == "x2" || k == "y2" || k == "rx" || k == "ry") n.ValueChanged += (s, e) => { if (k[0] == 'r' || k == "x" || k == "y") rangeChanged = true; if (k == "x" || k == "y") hasStart = true; if (k == "x2" || k == "y2") hasEnd = true; if (Screen != null) Screen.Invalidate(); };
                Line(label, n); return;
            }
            var b = Ui.Box(v == null ? "" : Py.Str(v)); read[k] = () => b.Text.Trim(); inputs[k] = b;
            if (k == "path" || k == "manager") { Line(label, b, Ui.Btn("찾기", () => { using (var d = new OpenFileDialog { Filter = k == "path" ? "매크로 파일 (*.json)|*.json" : "MuMu 관리 도구|mumu-cli.exe;MuMuManager.exe" }) if (d.ShowDialog(this) == DialogResult.OK) b.Text = d.FileName; })); return; }
            Line(label, b); if (k == "package") { var p = Ui.Row(); p.Controls.Add(Ui.Btn("지금 켜진 앱", () => app.Adb1(this, a => a.ForegroundPackage(), r => b.Text = r))); p.Controls.Add(Ui.Btn("설치된 앱에서 고르기", () => app.PickPackage(this, r => b.Text = r))); Wide(p); }
        }
        void SetNum(string k, int v) { ((NumericUpDown)inputs[k]).Value = v; }
        int Num(string k) { return (int)((NumericUpDown)inputs[k]).Value; }

        // ── 화면 가져오기 ──
        void Tick() { if (live.Checked && !pending && testCtl == null && dragFrom == null && !crop1Dragging && (DateTime.Now - last).TotalMilliseconds > 450) Request(false); }
        bool crop1Dragging { get { return crop != null && crop.IsDragging; } }
        void Request(bool force)
        {
            if (pending || closing || testCtl != null || (!force && !live.Checked)) return; IDevice d; try { d = app.Device(); } catch (UserError e) { status.Text = e.Message; Screen.Hint = e.Message; Screen.Invalidate(); live.Checked = false; return; }
            pending = true; int g = generation;
            Task.Run(() => d.Screenshot()).ContinueWith(t => app.Post(() =>
            {
                pending = false; last = DateTime.Now; if (closing || IsDisposed || (g != generation && !force)) return;
                if (t.IsFaulted) { status.Text = "화면을 가져오지 못함: " + MainForm.Why(t.Exception); live.Checked = false; return; }
                if (dragFrom != null || crop1Dragging) return; SetFrame(t.Result, true);
            }));
        }
        void SetFrame(Frame f, bool fresh)
        {
            var size = Spec.Size(app.Doc); if (size != null && (size[0] != f.W || size[1] != f.H)) { status.Text = "기준 해상도 " + size[0] + "×" + size[1] + "와 다른 화면입니다 (" + f.W + "×" + f.H + "). [실행 설정] 탭에서 맞출 수 있습니다."; live.Checked = false; return; }
            shot = f; foundBox = null; Screen.Frame = f; status.Text = f.W + "×" + f.H; if (op == "ocr" && crop.Box != null) { crop.Source = f; crop.Reload(); }
        }

        // ── 화면에서 지정 ──
        void Down(Point p)
        {
            if (testCtl != null) return;
            if (op == "swipe" || !Points.Contains(op)) { dragFrom = dragTo = p; return; }
            SetNum("x", p.X); SetNum("y", p.Y); hasStart = true; Screen.Invalidate();
        }
        void Up(Point p)
        {
            if (dragFrom == null) return; var a = dragFrom.Value; dragFrom = dragTo = null; int far = Math.Abs(a.X - p.X) + Math.Abs(a.Y - p.Y);
            if (op == "swipe")
            {
                if (far > 4) { SetNum("x", a.X); SetNum("y", a.Y); SetNum("x2", p.X); SetNum("y2", p.Y); hasStart = hasEnd = true; wantEnd = false; }
                else if (!wantEnd) { SetNum("x", a.X); SetNum("y", a.Y); hasStart = true; hasEnd = false; wantEnd = true; status.Text = "이제 끝 위치를 누르세요."; }
                else { SetNum("x2", p.X); SetNum("y2", p.Y); hasEnd = true; wantEnd = false; }
                Screen.Invalidate(); return;
            }
            int l = Math.Min(a.X, p.X), t = Math.Min(a.Y, p.Y), r = Math.Max(a.X, p.X), b = Math.Max(a.Y, p.Y); if (r - l < 2 || b - t < 2) { status.Text = "영역이 너무 작습니다. 조금 더 크게 끌어 주세요."; Screen.Invalidate(); return; }
            live.Checked = false; crop.Source = shot; crop.Box = new[] { l, t, r, b }; firstCrop = (int[])crop.Box.Clone();
            if (op != "ocr")
            {
                string cur = imageBox.SelectedItem as string ?? "", want = imageName.Text.Trim(), name = captured != null && captured == cur ? captured : null;
                if (name == null) name = assets.Has(cur) ? (Shared(cur) ? FreeAsset() : cur) : want != "" && !assets.Has(want) ? want : FreeAsset();
                assets[name] = JObj.Of("png", "", "threshold", (double)match.Value / 100); captured = name; SelectAsset(name);
            }
            crop.Reload(); CropChanged();
        }
        void CropChanged()
        {
            ClearFound(); CropLabel(); if (op == "ocr" || crop.Box == null || crop.Source == null) { Screen.Invalidate(); return; }
            var b = crop.Box; assets.Obj((string)imageBox.SelectedItem)["png"] = crop.Source.Crop(b[0], b[1], b[2], b[3]).ToBase64(); Screen.Invalidate();
        }
        void CropLabel() { var b = crop.Box; cropText.Text = b != null ? (b[2] - b[0] + 1) + "×" + (b[3] - b[1] + 1) + "픽셀 · 테두리를 끌어 조절, 화살표 키로 이동" : crop.Fixed != null ? crop.Fixed.W + "×" + crop.Fixed.H + "픽셀 · 더 넓히려면 새로 지정하세요" : ""; }
        string FreeAsset() { int n = 1; while (assets.Has("이미지_" + n)) n++; return "이미지_" + n; }
        bool Shared(string name) { int n = Spec.Steps(app.Doc).Count(s => Spec.Args(s).Str("image") == name); return n > (!isNew && original.Str("image") == name ? 1 : 0); }
        void SelectAsset(string name) { filling = true; imageBox.Items.Clear(); imageBox.Items.AddRange(assets.Keys.Cast<object>().ToArray()); imageBox.SelectedItem = name; imageName.Text = name; filling = false; }
        void ShowAsset()
        {
            string n = imageBox.SelectedItem as string ?? ""; var a = assets.Obj(n); crop.Fixed = a == null || a.Str("png") == "" ? null : Frame.FromBase64(a.Str("png")); filling = true; imageName.Text = n; if (a != null) match.Value = (decimal)Math.Max(50, Math.Min(100, Math.Round(a.Dbl("threshold", .9) * 100, 1))); filling = false; crop.Reload(); CropLabel(); ClearFound();
        }
        void ClearFound() { foundBox = null; result.Text = ""; if (Screen != null) Screen.Invalidate(); }

        void Draw(Graphics g, ScreenView v)
        {
            var yellow = Color.FromArgb(255, 214, 64); var green = Color.FromArgb(90, 240, 160); var red = Color.FromArgb(255, 110, 110);
            if (Points.Contains(op) && hasStart)
            {
                int x = Num("x"), y = Num("y"); if (op == "swipe") { if (hasEnd) { Arrow(g, v, x, y, Num("x2"), Num("y2"), yellow); v.Mark(g, Num("x2"), Num("y2"), red, "끝"); } v.Mark(g, x, y, green, "시작"); }
                else { int rx = Num("rx"), ry = Num("ry"); if (rx + ry > 0) v.Box(g, new[] { x - rx, y - ry, x + rx, y + ry }, yellow, true); v.Mark(g, x, y, green, "여기"); }
            }
            if (dragFrom != null && dragTo != null) { var a = dragFrom.Value; var b = dragTo.Value; if (op == "swipe") Arrow(g, v, a.X, a.Y, b.X, b.Y, yellow); else v.Box(g, new[] { Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y) }, yellow); }
            else if (crop != null && crop.Box != null && (op == "ocr" || crop.Source == shot)) v.Box(g, crop.Box, yellow);
            if (foundBox != null) v.Box(g, foundBox, foundOk ? green : red);
        }
        static void Arrow(Graphics g, ScreenView v, int x, int y, int x2, int y2, Color c) { using (var p = new Pen(c, Ui.S(3)) { CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(4, 5) }) { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.DrawLine(p, v.ToView(x + .5, y + .5), v.ToView(x2 + .5, y2 + .5)); } }

        // ── 값 모으기와 저장 ──
        string AssetSettings()
        {
            string name = imageBox.SelectedItem as string ?? ""; var a = assets.Obj(name); if (a == null) throw new UserError("화면에서 이미지를 끌어 지정하거나 등록된 이미지를 고르세요.");
            double t = (double)match.Value / 100; string want = imageName.Text.Trim() == "" ? name : imageName.Text.Trim(); bool changed = Math.Abs(t - a.Dbl("threshold", .9)) > 1e-9;
            if (want != name || (changed && Shared(name))) { if (want == name || assets.Has(want)) want = FreeAsset(); var c = a.Clone(); c["threshold"] = t; assets[want] = c; captured = want; SelectAsset(want); return want; }
            if (changed) a["threshold"] = t; return name;
        }
        public JObj Collect()
        {
            var d = args.Clone(); foreach (var p in read) d[p.Key] = p.Value(); var size = shot != null ? new[] { shot.W, shot.H } : Spec.Size(app.Doc);
            if (Visual(op))
            {
                if (size == null) throw new UserError("기기 화면을 먼저 가져와야 합니다. 앱플레이어 연결을 확인하세요.");
                if (Points.Contains(op))
                {
                    if (!hasStart) throw new UserError("왼쪽 화면에서 누를 위치를 지정하세요.");
                    if (op == "swipe")
                    {
                        if (!hasEnd || wantEnd) throw new UserError("끝 위치를 지정하세요."); if (d.Int("x") == d.Int("x2") && d.Int("y") == d.Int("y2")) throw new UserError("시작과 끝이 같습니다.");
                        foreach (var q in new[] { new[] { "x", "y" }, new[] { "x2", "y2" } }) if (d.Int(q[0]) >= size[0] || d.Int(q[1]) >= size[1]) throw new UserError("화면 밖 좌표입니다.");
                    }
                    else { if (original.Has("region") && !original.Has("rx") && !rangeChanged) { d.Remove("rx"); d.Remove("ry"); } else d.Remove("region"); Spec.ClickRegion(d, size[0], size[1]); }
                }
                else if (op == "ocr") { d["ocr_region"] = crop.Box == null ? null : Py.List(crop.Box); Ocr.Validate(d, size); }
                else d["image"] = AssetSettings();
            }
            if (op == "set" && d.Str("name") == "") throw new UserError("저장할 값 이름을 적으세요."); if (op == "set" && (d.Str("name") == "현재항목" || d.Str("name").StartsWith("$"))) throw new UserError("다른 이름을 써 주세요.");
            if (d.Has("package")) { string p = d.Str("package"); bool need = op != "player_restart" && op != "android_reboot"; if ((need || p != "") && !Spec.Package.IsMatch(p)) throw new UserError("앱을 고르세요. [지금 켜진 앱]이나 [설치된 앱에서 고르기]를 쓰면 됩니다."); }
            if (op == "call")
            {
                string f = d.Str("path"); if (f == "" || !File.Exists(f)) throw new UserError("매크로 파일을 고르세요."); var c = Json.Load(f); var cs = Spec.Size(c); if (c.Arr("steps") == null || cs == null) throw new UserError("실행할 수 있는 매크로 파일이 아닙니다. [내보내기]로 만든 파일을 고르세요.");
                var mine = Spec.Size(app.Doc); if (mine != null && !mine.SequenceEqual(cs)) throw new UserError("기준 해상도가 다른 매크로입니다."); d["path"] = Path.GetFullPath(f);
            }
            return d;
        }
        public void Save()
        {
            if (testCtl != null) return;
            try
            {
                var d = Collect(); var doc = app.Doc; if (IsImage(op)) doc.Obj("images")[d.Str("image")] = assets[d.Str("image")]; // 고른 이미지 하나만 프로젝트에 반영
                if (doc["size"] == null) { if (Visual(op) && shot != null) doc["size"] = Py.List(shot.W, shot.H); else if (op == "call") doc["size"] = Json.Clone(Json.Load(d.Str("path"))["size"]); else if (app.LastFrame != null) doc["size"] = Py.List(app.LastFrame.W, app.LastFrame.H); }
                if (listText != null) app.SetList(listText, true); ResultArgs = d; ResultTitle = title.Text.Trim(); DialogResult = DialogResult.OK; if (!Modal) Close();
            }
            catch (Exception e) when (e is UserError || e is IOException) { Ui.Error(this, "설정 확인", e.Message); }
        }

        // ── 테스트 ──
        void Busy(Control c) { testCtl = c; save.Enabled = c == null; if (tryBtn != null) tryBtn.Enabled = c == null; if (actBtn != null) actBtn.Enabled = c == null; if (c != null && live != null) live.Checked = false; }
        void Say(string t, bool? good) { result.Text = t; result.ForeColor = good == null ? Ui.Soft : good.Value ? Ui.Good : Ui.Danger; }
        void Background(Func<Control, Action> work)
        {
            var c = new Control(); Busy(c); Say("테스트 중…", null);
            Task.Run(() => work(c)).ContinueWith(t => app.Post(() => { Busy(null); if (IsDisposed) return; if (t.IsFaulted) Say("테스트 실패: " + MainForm.Why(t.Exception), false); else t.Result(); }));
        }
        void Guard(Action a) { if (testCtl != null) return; try { a(); } catch (UserError e) { Say(e.Message, false); } }
        void SameSize(Frame f) { var s = Spec.Size(app.Doc); if (s != null && (s[0] != f.W || s[1] != f.H)) throw new UserError("기준 해상도와 다른 화면입니다."); }
        void TestImage()
        {
            Guard(() =>
            {
                string n = AssetSettings(); var spec = assets.Obj(n).Clone(); var d = app.Device();
                Background(c => { var f = d.Screenshot(); SameSize(f); var w = System.Diagnostics.Stopwatch.StartNew(); var m = Finder.Find(f, spec); long ms = w.ElapsedMilliseconds; return () => { shot = f; Screen.Frame = f; foundBox = m.Box; foundOk = m.Found; Say((m.Found ? "찾았습니다" : "기준보다 낮아 찾지 못한 것으로 봅니다") + " · 일치율 " + (m.Score * 100).ToString("0.0") + "% / 기준 " + (spec.Dbl("threshold", .9) * 100).ToString("0.#") + "% · " + ms + "ms", m.Found); Screen.Invalidate(); }; });
            });
        }
        void TestOcr()
        {
            Guard(() => { var a = Collect(); var d = app.Device(); Background(c => { var f = d.Screenshot(); double s; string v; try { v = Ocr.Read(f, a, c.Checkpoint, out s); } catch (Unreadable e) { throw new UserError(e.Message); } return () => { shot = f; Screen.Frame = f; crop.Source = f; crop.Reload(); Say("읽은 값: " + v + " · 신뢰도 " + s.ToString("0.0") + "%", true); }; }); });
        }
        void TestAction()
        {
            Guard(() =>
            {
                var a = Collect(); var d = app.Device(); if (!Ui.Ask(this, "실제로 눌러 보기", "연결된 기기에서 이 동작을 한 번 실행합니다. 지금 화면에서 눌러도 괜찮은지 확인하셨나요?", true)) return;
                var size = shot != null ? Py.List(shot.W, shot.H) : app.Doc["size"]; var doc = JObj.Of("name", "테스트", "size", size, "images", assets.Clone(), "groups", new JObj(), "limit", 60); doc["steps"] = new List<object> { JObj.Of("op", op, "args", a) };
                Background(c => { Engine.Run(d, doc, new List<string> { "테스트" }, c, new RunOptions { Test = true }); return () => { Say("동작을 보냈습니다. 게임 화면이 바뀌었는지 확인하세요.", true); Request(true); }; });
            });
        }
        void TestCompare()
        {
            Guard(() =>
            {
                var d = Collect(); var known = Spec.Steps(app.Doc).Where(s => s.Str("op") == "set").GroupBy(s => Spec.Args(s).Str("name")).ToDictionary(x => x.Key, x => Spec.Args(x.Last()).Str("value"));
                Func<string, string> val = k => { string v = d.Str(k), r; if (!v.StartsWith("$")) return v; if (!known.TryGetValue(v.Substring(1), out r) || r.StartsWith("$")) throw new UserError("[" + v.Substring(1) + "]은 실행해야 정해지는 값입니다. 숫자를 직접 넣어 시험해 보세요."); return r; };
                bool ok = Spec.CompareValues(val("left"), val("right"), d.Str("compare")); Say((ok ? "조건이 맞습니다" : "조건이 맞지 않습니다") + " → " + inputs[ok ? "yes" : "no"].Text, ok);
            });
        }
        void EditList()
        {
            using (var f = Ui.Dialog("목록을 한 줄씩 입력", 480, 420))
            {
                var t = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = (listText ?? app.ListText()).Replace("\r\n", "\n").Replace("\n", "\r\n"), AcceptsReturn = true }; var p = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(12)) };
                var l = Ui.Text("한 줄에 하나씩 적으세요. 전체 명령어를 줄 수만큼 반복하면서 한 줄씩 넣습니다.", true, 450); l.Dock = DockStyle.Top; var b = Ui.OkCancel(f, "적용"); b.Dock = DockStyle.Bottom; f.AcceptButton = null; p.Controls.Add(t); p.Controls.Add(l); p.Controls.Add(b); f.Controls.Add(p);
                if (f.ShowDialog(this) == DialogResult.OK) { listText = string.Join("\n", Spec.Lines(t.Text)); inputs["value"].Text = "[목록의 현재 항목]"; }
            }
        }
        // 시험용
        public void TestPick(int x, int y) { Down(new Point(x, y)); Up(new Point(x, y)); }
        public void TestDrag(int x, int y, int x2, int y2) { Down(new Point(x, y)); dragTo = new Point(x2, y2); Up(new Point(x2, y2)); }
        public bool Ready { get { return shot != null && !pending && testCtl == null; } }
        public string ResultText { get { return result.Text; } }
        public void RunTest() { if (op == "ocr") TestOcr(); else if (IsImage(op)) TestImage(); else if (op == "if") TestCompare(); }
        public T Input<T>(string k) where T : System.Windows.Forms.Control { return (T)inputs[k]; }
        protected override void Dispose(bool d) { if (d) timer.Dispose(); base.Dispose(d); }
    }
}
