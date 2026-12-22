using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UMS
{
    /// <summary>실행 엔진이 기기에 시킬 수 있는 일. 시험에서는 가짜 기기로 바꿉니다.</summary>
    public interface IDevice
    {
        string Serial { get; set; }
        Frame Screenshot();
        void Tap(int x, int y);
        void Swipe(int x, int y, int x2, int y2, int ms);
        void Text(string s); void ClearText(); void Back(); void Home();
        string PrepareUnicode(); void UnicodeText(string s); void RestoreIme(string old);
        void CloseApp(string package); void LaunchApp(string package);
        void Restart(JObj args, Control ctl, Action<string> log, bool player);
    }

    public sealed class Adb : IDevice
    {
        const string Ime = "com.android.adbkeyboard/.AdbIME";
        readonly string exe; bool rawFailed; public string CaptureMode { get { return rawFailed ? "PNG 방식" : "빠른 방식"; } }
        static readonly HashSet<string> started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Serial { get; set; }
        public string Exe { get { return exe; } }

        public Adb(string executable, string serial = null)
        {
            if (string.IsNullOrWhiteSpace(executable)) throw new UserError("ADB 실행 파일을 먼저 지정하세요. [찾기]를 누르면 MuMu 폴더의 adb.exe를 고를 수 있습니다.");
            if (!File.Exists(executable)) throw new UserError("ADB 실행 파일이 없습니다: " + executable);
            exe = executable; Serial = serial;
        }

        public static string Find(string appDir)
        {
            var c = new List<string>();
            foreach (var d in new[] { appDir, Path.Combine(appDir, "system") }) { c.Add(Path.Combine(d, "platform-tools", "adb.exe")); c.Add(Path.Combine(d, "adb.exe")); }
            var roots = new[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)" }.Select(Environment.GetEnvironmentVariable).Where(x => !string.IsNullOrEmpty(x)).ToList();
            foreach (var r in roots) foreach (var p in new[] { @"Netease\MuMuPlayer\nx_main\adb.exe", @"Netease\MuMu\nx_main\adb.exe", @"Netease\MuMuPlayerGlobal-12.0\shell\adb.exe", @"Netease\MuMuPlayer-12.0\shell\adb.exe" }) c.Add(Path.Combine(r, p));
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) try { c.Add(Path.Combine(d.Trim('"'), "adb.exe")); } catch (ArgumentException) { }
            return c.FirstOrDefault(File.Exists) ?? "";
        }

        byte[] Raw(bool device, int timeout, string[] args)
        {
            lock (started)
                if (started.Add(exe))
                    // ADB 서버가 우리 출력 통로를 물고 있지 않도록 따로 먼저 켬
                    using (var p = Process.Start(new ProcessStartInfo(exe, "start-server") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(15000);
            var all = new List<string>();
            if (device) { if (string.IsNullOrEmpty(Serial)) throw new UserError("대상 기기를 선택하세요."); all.Add("-s"); all.Add(Serial); }
            all.AddRange(args);
            ProcResult r;
            try { r = Proc.Run(exe, string.Join(" ", all.Select(Proc.Quote)), timeout * 1000); }
            catch (System.ComponentModel.Win32Exception e) { throw new UserError("ADB를 실행하지 못했습니다: " + e.Message, e); }
            if (r.TimedOut) throw new UserError("기기가 " + timeout + "초 안에 응답하지 않았습니다. 앱플레이어가 켜져 있는지 확인하세요.");
            if (r.Code != 0) { string m = (r.Error.Trim() != "" ? r.Error : r.Text).Trim(); throw new UserError(m == "" ? "ADB 오류 " + r.Code : "ADB 오류: " + m); }
            return r.Data;
        }
        string Cmd(params string[] a) { return Encoding.UTF8.GetString(Raw(false, 12, a)).Trim(); }
        string Dev(params string[] a) { return Encoding.UTF8.GetString(Raw(true, 12, a)).Trim(); }
        string Shell(params string[] a) { return Dev(new[] { "shell" }.Concat(a).ToArray()); }

        /// <summary>[기기 이름, 상태] 목록.</summary>
        public List<string[]> Devices()
        {
            return Cmd("devices", "-l").Split('\n').Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("*") && !l.StartsWith("List "))
                .Select(l => Regex.Split(l, @"\s+")).Where(f => f.Length >= 2).Select(f => new[] { f[0], f[1] }).ToList();
        }
        public string Connect(string endpoint)
        {
            var m = Regex.Match(endpoint ?? "", @"^(?:127\.0\.0\.1|localhost):([0-9]{1,5})\z");
            if (!m.Success) throw new UserError("연결 주소는 127.0.0.1:포트 형식으로 입력하세요.");
            int port = int.Parse(m.Groups[1].Value); if (port < 1 || port > 65535) throw new UserError("포트 범위 오류");
            return Cmd("connect", endpoint);
        }
        public Frame Screenshot()
        {
            if (!rawFailed)
            {
                // 기기에서 PNG로 압축하지 않은 화면을 먼저 시도(더 빠름). 형식을 모르면 이후 PNG 방식만 사용
                var f = Frame.FromRaw(Raw(true, 12, new[] { "exec-out", "screencap" }));
                if (f != null) return f;
                rawFailed = true;
            }
            var d = Raw(true, 12, new[] { "exec-out", "screencap", "-p" });
            try { return Frame.FromPng(d); } catch (ArgumentException e) { throw new UserError("화면 캡처를 읽을 수 없습니다.", e); }
        }
        static string N(int v) { return v.ToString(Py.Inv); }
        public void Tap(int x, int y) { Shell("input", "tap", N(x), N(y)); }
        public void Swipe(int x, int y, int x2, int y2, int ms) { Raw(true, 12 + ms / 1000, new[] { "shell", "input", "swipe", N(x), N(y), N(x2), N(y2), N(ms) }); }
        public void ClearText() { Shell(new[] { "input", "keyevent", "123" }.Concat(Enumerable.Repeat("67", 64)).ToArray()); }
        public void Text(string s) { if (!Spec.PlainText.IsMatch(s)) throw new UserError("지원하지 않는 문자"); Shell("input", "text", s); }
        public void Back() { Shell("input", "keyevent", "4"); }
        public void Home() { Shell("input", "keyevent", "3"); }

        string CurrentIme() { return Shell("settings", "get", "secure", "default_input_method"); }
        public bool HasKeyboard() { return Shell("ime", "list", "-s", "-a").Split('\n').Any(l => l.Trim() == Ime); }
        public string PrepareUnicode()
        {
            string old = CurrentIme();
            if (!Regex.IsMatch(old, @"^[A-Za-z0-9_.$]+/[A-Za-z0-9_.$]+\z")) throw new UserError("기존 키보드를 확인할 수 없어 바꾸지 않습니다.");
            if (!HasKeyboard()) throw new UserError("한글 입력에는 기기에 ADBKeyBoard가 필요합니다. 도구 → 한글 키보드 설치를 이용하세요.");
            if (old == Ime) return old;
            try { Shell("ime", "enable", Ime); Shell("ime", "set", Ime); if (CurrentIme() != Ime) throw new UserError("ADBKeyBoard 전환 실패"); }
            catch { RestoreIme(old); throw; }
            return old;
        }
        public void RestoreIme(string old)
        {
            if (old == Ime) return;
            Shell("ime", "set", old);
            if (CurrentIme() != old) throw new UserError("기존 키보드로 되돌리지 못했습니다. 안드로이드 설정에서 직접 바꿔 주세요.");
        }
        public void UnicodeText(string s)
        {
            if (CurrentIme() != Ime) throw new UserError("ADBKeyBoard가 활성화되어 있지 않습니다.");
            Shell("am", "broadcast", "-a", "ADB_INPUT_B64", "-p", "com.android.adbkeyboard", "--es", "msg", Convert.ToBase64String(Encoding.UTF8.GetBytes(s)));
        }
        public string InstallKeyboard(string apk) { return Encoding.UTF8.GetString(Raw(true, 90, new[] { "install", "-r", apk })).Trim(); }

        static void Check(string p) { if (!Spec.Package.IsMatch(p ?? "")) throw new UserError("앱 패키지 이름을 확인하세요."); }
        public void CloseApp(string p) { Check(p); Shell("am", "force-stop", p); }
        public void LaunchApp(string p)
        {
            Check(p); string o = Shell("monkey", "-p", p, "-c", "android.intent.category.LAUNCHER", "1");
            if (o.Contains("No activities found") || o.ToLowerInvariant().Contains("monkey aborted")) throw new UserError("앱 실행 실패: " + p);
        }
        public List<string> Packages() { return Shell("pm", "list", "packages", "-3").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("package:")).Select(l => l.Substring(8)).OrderBy(x => x, StringComparer.Ordinal).ToList(); }
        public string ForegroundPackage()
        {
            foreach (var l in Shell("dumpsys", "activity", "activities").Split('\n'))
                if (l.Contains("mResumedActivity") || l.Contains("topResumedActivity")) { var m = Regex.Match(l, @"([A-Za-z]\w*(?:\.[A-Za-z]\w*)+)/"); if (m.Success) return m.Groups[1].Value; }
            throw new UserError("현재 앱을 알아내지 못했습니다. 설치된 앱 목록에서 고르세요.");
        }

        // ── MuMu / 안드로이드 다시 시작 ──
        string Manager(string given)
        {
            string d = Path.GetDirectoryName(exe), up = Path.GetDirectoryName(d) ?? d;
            var c = string.IsNullOrWhiteSpace(given) ? new[] { d, Path.Combine(up, "shell"), Path.Combine(up, "nx_main") }.SelectMany(x => new[] { "mumu-cli.exe", "MuMuManager.exe" }.Select(n => Path.Combine(x, n))) : new[] { given };
            foreach (var p in c) { string n = Path.GetFileName(p).ToLowerInvariant(); if ((n == "mumu-cli.exe" || n == "mumumanager.exe") && File.Exists(p)) return p; }
            throw new UserError("MuMu 관리 도구를 찾을 수 없습니다. mumu-cli.exe 또는 MuMuManager.exe를 지정하세요.");
        }
        static string Cli(string path, params string[] a)
        {
            var r = Proc.Run(path, string.Join(" ", a), 15000);
            if (r.Code != 0) throw new UserError("MuMu 관리 도구 실패: " + (r.Error.Trim() != "" ? r.Error.Trim() : r.Text));
            return r.Text;
        }
        /// <summary>MuMu 관리 도구의 info 응답에서 해당 인스턴스 정보를 꺼냅니다.</summary>
        public static JObj ParseInfo(string text, int index)
        {
            object raw = Json.Parse(text); string key = index.ToString(Py.Inv); var o = raw as JObj; var l = raw as List<object>;
            if (o != null && !o.Has("adb_port") && o.Obj(key) != null) o = o.Obj(key);
            if (l != null) o = l.OfType<JObj>().FirstOrDefault(x => x.Str("index") == key);
            if (o == null || o.Str("index", key) != key) throw new UserError("MuMu 인스턴스 정보를 확인하지 못했습니다.");
            if (o.Bool("error_code")) throw new UserError("MuMu 인스턴스 오류");
            return o;
        }
        static string Endpoint(JObj m) { int p = m["adb_port"] == null ? 0 : m.Int("adb_port"); return p > 0 && p <= 65535 ? "127.0.0.1:" + p : ""; }
        public bool SameDevice(string ep)
        {
            if (ep == "") return false;
            if (Serial == ep || Serial == ep.Replace("127.0.0.1", "localhost")) return true;
            Connect(ep); var other = new Adb(exe, ep);
            try
            {
                string a = Shell("settings", "get", "secure", "android_id"), b = other.Shell("settings", "get", "secure", "android_id");
                string x = Shell("cat", "/proc/sys/kernel/random/boot_id"), y = other.Shell("cat", "/proc/sys/kernel/random/boot_id");
                return a != "" && a != "null" && a == b && Regex.IsMatch(x, @"^[0-9a-fA-F-]{36}\z") && x == y;
            }
            catch (UserError) { return false; }
        }
        public void Restart(JObj a, Control ctl, Action<string> log, bool player)
        {
            var clock = Stopwatch.StartNew(); double limit = a.Dbl("boot_timeout", 120); string original = Serial, path = null; int index = 0;
            if (player)
            {
                path = Manager(a.Str("manager")); index = a.Int("instance"); string i = index.ToString(Py.Inv);
                if (!SameDevice(Endpoint(ParseInfo(Cli(path, "info", "--vmindex", i), index)))) throw new UserError("연결한 기기와 MuMu 인스턴스 번호가 다릅니다. 종료하지 않았습니다.");
                ctl.Checkpoint(); log("MuMu " + index + "번 종료"); Cli(path, "control", "--vmindex", i, "shutdown");
                while (true)
                {
                    ctl.Checkpoint(); var m = ParseInfo(Cli(path, "info", "--vmindex", i), index);
                    if (m["is_process_started"] is bool && !(bool)m["is_process_started"]) break;
                    if (clock.Elapsed.TotalSeconds >= limit) throw new UserError("MuMu 종료 확인 시간 초과");
                    ctl.Wait(.5);
                }
                ctl.Wait(2); ctl.Checkpoint(); log("MuMu " + index + "번 실행"); Cli(path, "control", "--vmindex", i, "launch");
            }
            else { ctl.Checkpoint(); Dev("reboot"); ctl.Wait(3); }
            while (clock.Elapsed.TotalSeconds < limit)
            {
                ctl.Checkpoint();
                try
                {
                    string s = player ? Endpoint(ParseInfo(Cli(path, "info", "--vmindex", index.ToString(Py.Inv)), index)) : original;
                    if (s != "")
                    {
                        if (s.Contains(":")) Connect(s);
                        Serial = s;
                        if (Encoding.UTF8.GetString(Raw(true, 4, new[] { "shell", "getprop", "sys.boot_completed" })).Trim() == "1") { Screenshot(); log("안드로이드 부팅 및 화면 캡처 확인"); return; }
                    }
                }
                catch (UserError) { } // 아직 켜지는 중
                ctl.Wait(1);
            }
            throw new UserError("다시 켜진 기기에 연결하지 못했습니다(시간 초과). 추가 동작 없이 멈춥니다.");
        }
    }
}
