using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UMS
{
    static class AppInfo
    {
        public const string Version = "0.21.0", Name = "UniversalMacroStudio", Label = "Universal Macro Studio";
        /// <summary>미리보기 기간에는 GitHub의 Pre-release도 업데이트로 받습니다. 정식판에서 false로 바꿉니다.</summary>
        public const bool Preview = true;
        public static string Title { get { return Label + " " + Version + (Preview ? " (C# 미리보기)" : ""); } }
        public static string Exe { get { return Path.GetFullPath(Application.ExecutablePath); } }
        public static string Dir { get { return Path.GetDirectoryName(Exe); } }
        /// <summary>같은 폴더의 프로그램이 두 번 켜져 같은 data를 동시에 고치는 것을 막습니다.</summary>
        public static string MutexName { get { using (var h = SHA256.Create()) return @"Local\UniversalMacroStudio." + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Dir.ToLowerInvariant())), 0, 8).Replace("-", ""); } }
    }

    sealed class UpdateInfo { public Version Version; public string Tag, Notes, Url, Sha256; public long Size; }

    /// <summary>GitHub 릴리스 업데이트. 사용자가 누를 때만 확인하고 EXE 하나만 바꿉니다. data 폴더는 건드리지 않습니다.</summary>
    static class Updater
    {
        const string Repo = "chowoon-apps/UniversalMacroStudio"; public const string Asset = "UniversalMacroStudio.exe", PageUrl = "https://github.com/" + Repo + "/releases";
        static string Old { get { return AppInfo.Exe + ".old"; } }
        public static string DownloadPath { get { return AppInfo.Exe + ".download"; } }
        static string EventName(int pid) { return @"Local\UniversalMacroStudio.UpdateReady." + pid; }
        static HttpWebRequest Request(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "UniversalMacroStudio-Updater/" + AppInfo.Version; r.Timeout = 20000; r.ReadWriteTimeout = 30000; return r;
        }
        public static UpdateInfo Check() { return Check(new Version(AppInfo.Version)); }
        public static UpdateInfo Check(Version current)
        {
            var r = Request("https://api.github.com/repos/" + Repo + "/releases?per_page=30"); r.Accept = "application/vnd.github+json";
            try { using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return Parse(s.ReadToEnd(), AppInfo.Preview, current); }
            catch (WebException e)
            {
                var h = e.Response as HttpWebResponse; if (h != null && ((int)h.StatusCode == 403 || (int)h.StatusCode == 429)) throw new UserError("GitHub 확인 횟수 제한에 걸렸습니다. 1시간쯤 뒤에 다시 시도하세요.");
                throw new UserError("GitHub에 연결하지 못했습니다. 인터넷 연결을 확인하세요.\n" + e.Message, e);
            }
        }
        /// <summary>릴리스 목록에서 이 EXE가 들어 있는 가장 높은 버전을 고릅니다(같은 저장소의 Python 버전은 건너뜀).</summary>
        public static UpdateInfo Parse(string json, bool preview, Version current = null)
        {
            var l = Json.Parse(json) as List<object>; if (l == null) throw new UserError("업데이트 정보를 읽을 수 없습니다."); UpdateInfo best = null;
            foreach (var d in l.OfType<JObj>())
            {
                if (d.Bool("draft") || (d.Bool("prerelease") && !preview)) continue; var m = Regex.Match(d.Str("tag_name"), @"^v(\d{1,4})\.(\d{1,4})\.(\d{1,4})\z"); if (!m.Success) continue;
                var a = (d.Arr("assets") ?? new List<object>()).OfType<JObj>().FirstOrDefault(x => x.Str("name") == Asset); if (a == null) continue; var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)); if (best != null && best.Version >= v) continue;
                string body = d.Str("body"), dg = a.Str("digest"); var h = Regex.Matches(body, @"^SHA256:\s*([0-9a-fA-F]{64})\s*$", RegexOptions.Multiline);
                best = new UpdateInfo { Version = v, Tag = d.Str("tag_name"), Notes = Regex.Replace(body, @"^SHA256:.*$", "", RegexOptions.Multiline).Trim(), Url = a.Str("browser_download_url"), Size = a.Has("size") ? (long)a.Dbl("size") : 0, Sha256 = h.Count == 1 ? h[0].Groups[1].Value.ToLowerInvariant() : null };
                if (dg.StartsWith("sha256:") && best.Sha256 != null && dg.Substring(7).ToLowerInvariant() != best.Sha256) best.Sha256 = null;
            }
            if (best == null || best.Version <= (current ?? new Version(AppInfo.Version))) return null;
            if (!best.Url.StartsWith("https://github.com/" + Repo + "/releases/download/" + best.Tag + "/", StringComparison.Ordinal)) throw new UserError("허용되지 않은 다운로드 주소라 업데이트하지 않습니다.");
            if (best.Sha256 == null) throw new UserError("릴리스의 SHA256 확인 값이 없거나 서로 달라 업데이트하지 않습니다."); if (best.Size <= 0 || best.Size > 100L << 20) throw new UserError("릴리스 파일 크기 정보가 올바르지 않습니다."); return best;
        }
        public static void Download(UpdateInfo u, string to)
        {
            try
            {
                using (var a = Request(u.Url).GetResponse()) using (var i = a.GetResponseStream()) using (var o = new FileStream(to, FileMode.Create)) { var b = new byte[81920]; int n; long t = 0; while ((n = i.Read(b, 0, b.Length)) > 0) { t += n; if (t > u.Size) throw new UserError("받은 파일 크기가 릴리스 정보와 다릅니다."); o.Write(b, 0, n); } }
                Verify(to, u);
            }
            catch (WebException e) { Delete(to); throw new UserError("새 버전을 받지 못했습니다: " + e.Message, e); }
            catch { Delete(to); throw; }
        }
        public static void Verify(string file, UpdateInfo u)
        {
            if (new FileInfo(file).Length != u.Size) throw new UserError("받은 파일 크기가 릴리스 정보와 다릅니다."); using (var f = File.OpenRead(file)) using (var h = SHA256.Create()) if (BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant() != u.Sha256) throw new UserError("받은 파일이 손상되었거나 바뀌었습니다(SHA256 불일치).");
            AssemblyName n; try { n = AssemblyName.GetAssemblyName(file); } catch (BadImageFormatException) { throw new UserError("받은 파일이 프로그램이 아닙니다."); } if (n.Name != AppInfo.Name || new Version(n.Version.Major, n.Version.Minor, n.Version.Build) != u.Version) throw new UserError("받은 프로그램의 이름이나 버전이 릴리스와 다릅니다.");
        }
        /// <summary>실행 중인 EXE를 .old로 옮기고 새 EXE를 놓은 뒤 실행합니다. 시작 신호가 없으면 되돌리고 UserError.</summary>
        public static void Swap(string fresh, string extra = "", int seconds = 40)
        {
            string exe = AppInfo.Exe; int pid = Process.GetCurrentProcess().Id; Delete(Old); File.Move(exe, Old); try { File.Move(fresh, exe); } catch { File.Move(Old, exe); throw; }
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(pid)))
            {
                Process p; try { p = Process.Start(new ProcessStartInfo(exe, ("--updated " + pid + " " + extra).Trim()) { UseShellExecute = false, WorkingDirectory = AppInfo.Dir }); } catch (System.ComponentModel.Win32Exception e) { Back(); throw new UserError("새 버전을 실행하지 못해 이전 버전으로 되돌렸습니다: " + e.Message, e); }
                var w = Stopwatch.StartNew();
                while (w.Elapsed.TotalSeconds < seconds) { if (ready.WaitOne(200)) return; if (p.HasExited) { Back(); throw new UserError("새 버전이 바로 꺼져 이전 버전으로 되돌렸습니다."); } }
                try { p.Kill(); p.WaitForExit(5000); } catch (InvalidOperationException) { } Back(); throw new UserError("새 버전이 " + seconds + "초 안에 시작되지 않아 이전 버전으로 되돌렸습니다.");
            }
        }
        static void Back() { for (int i = 0; i < 40; i++) try { File.Delete(AppInfo.Exe); File.Move(Old, AppInfo.Exe); return; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Thread.Sleep(250); } }
        public static void Ready(int pid) { EventWaitHandle h; if (EventWaitHandle.TryOpenExisting(EventName(pid), out h)) using (h) h.Set(); }
        public static void CleanLater(int pid) { Task.Run(() => { if (pid > 0) try { Process.GetProcessById(pid).WaitForExit(20000); } catch (ArgumentException) { } for (int i = 0; i < 20 && (File.Exists(Old) || File.Exists(DownloadPath)); i++) { Delete(Old); Delete(DownloadPath); Thread.Sleep(300); } }); }
        static void Delete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } }
    }

    static class UpdateUi
    {
        public static void Check(MainForm f)
        {
            f.UseWaitCursor = true; f.Log("업데이트를 확인합니다.");
            Task.Run(() => Updater.Check()).ContinueWith(t => f.Post(() =>
            {
                f.UseWaitCursor = false; if (t.IsFaulted) { Ui.Error(f, "업데이트 확인", MainForm.Why(t.Exception)); return; } var u = t.Result; if (u == null) { Ui.Info(f, "업데이트 확인", "최신 버전입니다. (현재 " + AppInfo.Version + ")"); return; }
                string n = u.Notes.Length > 1200 ? u.Notes.Substring(0, 1200) + "…" : u.Notes; if (f.Busy || !Ui.Ask(f, "업데이트", "새 버전 " + u.Version + "이 있습니다. (현재 " + AppInfo.Version + ")\n\n" + n + "\n\n지금 업데이트할까요?\n프로젝트와 이미지, 진행 기록은 그대로 유지되고 프로그램이 다시 시작됩니다.")) return;
                f.UseWaitCursor = true; f.Enabled = false; f.Log("새 버전을 받는 중입니다.");
                Task.Run(() => Updater.Download(u, Updater.DownloadPath)).ContinueWith(d => f.Post(() =>
                {
                    f.UseWaitCursor = false; f.Enabled = true; if (d.IsFaulted) { Ui.Error(f, "업데이트", MainForm.Why(d.Exception)); return; }
                    try { f.Persist(); Program.Unlock(); Updater.Swap(Updater.DownloadPath); f.Close(); }
                    catch (Exception e) when (e is UserError || e is IOException || e is UnauthorizedAccessException) { Program.Lock(); Ui.Error(f, "업데이트", e.Message); }
                }));
            }));
        }
    }
}
