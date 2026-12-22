using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UMS
{
    /// <summary>명령어 정의, 기본값, 설정 검사. 내부 이름과 저장 형식은 Python 0.15와 같습니다.</summary>
    public static class Spec
    {
        public static readonly string[][] Catalog =
        {
            new[]{"터치","click","좌표 클릭"}, new[]{"터치","double","더블 클릭"}, new[]{"터치","hold","길게 누르기"}, new[]{"터치","swipe","스와이프"},
            new[]{"입력","text","문자 입력"}, new[]{"입력","clear","문자 지우기"}, new[]{"입력","back","뒤로 가기"}, new[]{"입력","home","홈 화면"},
            new[]{"이미지·문자 인식","image_click","이미지 클릭"}, new[]{"이미지·문자 인식","image_wait","이미지 대기"}, new[]{"이미지·문자 인식","image_gone","이미지 사라짐 대기"}, new[]{"이미지·문자 인식","ocr","문자·숫자 인식"},
            new[]{"흐름","wait","시간 대기"}, new[]{"흐름","image_branch","이미지 조건 분기"}, new[]{"흐름","if","값 비교 분기"}, new[]{"흐름","call_group","그룹 호출"}, new[]{"흐름","goto","단계 이동"}, new[]{"흐름","call","다른 매크로 실행"}, new[]{"흐름","stop","작업 종료"},
            new[]{"값·기록","set","값 저장"}, new[]{"값·기록","record","결과 기록"}, new[]{"값·기록","result","결과 이미지 분기"},
            new[]{"앱·앱플레이어","app_launch","앱 실행"}, new[]{"앱·앱플레이어","app_close","앱 종료"}, new[]{"앱·앱플레이어","app_restart","앱 재시작 / 복구"}, new[]{"앱·앱플레이어","android_reboot","안드로이드 재부팅"}, new[]{"앱·앱플레이어","player_restart","앱플레이어 재실행"},
        };
        public static readonly Dictionary<string, string> Labels = Catalog.ToDictionary(c => c[1], c => c[2]);

        public static readonly Dictionary<string, string> Fields = new Dictionary<string, string>
        {
            {"x","X 좌표"},{"y","Y 좌표"},{"x2","끝 X 좌표"},{"y2","끝 Y 좌표"},{"rx","가로 범위 (±px)"},{"ry","세로 범위 (±px)"},{"delay","동작 후 대기 (초)"},{"ms","누르는 시간 (초)"},
            {"value","입력 내용 / 값"},{"clear","기존 문자 지우기"},{"seconds","대기 시간 (초)"},{"image","등록 이미지"},{"timeout","최대 검색 시간 (초)"},{"yes","조건이 맞으면"},{"no","조건이 아니면"},
            {"name","저장할 값 이름"},{"left","비교할 값"},{"right","기준 값"},{"compare","비교 방식"},{"step","이동 단계"},{"target","완료 후 실행 그룹"},{"package","앱 (패키지 이름)"},{"restart_delay","앱 종료 후 대기 (초)"},
            {"manager","MuMu 관리 도구 (자동: 빈칸)"},{"instance","MuMu 인스턴스 번호"},{"boot_timeout","최대 부팅 대기 (초)"},{"ocr_mode","인식 종류"},{"ocr_language","언어"},{"digits","숫자 자릿수 (0: 제한 없음)"},
            {"confidence","최소 신뢰도 (%)"},{"attempts","최대 시도 횟수"},{"on_failure","인식 실패 시"},{"random_inside","이미지 안에서 무작위 위치 클릭"},{"path","매크로 파일"},{"repeat","실행 횟수"},{"on_error","오류 발생 시"},
        };

        public static readonly Dictionary<string, string> Help = new Dictionary<string, string>
        {
            {"click","화면에서 고른 위치를 누릅니다. 범위를 0으로 두면 항상 같은 자리, 숫자를 넣으면 그 안에서 무작위로 누릅니다."},
            {"double","고른 위치를 빠르게 두 번 누릅니다."},{"hold","고른 위치를 정한 시간만큼 누르고 있습니다."},
            {"swipe","시작점에서 끝점으로 밉니다. 화면에서 한 번에 끌거나, 두 곳을 차례로 누르면 됩니다."},
            {"text","입력칸이 열린 상태에서 글자를 넣습니다. 한글은 기기에 ADBKeyBoard가 필요합니다."},{"clear","열려 있는 입력칸의 글자를 지웁니다."},
            {"wait","정한 시간만큼 기다립니다."},{"back","안드로이드 뒤로 가기를 누릅니다."},{"home","안드로이드 홈 화면으로 나갑니다."},
            {"image_click","등록한 이미지를 화면에서 찾아 누릅니다. 무작위 클릭을 끄면 이미지 가운데를 누릅니다. 제한 시간 안에 못 찾으면 멈춥니다."},
            {"image_wait","등록한 이미지가 나타날 때까지 기다립니다. 제한 시간 안에 없으면 멈춥니다."},{"image_gone","등록한 이미지가 사라질 때까지 기다립니다."},
            {"image_branch","이미지가 보이면 한쪽, 안 보이면 다른 쪽 그룹을 실행합니다. 그룹이 끝나면 다음 명령어로 돌아옵니다."},
            {"set","값에 이름을 붙여 저장합니다. 다른 명령어에서 골라 쓸 수 있습니다."},{"if","저장한 값과 기준을 비교해 다른 그룹을 실행합니다. 크기 비교는 숫자만 됩니다."},
            {"goto","지정한 번호의 명령어로 이동합니다. 앞 번호로 가면 반복되며 최대 실행 시간까지 계속될 수 있습니다."},{"result","예전 쿠폰 매크로의 성공·중복·무효 판정입니다."},
            {"record","목록 반복에서 지금 항목의 결과로 남길 말을 정합니다. 예: 성공, 중복, 실패"},{"stop","매크로를 여기서 끝냅니다."},{"call_group","고른 그룹을 실행하고 다음 명령어로 돌아옵니다."},
            {"call","저장해 둔 다른 매크로 파일을 실행하고 돌아옵니다. 최대 5단계까지 이어 부를 수 있습니다."},
            {"app_launch","고른 앱을 실행합니다."},{"app_close","고른 앱을 종료합니다. 앱 데이터는 지우지 않습니다."},{"app_restart","앱을 종료했다가 다시 실행합니다."},
            {"android_reboot","연결된 안드로이드를 다시 시작하고, 켜지면 고른 앱을 실행합니다."},{"player_restart","MuMu 앱플레이어를 껐다 켭니다. 지금 연결된 기기와 인스턴스 번호가 같을 때만 동작합니다."},
            {"ocr","화면의 글자나 숫자를 읽어 이름을 붙여 저장합니다. PC에 Tesseract OCR이 필요합니다."},
        };

        public static readonly string[][] Compare = { new[]{"==","같다"}, new[]{"!=","같지 않다"}, new[]{">","초과 (크다)"}, new[]{"<","미만 (작다)"}, new[]{">=","이상 (크거나 같다)"}, new[]{"<=","이하 (작거나 같다)"}, new[]{"contains","포함한다"}, new[]{"not_contains","포함하지 않는다"} };

        public static JObj Defaults(string op)
        {
            switch (op)
            {
                case "click": case "double": return JObj.Of("x", 0, "y", 0, "delay", 0, "rx", 0, "ry", 0);
                case "hold": return JObj.Of("x", 0, "y", 0, "ms", 700, "delay", 0, "rx", 0, "ry", 0);
                case "swipe": return JObj.Of("x", 0, "y", 0, "x2", 0, "y2", 0, "ms", 350, "delay", 0);
                case "text": return JObj.Of("value", "$현재항목", "clear", true);
                case "wait": return JObj.Of("seconds", 1.0);
                case "image_click": return JObj.Of("image", "", "timeout", 5.0, "random_inside", true);
                case "image_wait": case "image_gone": return JObj.Of("image", "", "timeout", 5.0);
                case "image_branch": return JObj.Of("image", "", "timeout", 3.0, "yes", "next", "no", "next");
                case "set": return JObj.Of("name", "값", "value", "");
                case "if": return JObj.Of("left", "$값", "compare", "==", "right", "", "yes", "next", "no", "next");
                case "goto": return JObj.Of("step", 1);
                case "result": return JObj.Of("cases", new List<object>(), "timeout", 5.0, "delay", 0.7);
                case "record": return JObj.Of("value", "완료");
                case "call_group": return JObj.Of("target", "next");
                case "app_restart": return JObj.Of("package", "", "restart_delay", 3.0, "seconds", 5.0, "target", "next");
                case "app_launch": return JObj.Of("package", "", "seconds", 15.0, "target", "next");
                case "app_close": return JObj.Of("package", "", "target", "next");
                case "player_restart": return JObj.Of("manager", "", "instance", 0, "boot_timeout", 120.0, "package", "", "seconds", 15.0, "target", "next");
                case "android_reboot": return JObj.Of("boot_timeout", 120.0, "package", "", "seconds", 15.0, "target", "next");
                case "ocr": return JObj.Of("name", "인식값", "ocr_mode", "숫자만", "ocr_language", "한글+영문", "digits", 0, "confidence", 80.0, "attempts", 3, "on_failure", "정지", "ocr_region", null);
                case "call": return JObj.Of("path", "", "repeat", 1, "on_error", "중지");
                default: return new JObj();
            }
        }

        public static readonly Regex Package = new Regex(@"^[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+\z");
        public static readonly Regex PlainText = new Regex(@"^[A-Za-z0-9_-]{1,64}\z");

        public static JObj Blank(string name = "새 매크로")
        {
            return JObj.Of("name", name, "size", null, "steps", new List<object>(), "images", new JObj(), "list_mode", false, "items", "", "limit", 1800,
                "groups", new JObj(), "project_id", Guid.NewGuid().ToString("N"), "finish_mode", "아무것도 하지 않음", "finish_package", "");
        }
        public static List<JObj> Steps(JObj doc) { var l = doc.Arr("steps"); return l == null ? new List<JObj>() : l.Cast<JObj>().ToList(); }
        public static JObj Args(JObj step) { return step.Obj("args") ?? new JObj(); }
        public static string Group(JObj step) { var g = step["group"] as string; return string.IsNullOrEmpty(g) ? null : g; }
        public static JObj Groups(JObj doc) { return doc.Obj("groups") ?? new JObj(); }
        public static bool BranchOnly(JObj doc, string g) { var m = g == null ? null : Groups(doc).Obj(g); return m != null && m.Bool("branch_only"); }
        public static string TitleOf(JObj s) { var t = s["title"] as string; return string.IsNullOrEmpty(t) ? Labels[s.Str("op")] : t; }
        public static bool IsNext(object v) { return v is string && (string)v == "next"; }
        public static string GroupRef(object v) { var s = v as string; return s != null && s.StartsWith("group:", StringComparison.Ordinal) ? s.Substring(6) : null; }
        public static string[] TargetKeys(string op)
        {
            switch (op)
            {
                case "if": case "image_branch": return new[] { "yes", "no" };
                case "goto": return new[] { "step" };
                case "call_group": case "app_restart": case "app_launch": case "app_close": case "player_restart": case "android_reboot": return new[] { "target" };
                default: return new string[0];
            }
        }

        static decimal Number(string s)
        {
            decimal d;
            if (decimal.TryParse(s.Replace(",", "").Trim(), NumberStyles.Float, Py.Inv, out d)) return d;
            throw new UserError("숫자 비교에는 숫자 값이 필요합니다.");
        }
        public static bool CompareValues(string l, string r, string cmp)
        {
            switch (cmp)
            {
                case "==": return l == r;
                case "!=": return l != r;
                case "contains": return l.Contains(r);
                case "not_contains": return !l.Contains(r);
                case ">": return Number(l) > Number(r);
                case "<": return Number(l) < Number(r);
                case ">=": return Number(l) >= Number(r);
                case "<=": return Number(l) <= Number(r);
                default: throw new UserError("비교 방식 오류");
            }
        }

        /// <summary>클릭 허용 범위 [왼쪽, 위, 오른쪽, 아래]. 고정 클릭이면 null.</summary>
        public static int[] ClickRegion(JObj a, int w, int h)
        {
            int x = a.Int("x"), y = a.Int("y"), rx = a.Int("rx"), ry = a.Int("ry");
            if (rx < 0 || ry < 0) throw new UserError("범위는 0 이상이어야 합니다.");
            if (x < 0 || x >= w || y < 0 || y >= h) throw new UserError("화면 밖 좌표");
            if (!a.Has("rx") && !a.Has("ry")) return Py.Ints(a["region"]);
            if (x - rx < 0 || y - ry < 0 || x + rx >= w || y + ry >= h) throw new UserError("클릭 범위가 화면 밖입니다.");
            return rx != 0 || ry != 0 ? new[] { x - rx, y - ry, x + rx, y + ry } : null;
        }

        public static int[] Size(JObj doc)
        {
            var s = Py.Ints(doc["size"]);
            return s != null && s.Length == 2 ? s : null;
        }

        /// <summary>기기에 접근하지 않는 설정 검사. 문제가 있으면 UserError.</summary>
        public static void Validate(JObj doc)
        {
            var steps = Steps(doc); var groups = Groups(doc);
            string fm = doc.Str("finish_mode");
            if ((fm == "게임 종료" || fm == "게임 재실행") && !Package.IsMatch(doc.Str("finish_package"))) throw new UserError("완료 후 동작의 게임 패키지를 지정하세요.");
            foreach (var g in groups.Keys) Organize.CheckContiguous(steps, g);
            Action<object> target = v =>
            {
                if (IsNext(v)) return;
                string g = GroupRef(v);
                if (g != null) { if (!groups.Has(g)) throw new UserError("연결된 그룹이 없습니다."); }
                else { int n = Py.Int(v); if (n < 1 || n > steps.Count) throw new UserError("이동 단계가 없습니다."); }
            };
            for (int i = 0; i < steps.Count; i++)
            {
                try
                {
                    var s = steps[i]; string op = s.Str("op"); var a = Args(s);
                    if (!Labels.ContainsKey(op)) throw new UserError("지원하지 않는 명령");
                    if (s.Bool("todo") && s.Bool("enabled", true)) throw new UserError("아직 설정하지 않은 명령어입니다. 두 번 눌러 설정하거나, 쓰지 않으면 체크를 끄세요.");
                    if (s.Bool("todo")) continue;
                    if (Group(s) != null && !groups.Has(Group(s))) throw new UserError("그룹 정보 없음");
                    if (op.StartsWith("image_") && (doc.Obj("images") == null || !doc.Obj("images").Has(a.Str("image")))) throw new UserError("등록 이미지 없음");
                    foreach (var k in new[] { "seconds", "delay", "timeout", "restart_delay", "boot_timeout" })
                        if (a.Has(k)) { double t = a.Dbl(k); if (!(t >= 0 && t <= 600)) throw new UserError("시간은 0~600초"); }
                    if (a.Has("ms")) { double t = a.Dbl("ms"); if (!(t >= 1 && t <= 60000)) throw new UserError("누르는 시간은 0.001~60초"); }
                    foreach (var k in TargetKeys(op)) target(a.Has(k) ? a[k] : "next");
                    if (op == "ocr") Ocr.Validate(a, Size(doc));
                    if (op == "set" && a.Str("name").Trim() == "") throw new UserError("저장할 값 이름 필요");
                    string pk = a.Str("package");
                    if ((op == "app_restart" || op == "app_launch" || op == "app_close" || ((op == "player_restart" || op == "android_reboot") && pk != "")) && !Package.IsMatch(pk)) throw new UserError("앱 패키지 이름 오류");
                    if (op == "player_restart") { int n; if (!int.TryParse(a.Str("instance", "0"), NumberStyles.None, Py.Inv, out n) || n > 999) throw new UserError("MuMu 인스턴스 번호 오류"); }
                    if (op == "player_restart" || op == "android_reboot") { double t = a.Dbl("boot_timeout", 120); if (t < 5 || t > 600) throw new UserError("부팅 대기 시간은 5~600초"); }
                }
                catch (Exception e) when (e is UserError || e is OverflowException) { throw new UserError((i + 1) + "단계: " + e.Message, e); }
            }
            var graph = groups.Keys.ToDictionary(g => g, g => new HashSet<string>());
            foreach (var s in steps)
            {
                string g = Group(s); if (g == null || !graph.ContainsKey(g)) continue;
                foreach (var k in new[] { "yes", "no", "target" }) { string t = GroupRef(Args(s)[k]); if (t != null) graph[g].Add(t); }
            }
            var done = new HashSet<string>();
            Action<string, HashSet<string>> visit = null;
            visit = (g, path) =>
            {
                if (path.Contains(g)) throw new UserError("순환 그룹 호출: " + groups.Obj(g).Str("name"));
                if (done.Contains(g) || !graph.ContainsKey(g)) return;
                path.Add(g); foreach (var c in graph[g]) visit(c, path); path.Remove(g); done.Add(g);
            };
            foreach (var g in graph.Keys) visit(g, new HashSet<string>());
        }

        public static HashSet<string> UsedImages(JObj doc) { return new HashSet<string>(Steps(doc).Select(s => Args(s)["image"] as string).Where(x => x != null)); }

        public static List<string> Lines(string text)
        {
            var r = new List<string>(); var seen = new HashSet<string>();
            foreach (var l in Regex.Split(text ?? "", "\r\n|\r|\n")) { var t = l.Trim(); if (t != "" && seen.Add(t)) r.Add(t); }
            return r;
        }

        /// <summary>목록 진행 기록의 열쇠. Python 버전과 같은 값이라 기존 기록을 그대로 이어 씁니다.</summary>
        public static string JournalKey(JObj doc, string serial, List<string> items)
        {
            var l = new List<object>();
            if (doc["project_id"] is string && (string)doc["project_id"] != "") { l.Add(doc["project_id"]); l.Add(serial); }
            else { l.Add(doc["name"]); l.Add(serial); l.Add(items.Cast<object>().ToList()); }
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Write(l, false))).Select(b => b.ToString("x2")));
        }

        /// <summary>실행 전 화면 없이 보여 줄 한 줄 요약.</summary>
        public static string Summary(JObj s, JObj doc)
        {
            var a = Args(s); string op = s.Str("op");
            Func<object, string> dest = v => { if (v == null || IsNext(v)) return "다음"; string g = GroupRef(v); if (g != null) { var m = Groups(doc).Obj(g); return m == null ? "(없는 그룹)" : m.Str("name"); } return Py.Str(v) + "번"; };
            Func<string, string> val = k => { var v = a.Str(k); return v.StartsWith("$") ? "[" + v.Substring(1) + "]" : v; };
            Func<string, string> sec = k => a.Dbl(k).ToString("0.###", Py.Inv) + "초";
            try
            {
                switch (op)
                {
                    case "click": case "double": return a.Int("x") + ", " + a.Int("y") + (a.Int("rx") + a.Int("ry") > 0 ? " ±" + a.Int("rx") + "·" + a.Int("ry") : "");
                    case "hold": return a.Int("x") + ", " + a.Int("y") + " · " + (a.Dbl("ms", 700) / 1000).ToString("0.###", Py.Inv) + "초";
                    case "swipe": return a.Int("x") + ", " + a.Int("y") + " → " + a.Int("x2") + ", " + a.Int("y2");
                    case "text": case "record": return val("value");
                    case "wait": return sec("seconds");
                    case "image_click": case "image_wait": case "image_gone": return a.Str("image") + " · 최대 " + sec("timeout");
                    case "image_branch": return a.Str("image") + " · 있으면 " + dest(a["yes"]) + " / 없으면 " + dest(a["no"]);
                    case "set": return a.Str("name") + " = " + val("value");
                    case "if": return val("left") + " " + a.Str("compare") + " " + val("right") + " · 맞으면 " + dest(a["yes"]) + " / 아니면 " + dest(a["no"]);
                    case "goto": return a.Str("step") + "번으로";
                    case "call_group": return dest(a["target"]);
                    case "ocr": return a.Str("name") + "에 저장 · " + a.Str("ocr_mode");
                    case "call": return System.IO.Path.GetFileName(a.Str("path")) + " × " + a.Str("repeat", "1");
                    case "app_launch": case "app_close": case "app_restart": case "android_reboot": return a.Str("package");
                    case "player_restart": return a.Str("instance", "0") + "번 인스턴스";
                }
            }
            catch (Exception) { return "(설정 확인 필요)"; }
            return "";
        }
    }
}
