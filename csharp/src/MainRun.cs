using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    // 실행과 정지
    partial class MainForm
    {
        public void Run(string mode)
        {
            if (busy) return;
            try
            {
                var d = Collect().Clone(); if (d.Arr("steps").Count == 0) throw new UserError("명령어를 먼저 추가하세요."); Spec.Validate(d); if (d["size"] == null && LastFrame != null) { d["size"] = Py.List(LastFrame.W, LastFrame.H); Doc["size"] = Json.Clone(d["size"]); } if (d["size"] == null) throw new UserError("[화면 가져오기]로 기준 화면을 먼저 정하세요.");
                var dev = Device(); var steps = Spec.Steps(d); var sel = List.PickedSteps(); var h = List.Header; int start = 0, stop = -1; string group = null;
                if (mode == "from" && h != null) { start = h.Value.Index; group = h.Value.Group; }
                else if (mode == "from" || mode == "test" || mode == "until") { if (sel.Count != 1 || h != null) throw new UserError("명령어 하나를 고르세요."); if (mode != "until") start = sel[0]; else stop = sel[0]; }
                else if (mode == "range") { if (sel.Count < 2) throw new UserError("Ctrl이나 Shift를 누른 채 처음과 끝 명령어를 고르세요."); start = sel[0]; stop = sel[sel.Count - 1]; }
                if ((mode == "test" && !steps[start].Bool("enabled", true)) || (stop >= 0 && !steps[stop].Bool("enabled", true))) throw new UserError("사용을 끈 명령어입니다. 체크를 켜고 실행하세요.");
                if ((mode == "from" || mode == "range") && group == null && Spec.BranchOnly(d, Spec.Group(steps[start]))) group = Spec.Group(steps[start]); if (mode == "range" && group != null && Spec.Group(steps[stop]) != group) throw new UserError("같은 분기 그룹 안에서 처음과 끝을 고르세요.");
                bool list = d.Bool("list_mode"), use = list && mode == "all"; var all = list ? Spec.Lines(d.Str("items")) : new List<string> { "일반 작업" }; if (all.Count == 0) throw new UserError("[목록 반복] 탭에 처리할 목록을 적으세요."); string key = Spec.JournalKey(d, dev.Serial, all); var items = all;
                if (use)
                {
                    var st = Store.Journal.State(key); if (st["pending"] is string) { if (!Ui.Ask(this, "처리하다 멈춘 항목", "'" + st.Str("pending") + "' 항목을 처리하다 멈춘 기록이 있습니다.\n게임 화면을 직접 보고, 시작 화면으로 돌아와 있으면 [예]를 눌러 이 항목부터 다시 하세요.", true)) return; Store.Journal.ClearPending(key); }
                    items = all.Where(x => !st.Obj("done").Has(x)).ToList(); if (items.Count == 0) throw new UserError("목록을 모두 처리했습니다. 다시 하려면 [목록 반복] 탭의 [진행 기록 초기화]를 누르세요.");
                }
                else items = all.Take(1).ToList();
                string what = mode == "all" ? "처음부터 실행" : mode == "test" ? (start + 1) + "번 명령어만 실행" : mode == "from" ? (group != null ? "그룹 안에서 " : "") + (start + 1) + "번부터 실행" : (start + 1) + "번부터 " + (stop + 1) + "번까지 실행"; if (use) what += " · " + items.Count + "개 항목"; if (mode != "all" && list) what += "\n목록의 첫 항목(" + items[0] + ")만 쓰고 진행 기록은 바꾸지 않습니다."; if (mode == "from" || mode == "test" || mode == "range") what += "\n앞 명령어에서 저장하는 값은 준비되지 않습니다.";
                if (!Ui.Ask(this, "실행 확인", "기기: " + dev.Serial + "\n" + what + "\n\n맞는 계정과 화면인지 확인하셨나요?")) return;
                Go(dev, d, items, new RunOptions { Start = start, Test = mode == "test", Group = group, FinishAction = mode == "all" }, stop, use ? key : null, all);
            }
            catch (Exception e) when (e is UserError || e is IOException) { Ui.Error(this, "실행", e.Message); }
        }
        void RunGroup(string g)
        {
            if (busy || g == null) return; Try("그룹 실행", () => { var d = Collect().Clone(); Spec.Validate(d); int at = Organize.Members(d, g).DefaultIfEmpty(-1).First(); if (at < 0) throw new UserError("비어 있는 그룹입니다."); if (d["size"] == null) throw new UserError("[화면 가져오기]로 기준 화면을 먼저 정하세요."); var dev = Device(); var l = d.Bool("list_mode") ? Items_().Take(1).ToList() : new List<string>(); if (l.Count == 0) l.Add("그룹 실행"); if (Ui.Ask(this, "그룹 실행", "'" + Spec.Groups(d).Obj(g).Str("name") + "' 그룹만 실행합니다. 화면을 확인하셨나요?")) Go(dev, d, l, new RunOptions { Start = at, Group = g }, -1, null, l); });
        }
        void Go(IDevice dev, JObj d, List<string> items, RunOptions o, int stop, string key, List<string> all)
        {
            Persist(); states.Clear(); var c = new Control { Scale = (double)scaleBox.Value }; if (stop >= 0) c.StopAfter = stop; ctl = c; runDevice = dev; string serial = dev.Serial; Frame lastFrame = null; SetBusy(true, true); if (stop >= 0) StopNote(); valuesLabel.Visible = true; valuesLabel.Text = "저장된 값 없음"; List.Invalidate();
            Action carry = () => { if (key != null && dev.Serial != serial) Store.Journal.Carry(key, Spec.JournalKey(d, dev.Serial, all)); }; // 재시작으로 주소가 바뀌어도 기록이 이어지게 함
            o.Log = Log; o.OnFrame = f => { lastFrame = f; System.Threading.Interlocked.Exchange(ref nextFrame, f); }; o.OnStep = e => Post(() => StepChanged(e));
            o.OnBegin = x => { if (key != null) { Store.Journal.Begin(key, x); carry(); } };
            o.OnFinish = (x, r) => { if (key == null) return; Store.Journal.Finish(key, x, r); carry(); var done = Store.Journal.State(key).Obj("done"); string t = done.Count + "/" + all.Count + " 처리 · " + string.Join(" / ", done.Keys.Select(k => done.Str(k)).GroupBy(v => v).Select(v => v.Key + " " + v.Count())); Post(() => progress.Text = t); Log(x + ": " + r); };
            Task.Run(() => Engine.Run(dev, d, items, c, o)).ContinueWith(t => Post(() =>
            {
                ctl = null; runDevice = null; SetBusy(false, false); List.Invalidate(); if (dev.Serial != serial) { if (!deviceBox.Items.Contains(dev.Serial)) deviceBox.Items.Add(dev.Serial); deviceBox.SelectedItem = dev.Serial; Log("기기 주소가 바뀌어 다시 연결했습니다: " + dev.Serial); }
                if (quit) { Close(); return; }
                if (t.IsFaulted)
                {
                    string why = Why(t.Exception); Log("오류: " + why); if (lastFrame != null) try { string dir = Path.Combine(Store.Dir, "errors"); Directory.CreateDirectory(dir); string f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"); File.WriteAllBytes(f, lastFrame.ToPng()); Log("멈춘 화면 저장: " + Path.GetFileName(f)); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log("화면 저장 실패: " + e.Message); }
                    Ui.Error(this, "매크로가 멈췄습니다", why);
                }
                else { status.Text = t.Result == RunResult.Completed || t.Result == RunResult.Single ? "완료" : "정지됨"; if (t.Result == RunResult.Completed) Log("모두 마쳤습니다."); if (key == null && t.Result == RunResult.Completed) progress.Text = "완료"; }
            }));
        }
        void StepChanged(StepEvent e)
        {
            states[e.Index] = e.State; var v = e.Values.Where(p => p.Key != "현재항목").Select(p => p.Key + " = " + p.Value).ToList(); valuesLabel.Text = (e.Index + 1) + "번 " + e.State + " · " + (v.Count == 0 ? "저장된 값 없음" : "저장된 값: " + string.Join(", ", v));
            if (follow.Checked && e.State != "완료" && e.Index < Doc.Arr("steps").Count)
            {
                string g = Spec.Group(Spec.Steps(Doc)[e.Index]); bool b = Spec.BranchOnly(Doc, g); var m = g == null ? null : Spec.Groups(Doc).Obj(g); bool open = m != null && !b && m.Bool("collapsed"); if (open) m["collapsed"] = false; if (b != branchView || (b && g != branch) || open) { branchView = b; if (b) branch = g; RefreshList(); } List.Pick(new[] { e.Index });
            }
            List.Invalidate();
        }
        void StopNote() { stopNote.Visible = ctl != null && ctl.StopAfter >= 0; if (stopNote.Visible) stopNote.Text = (ctl.StopAfter + 1) + "번 명령어까지 하고 정지합니다."; List.Invalidate(); }
        void Until()
        {
            if (!running) { if (!busy) Run("until"); return; }
            var s = List.PickedSteps(); if (ctl == null) return; if (s.Count != 1 || !Spec.Steps(Doc)[s[0]].Bool("enabled", true)) { Log("정지할 위치로 쓸 명령어 하나를 고르세요."); return; } ctl.StopAfter = s[0]; follow.Checked = false; StopNote(); Log((s[0] + 1) + "번 명령어까지 하고 정지하도록 예약했습니다.");
        }
        void CancelStop() { if (ctl != null) { ctl.StopAfter = -1; StopNote(); Log("정지 예약을 취소했습니다."); } }
        void Pause() { if (ctl == null) return; if (!ctl.Paused) { ctl.Paused = true; return; } if (!ctl.Parked) return; ctl.Scale = (double)scaleBox.Value; ctl.Paused = false; }
        void Stop_() { if (ctl != null && !ctl.Stop.IsSet) { ctl.Stop.Set(); status.Text = "정지하는 중"; Log("정지 요청 - 이미 보낸 동작까지만 끝냅니다."); } }
        void ChangeTime()
        {
            var s = List.PickedSteps(); if (ctl == null || !ctl.Parked || s.Count != 1) { Log("일시정지한 뒤 명령어 하나를 고르세요."); return; } var a = Spec.Args(Spec.Steps(Doc)[s[0]]); var keys = new[] { "seconds", "delay", "timeout" }.Where(a.Has).ToList(); if (keys.Count == 0) { Ui.Info(this, "시간 변경", "이 명령어에는 바꿀 시간이 없습니다."); return; }
            foreach (var k in keys) { string v = Ui.Prompt(this, "시간 변경", Spec.Fields[k], a.Dbl(k).ToString("0.###", Py.Inv)); double x; if (v == null) continue; if (!double.TryParse(v, System.Globalization.NumberStyles.Float, Py.Inv, out x) || !(x >= 0 && x <= 600)) { Ui.Error(this, "시간 변경", "0~600 사이의 숫자를 넣으세요."); return; } a[k] = x; ctl.SetTime(s[0], k, x); }
            SaveDoc(); List.Invalidate(); Log("바꾼 시간은 그 명령어가 다음에 실행될 때부터 적용됩니다.");
        }
        // 시험용
        public bool Pending(int i) { return Spec.Steps(Doc)[i].Bool("todo"); }
        public void TestFit() { FitSize(); }
        public bool Busy { get { return busy; } }
        public Control Ctl { get { return ctl; } }
        public string State(int i) { string s; return states.TryGetValue(i, out s) ? s : null; }
        public string LogText { get { return logBox.Text; } }
        public string ProgressText { get { return progress.Text; } }
        public void TestSerial(string s) { deviceBox.Items.Clear(); deviceBox.Items.Add(s); deviceBox.SelectedIndex = 0; }
        public void TestTab(int i) { tabs.SelectedIndex = i; }
        public void TestView(bool b, string g = null) { if (g != null) branch = g; View(b); }
        public void TestDo(Action a) { Edit(a); }
        public void TestUndo() { Undo(undo, redo); }
        public void TestRedo() { Undo(redo, undo); }
        public void TestPause() { Pause(); }
        public void TestStop() { Stop_(); }
    }
}
