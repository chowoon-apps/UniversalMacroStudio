using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UMS
{
    /// <summary>화면에서 읽지 못함(다시 시도할 수 있는 실패).</summary>
    public sealed class Unreadable : Exception { public Unreadable(string m) : base(m) { } }

    /// <summary>PC에 설치된 Tesseract로 글자를 읽습니다. 화면을 누르거나 값을 입력하지 않습니다.</summary>
    public static class Ocr
    {
        public static readonly string[] Modes = { "숫자만", "문자만", "문자와 숫자" };

        public static void Validate(JObj a, int[] size)
        {
            var r = a["ocr_region"] as List<object>;
            if (r == null || r.Count != 4 || r.Any(v => !(v is long))) throw new UserError("인식 영역을 지정하세요.");
            var q = Py.Ints(r);
            if (size == null || !(0 <= q[0] && q[0] < q[2] && q[2] < size[0] && 0 <= q[1] && q[1] < q[3] && q[3] < size[1])) throw new UserError("인식 영역이 화면 밖이거나 너무 작습니다.");
            if (!Modes.Contains(a.Str("ocr_mode"))) throw new UserError("인식 종류 오류");
            string n = a["name"] as string;
            if (string.IsNullOrWhiteSpace(n) || n != n.Trim() || n.StartsWith("$") || n == "현재항목") throw new UserError("저장할 값 이름을 지정하세요 (현재항목 제외).");
            if (!(a["digits"] is long) || a.Int("digits") < 0 || a.Int("digits") > 64) throw new UserError("자릿수는 0~64");
            if (!(a["attempts"] is long) || a.Int("attempts") < 1 || a.Int("attempts") > 5) throw new UserError("최대 시도 횟수는 1~5");
            double c = a.Dbl("confidence", 80); if (!(c >= 0 && c <= 100)) throw new UserError("최소 인식 신뢰도는 0~100%");
            string l = a.Str("ocr_language", "한글+영문"); if (l != "한글+영문" && l != "영문") throw new UserError("인식 언어 오류");
            string f = a.Str("on_failure", "정지"); if (f != "정지" && f != "건너뛰기") throw new UserError("인식 실패 처리 오류");
        }

        public static string FindExe()
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).ToList();
            foreach (var v in new[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)", "LOCALAPPDATA" })
            {
                string b = Environment.GetEnvironmentVariable(v); if (string.IsNullOrEmpty(b)) continue;
                dirs.Add(Path.Combine(b, "Tesseract-OCR")); dirs.Add(Path.Combine(b, "Programs", "Tesseract-OCR"));
            }
            foreach (var d in dirs)
                foreach (var n in new[] { "tesseract.exe", "tesseract" })
                    try { string p = Path.Combine(d.Trim('"'), n); if (File.Exists(p)) return p; } catch (ArgumentException) { }
            return null;
        }
        static string Exe()
        {
            string p = FindExe();
            if (p == null) throw new UserError("문자 인식에는 Tesseract OCR 설치가 필요합니다. 도구 → OCR 준비 상태에서 설치 방법을 확인하세요.");
            return p;
        }

        static readonly Regex NumberForm = new Regex(@"^-?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?\z");
        public static string Normalize(string raw, string mode, int digits)
        {
            raw = raw.Normalize(NormalizationForm.FormKC).Trim();
            if (mode == "숫자만")
            {
                raw = Regex.Replace(raw, @"\s+", "");
                if (!NumberForm.IsMatch(raw)) throw new Unreadable("숫자 형식 불일치");
                raw = raw.Replace(",", ""); // 앞자리 0은 그대로 둠
                if (digits > 0 && !Regex.IsMatch(raw, @"^[0-9]{" + digits + @"}\z")) throw new Unreadable(digits + "자리 숫자 불일치");
            }
            else if (mode == "문자만") { if (!raw.Any(char.IsLetter) || raw.Any(char.IsDigit)) throw new Unreadable("문자 조건 불일치"); }
            else if (!raw.Any(char.IsLetterOrDigit)) throw new Unreadable("빈 인식 결과");
            if (raw.Length > 256) throw new Unreadable("인식 결과가 너무 깁니다.");
            return raw;
        }

        static Frame Prepare(Frame im, int[] r)
        {
            var c = im.Crop(r[0], r[1], r[2], r[3]); int w = c.W, h = c.H; var g = Resample.Gray(c);
            int lo = g.Min(), hi = g.Max();
            if (hi > lo) { double s = 255.0 / (hi - lo); for (int i = 0; i < g.Length; i++) g[i] = (byte)Math.Max(0, Math.Min(255, (int)(g[i] * s - lo * s))); }
            int k = Math.Max(1, Math.Min(4, 80 / Math.Max(1, h)));
            if (k > 1) { g = Resample.Run(g, w, h, 1, w * k, h * k, Resample.Kind.Lanczos); w *= k; h *= k; }
            if (Resample.Run(g, w, h, 1, 1, 1, Resample.Kind.Bicubic)[0] < 115) for (int i = 0; i < g.Length; i++) g[i] = (byte)(255 - g[i]); // 어두운 배경은 반전
            const int m = 12; var f = Frame.Solid(w + 2 * m, h + 2 * m, System.Drawing.Color.White);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int p = ((y + m) * f.W + x + m) * 3; f.Px[p] = f.Px[p + 1] = f.Px[p + 2] = g[y * w + x]; }
            return f;
        }

        static string Run(Frame im, string args, int seconds, Action checkpoint)
        {
            string dir = Path.Combine(Path.GetTempPath(), "ums-ocr-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                string png = Path.Combine(dir, "region.png"); File.WriteAllBytes(png, im.ToPng());
                var r = Proc.Run(Exe(), "\"" + png + "\" stdout " + args, seconds * 1000, checkpoint);
                if (r.TimedOut) throw new Unreadable("OCR 시간 초과");
                if (r.Code != 0) throw new UserError("OCR 실행 실패 (설치 및 언어 데이터 확인): " + r.Error.Substring(0, Math.Min(300, r.Error.Length)));
                return r.Text;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        public static string Read(Frame im, JObj a, Action checkpoint, out double score)
        {
            Validate(a, new[] { im.W, im.H }); string mode = a.Str("ocr_mode");
            string lang = mode == "숫자만" || a.Str("ocr_language", "한글+영문") == "영문" ? "eng" : "kor+eng";
            string text = Run(Prepare(im, Py.Ints(a["ocr_region"])), "-l " + lang + " --psm 7 " + (mode == "숫자만" ? "-c tessedit_char_whitelist=0123456789,.- " : "") + "tsv", 12, checkpoint);
            var words = new List<string>(); score = 100;
            foreach (var line in text.Split('\n').Skip(1))
            {
                var c = line.TrimEnd('\r').Split('\t'); double s;
                if (c.Length < 12 || c[11].Trim() == "" || !double.TryParse(c[10], System.Globalization.NumberStyles.Float, Py.Inv, out s) || s < 0) continue;
                words.Add(c[11].Trim()); score = Math.Min(score, s);
            }
            if (words.Count == 0) throw new Unreadable("문자·숫자를 찾지 못했습니다.");
            if (score < a.Dbl("confidence", 80)) throw new Unreadable("신뢰도 부족 (" + score.ToString("0.0", Py.Inv) + "%)");
            return Normalize(string.Join(" ", words), mode, a.Int("digits"));
        }

        /// <summary>그림에서 여러 줄을 읽어 목록으로 만듭니다. colon이면 콜론 앞 코드만 가져옵니다.</summary>
        public static List<string> ReadLines(Frame im, bool colon, Action checkpoint) { return Extract(Run(im, "-l kor+eng --psm 6", 90, checkpoint), colon); }
        public static List<string> Extract(string text, bool colon)
        {
            var o = new List<string>();
            foreach (var l in text.Replace("\r", "").Split('\n'))
            {
                string s = l.Trim();
                if (colon) { s = s.Replace('：', ':'); int i = s.IndexOf(':'); if (i < 0) continue; s = s.Substring(0, i).Trim().Replace(" ", ""); }
                if (s != "" && !o.Contains(s)) o.Add(s);
            }
            return o;
        }
    }

    public sealed class ProcResult { public int Code; public byte[] Data; public string Error; public bool TimedOut; public string Text { get { return Encoding.UTF8.GetString(Data).Trim(); } } }

    public static class Proc
    {
        /// <summary>창 없이 실행하고 출력을 모읍니다. checkpoint가 예외를 내면(정지) 바로 끝냅니다.</summary>
        public static ProcResult Run(string exe, string args, int timeoutMs, Action checkpoint = null)
        {
            var info = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(info))
            using (var ms = new MemoryStream())
            {
                var o = p.StandardOutput.BaseStream.CopyToAsync(ms); var e = p.StandardError.ReadToEndAsync(); var w = Stopwatch.StartNew(); bool timeout = false;
                try
                {
                    while (!p.WaitForExit(checkpoint == null ? timeoutMs : 60))
                    {
                        if (checkpoint != null) checkpoint();
                        if (w.ElapsedMilliseconds >= timeoutMs) { timeout = true; break; }
                    }
                }
                finally { if (!p.HasExited) try { p.Kill(); } catch (Exception) { } }
                // adb가 백그라운드 서버를 남기면 출력 통로가 계속 열려 있을 수 있어 오래 기다리지 않음
                o.Wait(timeout ? 500 : 5000); e.Wait(500);
                return new ProcResult { Code = timeout ? -1 : p.ExitCode, Data = ms.ToArray(), Error = e.IsCompleted ? e.Result : "", TimedOut = timeout };
            }
        }
        public static string Quote(string s) { return s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? s : "\"" + s.Replace("\"", "\\\"") + "\""; }
    }
}
