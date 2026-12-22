using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace UMS
{
    /// <summary>색, 글꼴, 공통 버튼과 알림창.</summary>
    static class Ui
    {
        public static readonly Color Back = Color.FromArgb(244, 246, 250), Panel = Color.White, Ink = Color.FromArgb(32, 40, 56), Soft = Color.FromArgb(104, 116, 138),
            Line = Color.FromArgb(214, 221, 233), Accent = Color.FromArgb(45, 98, 200), Danger = Color.FromArgb(184, 48, 60), Good = Color.FromArgb(24, 120, 72);
        public static float Scale = 1; public static Font Font, Bold, Title, Small;
        static readonly List<Font> made = new List<Font>();

        public static void Init(float scale = 0)
        {
            if (scale <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Scale = scale; float k = 96f / 72f * scale; // 픽셀 단위 글꼴: 화면 배율을 한 곳에서만 적용
            Func<float, FontStyle, Font> f = (pt, st) => { var x = new Font("맑은 고딕", (float)Math.Round(pt * k), st, GraphicsUnit.Pixel); made.Add(x); return x; };
            Font = f(9.5f, FontStyle.Regular); Bold = f(9.5f, FontStyle.Bold); Title = f(13, FontStyle.Bold); Small = f(8.5f, FontStyle.Regular);
        }
        public static int S(double v) { return (int)Math.Round(v * Scale); }

        // 시험에서 대신 대답하기 위한 연결 고리
        public static Func<string, string, bool> AskHook; public static Action<string, string> SayHook; public static Func<string, string, string> PromptHook;
        public static void Info(IWin32Window o, string title, string text) { if (SayHook != null) { SayHook(title, text); return; } MessageBox.Show(o, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        public static void Error(IWin32Window o, string title, string text) { if (SayHook != null) { SayHook("오류: " + title, text); return; } MessageBox.Show(o, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        public static bool Ask(IWin32Window o, string title, string text, bool danger = false)
        {
            if (AskHook != null) return AskHook(title, text);
            return MessageBox.Show(o, text, title, MessageBoxButtons.YesNo, danger ? MessageBoxIcon.Warning : MessageBoxIcon.Question, danger ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) == DialogResult.Yes;
        }
        public static string Prompt(IWin32Window o, string title, string label, string value = "")
        {
            if (PromptHook != null) return PromptHook(title, value);
            using (var f = Dialog(title, 400, 0))
            {
                var t = Box(value); t.Width = S(360); var p = Stack(); p.Padding = new Padding(S(16)); p.Controls.Add(Text(label)); p.Controls.Add(t);
                p.Controls.Add(OkCancel(f, "확인")); f.Controls.Add(p); f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink; f.Shown += (s, e) => { t.Focus(); t.SelectAll(); };
                return f.ShowDialog(o) == DialogResult.OK && t.Text.Trim() != "" ? t.Text.Trim() : null;
            }
        }
        public static Form Dialog(string title, int w, int h)
        {
            return new Form { Text = title, Font = Font, BackColor = Back, ForeColor = Ink, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = h == 0 ? FormBorderStyle.FixedDialog : FormBorderStyle.Sizable, MaximizeBox = h != 0, MinimizeBox = false, ShowInTaskbar = false, ShowIcon = false, ClientSize = new Size(S(w), S(Math.Max(h, 60))), AutoScaleMode = AutoScaleMode.None };
        }
        public static FlowLayoutPanel OkCancel(Form f, string ok, Func<bool> accept = null)
        {
            var p = Row(); p.Margin = new Padding(0, S(12), 0, 0); var a = Btn(ok, null, true); var c = Btn("취소", null); a.MinimumSize = c.MinimumSize = new Size(S(92), S(32));
            a.Click += (s, e) => { if (accept == null || accept()) f.DialogResult = DialogResult.OK; }; c.DialogResult = DialogResult.Cancel; p.Controls.Add(a); p.Controls.Add(c); f.AcceptButton = a; f.CancelButton = c; return p;
        }
        public static FlowLayoutPanel Row() { var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left }; Center(p); return p; }
        /// <summary>한 줄에 놓인 글자, 체크 상자, 버튼의 높이 가운데를 맞춥니다.</summary>
        public static void Center(FlowLayoutPanel p) { p.ControlAdded += (s, e) => e.Control.Anchor = AnchorStyles.Left; }
        public static TableLayoutPanel Table(params RowStyle[] rows) { var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Margin = Padding.Empty }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foreach (var r in rows) t.RowStyles.Add(r); return t; }
        public static FlowLayoutPanel Stack() { return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty }; }
        public static Button Btn(string text, Action click, bool accent = false)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, Padding = new Padding(S(6), S(2), S(6), S(2)), Margin = new Padding(0, S(2), S(6), S(2)), UseVisualStyleBackColor = false, Font = accent ? Bold : Font, UseMnemonic = false };
            b.FlatAppearance.BorderSize = 1; Paint(b, accent); b.EnabledChanged += (s, e) => Paint(b, accent);
            if (click != null) b.Click += (s, e) => click(); return b;
        }
        static void Paint(Button b, bool accent)
        {
            bool on = b.Enabled; b.BackColor = accent && on ? Accent : on ? Panel : Color.FromArgb(236, 239, 245); b.ForeColor = accent && on ? Color.White : Ink;
            b.FlatAppearance.BorderColor = accent && on ? Accent : Line; b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(36, 82, 172) : Color.FromArgb(232, 239, 252);
        }
        public static Label Text(string t, bool soft = false, int wrap = 0) { return new Label { Text = t, AutoSize = true, ForeColor = soft ? Soft : Ink, Margin = new Padding(0, S(5), S(6), S(4)), MaximumSize = wrap > 0 ? new Size(S(wrap), 0) : Size.Empty, UseMnemonic = false }; }
        public static TextBox Box(string t) { return new TextBox { Text = t, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, S(3), S(6), S(3)), Width = S(180) }; }
        public static ComboBox Combo(IEnumerable<string> items, string value, bool edit = false)
        {
            var c = new ComboBox { DropDownStyle = edit ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.System, Margin = new Padding(0, S(3), S(6), S(3)), Width = S(180), MaxDropDownItems = 16 };
            c.Items.AddRange(items.Cast<object>().ToArray()); if (edit) c.Text = value; else c.SelectedItem = value; return c;
        }
        public static CheckBox Check(string t, bool v, Action changed = null) { var c = new CheckBox { Text = t, Checked = v, AutoSize = true, Margin = new Padding(0, S(4), S(10), S(4)), UseMnemonic = false }; if (changed != null) c.CheckedChanged += (s, e) => changed(); return c; }
        public static ToolStripMenuItem Item(ToolStripItemCollection m, string t, Action a, bool on = true, string keys = null) { var i = new ToolStripMenuItem(t.Replace("&", "&&")) { Enabled = on, ShortcutKeyDisplayString = keys }; i.Click += (s, e) => a(); m.Add(i); return i; }
        public static ContextMenuStrip Menu() { return new ContextMenuStrip { Font = Font, ShowImageMargin = false }; }
        public static GraphicsPath Round(RectangleF r, float d) { var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
        public static Bitmap Icon(int s)
        {
            var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; float u = s / 32f;
                using (var p = Round(new RectangleF(u, u, 30 * u, 30 * u), 12 * u)) using (var f = new SolidBrush(Accent)) g.FillPath(f, p);
                using (var pen = new Pen(Color.White, 2.6f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, 8 * u, 10 * u, 15 * u, 10 * u); g.DrawLine(pen, 8 * u, 16 * u, 13 * u, 16 * u); g.DrawLine(pen, 8 * u, 22 * u, 13 * u, 22 * u); }
                g.FillPolygon(Brushes.White, new[] { new PointF(17 * u, 12.5f * u), new PointF(26 * u, 18.5f * u), new PointF(17 * u, 24.5f * u) });
            }
            return b;
        }
    }

    /// <summary>기기 화면을 보여 주고 마우스 위치를 원본 픽셀로 바꿉니다. 휠: 확대, 오른쪽 버튼 끌기: 이동, 더블 오른쪽 클릭: 원래 크기.</summary>
    class ScreenView : System.Windows.Forms.Control
    {
        Frame frame; Bitmap bmp; float zoom = 1, ox, oy; Point pan; bool panning;
        public string Hint = ""; public Action<Graphics, ScreenView> Overlay; public Action<Point> Down, Move2, Up; public Action<Point?> Hover;
        public ScreenView() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Color.FromArgb(34, 40, 51); ForeColor = Color.FromArgb(205, 213, 228); TabStop = false; }
        public Frame Frame { get { return frame; } set { frame = value; var old = bmp; bmp = value == null ? null : value.ToBitmap(); if (old != null) old.Dispose(); Invalidate(); } }
        public RectangleF View
        {
            get
            {
                if (frame == null) return RectangleF.Empty; float s = Math.Min((float)Width / frame.W, (float)Height / frame.H) * zoom, w = frame.W * s, h = frame.H * s;
                float x = w <= Width ? (Width - w) / 2 : Math.Max(Width - w, Math.Min(0, ox)), y = h <= Height ? (Height - h) / 2 : Math.Max(Height - h, Math.Min(0, oy)); return new RectangleF(x, y, w, h);
            }
        }
        public Point? ToPixel(Point p, bool clamp = false)
        {
            if (frame == null) return null; var v = View; double x = (p.X - v.X) * frame.W / v.Width, y = (p.Y - v.Y) * frame.H / v.Height;
            if (!clamp && (x < 0 || y < 0 || x >= frame.W || y >= frame.H)) return null;
            return new Point(Math.Max(0, Math.Min(frame.W - 1, (int)Math.Floor(x))), Math.Max(0, Math.Min(frame.H - 1, (int)Math.Floor(y))));
        }
        public PointF ToView(double x, double y) { var v = View; return new PointF((float)(v.X + x * v.Width / frame.W), (float)(v.Y + y * v.Height / frame.H)); }
        /// <summary>양 끝을 포함하는 픽셀 상자.</summary>
        public void Box(Graphics g, int[] b, Color c, bool dash = false) { var p = ToView(b[0], b[1]); var q = ToView(b[2] + 1, b[3] + 1); using (var pen = new Pen(c, Ui.S(2)) { DashStyle = dash ? DashStyle.Dash : DashStyle.Solid }) g.DrawRectangle(pen, p.X, p.Y, q.X - p.X, q.Y - p.Y); }
        public void Mark(Graphics g, int x, int y, Color c, string label)
        {
            var p = ToView(x + .5, y + .5); float r = Ui.S(6); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var o = new Pen(Color.FromArgb(150, 0, 0, 0), Ui.S(4))) g.DrawEllipse(o, p.X - r, p.Y - r, 2 * r, 2 * r); using (var pen = new Pen(c, Ui.S(2))) g.DrawEllipse(pen, p.X - r, p.Y - r, 2 * r, 2 * r);
            if (label != "") { var s = TextRenderer.MeasureText(label, Ui.Bold); var at = new Point((int)Math.Min(Width - s.Width, p.X + r + 2), (int)Math.Max(0, p.Y - s.Height)); TextRenderer.DrawText(g, label, Ui.Bold, at, c, Color.FromArgb(34, 40, 51)); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (bmp == null) { TextRenderer.DrawText(g, Hint, Ui.Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
            var v = View; g.InterpolationMode = v.Width >= frame.W * 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(bmp, v); g.PixelOffsetMode = PixelOffsetMode.Default;
            if (Overlay != null) Overlay(g, this);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { if (e.Clicks == 2) { zoom = 1; ox = oy = 0; Invalidate(); } else { panning = true; pan = e.Location; } return; }
            var p = ToPixel(e.Location); if (e.Button == MouseButtons.Left && p != null && Down != null) { Capture = true; Down(p.Value); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (panning) { var v = View; ox = v.X + e.X - pan.X; oy = v.Y + e.Y - pan.Y; pan = e.Location; Invalidate(); return; }
            if (Hover != null) Hover(ToPixel(e.Location));
            if (e.Button == MouseButtons.Left && Move2 != null) { var p = ToPixel(e.Location, true); if (p != null) Move2(p.Value); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { panning = false; if (e.Button == MouseButtons.Left && Up != null) { var p = ToPixel(e.Location, true); if (p != null) Up(p.Value); } }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); var f = FindForm(); if (f != null && f.ContainsFocus && !(f.ActiveControl is TextBoxBase) && !(f.ActiveControl is ComboBox)) Focus(); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (frame == null) return; var v = View; float px = (e.X - v.X) / v.Width, py = (e.Y - v.Y) / v.Height; zoom = Math.Max(1, Math.Min(12, zoom * (e.Delta > 0 ? 1.25f : .8f)));
            float s = Math.Min((float)Width / frame.W, (float)Height / frame.H) * zoom; ox = e.X - px * frame.W * s; oy = e.Y - py * frame.H * s; Invalidate();
        }
        protected override void Dispose(bool d) { if (d && bmp != null) { bmp.Dispose(); bmp = null; } base.Dispose(d); }
    }

    /// <summary>잘라낸 영역을 크게 보여 주고 테두리 8곳을 끌어 조절합니다. 화살표 키로 1픽셀씩 옮길 수 있습니다.</summary>
    class CropView : System.Windows.Forms.Control
    {
        Bitmap view; Rectangle shown; string mode; Point from; int[] origin;
        public Frame Source; public int[] Box; public Frame Fixed; public Action Changed, Dragging;
        public CropView() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Color.FromArgb(226, 231, 240); SetStyle(ControlStyles.Selectable, true); TabStop = true; }
        public bool Editable { get { return Source != null && Box != null; } }
        public bool IsDragging { get { return mode != null; } }
        public void Reload()
        {
            if (view != null) { view.Dispose(); view = null; }
            var f = Editable ? Source : Fixed;
            if (f != null)
            {
                if (Editable) { int w = Box[2] - Box[0] + 1, h = Box[3] - Box[1] + 1, pad = Math.Max(18, (int)(Math.Max(w, h) * .4)); int l = Math.Max(0, Box[0] - pad), t = Math.Max(0, Box[1] - pad); shown = Rectangle.FromLTRB(l, t, Math.Min(f.W, Box[2] + pad + 1), Math.Min(f.H, Box[3] + pad + 1)); }
                else shown = new Rectangle(0, 0, f.W, f.H);
                view = f.Crop(shown.Left, shown.Top, shown.Right - 1, shown.Bottom - 1).ToBitmap();
            }
            Invalidate();
        }
        RectangleF Area() { float s = Math.Min((Width - 8f) / shown.Width, (Height - 8f) / shown.Height); return new RectangleF((Width - shown.Width * s) / 2, (Height - shown.Height * s) / 2, shown.Width * s, shown.Height * s); }
        RectangleF BoxView() { var a = Area(); float s = a.Width / shown.Width; return RectangleF.FromLTRB(a.X + (Box[0] - shown.X) * s, a.Y + (Box[1] - shown.Y) * s, a.X + (Box[2] + 1 - shown.X) * s, a.Y + (Box[3] + 1 - shown.Y) * s); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (view == null) { TextRenderer.DrawText(g, "왼쪽 화면에서 영역을 끌어 지정하세요.", Ui.Font, ClientRectangle, Ui.Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
            var a = Area(); g.InterpolationMode = a.Width > shown.Width * 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(view, a); g.PixelOffsetMode = PixelOffsetMode.Default;
            if (!Editable) return; var b = BoxView(); using (var p = new Pen(Ui.Accent, Ui.S(2))) g.DrawRectangle(p, b.X, b.Y, b.Width, b.Height);
            int q = Ui.S(4); foreach (var x in new[] { b.X, (b.X + b.Right) / 2, b.Right }) foreach (var y in new[] { b.Y, (b.Y + b.Bottom) / 2, b.Bottom }) { if (x == (b.X + b.Right) / 2 && y == (b.Y + b.Bottom) / 2) continue; g.FillRectangle(Brushes.White, x - q, y - q, 2 * q, 2 * q); using (var p = new Pen(Ui.Accent)) g.DrawRectangle(p, x - q, y - q, 2 * q, 2 * q); }
        }
        string Hit(Point p)
        {
            if (!Editable || view == null) return null; var b = BoxView(); float d = Ui.S(8); if (p.X < b.X - d || p.X > b.Right + d || p.Y < b.Y - d || p.Y > b.Bottom + d) return null;
            string h = Math.Abs(p.X - b.X) <= d ? "l" : Math.Abs(p.X - b.Right) <= d ? "r" : "", v = Math.Abs(p.Y - b.Y) <= d ? "t" : Math.Abs(p.Y - b.Bottom) <= d ? "b" : ""; return h + v == "" ? "move" : h + v;
        }
        public static int[] Stretch(int[] b, int dx, int dy, string mode, int w, int h)
        {
            int l = b[0], t = b[1], r = b[2], m = b[3];
            if (mode == "move") { dx = Math.Max(-l, Math.Min(w - 1 - r, dx)); dy = Math.Max(-t, Math.Min(h - 1 - m, dy)); return new[] { l + dx, t + dy, r + dx, m + dy }; }
            if (mode.Contains("l")) l = Math.Max(0, Math.Min(r - 2, l + dx)); if (mode.Contains("r")) r = Math.Min(w - 1, Math.Max(l + 2, r + dx));
            if (mode.Contains("t")) t = Math.Max(0, Math.Min(m - 2, t + dy)); if (mode.Contains("b")) m = Math.Min(h - 1, Math.Max(t + 2, m + dy)); return new[] { l, t, r, m };
        }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); mode = e.Button == MouseButtons.Left ? Hit(e.Location) : null; from = e.Location; if (mode != null) { origin = (int[])Box.Clone(); if (Dragging != null) Dragging(); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (mode == null) { string h = Hit(e.Location); Cursor = h == null ? Cursors.Default : h == "move" ? Cursors.SizeAll : h.Length == 2 ? (h == "lt" || h == "rb" ? Cursors.SizeNWSE : Cursors.SizeNESW) : h == "l" || h == "r" ? Cursors.SizeWE : Cursors.SizeNS; return; }
            float s = Area().Width / shown.Width; Box = Stretch(origin, (int)Math.Round((e.X - from.X) / s), (int)Math.Round((e.Y - from.Y) / s), mode, Source.W, Source.H); Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { if (mode == null) return; mode = null; Reload(); if (Changed != null) Changed(); }
        protected override bool IsInputKey(Keys k) { var c = k & Keys.KeyCode; return c == Keys.Left || c == Keys.Right || c == Keys.Up || c == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int n = e.Control ? 10 : 1, dx = e.KeyCode == Keys.Left ? -n : e.KeyCode == Keys.Right ? n : 0, dy = e.KeyCode == Keys.Up ? -n : e.KeyCode == Keys.Down ? n : 0;
            if (!Editable || (dx == 0 && dy == 0)) return; if (Dragging != null) Dragging(); Box = Stretch(Box, dx, dy, e.Shift ? (dx != 0 ? "r" : "b") : "move", Source.W, Source.H); Reload(); if (Changed != null) Changed();
        }
        protected override void Dispose(bool d) { if (d && view != null) { view.Dispose(); view = null; } base.Dispose(d); }
    }
}
