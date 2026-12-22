using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    // 프로젝트와 명령어 편집
    partial class MainForm
    {
        List<int> pickAfter;

        // ── 문서 ──
        public string ListText() { return itemsBox.Text; }
        public void SetList(string t, bool on) { itemsBox.Text = t.Replace("\r\n", "\n").Replace("\n", "\r\n"); listMode.Checked = on; }
        List<string> Items_() { return Spec.Lines(itemsBox.Text); }
        /// <summary>화면에 적은 목록·실행 설정을 문서에 모읍니다.</summary>
        JObj Collect()
        {
            string t = itemsBox.Text.Replace("\r\n", "\n"); if (Doc.Str("items") != t) Doc["items"] = t; Doc["list_mode"] = listMode.Checked; if ((decimal)Doc.Dbl("limit", 1800) != limitBox.Value) Doc["limit"] = (long)limitBox.Value;
            Doc["finish_mode"] = finishBox.SelectedItem as string ?? "아무것도 하지 않음"; Doc["finish_package"] = finishApp.Text.Trim(); return Doc;
        }
        public void LoadDoc(JObj d)
        {
            loading = true; Doc = d; states.Clear(); itemsBox.Text = d.Str("items").Replace("\r\n", "\n").Replace("\n", "\r\n"); listMode.Checked = d.Bool("list_mode"); double l = d.Dbl("limit", 1800); limitBox.Value = (decimal)Math.Max(1, Math.Min(86400, l)); finishBox.SelectedItem = d.Str("finish_mode"); if (finishBox.SelectedIndex < 0) finishBox.SelectedIndex = 0; finishApp.Text = d.Str("finish_package"); loading = false;
            if (branch != null && !Spec.BranchOnly(d, branch)) branch = null; RefreshAll();
        }
        void SaveDoc() { try { Store.Save(Collect()); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log("저장 오류: " + e.Message); Ui.Error(this, "저장", "프로젝트를 저장하지 못했습니다.\n" + e.Message); } }
        public void Persist() { Collect(); Store.Save(Doc); Store.SaveSession(Doc, adbPath, Serial, endpoint, scaleBox.Value.ToString("0.0", Py.Inv)); }
        /// <summary>되돌릴 수 있는 편집. 실패하면 편집 전으로 돌려놓습니다.</summary>
        bool Edit(Action a)
        {
            var before = Collect().Clone(); pickAfter = null;
            try { a(); }
            catch (UserError e) { LoadDoc(before); Ui.Error(this, "편집", e.Message); return false; }
            if (Json.Same(before, Doc)) { RefreshAll(); return false; }
            undo.Add(before); if (undo.Count > 60) undo.RemoveAt(0); redo.Clear(); states.Clear(); RefreshAll(); if (pickAfter != null) List.Pick(pickAfter); SaveDoc(); return true;
        }
        void Undo(List<JObj> from, List<JObj> to) { if (busy || from.Count == 0) return; to.Add(Collect().Clone()); var d = from[from.Count - 1]; from.RemoveAt(from.Count - 1); LoadDoc(d); SaveDoc(); UndoState(); }

        List<string> BranchIds() { return Spec.Groups(Doc).Keys.Where(g => Spec.BranchOnly(Doc, g)).ToList(); }
        void View(bool b) { branchView = b; RefreshList(); }
        void RefreshAll() { RefreshList(); RefreshImages(); SizeText(); UndoState(); screen.Invalidate(); }
        void RefreshList()
        {
            var ids = BranchIds(); if (branch == null || !ids.Contains(branch)) branch = ids.FirstOrDefault(); loading = true; branchBox.Items.Clear(); branchBox.Items.AddRange(ids.Select(g => (object)Spec.Groups(Doc).Obj(g).Str("name")).ToArray()); branchBox.SelectedIndex = branch == null ? -1 : ids.IndexOf(branch); loading = false;
            branchBox.Visible = newGroupBtn.Visible = branchView; foreach (var x in new[] { mainBtn, branchBtn }) { bool on = (x == branchBtn) == branchView; x.BackColor = on ? Color.FromArgb(222, 232, 252) : Ui.Panel; x.ForeColor = on ? Ui.Accent : Ui.Ink; x.Font = on ? Ui.Bold : Ui.Font; } branchBtn.Text = "분기 작업" + (ids.Count > 0 ? " (" + ids.Count + ")" : "");
            var rows = new List<ListRow>(); var steps = Spec.Steps(Doc); string prev = null; var groups = Spec.Groups(Doc);
            for (int i = 0; i < steps.Count; i++)
            {
                string g = Spec.Group(steps[i]); var m = g == null ? null : groups.Obj(g); if (m == null) g = null; bool only = m != null && m.Bool("branch_only"); if (branchView ? g != branch || branch == null : only) { prev = g; continue; }
                if (g != null && g != prev && !branchView) rows.Add(new ListRow { IsGroup = true, Index = i, Group = g }); if (g == null || branchView || !m.Bool("collapsed")) rows.Add(new ListRow { Index = i, Group = branchView ? null : g }); prev = g;
            }
            var keep = List.PickedSteps(); string head = List.Header == null ? null : List.Header.Value.Group; List.Doc = Doc; List.BranchGroup = branchView ? branch : null; List.EmptyText = branchView ? branch == null ? "[분기 그룹 추가]를 눌러 조건에 따라 실행할 묶음을 만드세요." : "이 그룹은 비어 있습니다. [+ 명령어 추가]를 누르세요." : "[+ 명령어 추가]를 눌러 첫 명령어를 만드세요."; List.Load2(rows); if (head != null) List.Pick(new int[0], head); else if (keep.Count > 0) List.Pick(keep); ShowPick();
        }
        void ShowPick()
        {
            if (Doc == null || detail == null) return; var ids = List.Picked(); var h = List.Header; var steps = Spec.Steps(Doc);
            if (h != null) detail.Text = "그룹 " + Spec.Groups(Doc).Obj(h.Value.Group).Str("name") + " · 명령어 " + ids.Count + "개"; else if (ids.Count == 1 && ids[0] < steps.Count) detail.Text = Spec.Help[steps[ids[0]].Str("op")]; else detail.Text = ids.Count > 1 ? ids.Count + "개 선택" : steps.Count == 0 ? "" : "명령어를 고르세요. 두 번 누르면 수정, 끌면 순서를 바꿉니다."; screen.Invalidate();
        }

        // ── 명령어 ──
        void AddMenu(System.Windows.Forms.Control at, Point p)
        {
            var m = Ui.Menu(); foreach (var g in Spec.Catalog.GroupBy(c => c[0])) { var sub = new ToolStripMenuItem(g.Key); ((ToolStripDropDownMenu)sub.DropDown).ShowImageMargin = false; foreach (var c in g) if (c[1] != "result") { string op = c[1]; var i = Ui.Item(sub.DropDownItems, c[2], () => AddStep(op)); i.ToolTipText = Spec.Help[op]; } m.Items.Add(sub); }
            m.Show(at, p);
        }
        /// <summary>고른 명령어 바로 뒤(없으면 맨 끝)에 추가합니다.</summary>
        void AddStep(string op)
        {
            if (busy) return; if (branchView && branch == null) { NewBranch(); if (branch == null) return; }
            using (var f = new StepEditor(this, op, null)) { PauseLive(() => f.ShowDialog(this)); if (f.ResultArgs == null) { RefreshImages(); return; } Insert(op, f.ResultTitle, f.ResultArgs); }
        }
        public void Insert(string op, string title, JObj a)
        {
            var ids = List.Picked(); var h = List.Header; Edit(() =>
            {
                var steps = Doc.Arr("steps"); int n = steps.Count; var s = JObj.Of("op", op, "title", title ?? "", "args", a); steps.Add(s); int at = ids.Count > 0 ? ids.Last() + 1 : n; string g = null;
                if (branchView) { g = branch; var m = Organize.Members(Doc, branch); if (m.Count == 0) at = n; else if (ids.Count == 0) at = m.Last() + 1; } else if (h == null && ids.Count > 0) g = Spec.Group((JObj)steps[ids.Last()]);
                // 방금 추가한 명령어로 가는 번호 이동은 새 위치에 맞게 자동으로 바뀜
                int pos = Organize.Relocate(Doc, new[] { n }, at, g); pickAfter = new List<int> { pos };
            });
        }
        void EditStep(int i)
        {
            if (busy || i < 0 || i >= Doc.Arr("steps").Count) return; var s = Spec.Steps(Doc)[i]; var before = Collect().Clone();
            using (var f = new StepEditor(this, s.Str("op"), s)) { PauseLive(() => f.ShowDialog(this)); if (f.ResultArgs == null) return; Commit(before, i, f.ResultTitle, f.ResultArgs); }
        }
        public void Commit(JObj before, int i, string title, JObj a) { var s = Spec.Steps(Doc)[i]; s["title"] = title; s["args"] = a; if (!Json.Same(before, Doc)) { undo.Add(before); redo.Clear(); states.Clear(); } RefreshAll(); List.Pick(new[] { i }); SaveDoc(); }
        void PauseLive(Action a) { bool l = live.Checked; live.Checked = false; try { a(); } finally { live.Checked = l; } }
        void ToggleIds(List<int> ids) { var s = Spec.Steps(Doc); bool on = !ids.All(i => s[i].Bool("enabled", true)); foreach (int i in ids) s[i]["enabled"] = on; }
        void Fold(ListRow r) { if (!r.IsGroup) return; var m = Spec.Groups(Doc).Obj(r.Group); m["collapsed"] = !m.Bool("collapsed"); RefreshList(); if (!busy) SaveDoc(); }
        void DeleteSteps() { var ids = List.Picked(); var h = List.Header; if (busy || ids.Count == 0 || !Ui.Ask(this, "삭제", (h != null ? "그룹과 " : "") + "명령어 " + ids.Count + "개를 지울까요? [되돌리기]로 되살릴 수 있습니다.")) return; Edit(() => { Organize.Delete(Doc, ids); if (h != null && !IsReferenced(h.Value.Group)) Spec.Groups(Doc).Remove(h.Value.Group); }); }
        bool IsReferenced(string g) { return Spec.Steps(Doc).Any(s => new[] { "yes", "no", "target" }.Any(k => Spec.GroupRef(Spec.Args(s)[k]) == g)); }
        void CopySteps() { var ids = List.Picked(); if (ids.Count == 0) return; clipDoc = Doc.Clone(); clipIds = ids; clipWhole = List.Header != null; Log("명령어 " + ids.Count + "개 복사"); }
        void PasteSteps() { if (clipDoc == null || busy) return; if (!Json.Same(clipDoc["steps"], Doc["steps"])) { Ui.Info(this, "붙여넣기", "복사한 뒤 명령어가 바뀌었습니다. 다시 복사하세요."); return; } Duplicate(clipIds, clipWhole); }
        void Duplicate() { Duplicate(List.Picked(), List.Header != null); }
        void Duplicate(List<int> ids, bool whole)
        {
            if (busy || ids.Count == 0) return; var sel = List.Picked(); int last = sel.Count > 0 ? sel.Last() : ids.Last(); string g = Spec.Group(Spec.Steps(Doc)[last]); int at = last + 1; if (whole) { if (g != null) at = Organize.Members(Doc, g).Last() + 1; g = null; }
            Edit(() => { int pos = Organize.Duplicate(Doc, ids, at, g, whole); pickAfter = Enumerable.Range(pos, ids.Count).ToList(); });
        }
        void Rename()
        {
            var h = List.Header; if (h != null) { var m = Spec.Groups(Doc).Obj(h.Value.Group); string v = Ui.Prompt(this, "그룹 이름", "새 이름", m.Str("name")); if (v != null) Edit(() => m["name"] = v); return; }
            var ids = List.PickedSteps(); if (ids.Count != 1) return; var s = Spec.Steps(Doc)[ids[0]]; string n = Ui.Prompt(this, "표시 이름", "목록에 보일 이름", Spec.TitleOf(s)); if (n != null) Edit(() => s["title"] = n);
        }
        void MakeGroup() { var ids = List.PickedSteps(); if (ids.Count == 0) return; string n = Ui.Prompt(this, "그룹 만들기", "그룹 이름", "새 그룹"); if (n != null) Edit(() => Organize.Make(Doc, ids, n)); }
        void NewBranch() { if (busy) return; string n = Ui.Prompt(this, "분기 그룹 추가", "그룹 이름 (예: 보상 받기)", ""); if (n == null) return; string g = Guid.NewGuid().ToString("N"); Edit(() => { if (Doc.Obj("groups") == null) Doc["groups"] = new JObj(); Doc.Obj("groups")[g] = JObj.Of("name", n, "branch_only", true, "collapsed", false); }); branch = g; branchView = true; RefreshList(); }
        void DeleteBranch() { if (branch == null) return; if (IsReferenced(branch)) { Ui.Info(this, "분기 그룹 삭제", "이 그룹을 부르는 명령어가 있습니다. 그 명령어의 설정을 먼저 바꾸세요."); return; } if (!Ui.Ask(this, "분기 그룹 삭제", "그룹과 안에 든 명령어를 지울까요? [되돌리기]로 되살릴 수 있습니다.")) return; string g = branch; Edit(() => { Organize.Delete(Doc, Organize.Members(Doc, g)); Spec.Groups(Doc).Remove(g); }); }
        void TakeOut() { var ids = List.PickedSteps().Where(i => Spec.Group(Spec.Steps(Doc)[i]) != null).ToList(); if (ids.Count == 0) return; Edit(() => { int pos = Organize.Relocate(Doc, ids, Doc.Arr("steps").Count, null); branchView = false; pickAfter = Enumerable.Range(pos, ids.Count).ToList(); }); }
        void Breakpoint() { var ids = List.PickedSteps(); if (ids.Count > 0) Edit(() => { foreach (int i in ids) { var s = Spec.Steps(Doc)[i]; s["breakpoint"] = !s.Bool("breakpoint"); } }); }

        void StepMenu(ListRow r, Point p)
        {
            var m = Ui.Menu(); var i = m.Items; if (busy) { if (!running || r.IsGroup || r.Index < 0) return; Ui.Item(i, "여기까지 하고 정지", Until, true, "F10"); Ui.Item(i, "정지 예약 취소", CancelStop, ctl != null && ctl.StopAfter >= 0); m.Show(List, p); return; }
            if (r.Index < 0) { Ui.Item(i, "명령어 추가…", () => AddMenu(List, p)); if (branchView) Ui.Item(i, "이 분기 그룹 삭제…", DeleteBranch, branch != null); m.Show(List, p); return; }
            int n = List.PickedSteps().Count; bool one = n == 1 && List.SelectedIndices.Count == 1; bool inGroup = List.PickedSteps().Any(x => Spec.Group(Spec.Steps(Doc)[x]) != null);
            if (r.IsGroup) { Ui.Item(i, "이 그룹만 실행", () => RunGroup(r.Group)); Ui.Item(i, "접기 / 펼치기", () => Fold(r)); Ui.Item(i, "그룹 풀기 (명령어는 유지)", () => { if (IsReferenced(r.Group)) Ui.Info(this, "그룹 풀기", "이 그룹을 부르는 명령어가 있습니다. 그 설정을 먼저 바꾸세요."); else Edit(() => Organize.Ungroup(Doc, r.Group)); }); }
            else { Ui.Item(i, "수정…", () => EditStep(r.Index), one, "Enter"); Ui.Item(i, "이 명령어만 실행", () => Run("test"), one); Ui.Item(i, "그룹으로 묶기…", MakeGroup, !branchView && !inGroup, "Ctrl+G"); if (inGroup) Ui.Item(i, "그룹에서 꺼내기", TakeOut, true, "Ctrl+Shift+G"); if (branchView) Ui.Item(i, "이 분기 그룹만 실행", () => RunGroup(branch)); }
            i.Add(new ToolStripSeparator()); Ui.Item(i, "여기부터 실행", () => Run("from"), one || r.IsGroup); Ui.Item(i, "여기까지 실행", () => Run("until"), one); Ui.Item(i, "고른 처음~끝 구간 실행", () => Run("range"), n >= 2); Ui.Item(i, "여기서 자동 일시정지 켜기/끄기", Breakpoint, n > 0);
            i.Add(new ToolStripSeparator()); Ui.Item(i, "이름 변경…", Rename, one || r.IsGroup, "F2"); Ui.Item(i, "복사", CopySteps, true, "Ctrl+C"); Ui.Item(i, "붙여넣기", PasteSteps, clipDoc != null, "Ctrl+V"); Ui.Item(i, "복제", Duplicate, true, "Ctrl+D"); Ui.Item(i, "삭제…", DeleteSteps, true, "Del"); if (branchView) Ui.Item(i, "이 분기 그룹 삭제…", DeleteBranch); m.Show(List, p);
        }
        public ContextMenuStrip ToolMenu()
        {
            var m = Ui.Menu(); var i = m.Items; bool parked = ctl != null && ctl.Parked; Ui.Item(i, "설정 오류 검사", () => { try { Spec.Validate(Collect()); Ui.Info(this, "설정 검사", "그룹 연결, 이미지, 시간 설정에 문제가 없습니다.\n실제 화면에서 잘 되는지는 실행해서 확인하세요."); } catch (UserError e) { Ui.Error(this, "설정 검사", e.Message); } }, !busy);
            Ui.Item(i, parked ? "한 단계만 실행" : "고른 명령어만 실행", () => { if (ctl != null && ctl.Parked) { ctl.SingleStep = true; ctl.Paused = false; } else Run("test"); }, parked || (!busy && List.PickedSteps().Count == 1)); Ui.Item(i, "정지 예약 취소", CancelStop, ctl != null && ctl.StopAfter >= 0); i.Add(new ToolStripSeparator());
            Ui.Item(i, "준비 상태 확인", ReadyCheck, !busy); Ui.Item(i, "한글 키보드(ADBKeyBoard) 설치…", InstallKeyboard, !busy); Ui.Item(i, "오류 화면 폴더 열기", () => { string d = Path.Combine(Store.Dir, "errors"); Directory.CreateDirectory(d); Open(d); }); Ui.Item(i, "데이터 폴더 열기", () => Open(Store.Dir)); i.Add(new ToolStripSeparator()); Ui.Item(i, "업데이트 확인", () => UpdateUi.Check(this), !busy); Ui.Item(i, "프로그램 정보", () => Ui.Info(this, "프로그램 정보", AppInfo.Title + "\n\n" + Updater.PageUrl)); return m;
        }
        static void Open(string p) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } }
        void InstallKeyboard() { using (var o = new OpenFileDialog { Title = "ADBKeyBoard APK 고르기", Filter = "안드로이드 앱 (*.apk)|*.apk" }) if (o.ShowDialog(this) == DialogResult.OK) { string f = o.FileName; Adb1(this, a => a.InstallKeyboard(f), r => { Log("키보드 설치: " + r); Ui.Info(this, "한글 키보드", "설치했습니다. 한글 입력이 필요할 때 자동으로 바꿔 쓰고, 끝나면 원래 키보드로 되돌립니다."); }); } }
        void ReadyCheck()
        {
            string serial = Serial, path = adbPath; Work(() =>
            {
                var l = new List<string>(); Action<bool, string, string> add = (ok, t, bad) => l.Add((ok ? "✔ " : "✖ ") + t + (ok ? "" : "\n     → " + bad)); bool adb = File.Exists(path); add(adb, "ADB 실행 파일", "[연결 설정…]에서 앱플레이어의 adb.exe를 지정하세요."); bool dev = false;
                if (adb && serial != "") try { var a = new Adb(path, serial); var f = a.Screenshot(); dev = true; add(true, "앱플레이어 연결 · 화면 " + f.W + "×" + f.H, ""); add(a.HasKeyboard(), "한글 입력용 ADBKeyBoard", "한글을 입력할 때만 필요합니다. 도구 → 한글 키보드 설치"); } catch (UserError e) { if (!dev) add(false, "앱플레이어 연결", e.Message); else add(false, "한글 입력용 ADBKeyBoard", e.Message); } else add(false, "앱플레이어 연결", "[기기 찾기]를 누르세요.");
                add(Ocr.FindExe() != null, "글자 인식용 Tesseract OCR", "[문자·숫자 인식]을 쓸 때만 필요합니다. github.com/UB-Mannheim/tesseract/wiki 에서 설치하고, 설치할 때 Korean 언어를 고르세요."); return string.Join("\n\n", l);
            }, r => Ui.Info(this, "준비 상태", r));
        }

        // ── 프로젝트 ──
        void RefreshProjects() { loading = true; projectBox.Items.Clear(); projectBox.Items.AddRange(Store.Projects.Keys.Cast<object>().ToArray()); projectBox.SelectedItem = Store.Current; loading = false; Text = Store.Current + " - " + AppInfo.Title; }
        void OpenProject(string n) { Store.Current = n; undo.Clear(); redo.Clear(); branchView = false; branch = null; progress.Text = ""; LoadDoc(Store.Open(n)); RefreshProjects(); SaveDoc(); }
        void Switch(string n) { if (busy || n == null || n == Store.Current) return; SaveDoc(); try { OpenProject(n); } catch (UserError e) { Ui.Error(this, "프로젝트", n + ": " + e.Message); RefreshProjects(); } }
        void NewProject() { string n = Ui.Prompt(this, "새 프로젝트", "게임이나 작업 이름", ""); if (n == null) return; if (Store.Projects.Has(n)) { Ui.Error(this, "새 프로젝트", "같은 이름이 이미 있습니다."); return; } SaveDoc(); Store.Projects[n] = Spec.Blank(n); OpenProject(n); }
        void RenameProject()
        {
            string n = Ui.Prompt(this, "이름 변경", "새 이름", Store.Current); if (n == null || n == Store.Current) return; if (Store.Projects.Has(n)) { Ui.Error(this, "이름 변경", "같은 이름이 이미 있습니다."); return; }
            var o = new JObj(); foreach (var k in Store.Projects.Keys) o[k == Store.Current ? n : k] = Store.Projects[k]; Store.Projects = o; Store.Current = n; SaveDoc(); RefreshProjects();
        }
        void DeleteProject() { if (!Ui.Ask(this, "프로젝트 삭제", "'" + Store.Current + "' 프로젝트를 지울까요? 이 작업은 [되돌리기]로 되살릴 수 없습니다.", true)) return; Store.Projects.Remove(Store.Current); if (Store.Projects.Count == 0) Store.Projects["새 매크로"] = Spec.Blank(); OpenProject(Store.Projects.Keys[0]); }
        string AskJson(string title) { using (var o = new OpenFileDialog { Title = title, Filter = "매크로 파일 (*.json)|*.json" }) return o.ShowDialog(this) == DialogResult.OK ? o.FileName : null; }
        void Try(string title, Action a) { try { a(); } catch (Exception e) when (e is UserError || e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException) { Ui.Error(this, title, e.Message); } }
        /// <summary>남이 만든 매크로가 할 수 있는 큰 동작을 미리 알려 줍니다.</summary>
        public static string Risks(JObj d)
        {
            var ops = new HashSet<string>(Spec.Steps(d).Select(s => s.Str("op"))); var l = new List<string>(); if (ops.Contains("app_close") || ops.Contains("app_restart")) l.Add("앱을 종료합니다"); if (ops.Contains("android_reboot")) l.Add("안드로이드를 다시 시작합니다"); if (ops.Contains("player_restart")) l.Add("앱플레이어를 껐다 켭니다"); if (ops.Contains("call")) l.Add("이 PC의 다른 매크로 파일을 실행합니다"); return string.Join("\n", l.Select(x => "· " + x));
        }
        void ImportProject()
        {
            string f = AskJson("프로젝트 파일 가져오기"); if (f == null) return; Try("가져오기", () =>
            {
                var raw = Json.Load(f); SaveDoc(); string cur = Store.Current; var before = Store.Projects.Keys.ToList(); string last = Store.Import(raw); string risk = string.Join("\n", Store.Projects.Keys.Except(before).Select(k => Risks(Store.Projects.Obj(k))).Where(x => x != "").Distinct());
                if (risk != "" && !Ui.Ask(this, "가져오기", "이 매크로에는 다음 동작이 들어 있습니다.\n\n" + risk + "\n\n믿을 수 있는 파일이면 [예]를 누르세요. 가져오기만 하고 바로 실행하지는 않습니다.")) { foreach (var k in Store.Projects.Keys.Except(before).ToList()) Store.Projects.Remove(k); Store.Current = cur; return; }
                OpenProject(last); Log("가져왔습니다: " + last);
            });
        }
        void AppendFile()
        {
            string f = AskJson("명령어를 추가할 매크로"); if (f == null) return; Try("명령어 추가", () =>
            {
                var d = Store.Prepare(Json.Load(f)); if (d.Bool("list_mode")) throw new UserError("목록 반복을 쓰는 매크로는 합칠 수 없습니다. [다른 매크로 실행] 명령어를 쓰세요."); var a = Spec.Size(Doc); var b = Spec.Size(d); if (a != null && b != null && !a.SequenceEqual(b)) throw new UserError("기준 해상도가 다릅니다."); string r = Risks(d); if (r != "" && !Ui.Ask(this, "명령어 추가", "이 매크로에는 다음 동작이 들어 있습니다.\n\n" + r + "\n\n추가할까요?")) return; Edit(() => Organize.Append(Doc, d));
            });
        }
        void ImportOld() { using (var o = new FolderBrowserDialog { Description = "이전 버전 폴더(Universal_Macro_Studio) 또는 그 안의 data 폴더를 고르세요.", ShowNewFolderButton = false }) if (o.ShowDialog(this) == DialogResult.OK) ImportFrom(o.SelectedPath); }
        public void ImportFrom(string dir) { Try("이전 데이터", () => { SaveDoc(); bool fresh = Store.IsFresh; string first = Store.Current, last; int n = Store.ImportData(dir, out last); if (fresh) Store.Projects.Remove(first); if (adbPath == "" && Store.Session.Str("adb") != "") adbPath = Store.Session.Str("adb"); if (Store.Session.Str("endpoint") != "") endpoint = Store.Session.Str("endpoint"); string ser = Store.Session.Str("serial"); if (Serial == "" && ser != "") { deviceBox.Items.Add(ser); deviceBox.SelectedItem = ser; } OpenProject(last); Persist(); Log("이전 버전에서 프로젝트 " + n + "개와 진행 기록을 가져왔습니다."); }); }
        void Export() { using (var o = new SaveFileDialog { Filter = "매크로 파일 (*.json)|*.json", FileName = string.Join("_", Store.Current.Split(Path.GetInvalidFileNameChars())) + ".json" }) if (o.ShowDialog(this) == DialogResult.OK) Try("내보내기", () => { SaveDoc(); Json.Save(o.FileName, Doc); Log("내보냈습니다(이미지 포함): " + o.FileName); }); }

        // ── 목록 반복 기록 ──
        string Key() { return Spec.JournalKey(Collect(), Serial, Items_()); }
        void ShowResults()
        {
            Try("진행 결과", () =>
            {
                var st = Store.Journal.State(Key()); using (var f = Ui.Dialog("진행 결과", 480, 460)) { var v = new ListView { Dock = DockStyle.Fill, View = System.Windows.Forms.View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None }; v.Columns.Add("항목", Ui.S(260)); v.Columns.Add("결과", Ui.S(190)); foreach (var x in Items_()) { string r = st.Obj("done").Has(x) ? st.Obj("done").Str(x) : st["pending"] as string == x ? "처리하다 멈춤" : "아직 안 함"; v.Items.Add(new ListViewItem(new[] { x, r })); } f.Controls.Add(v); f.ShowDialog(this); }
            });
        }
        void Retry() { Try("다시 하기", () => { string k = Key(); var d = Store.Journal.State(k).Obj("done"); var bad = d.Keys.Where(x => new[] { "실패", "무효", "유효하지", "오류" }.Any(w => d.Str(x).Contains(w))).ToList(); if (bad.Count == 0) { Ui.Info(this, "다시 하기", "실패로 기록된 항목이 없습니다."); return; } if (Ui.Ask(this, "다시 하기", "실패한 " + bad.Count + "개의 기록을 지웁니다. 다음 실행 때 다시 처리합니다.")) { Store.Journal.Forget(k, bad); Log("실패한 항목 " + bad.Count + "개를 다시 하도록 준비했습니다."); } }); }
        void ResetJournal() { if (Ui.Ask(this, "진행 기록 초기화", "이 프로젝트와 기기의 처리 기록을 지우고 목록을 처음부터 다시 합니다. 다른 계정으로 바꿨을 때 쓰세요.", true)) Try("초기화", () => { Store.Journal.Reset(Key()); progress.Text = "기록을 지웠습니다"; }); }
        void OcrList()
        {
            using (var f = Ui.Dialog("그림에서 목록 읽기", 560, 480))
            {
                var p = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(12)) }; var t = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill }; var note = Ui.Text("그림 파일을 고르거나, Win+Shift+S로 화면을 자른 뒤 [붙여넣기]를 누르세요.", true, 520); note.Dock = DockStyle.Top; var bar = Ui.Row(); bar.Dock = DockStyle.Top; var colon = Ui.Check("콜론(:) 앞의 코드만", true); bool work = false;
                Action<Image> start = im => { if (work) return; Frame fr; using (var b = new Bitmap(im)) fr = Frame.FromBitmap(b); work = true; note.Text = "글자를 읽는 중…"; bool c = colon.Checked; Task.Run(() => Ocr.ReadLines(fr, c, () => { })).ContinueWith(x => Post(() => { work = false; if (f.IsDisposed) return; if (x.IsFaulted) note.Text = Why(x.Exception); else { t.AppendText(string.Join("\r\n", x.Result) + "\r\n"); note.Text = x.Result.Count + "줄을 읽었습니다. 잘못 읽은 글자가 없는지 고친 뒤 추가하세요."; } })); };
                bar.Controls.Add(Ui.Btn("그림 파일…", () => { using (var o = new OpenFileDialog { Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp" }) if (o.ShowDialog(f) == DialogResult.OK) Try("그림", () => { using (var im = Image.FromFile(o.FileName)) start(im); }); })); bar.Controls.Add(Ui.Btn("붙여넣기", () => { var im = Clipboard.GetImage(); if (im == null) note.Text = "복사된 그림이 없습니다."; else using (im) start(im); })); bar.Controls.Add(colon);
                var foot = Ui.OkCancel(f, "목록에 추가"); foot.Dock = DockStyle.Bottom; f.AcceptButton = null; p.Controls.Add(t); p.Controls.Add(bar); p.Controls.Add(note); p.Controls.Add(foot); f.Controls.Add(p); if (f.ShowDialog(this) == DialogResult.OK) { SetList(string.Join("\n", Spec.Lines(itemsBox.Text + "\n" + t.Text)), true); SaveDoc(); }
            }
        }

        // ── 이미지 ──
        void RefreshImages() { string k = PickedImage; imageList.Items.Clear(); var used = Spec.UsedImages(Doc); foreach (var n in Doc.Obj("images").Keys) imageList.Items.Add(n + (used.Contains(n) ? "" : "   (안 씀)")); int at = k == null ? -1 : Doc.Obj("images").Keys.IndexOf(k); if (at >= 0) imageList.SelectedIndex = at; else ShowImage(); }
        string PickedImage { get { int i = imageList.SelectedIndex; var k = Doc.Obj("images").Keys; return i >= 0 && i < k.Count ? k[i] : null; } }
        void ShowImage() { string k = PickedImage; var a = k == null ? null : Doc.Obj("images").Obj(k); try { imageView.Fixed = a == null ? null : Frame.FromBase64(a.Str("png")); } catch (Exception e) when (e is FormatException || e is ArgumentException) { imageView.Fixed = null; } imageView.Reload(); imageInfo.Text = imageView.Fixed == null ? "" : imageView.Fixed.W + "×" + imageView.Fixed.H + "픽셀 · 일치율 기준 " + (a.Dbl("threshold", .9) * 100).ToString("0.#") + "%\n쓰는 명령어: " + (string.Join(", ", Spec.Steps(Doc).Select((s, i) => Spec.Args(s).Str("image") == k ? (i + 1) + "번" : null).Where(x => x != null)) is var u && u != "" ? u : "없음"); }
        void FindImage() { string k = PickedImage; if (k == null) return; var spec = Doc.Obj("images").Obj(k).Clone(); IDevice d; try { d = Device(); } catch (UserError e) { Ui.Error(this, "이미지", e.Message); return; } Work(() => { var f = d.Screenshot(); return new { f, m = Finder.Find(f, spec) }; }, r => { ShowFrame(r.f); Ui.Info(this, "찾기 결과", (r.m.Found ? "찾았습니다." : "찾지 못했습니다.") + "\n일치율 " + (r.m.Score * 100).ToString("0.0") + "%" + (r.m.Box != null ? "\n가장 비슷한 위치: " + r.m.Box[0] + ", " + r.m.Box[1] : "")); }); }
        void RenameImage() { string k = PickedImage; if (k == null) return; string n = Ui.Prompt(this, "이미지 이름", "새 이름", k); if (n == null || n == k) return; if (Doc.Obj("images").Has(n)) { Ui.Error(this, "이미지 이름", "같은 이름이 이미 있습니다."); return; } Edit(() => { var o = new JObj(); foreach (var x in Doc.Obj("images").Keys) o[x == k ? n : x] = Doc.Obj("images")[x]; Doc["images"] = o; foreach (var s in Spec.Steps(Doc)) if (Spec.Args(s).Str("image") == k) Spec.Args(s)["image"] = n; }); }
        void DeleteImage() { string k = PickedImage; if (k == null) return; if (Spec.UsedImages(Doc).Contains(k)) { Ui.Info(this, "이미지 삭제", "명령어에서 쓰고 있는 이미지입니다."); return; } Edit(() => Doc.Obj("images").Remove(k)); }
        void CleanImages() { var used = Spec.UsedImages(Doc); var l = Doc.Obj("images").Keys.Where(k => !used.Contains(k)).ToList(); if (l.Count == 0) { Ui.Info(this, "이미지 정리", "안 쓰는 이미지가 없습니다."); return; } if (Ui.Ask(this, "이미지 정리", "안 쓰는 이미지 " + l.Count + "개를 지울까요? [되돌리기]로 되살릴 수 있습니다.")) Edit(() => { foreach (var k in l) Doc.Obj("images").Remove(k); }); }
    }
}
