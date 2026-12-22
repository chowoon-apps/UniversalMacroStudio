using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace UMS
{
    /// <summary>프로그램 안에 든 시험. 가짜 기기만 쓰며 실제 기기나 사용자 data 폴더는 건드리지 않습니다.</summary>
    static class SelfTest
    {
        static readonly StringBuilder log = new StringBuilder(); static int bad; static string shots, tmp;
        static void Is(bool ok, string what) { log.AppendLine((ok ? "통과 " : "실패 ") + what); if (!ok) bad++; }
        static void Test(string name, Action a) { try { a(); log.AppendLine("완료 [" + name + "]"); } catch (Exception e) { bad++; log.AppendLine("실패 [" + name + "] " + e); } Ui.AskHook = null; Ui.SayHook = null; Ui.PromptHook = null; }
        static JObj Step(string op, params object[] a) { return JObj.Of("op", op, "args", JObj.Of(a)); }
        static JObj Doc(params JObj[] s) { var d = Spec.Blank("시험"); d["size"] = Py.List(80, 80); d["steps"] = s.Cast<object>().ToList(); return d; }
        static List<string> Exec(JObj d, FakeDevice dev = null, Control c = null, string item = "x") { dev = dev ?? new FakeDevice(); Engine.Run(dev, d, new List<string> { item }, c ?? new Control(), new RunOptions()); return dev.Actions; }
        static bool Throws(Action a, string part) { try { a(); } catch (UserError e) { return e.Message.Contains(part); } return false; }

        public static int Run(string report, string screens)
        {
            shots = screens; if (shots != null) Directory.CreateDirectory(shots); tmp = Path.Combine(Path.GetTempPath(), "ums-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
            try { Test("엔진", EngineTests); Test("동시 제어", ControlTests); Test("이미지", ImageTests); Test("저장", StoreTests); Test("재시작", RestartTests); Test("업데이트 정보", UpdateTests); Test("화면", UiTests); Test("쉬운 시작", StartTests); Test("설정 창", EditorTests); Test("모든 설정 창", AllEditors); Test("큰 배율", Scaled); Test("실제 OCR", OcrTest); }
            finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
            log.AppendLine(bad == 0 ? "PASS" : "FAIL " + bad); File.WriteAllText(report, log.ToString(), new UTF8Encoding(false)); return bad == 0 ? 0 : 1;
        }

        static void EngineTests()
        {
            var a = Exec(Doc(Step("click", "x", 5, "y", 6, "delay", 0), Step("text", "value", "$현재항목", "clear", true)), null, null, "쿠폰1"); Is(a.SequenceEqual(new[] { "ime on", "tap 5 6", "clear", "utext 쿠폰1", "ime off" }), "클릭과 한글 입력 순서, 키보드 되돌리기");
            var d = Doc(Step("wait", "seconds", 0)); d["steps"] = new List<object> { Step("goto", "step", 1) }; d["limit"] = 86400; Is(Throws(() => Exec(d), "20,000"), "끝없는 이동은 최대 동작 수에서 멈춤");
            var c = new Control { Scale = 10 }; c.Stop.Set(); var dev = new FakeDevice(); Is(Engine.Run(dev, Doc(Step("home")), new List<string> { "x" }, c, new RunOptions()) == RunResult.Cancelled && dev.Actions.Count == 0, "정지 상태에서는 아무 동작도 보내지 않음");
            string f = Path.Combine(tmp, "child.json"); var ch = Doc(Step("tap")); ch["steps"] = new List<object> { Step("back") }; Json.Save(f, ch); Is(Exec(Doc(Step("call", "path", f, "repeat", 3, "on_error", "중지"), Step("home"))).SequenceEqual(new[] { "back", "back", "back", "home" }), "다른 매크로 3번 실행 후 복귀");
            ch["steps"] = new List<object> { Step("call", "path", f, "repeat", 1, "on_error", "중지") }; Json.Save(f, ch); Is(Throws(() => Exec(Doc(Step("call", "path", f, "repeat", 1, "on_error", "중지"))), "끝없이"), "서로 부르는 매크로 차단");
            Is(Exec(Doc(Step("call", "path", f, "repeat", 1, "on_error", "건너뛰기"), Step("home"))).SequenceEqual(new[] { "home" }), "연결 매크로 오류 건너뛰기");
            dev = new FakeDevice(); dev.Screen = n => Frame.Solid(n > 1 ? 90 : 80, 80, Color.White); Is(Throws(() => Exec(Doc(Step("back"), Step("back"), Step("back")), dev), "해상도") && dev.Actions.Count == 1, "해상도가 바뀌면 멈춤");
            var many = new HashSet<string>(); for (int i = 0; i < 60; i++) many.Add(Exec(Doc(Step("click", "x", 40, "y", 40, "rx", 3, "ry", 2, "delay", 0)))[0]); Is(many.Count > 8 && many.All(s => { var p = s.Split(' '); int x = int.Parse(p[1]), y = int.Parse(p[2]); return x >= 37 && x <= 43 && y >= 38 && y <= 42; }), "무작위 클릭은 범위 안에서만");
            var ocr = Doc(Step("set", "name", "수", "value", "예전"), Step("ocr", "name", "수", "ocr_mode", "숫자만", "ocr_language", "영문", "digits", 0, "confidence", 80.0, "attempts", 1, "on_failure", "건너뛰기", "ocr_region", new[] { 0, 0, 60, 60 }), Step("text", "value", "$수", "clear", false)); if (Ocr.FindExe() != null) Is(Throws(() => Exec(ocr), "아직 저장되지 않은"), "인식 실패 때 예전 값을 쓰지 않음");
        }
        static void ControlTests()
        {
            var d = Doc(Step("wait", "seconds", 0), Step("back"), Step("wait", "seconds", 30), Step("home")); ((JObj)d.Arr("steps")[1])["breakpoint"] = true; var dev = new FakeDevice(); var c = new Control(); RunResult r = RunResult.Completed; var t = new Thread(() => r = Engine.Run(dev, d, new List<string> { "x" }, c, new RunOptions())); t.Start();
            Is(Until(() => c.Parked) && dev.Actions.Count == 0, "자동 일시정지 위치에서 실행 전에 멈춤"); c.SingleStep = true; c.Paused = false; Is(Until(() => c.Parked && dev.Actions.Count == 1), "한 단계만 실행하고 다시 멈춤"); c.Paused = false; Thread.Sleep(200); var w = Stopwatch.StartNew(); c.Stop.Set(); Is(t.Join(3000) && w.ElapsedMilliseconds < 1000 && r == RunResult.Cancelled && !dev.Actions.Contains("home"), "긴 대기 중 정지가 바로 듣고 뒤 동작은 안 함 (" + w.ElapsedMilliseconds + "ms)");
            var q = Doc(Step("wait", "seconds", 30)); q["limit"] = 1; w.Restart(); c = new Control(); Engine.Run(new FakeDevice(), q, new List<string> { "x" }, c, new RunOptions()); Is(c.TimedOut && w.ElapsedMilliseconds < 3000, "최대 실행 시간에 멈춤");
            w.Restart(); Engine.Run(new FakeDevice(), Doc(Step("wait", "seconds", 1.0)), new List<string> { "x" }, new Control(), new RunOptions()); Is(w.ElapsedMilliseconds > 900 && w.ElapsedMilliseconds < 1500, "1초 대기가 실제로 약 1초 (" + w.ElapsedMilliseconds + "ms)");
        }
        static bool Until(Func<bool> f, int ms = 8000) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(5); } return f(); }
        static Frame Noise(int w, int h, int seed) { var r = new Random(seed); var f = new Frame(w, h); for (int y = 0; y < h; y += 12) for (int x = 0; x < w; x += 12) f.Fill(x, y, Math.Min(12, w - x), Math.Min(12, h - y), Color.FromArgb(r.Next(256), r.Next(256), r.Next(256))); return f; }
        static void ImageTests()
        {
            var f = Noise(1080, 1920, 1); foreach (var s in new[] { new[] { 611, 1303, 96, 54 }, new[] { 3, 7, 420, 300 }, new[] { 1080 - 31, 1920 - 33, 31, 33 } })
            {
                var spec = JObj.Of("png", f.Crop(s[0], s[1], s[0] + s[2] - 1, s[1] + s[3] - 1).ToBase64(), "threshold", .95); Finder.Find(f, spec); var w = Stopwatch.StartNew(); Match m = new Match(); for (int i = 0; i < 5; i++) m = Finder.Find(f, spec);
                Is(m.Found && m.Score > .9999 && m.Box[0] == s[0] && m.Box[1] == s[1] && m.Box[2] == s[0] + s[2] - 1, "1080×1920 화면에서 " + s[2] + "×" + s[3] + " 이미지 찾기 · 평균 " + w.ElapsedMilliseconds / 5 + "ms (CPU " + Environment.ProcessorCount + "개)");
            }
            var raw = new byte[16 + 4 * 6]; BitConverter.GetBytes(3).CopyTo(raw, 0); BitConverter.GetBytes(2).CopyTo(raw, 4); BitConverter.GetBytes(1).CopyTo(raw, 8); raw[16] = 9; raw[17] = 8; raw[18] = 7; var q = Frame.FromRaw(raw); Is(q != null && q.W == 3 && q.H == 2 && q.Px[0] == 9 && q.Px[2] == 7, "압축 안 한 화면 형식 읽기"); Is(Frame.FromRaw(new byte[50]) == null && Frame.FromRaw(f.Crop(0, 0, 9, 9).ToPng()) == null, "모르는 형식은 PNG 방식으로 넘김");
            Is(CropView.Stretch(new[] { 5, 5, 10, 10 }, -9, 0, "move", 80, 80).SequenceEqual(new[] { 0, 5, 5, 10 }) && CropView.Stretch(new[] { 5, 5, 10, 10 }, 99, 99, "rb", 80, 80).SequenceEqual(new[] { 5, 5, 79, 79 }), "영역 조절은 화면 안에서만");
        }
        static void StoreTests()
        {
            string dir = Path.Combine(tmp, "py"), mine = Path.Combine(tmp, "mine"); var d = Doc(Step("click", "x", 1, "y", 2)); d["모르는항목"] = "유지"; d["name"] = "예전 게임"; Json.Save(Path.Combine(dir, "projects.json"), JObj.Of("current", "예전 게임", "projects", JObj.Of("예전 게임", d, "둘째", Doc()))); string key = Spec.JournalKey(d, "emulator-5556", new List<string>());
            Json.Save(Path.Combine(dir, "studio_progress.json"), JObj.Of(key, JObj.Of("done", JObj.Of("A1", "성공"), "pending", null))); Json.Save(Path.Combine(dir, "studio_session.json"), JObj.Of("doc", d, "adb", "C:\\adb.exe", "serial", "emulator-5556", "endpoint", "127.0.0.1:5555", "scale", "1.5")); string before = File.ReadAllText(Path.Combine(dir, "projects.json"));
            var s = new Store(mine); Is(s.IsFresh, "처음 실행은 빈 프로젝트"); string last; Is(s.ImportData(dir, out last) == 2 && last == "예전 게임" && s.Session.Str("serial") == "emulator-5556", "Python 버전 데이터 가져오기"); s.Current = last; var o = s.Open(last); s.Save(o); o["items"] = "z"; s.Save(o); s = new Store(mine); Is(s.Current == "예전 게임" && s.Open(last).Str("모르는항목") == "유지", "다시 열어도 유지, 모르는 항목 보존");
            Is(s.Journal.State(Spec.JournalKey(s.Open(last), "emulator-5556", new List<string>())).Obj("done").Str("A1") == "성공", "예전 진행 기록을 그대로 이어 씀"); Is(File.ReadAllText(Path.Combine(dir, "projects.json")) == before, "원본 데이터는 바뀌지 않음");
            File.WriteAllText(Path.Combine(mine, "projects.json"), "{ 깨진 파일"); s = new Store(mine); Is(s.LoadError != null && s.Projects.Has("예전 게임") && Directory.GetFiles(mine, "*.broken-*").Length == 1, "깨진 파일은 보관하고 백업에서 복구");
            var j = new Journal(Path.Combine(tmp, "j.json")); j.Begin("a", "1"); Is(j.State("a").Str("pending") == "1", "처리 중 항목 기록"); j.Finish("a", "1", "성공"); j.Carry("a", "b"); Is(j.State("b").Obj("done").Has("1") && j.State("a").Obj("done").Has("1"), "주소가 바뀌어도 진행 기록 이어짐");
        }
        class MovingDevice : FakeDevice { public override void Restart(JObj a, Control c, Action<string> l, bool p) { base.Restart(a, c, l, p); Serial = "127.0.0.1:16416"; } }
        static void RestartTests()
        {
            Is(Adb.ParseInfo("{\"1\":{\"index\":\"1\",\"adb_port\":16416,\"error_code\":0},\"0\":{\"index\":\"0\"}}", 1).Int("adb_port") == 16416 && Adb.ParseInfo("{\"index\":0,\"adb_port\":5}", 0).Int("adb_port") == 5, "MuMu 응답 읽기"); Is(Throws(() => Adb.ParseInfo("{\"index\":2,\"adb_port\":5}", 0), "확인"), "다른 인스턴스는 거부");
            using (var f = Form("restart")) { var dev = new MovingDevice { Serial = "emulator-5556" }; f.DeviceHook = () => dev; f.TestSerial("emulator-5556"); var d = Doc(Step("player_restart", "manager", "", "instance", 0, "boot_timeout", 120.0, "package", "", "seconds", 0.0, "target", "next")); f.LoadDoc(d); f.SetList("A\nB", true); Answers(true); f.Run("all"); Pump(f, () => !f.Busy); string k = Spec.JournalKey(f.Doc, "127.0.0.1:16416", new List<string> { "A", "B" }); Is(f.Store.Journal.State(k).Obj("done").Count == 2 && f.Device().Serial == "127.0.0.1:16416", "재실행 뒤 새 주소에서도 끝낸 항목을 기억 (B1 수정)"); }
        }
        static void UpdateTests()
        {
            string h = new string('a', 64); Func<string, bool, string, string, string> rel = (tag, pre, name, body) => "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":" + (pre ? "true" : "false") + ",\"body\":\"" + body + "\",\"assets\":[{\"name\":\"" + name + "\",\"size\":10,\"digest\":\"sha256:" + h + "\",\"browser_download_url\":\"https://github.com/chowoon-apps/UniversalMacroStudio/releases/download/" + tag + "/" + name + "\"}]}";
            string py = rel("v99.9.0", false, "Universal_Macro_Studio.zip", "SHA256: " + h), cs = rel("v90.0.0", true, Updater.Asset, "바뀐 점\\n\\nSHA256: " + h); var u = Updater.Parse("[" + py + "," + cs + "]", true); Is(u != null && u.Version == new Version(90, 0, 0) && u.Notes == "바뀐 점", "Python 릴리스를 건너뛰고 C# 미리보기를 찾음"); Is(Updater.Parse("[" + py + "," + cs + "]", false) == null, "정식판은 미리보기를 받지 않음"); Is(Updater.Parse("[" + rel("v0.0.1", false, Updater.Asset, "SHA256: " + h) + "]", true) == null, "낮은 버전은 무시");
            Is(Throws(() => Updater.Parse("[" + rel("v90.0.0", false, Updater.Asset, "SHA256: " + new string('b', 64)) + "]", true), "SHA256"), "SHA256이 서로 다르면 거부"); Is(Throws(() => Updater.Parse("[" + cs.Replace("https://github.com/", "https://example.com/") + "]", true), "주소"), "다른 주소는 거부");
        }

        // ── 화면 ──
        static MainForm Form(string name) { var f = new MainForm(new Store(Path.Combine(tmp, name + Guid.NewGuid().ToString("N").Substring(0, 6)))) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) }; f.Show(); return f; }
        static readonly List<string> said = new List<string>(); static void Answers(bool yes) { said.Clear(); Ui.AskHook = (t, m) => { said.Add(t + "|" + m); return yes; }; Ui.SayHook = (t, m) => said.Add(t + "|" + m); }
        static void Pump(Form f, Func<bool> done, int ms = 15000) { var w = Stopwatch.StartNew(); while (!done() && w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } for (int i = 0; i < 12; i++) { Application.DoEvents(); Thread.Sleep(12); } if (!done()) throw new TimeoutException("화면이 끝나지 않음"); }
        static void Shot(Form f, string name) { if (shots == null) return; for (int i = 0; i < 6; i++) { Application.DoEvents(); Thread.Sleep(10); } using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(Path.Combine(shots, name + ".png"), ImageFormat.Png); } }
        static Frame Game(int n = 0)
        {
            using (var b = new Bitmap(540, 960)) using (var g = Graphics.FromImage(b)) using (var font = new Font("Arial", 34, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (var back = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 540, 960), Color.FromArgb(40, 60, 110), Color.FromArgb(120, 70, 120), 70f)) g.FillRectangle(back, 0, 0, 540, 960); for (int i = 0; i < 9; i++) using (var s = new SolidBrush(Color.FromArgb(60, 255, 255, 255))) g.FillEllipse(s, (i * 137) % 480, 150 + (i * 211) % 500, 40 + i * 6, 40 + i * 6);
                g.FillRectangle(Brushes.Black, 20, 20, 250, 60); g.DrawString("328500", font, Brushes.White, 40, 28); using (var p = Ui.Round(new RectangleF(150, 780, 240, 90), 30)) g.FillPath(Brushes.Gold, p); g.DrawString("START", font, Brushes.SaddleBrown, 205, 804); return Frame.FromBitmap(b);
            }
        }
        static void UiTests()
        {
            var game = Game(); using (var f = Form("ui"))
            {
                Shot(f, "01-처음"); var dev = new FakeDevice { Serial = "127.0.0.1:16384", Screen = n => game }; f.DeviceHook = () => dev; f.TestSerial(dev.Serial); var d = Spec.Blank("시험"); d["size"] = Py.List(540, 960); d.Obj("images")["시작 버튼"] = JObj.Of("png", game.Crop(150, 780, 389, 869).ToBase64(), "threshold", .9); d.Obj("groups")["g1"] = JObj.Of("name", "보상 받기", "collapsed", false); d.Obj("groups")["b1"] = JObj.Of("name", "루비가 많을 때", "branch_only", true, "collapsed", false);
                d["steps"] = new List<object> { Step("image_click", "image", "시작 버튼", "timeout", 1.0, "random_inside", false), Step("wait", "seconds", 0.05), Step("click", "x", 270, "y", 500, "rx", 0, "ry", 0, "delay", 0), Step("back"), Step("set", "name", "루비", "value", "328500"), Step("if", "left", "$루비", "compare", ">=", "right", "300000", "yes", "group:b1", "no", "next"), Step("text", "value", "$루비", "clear", true), Step("home") };
                ((JObj)d.Arr("steps")[2])["group"] = "g1"; ((JObj)d.Arr("steps")[3])["group"] = "g1"; ((JObj)d.Arr("steps")[6])["group"] = "b1"; ((JObj)d.Arr("steps")[2])["title"] = "보상 버튼"; f.LoadDoc(d); Is(f.List.Rows.Count == 8 && f.List.Rows.Count(r => r.IsGroup) == 1 && f.List.Rows.All(r => r.Index != 6), "메인 목록: 분기 그룹은 숨기고 일반 그룹은 제목 줄 표시");
                f.List.Pick(new[] { 2 }); Shot(f, "02-명령어"); f.TestView(true, "b1"); Is(f.List.Rows.Count == 1 && f.List.Rows[0].Index == 6, "분기 작업 보기"); Shot(f, "03-분기"); f.TestView(false);
                Answers(true); f.Run("all"); Pump(f, () => !f.Busy); Is(string.Join(",", dev.Actions) == "ime on,tap 269 824,tap 270 500,back,clear,utext 328500,home,ime off", "화면에서 전체 실행: " + string.Join(",", dev.Actions)); Is(f.State(0) == "완료" && f.State(6) == "완료" && f.State(7) == "완료" && said.Count == 1, "실행 상태 색 표시, 실행 전 한 번 확인"); Shot(f, "04-실행 뒤");
                f.List.Pick(new[] { 3 }); dev.Actions.Clear(); f.Run("until"); Pump(f, () => !f.Busy); Is(string.Join(",", dev.Actions) == "ime on,tap 269 824,tap 270 500,back,ime off", "선택 위치까지 실행"); f.List.Pick(new[] { 7 }); dev.Actions.Clear(); f.Run("test"); Pump(f, () => !f.Busy); Is(dev.Actions.Contains("home") && !dev.Actions.Contains("back"), "고른 명령어만 실행");
                // 끌어 놓기와 되돌리기 (마우스 메시지로 확인)
                f.List.Simulated = true; int before = f.Doc.Arr("steps").Count; Drag(f.List, 1, 0, -.4); Is(Spec.Steps(f.Doc)[0].Str("op") == "wait" && Spec.Steps(f.Doc)[1].Str("op") == "image_click", "끌어서 순서 바꾸기"); f.TestUndo(); Is(Spec.Steps(f.Doc)[0].Str("op") == "image_click", "되돌리기"); f.TestRedo(); Is(Spec.Steps(f.Doc)[0].Str("op") == "wait", "다시 적용"); f.TestUndo();
                Drag(f.List, 1, 2, 0); Is(Spec.Group(Spec.Steps(f.Doc)[3]) == "g1" && Spec.Steps(f.Doc)[3].Str("op") == "wait", "그룹 제목에 놓으면 그룹 안으로"); f.TestUndo(); Drag(f.List, 2, f.List.Rows.Count - 1, .4); Is(Organize.Members(f.Doc, "g1").SequenceEqual(new[] { 6, 7 }), "그룹 전체 옮기기"); f.TestUndo(); Is(f.Doc.Arr("steps").Count == before, "되돌린 뒤 개수 유지");
                Click(f.List, 1, Ui.S(12)); Is(!Spec.Steps(f.Doc)[1].Bool("enabled", true), "체크 상자로 사용 끄기"); f.TestUndo(); Click(f.List, 2, Ui.S(35)); Is(f.List.Rows.Count == 6, "그룹 접기"); Click(f.List, 2, Ui.S(35));
                f.List.Pick(new[] { 0 }); f.Insert("home", "추가", new JObj()); Is(Spec.Steps(f.Doc)[1].Str("op") == "home" && f.Doc.Arr("steps").Count == 9, "고른 명령어 바로 뒤에 추가"); f.TestUndo();
                // 목록 반복, 일시정지, 이어 하기
                f.TestDo(() => f.Doc["steps"] = new List<object> { Step("text", "value", "$현재항목", "clear", false), Step("wait", "seconds", 0.6) }); f.SetList("AA\nBB\n\nAA\nCC", true); dev.Actions.Clear(); f.Run("all"); Pump(f, () => dev.Actions.Contains("utext BB")); f.TestPause(); Pump(f, () => f.Ctl.Parked); Shot(f, "05-일시정지"); f.TestStop(); Pump(f, () => !f.Busy); Is(!dev.Actions.Contains("utext CC"), "일시정지 뒤 정지"); var st = f.Store.Journal.State(Spec.JournalKey(f.Doc, dev.Serial, new List<string>())); Is(st.Obj("done").Has("AA") && st.Str("pending") == "BB", "진행 기록: 끝낸 것과 처리하다 멈춘 것"); dev.Actions.Clear(); f.Run("all"); Pump(f, () => !f.Busy); Is(string.Join(",", dev.Actions.Where(x => x.StartsWith("utext"))) == "utext BB,utext CC" && said.Any(x => x.StartsWith("처리하다 멈춘")), "남은 항목만 이어서 처리");
                dev.Screen = n => { throw new UserError("기기 연결 끊김"); }; f.TestDo(() => Spec.Steps(f.Doc)[1]["title"] = "x"); f.SetList("", false); said.Clear(); f.Run("all"); Pump(f, () => !f.Busy); Is(said.Any(x => x.Contains("기기 연결 끊김")) && !f.Busy, "기기가 끊기면 이유를 알리고 다시 쓸 수 있음"); f.LoadDoc(d); dev.Screen = n => game; f.TestTab(1); Shot(f, "06-목록 반복"); f.TestTab(2); Shot(f, "07-실행 설정"); f.TestTab(3); Shot(f, "08-이미지"); f.TestTab(0);
                using (var m = f.ToolMenu()) Is(m.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == "업데이트 확인" && i.Enabled), "도구 메뉴에 업데이트 확인"); Is(MainForm.Risks(Doc(Step("player_restart"), Step("app_close"))).Contains("앱플레이어"), "가져올 매크로의 큰 동작 안내"); f.Close();
            }
        }
        static void StartTests()
        {
            Is(Finder2.Candidates(new[] { 80, 16384, 16416, 16400, 5555, 5037, 7555, 445, 62001 }).SequenceEqual(new[] { 16384, 16416, 5555, 7555, 62001 }), "앱플레이어 포트만 확인"); string ad = Path.Combine(tmp, "MuMu", "nx_device", "shell"), an = Path.Combine(tmp, "MuMu", "nx_main"); Directory.CreateDirectory(ad); Directory.CreateDirectory(an); File.WriteAllText(Path.Combine(an, "adb.exe"), ""); Is(Finder2.Near(ad) == Path.Combine(an, "adb.exe"), "앱플레이어 폴더에서 adb 찾기");
            foreach (var x in Templates.All) { var t = Templates.Make(x[0]); t["size"] = Py.List(540, 960); Is(Throws(() => Exec(t), "아직 설정하지 않은") && Spec.Steps(t).Count(s => s.Bool("todo")) >= 2, "예제는 설정 전에는 실행되지 않음: " + x[1]); foreach (var s in Spec.Steps(t)) if (s.Bool("todo")) s["enabled"] = false; Spec.Validate(t); }
            var big = Game(); var d = Doc(Step("click", "x", 270, "y", 480, "rx", 20, "ry", 10, "delay", 0), Step("swipe", "x", 0, "y", 0, "x2", 539, "y2", 959, "ms", 300, "delay", 0), Step("image_click", "image", "i", "timeout", 0.0, "random_inside", false)); d["size"] = Py.List(540, 960); d.Obj("images")["i"] = JObj.Of("png", big.Crop(150, 780, 389, 869).ToBase64(), "threshold", .9);
            var r = Rescale.Run(d, 1080, 1920); var a0 = Spec.Args(Spec.Steps(r)[0]); var a1 = Spec.Args(Spec.Steps(r)[1]); Is(a0.Int("x") == 541 && a0.Int("y") == 961 && a0.Int("rx") == 40 && a1.Int("x2") == 1079 && a1.Int("y2") == 1919 && Spec.Size(d)[0] == 540, "해상도 맞추기: 좌표"); var bigger = new Frame(1080, 1920, Resample.Run(big.Px, 540, 960, 3, 1080, 1920, Resample.Kind.Bilinear)); var m = Finder.Find(bigger, r.Obj("images").Obj("i")); Is(m.Found && Math.Abs(m.Box[0] - 300) <= 2 && Math.Abs(m.Box[1] - 1560) <= 2, "해상도 맞추기: 바꾼 이미지로 찾기 " + (m.Score * 100).ToString("0.0") + "%"); Is(Throws(() => Rescale.Run(d, 1920, 1080), "비율"), "비율이 다르면 거부");
            string lnk = Path.Combine(tmp, "t.lnk"); MainForm.MakeShortcut(lnk, AppInfo.Exe); Is(new FileInfo(lnk).Length > 100, "바로 가기 만들기");
            using (var f = Form("guide"))
            {
                var dev = new FakeDevice { Serial = "127.0.0.1:16384", Screen = n => big }; f.DeviceHook = () => dev; f.FindHook = () => new List<string> { "127.0.0.1:16384" }; Answers(true);
                using (var g = new StartGuide(f)) { g.Show(); Pump(g, () => g.StateText.StartsWith("연결되었습니다")); Shot(g, "16-시작 도우미"); g.TestNext(); g.TestPick("coupon"); Shot(g, "17-시작 방법"); g.TestNext(); Is(g.Choice == "coupon", "시작 도우미: 연결 확인 뒤 예제 고르기"); f.StartWith(g.Choice); }
                Is(f.Store.Projects.Count == 1 && f.Doc.Bool("list_mode") && f.Pending(0) && f.LastFrame != null, "예제 프로젝트 만들기(빈 프로젝트는 대신함)"); Shot(f, "18-예제"); f.SetList("AAA", true); f.Run("all"); Is(said.Any(x => x.Contains("아직 설정하지 않은")) && !f.Busy, "설정 전 실행은 이유를 알림");
                foreach (int i in new[] { 0, 3, 4 }) { var s = Spec.Steps(f.Doc)[i]; using (var e = new StepEditor(f, "click", s)) { e.Show(); Pump(e, () => e.Ready); said.Clear(); e.Save(); if (i == 0) Is(e.ResultArgs == null && said.Count == 1, "위치를 안 고르면 저장되지 않음"); e.TestPick(i == 0 ? 0 : 100 + i, 0); e.Save(); f.Commit(f.Doc.Clone(), i, e.ResultTitle, e.ResultArgs); } }
                Is(!f.Pending(0) && Spec.Args(Spec.Steps(f.Doc)[0]).Int("x") == 0, "설정하면 표시가 사라짐"); foreach (var s in Spec.Steps(f.Doc)) foreach (var k in new[] { "delay", "seconds" }) if (Spec.Args(s).Has(k)) Spec.Args(s)[k] = 0.0; f.Run("all"); Pump(f, () => !f.Busy); Is(string.Join(",", dev.Actions) == "ime on,tap 0 0,clear,utext AAA,tap 103 0,tap 104 0,ime off", "예제를 설정한 뒤 실행: " + string.Join(",", dev.Actions));
                dev.Screen = n => bigger; f.ShowFrame(bigger); f.TestFit(); Is(Spec.Size(f.Doc)[0] == 1080 && Spec.Args(Spec.Steps(f.Doc)[3]).Int("x") == 207, "화면에서 크기 맞추기"); f.TestUndo(); Is(Spec.Size(f.Doc)[0] == 540, "크기 맞추기 되돌리기"); f.Close();
            }
            using (var f = Form("guide2")) { f.FindHook = () => new List<string>(); using (var g = new StartGuide(f)) { g.Show(); Pump(g, () => !g.Working); Is(g.StateText.StartsWith("찾지 못했습니다"), "앱플레이어가 없을 때 안내"); } f.Close(); }
        }
        /// <summary>GitHub에 실제로 공개된 릴리스를 받아 검사까지 해 봅니다.</summary>
        public static int Fetch(string report)
        {
            try { var u = Updater.Check(new Version(0, 1, 0)); if (u == null) { File.WriteAllText(report, "NONE"); return 0; } string f = report + ".exe"; Updater.Download(u, f); File.WriteAllText(report, "FETCHED " + u.Version + " " + new FileInfo(f).Length); return 0; }
            catch (UserError e) { File.WriteAllText(report, "ERROR " + e.Message); return 0; }
        }
        static IntPtr Pos(Point p) { return (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)); }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        static Point Mid(StepList l, int row, int x, double dy) { var r = l.GetItemRectangle(row); return new Point(x, r.Y + r.Height / 2 + (int)(r.Height * dy)); }
        static void Drag(StepList l, int from, int to, double dy) { SendMessage(l.Handle, 0x201, (IntPtr)1, Pos(Mid(l, from, Ui.S(150), 0))); SendMessage(l.Handle, 0x200, (IntPtr)1, Pos(Mid(l, from, Ui.S(170), .3))); SendMessage(l.Handle, 0x200, (IntPtr)1, Pos(Mid(l, to, Ui.S(150), dy))); SendMessage(l.Handle, 0x202, IntPtr.Zero, Pos(Mid(l, to, Ui.S(150), dy))); }
        static void Click(StepList l, int row, int x) { var p = Pos(Mid(l, row, x, 0)); SendMessage(l.Handle, 0x201, (IntPtr)1, p); SendMessage(l.Handle, 0x202, IntPtr.Zero, p); }

        static void EditorTests()
        {
            var game = Game(); using (var f = Form("editor"))
            {
                var dev = new FakeDevice { Screen = n => game }; f.DeviceHook = () => dev; Answers(true);
                using (var e = new StepEditor(f, "click", null)) { e.Show(); Pump(e, () => e.Ready); e.TestPick(123, 456); Shot(e, "10-클릭 설정"); e.Save(); Is(e.ResultArgs != null && e.ResultArgs.Int("x") == 123 && e.ResultArgs.Int("y") == 456 && Spec.Size(f.Doc).SequenceEqual(new[] { 540, 960 }), "화면을 눌러 좌표 지정, 기준 해상도 저장"); f.Insert("click", "", e.ResultArgs); }
                using (var e = new StepEditor(f, "swipe", null)) { e.Show(); Pump(e, () => e.Ready); e.TestDrag(100, 700, 400, 200); e.Input<NumericUpDown>("ms").Value = .5m; Shot(e, "11-스와이프 설정"); e.Save(); Is(e.ResultArgs.Int("x2") == 400 && e.ResultArgs.Int("ms") == 500, "끌어서 스와이프 지정, 초를 밀리초로 저장"); }
                using (var e = new StepEditor(f, "image_click", null)) { e.Show(); Pump(e, () => e.Ready); e.TestDrag(150, 780, 389, 869); e.RunTest(); Pump(e, () => e.Ready && e.ResultText.Contains("일치율")); Is(e.ResultText.StartsWith("찾았습니다"), "이미지 인식 테스트: " + e.ResultText); Shot(e, "12-이미지 설정"); Is(f.Doc.Obj("images").Count == 0, "저장 전에는 프로젝트가 바뀌지 않음"); e.Save(); Is(f.Doc.Obj("images").Has("이미지_1") && e.ResultArgs.Str("image") == "이미지_1", "이미지 저장"); f.Insert("image_click", "", e.ResultArgs); f.Insert("image_wait", "", JObj.Of("image", "이미지_1", "timeout", 5.0)); }
                string png = f.Doc.Obj("images").Obj("이미지_1").Str("png"); var s1 = Spec.Steps(f.Doc)[1]; using (var e = new StepEditor(f, "image_click", s1)) { e.Show(); Pump(e, () => e.Ready); e.TestDrag(20, 20, 100, 60); e.Save(); Is(e.ResultArgs.Str("image") == "이미지_2" && f.Doc.Obj("images").Obj("이미지_1").Str("png") == png, "함께 쓰는 이미지를 다시 찍으면 따로 복사"); }
                f.Insert("set", "", JObj.Of("name", "루비", "value", "5")); using (var e = new StepEditor(f, "if", null)) { e.Show(); e.Input<ComboBox>("left").Text = "[저장값: 루비]"; e.Input<ComboBox>("right").Text = "3"; e.Input<ComboBox>("compare").SelectedIndex = 2; e.RunTest(); Pump(e, () => true); Shot(e, "13-값 비교 설정"); Is(e.ResultText.StartsWith("조건이 맞습니다"), "비교 테스트"); e.Save(); Is(e.ResultArgs.Str("left") == "$루비" && e.ResultArgs.Str("compare") == ">", "저장값 고르기"); }
                var old = JObj.Of("op", "click", "args", JObj.Of("x", 50, "y", 50, "delay", 0, "region", new[] { 40, 45, 70, 52 })); using (var e = new StepEditor(f, "click", old)) { e.Show(); Pump(e, () => e.Ready); e.Save(); Is(e.ResultArgs.Has("region") && !e.ResultArgs.Has("rx"), "예전 클릭 범위는 안 바꾸면 그대로 유지"); } f.Close();
            }
        }
        static void AllEditors()
        {
            var game = Game(); using (var f = Form("all"))
            {
                var dev = new FakeDevice { Screen = n => game }; f.DeviceHook = () => dev; Answers(true); f.Doc["size"] = Py.List(540, 960); f.Doc.Obj("images")["i"] = JObj.Of("png", game.Crop(150, 780, 389, 869).ToBase64(), "threshold", .9); f.Doc.Obj("groups")["b"] = JObj.Of("name", "분기", "branch_only", true); int n = 0; string path = Path.Combine(tmp, "c.json"); Json.Save(path, f.Doc);
                foreach (var c in Spec.Catalog)
                {
                    var a = Spec.Defaults(c[1]); if (a.Has("image")) a["image"] = "i"; if (a.Has("package")) a["package"] = "com.a.b"; if (a.Has("path")) a["path"] = path; if (a.Has("ocr_region")) a["ocr_region"] = Py.List(20, 20, 270, 80); if (a.Has("x2")) a["x2"] = 9L; if (a.Has("target")) a["target"] = "group:b"; if (a.Has("yes")) a["yes"] = "group:b"; var s = JObj.Of("op", c[1], "title", "이름", "args", a); f.Doc["steps"] = new List<object> { s };
                    using (var e = new StepEditor(f, c[1], s)) { e.Show(); Application.DoEvents(); said.Clear(); if (c[1] == "ocr") { Pump(e, () => e.Ready); Shot(e, "14-글자 인식 설정"); } if (c[1] == "player_restart") Shot(e, "15-앱플레이어 설정"); e.Save(); if (e.ResultArgs != null && Json.Same(e.ResultArgs, a)) n++; else Is(false, c[2] + ": 그대로 저장하면 값이 바뀌거나 저장 안 됨 " + string.Join(";", said) + " " + (e.ResultArgs == null ? "" : Json.Write(e.ResultArgs, false)) + " / " + Json.Write(a, false)); }
                }
                Is(n == 27, "명령어 27개 설정 창을 열고 저장해도 값이 그대로 (" + n + "개)"); f.Close();
            }
        }
        static void Scaled() { float s = Ui.Scale; Ui.Init(1.5f); try { using (var f = Form("scale")) { f.ClientSize = new Size(1700, 1050); f.LoadDoc(Doc(Step("click", "x", 1, "y", 2), Step("wait", "seconds", 3))); Shot(f, "20-배율 150"); f.Close(); } using (var f = Form("scale2")) { f.DeviceHook = () => new FakeDevice { Screen = n => Game() }; using (var e = new StepEditor(f, "image_click", null)) { e.Show(); Pump(e, () => e.Ready); Shot(e, "21-배율 150 설정"); } f.Close(); } } finally { Ui.Init(s); } }
        static void OcrTest() { if (Ocr.FindExe() == null) { log.AppendLine("건너뜀: Tesseract가 없음"); return; } var a = Spec.Defaults("ocr"); a["ocr_region"] = Py.List(24, 22, 260, 78); a["confidence"] = 40.0; double s; string v = Ocr.Read(Game(), a, () => { }, out s); Is(v == "328500", "화면 숫자 읽기: " + v + " (" + s.ToString("0") + "%)"); }

        // ── 업데이트 교체 시험: 자기 복사본을 새 버전으로 놓고 실제로 바꿔치기 ──
        public static int Update(string report, string mode)
        {
            try
            {
                string fresh = Updater.DownloadPath; File.Copy(AppInfo.Exe, fresh, true); Updater.Swap(fresh, mode == "broken" ? "--crash" : "--report \"" + report + ".child\""); File.WriteAllText(report, "SWAPPED"); return 0;
            }
            catch (UserError e) { File.WriteAllText(report, "ROLLBACK " + File.Exists(AppInfo.Exe) + " " + e.Message); return 0; }
        }
    }
}
