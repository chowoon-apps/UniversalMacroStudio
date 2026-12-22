using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UMS
{
    /// <summary>목록 반복의 진행 기록. 처리 중에 꺼진 항목은 몰래 다시 실행하지 않습니다.</summary>
    public sealed class Journal
    {
        readonly string path; readonly object gate = new object();
        public Journal(string path) { this.path = path; }
        JObj ReadAll() { return File.Exists(path) ? Json.Load(path) : new JObj(); }
        static JObj Entry(JObj d, string key) { if (d.Obj(key) == null) d[key] = JObj.Of("done", new JObj(), "pending", null); return d.Obj(key); }
        public JObj State(string key) { lock (gate) return ReadAll().Obj(key) ?? JObj.Of("done", new JObj(), "pending", null); }
        void Edit(Action<JObj> f) { lock (gate) { var d = ReadAll(); f(d); Json.Save(path, d); } }
        public void Begin(string key, string item) { Edit(d => Entry(d, key)["pending"] = item); }
        public void Finish(string key, string item, string outcome) { Edit(d => { var r = Entry(d, key); r.Obj("done")[item] = outcome; r["pending"] = null; }); }
        public void ClearPending(string key) { Edit(d => Entry(d, key)["pending"] = null); }
        public void Reset(string key) { Edit(d => d.Remove(key)); }
        public void Forget(string key, IEnumerable<string> items) { Edit(d => { foreach (var x in items) Entry(d, key).Obj("done").Remove(x); }); }
        /// <summary>앱플레이어를 다시 켜서 기기 주소가 바뀌었을 때, 같은 기기의 기록을 새 주소로도 이어 줍니다.</summary>
        public void Carry(string from, string to) { if (from != to) Edit(d => { if (d.Obj(from) != null) d[to] = d.Obj(from).Clone(); }); }
        public void Merge(JObj other) { Edit(d => { foreach (var k in other.Keys) if (!d.Has(k)) d[k] = Json.Clone(other[k]); }); }
    }

    /// <summary>프로젝트와 연결 설정 저장. 파일 이름과 형식은 Python 버전과 같습니다.</summary>
    public sealed class Store
    {
        public readonly string Dir; public readonly Journal Journal;
        public JObj Projects = new JObj(); public string Current; public JObj Session = new JObj(); public string LoadError;
        string ProjectFile { get { return Path.Combine(Dir, "projects.json"); } }
        string SessionFile { get { return Path.Combine(Dir, "studio_session.json"); } }

        public Store(string dir)
        {
            Dir = dir; Directory.CreateDirectory(dir); Journal = new Journal(Path.Combine(dir, "studio_progress.json"));
            try { if (File.Exists(SessionFile)) Session = Json.Load(SessionFile); } catch (Exception e) when (e is UserError || e is IOException) { LoadError = "연결 설정을 읽지 못했습니다: " + e.Message; }
            foreach (var f in new[] { ProjectFile, Path.Combine(dir, "projects.bak.json") })
            {
                if (!File.Exists(f)) continue;
                try { var d = Json.Load(f); if (d.Obj("projects") == null || d.Obj("projects").Count == 0) continue; Projects = d.Obj("projects"); Current = d.Str("current"); break; }
                catch (Exception e) when (e is UserError || e is IOException)
                {
                    // 읽지 못한 원본을 덮어쓰지 않도록 따로 보관
                    string keep = f + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"); try { File.Copy(f, keep); } catch (IOException) { }
                    LoadError = "프로젝트 파일을 읽지 못해 백업에서 불러옵니다. 원본은 " + Path.GetFileName(keep) + "로 보관했습니다.";
                }
            }
            if (Projects.Count == 0 && Session.Obj("doc") != null && Session.Obj("doc").Arr("steps") != null) Projects[Session.Obj("doc").Str("name", "새 매크로")] = Session.Obj("doc").Clone();
            if (Projects.Count == 0) Projects["새 매크로"] = Spec.Blank();
            if (Current == null || !Projects.Has(Current)) Current = Projects.Keys[0];
        }

        /// <summary>빠진 항목을 기본값으로 채워 화면에서 바로 쓸 수 있게 합니다. 모르는 항목은 그대로 둡니다.</summary>
        public static JObj Prepare(JObj d)
        {
            d = (d.Obj("doc") ?? d).Clone();
            if (d.Arr("steps") == null) throw new UserError("매크로 파일이 아닙니다(명령어 목록 없음).");
            foreach (var x in d.Arr("steps")) { var s = x as JObj; if (s == null || !Spec.Labels.ContainsKey(s.Str("op"))) throw new UserError("지원하지 않는 명령어가 들어 있는 파일입니다."); if (s.Obj("args") == null) s["args"] = new JObj(); }
            var b = Spec.Blank(); foreach (var k in b.Keys) if (!d.Has(k) || (d[k] == null && k != "size")) d[k] = b[k];
            return d;
        }
        public JObj Open(string name) { var d = Prepare(Projects.Obj(name)); d["name"] = name; return d; }

        public void Save(JObj doc)
        {
            doc["name"] = Current; Projects[Current] = doc.Clone();
            var data = JObj.Of("current", Current, "projects", Projects);
            if (File.Exists(ProjectFile))
            {
                string now = Json.Write(data), old = File.ReadAllText(ProjectFile);
                if (now == old) return;
                File.Copy(ProjectFile, Path.Combine(Dir, "projects.bak.json"), true);
            }
            Json.Save(ProjectFile, data);
        }
        public void SaveSession(JObj doc, string adb, string serial, string endpoint, string scale)
        {
            Session["doc"] = doc.Clone(); Session["adb"] = adb; Session["serial"] = serial; Session["endpoint"] = endpoint; Session["scale"] = scale; Json.Save(SessionFile, Session);
        }
        public string FreeName(string name) { string n = name; for (int i = 2; Projects.Has(n); i++) n = name + " (" + i + ")"; return n; }

        /// <summary>파일 하나(프로젝트, 프로젝트 모음, 예전 쿠폰 프로필)를 새 프로젝트로 추가하고 마지막 이름을 돌려줍니다.</summary>
        public string Import(JObj raw)
        {
            var incoming = raw.Obj("projects");
            if (incoming == null)
            {
                var d = raw.Obj("doc") ?? raw;
                if (!d.Has("steps") && (raw.Has("profile") || d.Has("points"))) d = Coupon.ConvertProfile(raw.Obj("profile") ?? d, raw.Str("codes"));
                incoming = new JObj(); incoming[d.Str("name", "가져온 프로젝트")] = d;
            }
            var ready = incoming.Keys.Select(k => new KeyValuePair<string, JObj>(k, Prepare(incoming.Obj(k) ?? new JObj()))).ToList();
            if (ready.Count == 0) throw new UserError("프로젝트가 없습니다.");
            string last = null;
            foreach (var p in ready)
            {
                last = FreeName(p.Key == "" ? "가져온 프로젝트" : p.Key); var id = p.Value.Str("project_id");
                if (Projects.Keys.Any(k => Projects.Obj(k).Str("project_id") == id)) p.Value["project_id"] = Guid.NewGuid().ToString("N");
                p.Value["name"] = last; Projects[last] = p.Value;
            }
            return last;
        }

        /// <summary>Python 버전의 data 폴더에서 프로젝트·연결 설정·진행 기록을 복사해 옵니다. 원본은 바꾸지 않습니다.</summary>
        public int ImportData(string dir, out string last)
        {
            if (!File.Exists(Path.Combine(dir, "projects.json")) && File.Exists(Path.Combine(dir, "data", "projects.json"))) dir = Path.Combine(dir, "data");
            string f = Path.Combine(dir, "projects.json"); if (!File.Exists(f)) throw new UserError("이 폴더에서 projects.json을 찾지 못했습니다. 이전 버전 폴더나 그 안의 data 폴더를 고르세요.");
            if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\', '/'), Path.GetFullPath(Dir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) throw new UserError("지금 사용 중인 data 폴더입니다.");
            var raw = Json.Load(f); int n = raw.Obj("projects") == null ? 0 : raw.Obj("projects").Count; string cur = raw.Str("current"); var before = new HashSet<string>(Projects.Keys);
            last = Import(raw); var made = Projects.Keys.Where(k => !before.Contains(k)).ToList();
            int at = raw.Obj("projects").Keys.IndexOf(cur); if (at >= 0 && at < made.Count) last = made[at];
            string j = Path.Combine(dir, "studio_progress.json"); if (File.Exists(j)) Journal.Merge(Json.Load(j));
            string s = Path.Combine(dir, "studio_session.json"); if (File.Exists(s)) { var o = Json.Load(s); foreach (var k in new[] { "adb", "serial", "endpoint", "scale" }) if (Session.Str(k) == "" && o.Str(k) != "") Session[k] = o[k]; }
            return n;
        }
        /// <summary>처음 만들어진 빈 프로젝트만 있는 상태인지.</summary>
        public bool IsFresh { get { return Projects.Count == 1 && Spec.Steps(Projects.Obj(Projects.Keys[0])).Count == 0; } }
    }
}
