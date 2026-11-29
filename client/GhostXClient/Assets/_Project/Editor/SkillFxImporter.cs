using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 스킬 이펙트 반입 (FIX-D). data/skills.csv 의 fx 열(effect/&lt;fx&gt;.pps) 을 OriginalFxImporter 로 반입하고,
    /// ppi 의 dress 메시(원작 smd → 변환본 glb/effect/&lt;dress&gt;.glb) 를 Art/OriginalFx/Resources/GhostXFx/mesh/ 로 복사.
    /// 런타임: GhostX.Client.View.Fx.SkillFx. 원작 에셋이라 gitignore (Art/OriginalFx/).
    /// </summary>
    public static class SkillFxImporter
    {
        const string MeshOut = "Assets/_Project/Art/OriginalFx/Resources/GhostXFx/mesh";

        [MenuItem("GhostX/Client/원작 스킬 이펙트 반입", priority = 61)]
        public static void ImportMenu() => Import(false);

        public static int Import(bool silent)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { if (!silent) Debug.LogWarning("[GhostX] 워크스페이스를 못 찾음"); return 0; }
            var fxNames = SkillFxNames(ws);
            if (fxNames.Count == 0) return 0;
            return ImportWithMeshes(silent, ws, fxNames, "스킬");
        }

        /// <summary>pps 들 + 딸린 ppi·그림(OriginalFxImporter) + dress 메시(glb). 기본 공격 휘두름(HitFxImporter)도 같이 씀</summary>
        public static int ImportWithMeshes(bool silent, string ws, List<string> fxNames, string label)
        {
            // pps·ppi·그림(업스케일판)·dress 메시(sprite 가 아닌 것 전부 — cylinder 변형 포함, 원작 exe 규칙)는 OriginalFxImporter 가 한꺼번에 반입.
            // 메시 없음 로그도 거기서 이름별 한 번 (원작 smd 있는데 변환 안 됨 = Error, 원작에도 없음 = Warning)
            int n = OriginalFxImporter.Import(true, fxNames.ToArray());
            if (!silent) Debug.Log($"[GhostX] 원작 {label} 이펙트 {fxNames.Count}종 반입 (새 파일 {n})");
            return n;
        }

        /// <summary>skills.csv 의 fx 열 (원작 이펙트 묶음 이름)</summary>
        static List<string> SkillFxNames(string ws)
        {
            var list = new List<string>();
            var csv = Path.Combine(ws, "03.Dev", "ghostx", "data", "skills.csv");
            if (!File.Exists(csv)) return list;
            int fxCol = -1;
            foreach (var line in File.ReadAllLines(csv))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split(',');
                if (fxCol < 0) { fxCol = System.Array.IndexOf(c, "fx"); if (fxCol < 0) return list; continue; }
                // fx 칸에 ';' 로 여러 이펙트 (C7 2026-11-29: 동작 없는 특수 연출 스킬 — 원작 exe 0x508c60 이 이펙트 2개를 띄움)
                if (fxCol < c.Length)
                    foreach (var f in c[fxCol].Split(';'))
                        if (f.Trim().Length > 0 && !list.Contains(f.Trim())) list.Add(f.Trim());
            }
            return list;
        }

        /// <summary>
        /// 컴파일 뒤 매번: skills.csv 에 새로 생긴 스킬 이펙트만 반입 (이미 있는 파일은 건너뜀).
        /// 예전에는 폴더가 없을 때만 돌아서, 스킬이 추가돼도 새 이펙트가 안 들어왔음 (2026-11-26 수정)
        /// 반입 뒤 스킬 이펙트 전수 검사(Check)도 한 번 — 못 찾는 것이 있으면 Error
        /// </summary>
        [InitializeOnLoad]
        static class Auto
        {
            static Auto()
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                    int n = Import(true);
                    if (n > 0) Debug.Log($"[GhostX] 새 스킬 이펙트 자동 반입: 파일 {n}개");
                    Check(true);
                };
            }
        }

        // ------------------------------------------------------------------ 전수 검사

        const string FxDir = "Assets/_Project/Art/OriginalFx/Resources/GhostXFx";

        [MenuItem("GhostX/Client/스킬 이펙트 전수 검사", priority = 62)]
        public static void CheckMenu() => Check(false);

        /// <summary>
        /// items.csv 의 요괴병기 전부(키트 16 · 큐브 연성 40 · 진화 9 = 65) → weapon_skills.csv 슬롯 → skills.csv fx →
        /// 런타임과 같은 규칙으로 pps · key 의 ppi · dress_image 그림 · dress 메시(sprite… 가 아니면 mesh/&lt;dress&gt;.glb) 가 반입돼 있는지.
        /// 패시브(form 8)·형태 전환(form 9)은 원작에도 이펙트가 없어 제외. 돌려줌: 못 찾은 것 수 (0 이어야 함)
        /// </summary>
        public static int Check(bool quietWhenOk)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { Debug.LogError("[GhostX] 스킬 이펙트 전수 검사: 워크스페이스를 못 찾음"); return -1; }
            var data = Path.Combine(ws, "03.Dev", "ghostx", "data");
            var items = ReadCsv(Path.Combine(data, "items.csv"));
            var slots = ReadCsv(Path.Combine(data, "weapon_skills.csv"));
            var skills = ReadCsv(Path.Combine(data, "skills.csv"));
            if (items.Count == 0 || slots.Count == 0 || skills.Count == 0) { Debug.LogError("[GhostX] 스킬 이펙트 전수 검사: data/items·weapon_skills·skills.csv 를 못 읽음"); return -1; }

            var skillById = new Dictionary<string, Dictionary<string, string>>();
            foreach (var s in skills) skillById[s["id"]] = s;
            var slotsOf = new Dictionary<string, List<string>>();
            foreach (var r in slots)
            {
                if (!slotsOf.TryGetValue(r["weapon_id"], out var l)) slotsOf[r["weapon_id"]] = l = new List<string>();
                if (r["skill_id"] != "0") l.Add(r["skill_id"]);
            }

            var problems = new List<string>();
            var notes = new List<string>();
            var fxOk = new HashSet<string>();
            int weapons = 0, skillCount = 0, fxChecked = 0;
            foreach (var it in items)
            {
                if (!it.TryGetValue("type", out var type) || type != "weapon") continue;
                weapons++;
                var wid = it["id"];
                var wname = it.TryGetValue("name", out var wn) ? wn : wid;
                if (!slotsOf.TryGetValue(wid, out var sl) || sl.Count == 0)
                {
                    notes.Add($"{wid} {wname}: 스킬 슬롯 없음 (weapon_skills.csv 에 없음 — 원작 list_arm skill 이 전부 0 인지 확인)");
                    continue;
                }
                foreach (var sid in sl)
                {
                    skillCount++;
                    if (!skillById.TryGetValue(sid, out var sk)) { problems.Add($"{wid} {wname}: 스킬 {sid} 가 skills.csv 에 없음"); continue; }
                    var form = sk.TryGetValue("form", out var f) ? f : "0";
                    var fx = sk.TryGetValue("fx", out var x) ? x.Trim().ToLowerInvariant() : "";
                    if (fx.Length == 0)
                    {
                        if (form == "8" || form == "9") continue;   // 패시브·형태 전환: 원작도 스킬 이펙트 없음
                        problems.Add($"{wid} {wname}: 스킬 {sk["name"]}({sid}) fx 비어 있음");
                        continue;
                    }
                    foreach (var one in fx.Split(';'))   // 여러 이펙트 칸 (C7 2026-11-29)
                    {
                        var f1 = one.Trim();
                        if (f1.Length == 0 || fxOk.Contains(f1)) continue;
                        fxChecked++;
                        var miss = ResolveFx(f1);
                        if (miss.Count == 0) fxOk.Add(f1);
                        else problems.Add($"{wid} {wname}: 스킬 {sk["name"]}({sid}) 이펙트 {f1} — {string.Join(", ", miss)}");
                    }
                }
            }

            foreach (var n in notes) Debug.Log("[GhostX] 스킬 이펙트 전수 검사 참고: " + n);
            foreach (var p in problems) Debug.LogError("[GhostX] 스킬 이펙트 못 찾음: " + p + " → 메뉴 GhostX/Client/원작 스킬 이펙트 반입");
            if (problems.Count > 0 || !quietWhenOk)
                Debug.Log($"[GhostX] 스킬 이펙트 전수 검사: 요괴병기 {weapons}종 · 스킬 슬롯 {skillCount}칸 · 이펙트 {fxChecked}종 확인 → 못 찾음 {problems.Count} · 슬롯 없는 요괴병기 {notes.Count}");
            return problems.Count;
        }

        /// <summary>런타임 OriginalFx 와 같은 규칙으로 한 이펙트(pps)의 파일을 찾음. 돌려줌: 빠진 것 목록</summary>
        static List<string> ResolveFx(string fx)
        {
            var miss = new List<string>();
            var pps = $"{FxDir}/{fx}.pps.txt";
            if (!File.Exists(pps)) { miss.Add($"{fx}.pps 없음"); return miss; }
            int keys = 0;
            foreach (var line in File.ReadAllLines(pps))
            {
                var t = Tokens(line);
                if (t.Count < 2 || t[0] != "key_info") continue;
                keys++;
                var ppi = t[1].ToLowerInvariant();
                var ppiPath = $"{FxDir}/{ppi}.ppi.txt";
                if (!File.Exists(ppiPath)) { miss.Add($"{ppi}.ppi 없음"); continue; }
                string image = null, dress = "sprite";
                foreach (var l2 in File.ReadAllLines(ppiPath))
                {
                    var u = Tokens(l2);
                    if (u.Count < 2) continue;
                    if (u[0] == "dress_image") image = Path.GetFileNameWithoutExtension(u[1]).ToLowerInvariant();
                    else if (u[0] == "dress") dress = u[1].ToLowerInvariant();
                }
                if (string.IsNullOrEmpty(image)) miss.Add($"{ppi}: dress_image 없음");
                else if (!HasTexture(image)) miss.Add($"{ppi}: 그림 {image} 없음");
                // 원작 exe 0x6199b1: 앞 6글자가 "sprite" 면 사각판, 아니면 이름 그대로 메시 (GhostX.Client.View.Fx.OriginalFx.IsSprite 와 같음)
                if (!dress.StartsWith("sprite") && !File.Exists($"{FxDir}/mesh/{dress}.glb")) miss.Add($"{ppi}: 메시 {dress}.glb 없음");
            }
            if (keys == 0) miss.Add("key_info 없음");
            return miss;
        }

        static bool HasTexture(string image)
        {
            foreach (var ext in new[] { ".png", ".tga", ".jpg", ".bmp", ".dds" })
                if (File.Exists($"{FxDir}/{image}{ext}")) return true;
            return false;
        }

        static List<string> Tokens(string line)
        {
            var r = new List<string>();
            foreach (Match m in Regex.Matches(line, "\"([^\"]*)\"|(\\S+)"))
                r.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            return r;
        }

        /// <summary># 주석 줄을 건너뛰고 첫 줄을 열 이름으로 읽는 단순 CSV (data/*.csv 는 쉼표 안 따옴표 없음)</summary>
        static List<Dictionary<string, string>> ReadCsv(string path)
        {
            var rows = new List<Dictionary<string, string>>();
            if (!File.Exists(path)) return rows;
            string[] header = null;
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split(',');
                if (header == null) { header = c; continue; }
                var d = new Dictionary<string, string>();
                for (int i = 0; i < header.Length && i < c.Length; i++) d[header[i].Trim()] = c[i].Trim();
                rows.Add(d);
            }
            return rows;
        }
    }
}
