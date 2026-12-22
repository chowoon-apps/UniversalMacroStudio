using System;
using System.Collections.Generic;
using System.Linq;

namespace UMS
{
    /// <summary>명령어 이동·복제·삭제와 그룹 정리. 번호로 된 이동 대상은 같은 명령어를 계속 가리키도록 고칩니다.</summary>
    public static class Organize
    {
        public static List<int> Members(JObj doc, string gid)
        {
            var s = Spec.Steps(doc); var r = new List<int>();
            for (int i = 0; i < s.Count; i++) if (Spec.Group(s[i]) == gid) r.Add(i);
            return r;
        }
        public static void CheckContiguous(List<JObj> steps, string gid)
        {
            int first = -1, last = -1, n = 0;
            for (int i = 0; i < steps.Count; i++) if (Spec.Group(steps[i]) == gid) { if (first < 0) first = i; last = i; n++; }
            if (n > 0 && last - first + 1 != n) throw new UserError("그룹은 연속 구간이어야 합니다.");
        }
        static JObj GroupsOf(JObj doc) { if (doc.Obj("groups") == null) doc["groups"] = new JObj(); return doc.Obj("groups"); }

        public static string Make(JObj doc, IEnumerable<int> indices, string name, bool branchOnly = false)
        {
            var ids = indices.Distinct().OrderBy(i => i).ToList(); var steps = Spec.Steps(doc);
            if (ids.Count == 0 || ids[ids.Count - 1] - ids[0] + 1 != ids.Count || ids[ids.Count - 1] >= steps.Count) throw new UserError("이어져 있는 명령어를 선택하세요.");
            if (ids.Any(i => Spec.Group(steps[i]) != null)) throw new UserError("이미 그룹에 든 명령어가 있습니다. 먼저 그룹을 해제하세요.");
            string g = Guid.NewGuid().ToString("N"); var m = JObj.Of("name", name, "collapsed", false);
            if (branchOnly) m["branch_only"] = true;
            GroupsOf(doc)[g] = m;
            foreach (int i in ids) steps[i]["group"] = g;
            return g;
        }
        public static void Ungroup(JObj doc, string gid)
        {
            foreach (var s in Spec.Steps(doc)) if (Spec.Group(s) == gid) s.Remove("group");
            GroupsOf(doc).Remove(gid);
        }

        static string[] NumberKeys(string op) { return op == "goto" ? new[] { "step" } : op == "if" || op == "image_branch" ? new[] { "yes", "no" } : new string[0]; }

        struct Slot { public int Source; public bool Copy; public string Group; public bool SetGroup; }

        static void Transform(JObj doc, List<Slot> order)
        {
            var old = Spec.Steps(doc); var map = new Dictionary<int, int>(); var copies = new Dictionary<int, int>();
            for (int i = 0; i < order.Count; i++) if (order[i].Copy) { if (!copies.ContainsKey(order[i].Source)) copies[order[i].Source] = i + 1; } else map[order[i].Source] = i + 1;
            var made = new List<JObj>();
            foreach (var slot in order)
            {
                var s = old[slot.Source].Clone();
                if (slot.SetGroup) { if (slot.Group != null) s["group"] = slot.Group; else s.Remove("group"); }
                foreach (var k in NumberKeys(s.Str("op")))
                {
                    var a = Spec.Args(s); object v = a[k];
                    if (Spec.IsNext(v) || Spec.GroupRef(v) != null) continue;
                    int t = Py.Int(v) - 1;
                    if (!map.ContainsKey(t)) throw new UserError("이동 대상이 삭제되거나 아직 없습니다. 분기 설정을 먼저 고치세요.");
                    a[k] = (long)(slot.Copy && copies.ContainsKey(t) ? copies[t] : map[t]);
                }
                made.Add(s);
            }
            foreach (var g in made.Select(Spec.Group).Where(g => g != null).Distinct()) CheckContiguous(made, g);
            doc["steps"] = made.Cast<object>().ToList();
        }
        static Slot Keep(int i) { return new Slot { Source = i }; }

        public static int Relocate(JObj doc, IEnumerable<int> indices, int boundary, string group, bool whole = false)
        {
            var ids = indices.Distinct().OrderBy(i => i).ToList(); var steps = Spec.Steps(doc); int n = steps.Count;
            if (ids.Count == 0 || boundary < 0 || boundary > n || ids[0] < 0 || ids[ids.Count - 1] >= n) throw new UserError("이동 범위 오류");
            if (whole)
            {
                string g = Spec.Group(steps[ids[0]]);
                if (group != null && group != g) throw new UserError("그룹 안에 그룹은 아직 넣을 수 없습니다.");
                if (!ids.SequenceEqual(Members(doc, g))) throw new UserError("그룹 전체를 선택하세요.");
                if (ids[0] <= boundary && boundary <= ids[ids.Count - 1] + 1) return ids[0];
            }
            var rest = Enumerable.Range(0, n).Where(i => !ids.Contains(i)).ToList(); int pos = rest.Count(i => i < boundary);
            var order = rest.Select(Keep).ToList();
            order.InsertRange(pos, ids.Select(i => new Slot { Source = i, SetGroup = !whole, Group = group }));
            Transform(doc, order); return pos;
        }
        public static void Delete(JObj doc, IEnumerable<int> indices)
        {
            var ids = new HashSet<int>(indices);
            Transform(doc, Enumerable.Range(0, Spec.Steps(doc).Count).Where(i => !ids.Contains(i)).Select(Keep).ToList());
        }
        public static int Duplicate(JObj doc, IEnumerable<int> indices, int boundary, string group, bool whole = false)
        {
            var ids = indices.Distinct().OrderBy(i => i).ToList(); var draft = doc.Clone(); var steps = Spec.Steps(doc);
            if (whole)
            {
                string old = Spec.Group(steps[ids[0]]); var m = Spec.Groups(doc).Obj(old).Clone(); m["name"] = m.Str("name") + " 복사";
                group = Guid.NewGuid().ToString("N"); GroupsOf(draft)[group] = m;
            }
            var order = Enumerable.Range(0, steps.Count).Select(Keep).ToList();
            order.InsertRange(boundary, ids.Select(i => new Slot { Source = i, Copy = true, SetGroup = true, Group = group }));
            Transform(draft, order); doc["steps"] = draft["steps"]; doc["groups"] = draft["groups"]; return boundary;
        }

        /// <summary>다른 매크로의 명령어를 끝에 붙입니다. 이미지 이름·그룹·단계 번호가 겹치지 않게 바꿉니다.</summary>
        public static void Append(JObj doc, JObj incoming)
        {
            var d = incoming.Clone(); var add = Spec.Steps(d); int offset = Spec.Steps(doc).Count;
            var images = doc.Obj("images"); var names = new Dictionary<string, string>(); var gmap = new Dictionary<string, string>();
            var newImages = new Dictionary<string, object>();
            if (d.Obj("images") != null) foreach (var k in d.Obj("images").Keys)
                { string n = k; for (int i = 2; images.Has(n) || newImages.ContainsKey(n); i++) n = k + "_" + i; names[k] = n; newImages[n] = d.Obj("images")[k]; }
            foreach (var g in Spec.Groups(d).Keys) gmap[g] = Guid.NewGuid().ToString("N");
            foreach (var s in add)
            {
                string g = Spec.Group(s); if (g != null) { if (gmap.ContainsKey(g)) s["group"] = gmap[g]; else s.Remove("group"); }
                var a = Spec.Args(s); var im = a["image"] as string; if (im != null && names.ContainsKey(im)) a["image"] = names[im];
                foreach (var k in new[] { "yes", "no", "target" }) { string r = Spec.GroupRef(a[k]); if (r != null && gmap.ContainsKey(r)) a[k] = "group:" + gmap[r]; }
                foreach (var k in NumberKeys(s.Str("op")))
                {
                    if (Spec.IsNext(a[k]) || Spec.GroupRef(a[k]) != null) continue;
                    int t = Py.Int(a[k]); if (t < 1 || t > add.Count) throw new UserError("원본 분기 단계 번호 오류");
                    a[k] = (long)(t + offset);
                }
            }
            foreach (var p in newImages) images[p.Key] = p.Value;
            foreach (var p in gmap) GroupsOf(doc)[p.Value] = Spec.Groups(d)[p.Key];
            doc.Arr("steps").AddRange(add);
            if (doc["size"] == null) doc["size"] = Json.Clone(d["size"]);
        }
    }
}
