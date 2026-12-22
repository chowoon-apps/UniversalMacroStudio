using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace UMS
{
    static class Program
    {
        static Mutex one;
        public static bool Lock() { bool made; one = new Mutex(true, AppInfo.MutexName, out made); if (made) return true; try { if (one.WaitOne(0)) return true; } catch (AbandonedMutexException) { return true; } one.Dispose(); one = null; return false; }
        public static void Unlock() { if (one == null) return; one.ReleaseMutex(); one.Dispose(); one = null; }

        [STAThread]
        static int Main(string[] a)
        {
            string cmd = a.Length > 0 ? a[0] : "";
            if (cmd == "--parity") { Parity.Run(a[1], a[2]); return 0; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Ui.Init();
            if (cmd == "--self-test") return SelfTest.Run(a[1], a.Length > 2 ? a[2] : null);
            if (cmd == "--self-test-fetch") return SelfTest.Fetch(a[1]);
            if (cmd == "--self-test-update") return SelfTest.Update(a[1], a.Length > 2 ? a[2] : "");
            if (a.Length > 2 && a[2] == "--crash") return 3; // 시험: 켜지자마자 꺼지는 새 버전
            int from = 0; if (cmd == "--updated" && a.Length > 1) int.TryParse(a[1], out from); string report = a.Length > 2 && a[2] == "--report" ? a[3] : null;
            if (!Lock()) { MessageBox.Show("이미 실행 중입니다.", AppInfo.Label); return 1; }
            string data = Path.Combine(AppInfo.Dir, "data");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Record(data, e.Exception); Ui.Error(null, "예상하지 못한 오류", e.Exception.Message + "\n\n자세한 내용은 data 폴더의 error.log에 기록했습니다."); }; AppDomain.CurrentDomain.UnhandledException += (s, e) => Record(data, e.ExceptionObject as Exception);
            try
            {
                Store store; try { store = new Store(data); string t = Path.Combine(data, ".write"); File.WriteAllText(t, ""); File.Delete(t); }
                catch (UnauthorizedAccessException) { MessageBox.Show("이 폴더에는 저장할 수 없습니다.\n\n프로그램을 바탕 화면이나 문서처럼 저장할 수 있는 폴더로 옮긴 뒤 실행하세요.", AppInfo.Label); return 1; }
                using (var f = new MainForm(store))
                {
                    f.Shown += (s, e) => { if (from > 0) Updater.Ready(from); Updater.CleanLater(from); if (report != null) { File.WriteAllText(report, "PASS " + AppInfo.Version); f.Close(); return; } f.AutoStart(); };
                    Application.Run(f);
                }
                return 0;
            }
            finally { Unlock(); }
        }
        static void Record(string dir, Exception e) { try { Directory.CreateDirectory(dir); File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("s") + " " + AppInfo.Version + "\r\n" + e + "\r\n\r\n"); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { } }
    }
}
