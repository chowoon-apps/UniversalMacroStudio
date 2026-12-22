using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace UMS
{
    struct ListRow { public bool IsGroup; public int Index; public string Group; }

    /// <summary>명령어 목록. 체크 상자, 그룹 접기, 여러 개 선택, 끌어서 옮기기를 처리합니다.</summary>
    class StepList : ListBox
    {
        public List<ListRow> Rows = new List<ListRow>(); public JObj Doc; public Func<int, string> StateOf = i => null; public Func<int> StopAt = () => -1; public bool Locked; public string EmptyText = "";
        public Action<ListRow> Toggle, Fold, Open; public Action<ListRow, Point> Context; public Action<List<int>, bool, int, string, bool> Drop; public Action PickChanged;
        Point down; bool pressed, dragging, collapseLater; int pressRow = -1, lineY = -1; bool inside;

        public StepList()
        {
            DrawMode = DrawMode.OwnerDrawFixed; SelectionMode = SelectionMode.MultiExtended; IntegralHeight = false; BorderStyle = BorderStyle.None; ItemHeight = Ui.S(30); BackColor = Ui.Panel; ForeColor = Ui.Ink;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); if (PickChanged != null) PickChanged(); }

        public void Load2(List<ListRow> rows)
        {
            int top = TopIndex; BeginUpdate(); Rows = rows; Items.Clear(); foreach (var r in rows) Items.Add(r.IsGroup ? "그룹" : (r.Index + 1).ToString());
            if (rows.Count > 0) TopIndex = Math.Max(0, Math.Min(top, rows.Count - 1)); EndUpdate(); Invalidate();
        }
        public void Pick(IEnumerable<int> steps, string group = null)
        {
            var set = new HashSet<int>(steps); ClearSelected(); int first = -1;
            for (int i = 0; i < Rows.Count; i++) if (group != null ? Rows[i].IsGroup && Rows[i].Group == group : !Rows[i].IsGroup && set.Contains(Rows[i].Index)) { SetSelected(i, true); if (first < 0) first = i; }
            if (first >= 0) { int n = Math.Max(1, ClientSize.Height / ItemHeight); if (first < TopIndex || first >= TopIndex + n) TopIndex = Math.Max(0, first - n / 2); }
        }
        public ListRow? Header { get { if (SelectedIndices.Count == 1) { var r = Rows[SelectedIndices[0]]; if (r.IsGroup) return r; } return null; } }
        /// <summary>선택한 명령어 번호. 그룹 줄은 안에 든 명령어 전체를 뜻합니다.</summary>
        public List<int> Picked() { return SelectedIndices.Cast<int>().Where(i => i < Rows.Count).SelectMany(i => Rows[i].IsGroup ? Organize.Members(Doc, Rows[i].Group) : new List<int> { Rows[i].Index }).Distinct().OrderBy(i => i).ToList(); }
        /// <summary>개별 명령어만 골랐을 때 그 번호들.</summary>
        public List<int> PickedSteps() { return SelectedIndices.Cast<int>().Where(i => i < Rows.Count && !Rows[i].IsGroup).Select(i => Rows[i].Index).OrderBy(i => i).ToList(); }

        static readonly Dictionary<string, Color> tint = new Dictionary<string, Color> { { "터치", Color.FromArgb(45, 98, 200) }, { "입력", Color.FromArgb(120, 84, 190) }, { "이미지·문자 인식", Color.FromArgb(20, 134, 120) }, { "흐름", Color.FromArgb(190, 110, 20) }, { "값·기록", Color.FromArgb(110, 120, 140) }, { "앱·앱플레이어", Color.FromArgb(184, 60, 90) } };
        static Color Tint(string op) { var c = Spec.Catalog.First(x => x[1] == op); return tint[c[0]]; }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Rows.Count || Doc == null) return;
            var r = Rows[e.Index]; var g = e.Graphics; var b = e.Bounds; bool sel = (e.State & DrawItemState.Selected) != 0; var steps = Doc.Arr("steps");
            var back = r.IsGroup ? Color.FromArgb(234, 239, 249) : Ui.Panel; string st = r.IsGroup ? null : StateOf(r.Index); bool stop = !r.IsGroup && StopAt() == r.Index;
            if (st == "완료") back = Color.FromArgb(222, 243, 232); else if (st == "실패") back = Color.FromArgb(252, 222, 226); else if (st == "실행 중") back = Color.FromArgb(255, 241, 194); if (stop) back = Color.FromArgb(255, 228, 228);
            if (sel) back = st == null && !stop ? Color.FromArgb(214, 227, 252) : Color.FromArgb(back.R * 93 / 100, back.G * 93 / 100, back.B * 93 / 100);
            using (var f = new SolidBrush(back)) g.FillRectangle(f, b); if (sel) using (var f = new SolidBrush(Ui.Accent)) g.FillRectangle(f, b.X, b.Y, Ui.S(3), b.Height);
            using (var p = new Pen(Color.FromArgb(238, 241, 247))) g.DrawLine(p, b.X, b.Bottom - 1, b.Right, b.Bottom - 1);
            int x = b.X + Ui.S(8); int mid = b.Y + b.Height / 2; const TextFormatFlags T = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (r.IsGroup)
            {
                var ids = Organize.Members(Doc, r.Group); int on = ids.Count(i => ((JObj)steps[i]).Bool("enabled", true)); var m = Spec.Groups(Doc).Obj(r.Group); Box(g, x, mid, on == ids.Count, on > 0 && on < ids.Count);
                TextRenderer.DrawText(g, m.Bool("collapsed") ? "▶" : "▼", Ui.Small, new Rectangle(b.X + Ui.S(28), b.Y, Ui.S(18), b.Height), Ui.Soft, T);
                TextRenderer.DrawText(g, m.Str("name") + "   " + (ids[0] + 1) + "~" + (ids[ids.Count - 1] + 1) + "번 · " + ids.Count + "개", Ui.Bold, new Rectangle(b.X + Ui.S(48), b.Y, b.Width - Ui.S(52), b.Height), on > 0 ? Ui.Ink : Ui.Soft, T); return;
            }
            var s = (JObj)steps[r.Index]; bool active = s.Bool("enabled", true); Box(g, x, mid, active, false); x = b.X + Ui.S(r.Group != null ? 46 : 32); string op = s.Str("op"), title = Spec.TitleOf(s), kind = Spec.Labels[op];
            TextRenderer.DrawText(g, (r.Index + 1).ToString("00"), Ui.Small, new Rectangle(x, b.Y, Ui.S(28), b.Height), Ui.Soft, T); x += Ui.S(28);
            using (var f = new SolidBrush(active ? Tint(op) : Color.Silver)) g.FillRectangle(f, x, b.Y + Ui.S(8), Ui.S(4), b.Height - Ui.S(16)); x += Ui.S(10);
            if (s.Bool("breakpoint")) { TextRenderer.DrawText(g, "⏸", Ui.Small, new Rectangle(x, b.Y, Ui.S(18), b.Height), Ui.Danger, T); x += Ui.S(18); }
            bool todo = s.Bool("todo"); string sum = todo ? "설정 필요 - 두 번 누르세요" : (title != kind ? kind + " · " : "") + Spec.Summary(s, Doc); int tw = Math.Min(TextRenderer.MeasureText(g, title, Ui.Font, new Size(9999, b.Height), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Ui.S(2), (b.Right - x) * 6 / 10); var ink = active ? Ui.Ink : Color.FromArgb(150, 156, 168);
            TextRenderer.DrawText(g, title, Ui.Font, new Rectangle(x, b.Y, tw, b.Height), ink, T); TextRenderer.DrawText(g, stop ? "여기까지 하고 정지 · " + sum : sum, Ui.Small, new Rectangle(x + tw + Ui.S(6), b.Y, Math.Max(0, b.Right - x - tw - Ui.S(10)), b.Height), stop || todo ? Ui.Danger : Ui.Soft, T);
        }
        static void Box(Graphics g, int x, int mid, bool on, bool half)
        {
            int s = Ui.S(14); var r = new Rectangle(x, mid - s / 2, s, s); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Ui.Round(r, Ui.S(5))) { using (var f = new SolidBrush(on || half ? Ui.Accent : Color.White)) g.FillPath(f, p); using (var pen = new Pen(on || half ? Ui.Accent : Color.FromArgb(160, 170, 188))) g.DrawPath(pen, p); }
            using (var pen = new Pen(Color.White, Ui.S(2))) { if (half) g.DrawLine(pen, r.X + s / 4, mid, r.Right - s / 4, mid); else if (on) g.DrawLines(pen, new[] { new PointF(r.X + s * .24f, r.Y + s * .52f), new PointF(r.X + s * .43f, r.Y + s * .72f), new PointF(r.X + s * .77f, r.Y + s * .3f) }); }
            g.SmoothingMode = SmoothingMode.Default;
        }

        int At(Point p) { int i = Items.Count == 0 ? -1 : IndexFromPoint(p); return i >= 0 && i < Rows.Count && GetItemRectangle(i).Contains(p) ? i : -1; }
        const int LDOWN = 0x201, LUP = 0x202, LDBL = 0x203, MOVE = 0x200, RDOWN = 0x204, PAINT = 0xF;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == LDOWN || m.Msg == LDBL)
            {
                var p = Pt(m.LParam); int i = At(p); if (Locked) { base.WndProc(ref m); return; }
                pressed = false; Focus(); if (i < 0) { ClearSelected(); return; }
                var r = Rows[i];
                if (p.X < Ui.S(27)) { if (Toggle != null) Toggle(r); return; }
                if (r.IsGroup && (p.X < Ui.S(47) || m.Msg == LDBL)) { if (Fold != null) Fold(r); return; }
                if (m.Msg == LDBL) { if (Open != null) Open(r); return; }
                down = p; pressed = true; dragging = false; pressRow = i; collapseLater = GetSelected(i) && SelectedIndices.Count > 1 && ModifierKeys == Keys.None;
                if (collapseLater) return; // 여러 개를 잡고 끌 수 있도록 선택을 유지
                Pressing(i); return;
            }
            if (m.Msg == MOVE && pressed)
            {
                if ((MouseButtons & MouseButtons.Left) == 0 && !Simulated) { pressed = dragging = false; Line(-1, false); }
                else { DragTo(Pt(m.LParam)); return; }
            }
            if (m.Msg == LUP && pressed) { Capture = false; Release(Pt(m.LParam)); return; }
            if (m.Msg == RDOWN)
            {
                var p = Pt(m.LParam); int i = At(p); Focus(); if (i >= 0 && !GetSelected(i)) { ClearSelected(); SetSelected(i, true); }
                if (Context != null) Context(i >= 0 ? Rows[i] : new ListRow { Index = -1 }, p); return;
            }
            base.WndProc(ref m);
            if (m.Msg == PAINT)
            {
                if (Rows.Count == 0 && EmptyText != "") using (var g = CreateGraphics()) TextRenderer.DrawText(g, EmptyText, Ui.Font, ClientRectangle, Ui.Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                if (lineY >= 0) using (var g = CreateGraphics()) using (var pen = new Pen(Ui.Accent, Ui.S(3))) if (inside) g.DrawRectangle(pen, 1, lineY, ClientSize.Width - 3, ItemHeight - 2); else g.DrawLine(pen, 0, lineY, ClientSize.Width, lineY);
            }
        }
        int anchor = -1;
        void Pressing(int i)
        {
            Capture = true; bool ctrl = (ModifierKeys & Keys.Control) != 0, shift = (ModifierKeys & Keys.Shift) != 0;
            if (shift && anchor >= 0 && anchor < Items.Count) { ClearSelected(); for (int k = Math.Min(anchor, i); k <= Math.Max(anchor, i); k++) SetSelected(k, true); }
            else if (ctrl) { SetSelected(i, !GetSelected(i)); anchor = i; }
            else { ClearSelected(); SetSelected(i, true); anchor = i; }
        }
        static Point Pt(IntPtr l) { int v = unchecked((int)l.ToInt64()); return new Point((short)(v & 0xFFFF), (short)(v >> 16)); }
        public bool Simulated; // 시험에서 마우스 버튼 상태 확인을 건너뜀
        void Line(int y, bool box) { if (y != lineY || box != inside) { lineY = y; inside = box; Invalidate(); } }

        /// <summary>놓을 자리: 끼워 넣을 위치, 들어갈 그룹, 그룹 안쪽 표시 여부.</summary>
        bool Target(Point p, bool whole, out int boundary, out string group, out int y, out bool into)
        {
            boundary = 0; group = null; y = -1; into = false; if (Rows.Count == 0) return false; var last = GetItemRectangle(Rows.Count - 1); int n = Doc.Arr("steps").Count;
            if (p.Y > last.Bottom) { var lr = Rows[Rows.Count - 1]; boundary = lr.IsGroup ? Organize.Members(Doc, lr.Group).Last() + 1 : lr.Index + 1; string only = BranchGroup; if (only != null) group = only; y = last.Bottom - 1; return true; }
            int i = At(new Point(5, Math.Max(0, p.Y))); if (i < 0) return false; var r = Rows[i]; var b = GetItemRectangle(i); double f = (double)(p.Y - b.Y) / b.Height;
            if (whole && r.Group != null && BranchGroup == null) { var m = Organize.Members(Doc, r.Group); boundary = f < .5 && r.IsGroup ? m[0] : m.Last() + 1; }
            else if (r.IsGroup) { var m = Organize.Members(Doc, r.Group); if (f < .25) boundary = m[0]; else { boundary = m.Last() + 1; if (f <= .75) { group = r.Group; into = true; } } }
            else { boundary = r.Index + (f >= .5 ? 1 : 0); group = r.Group; }
            y = into ? b.Y : f < .5 ? b.Y : b.Bottom - 1; return true;
        }
        public string BranchGroup;
        void DragTo(Point p)
        {
            if (!dragging && Math.Abs(p.X - down.X) + Math.Abs(p.Y - down.Y) < Ui.S(7)) return; dragging = true; Cursor = Cursors.SizeAll;
            if (p.Y < Ui.S(14) && TopIndex > 0) TopIndex--; else if (p.Y > ClientSize.Height - Ui.S(14) && TopIndex < Items.Count - 1) TopIndex++;
            int b, y; string g; bool into; if (Target(p, Rows[pressRow].IsGroup, out b, out g, out y, out into)) Line(y, into);
        }
        void Release(Point p)
        {
            pressed = false; Cursor = Cursors.Default; Line(-1, false); bool was = dragging; dragging = false;
            if (!was) { if (collapseLater) { ClearSelected(); SetSelected(pressRow, true); anchor = pressRow; } return; }
            bool whole = Rows[pressRow].IsGroup; var ids = whole ? Organize.Members(Doc, Rows[pressRow].Group) : Picked(); int b, y; string g; bool into;
            if (ids.Count > 0 && Target(p, whole, out b, out g, out y, out into) && Drop != null) Drop(ids, whole, b, whole ? null : g, (ModifierKeys & Keys.Control) != 0);
        }
    }
}
