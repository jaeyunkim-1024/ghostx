using System.Collections.Generic;
using System.IO;
using System.Linq;
using GhostX.Client.View;
using GhostX.Shared.Data;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// QA 18 (2026-11-29): 원작 모델 · 이펙트 반입 검사 — 몬스터가 초록 캡슐로 나온 원인(2단계 콘텐츠 뒤 '몹 모델 반입' 을 다시 안 돌림)을 막는다.
    /// 맵 일괄 조립(MapBatchAssembler) · 씬 만들기(ClientSceneBuilder) · Windows 배포 빌드(WindowsReleaseBuild) 전에 부름.
    /// 검사 대상과 자동 반입(각 메뉴와 같은 함수, 창 없이):
    ///  - 몬스터: spawns.csv 에 서 있는 몬스터의 monsters.csv model → MobCatalog (MobModelImporter.Import)
    ///  - NPC: npcs.csv · mission_npcs.csv 에 서 있는 NPC model → NpcCatalog (NpcModelImporter.Import)
    ///  - 요괴병기: items.csv 요괴병기 전부의 본체 xp · 손 무기 xa/xb/xc (WeaponLook.AllModels) → WeaponCatalog (WeaponModelImporter.Import)
    ///  - 이벤트 장면 배우: event_scene_actors.csv 몹 · NPC · CHAINFO(NPC 모습 · 옷) model → 장면 모델 카탈로그 (QuestFxImporter.ImportModels — QA-SCENE)
    ///  - 스킬 이펙트: skills.csv fx (SkillFxImporter.Import) + 전수 검사(SkillFxImporter.Check)
    /// 반입해도 없는 것(원작 파일 없음 · 임포트 실패)은 목록으로 Error. 알려진 "원작 모델 파일 없음"(KnownMissingMobModels)만 허용 목록.
    /// 캡슐 대체(CharacterView)는 그대로 — 런타임에 Error 로그.
    /// </summary>
    public static class ModelImportGate
    {
        /// <summary>
        /// 원작 모델 파일이 한국판 · 중국판 glb/Mob 어디에도 없는 몬스터 모델 (monsters.csv note 「모델 파일 없음」, tools/data/gen_monsters.py 가 짝도 못 찾음 — 2026-11-29 파일 확인).
        /// 이 모델을 쓰는 몬스터는 캡슐 + Error 로그로 나오지만 배포 빌드를 막지 않음. 원작 파일이 생기면(있으면) 그냥 반입됨.
        /// </summary>
        public static readonly string[] KnownMissingMobModels =
        {
            "m00116",   // 160116 피망치 로기통 (1차, 한국판)
            "m00888",   // 10340888 잃어버린 슬라임 (2차, 중국판)
        };

        public sealed class Report
        {
            public readonly List<string> Imported = new List<string>();
            /// <summary>배포 빌드를 멈추는 문제 (반입해도 없는 모델 · 이펙트)</summary>
            public readonly List<string> Blocking = new List<string>();
            /// <summary>허용 목록(원작 파일 없음으로 알려진 것)</summary>
            public readonly List<string> Allowed = new List<string>();
            public string Checked = "";
            public bool Ok => Blocking.Count == 0;

            public string Summary()
            {
                var s = $"모델 반입 검사 {(Ok ? "통과" : $"문제 {Blocking.Count}건")} · {Checked}";
                if (Imported.Count > 0) s += $"\n자동 반입: {string.Join(" · ", Imported)}";
                if (Allowed.Count > 0) s += $"\n허용(원작 파일 없음으로 알려짐): {string.Join(" · ", Allowed)}";
                if (Blocking.Count > 0) s += $"\n빠짐: {string.Join("\n  ", Blocking.Take(20))}{(Blocking.Count > 20 ? $"\n  … 외 {Blocking.Count - 20}건 (Console)" : "")}";
                return s;
            }
        }

        /// <summary>검사 + 빠진 것 자동 반입. who = 부른 곳 (로그용). 결과는 Console 에도 남김 (문제 있으면 Error)</summary>
        public static Report EnsureAll(string who)
        {
            var r = new Report();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { r.Blocking.Add("플레이 모드 중이라 반입 검사를 못 함"); return Done(who, r); }
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null) { r.Blocking.Add("02.Content 폴더를 찾지 못해 원작 모델을 반입할 수 없음"); return Done(who, r); }
            GameData data;
            try { data = MobModelImporter.LoadData(); }
            catch (System.Exception e) { r.Blocking.Add($"data/*.csv 를 읽지 못함 — {e.Message}"); return Done(who, r); }

            var parts = new List<string>();
            try
            {
                parts.Add(CheckMobs(work, data, r));
                parts.Add(CheckNpcs(data, r));
                parts.Add(CheckWeapons(r));
                parts.Add(CheckSceneModels(r));
                parts.Add(CheckSkillFx(r));
                parts.Add(CheckCostumes(r));
            }
            catch (System.Exception e)
            {
                r.Blocking.Add($"검사 중 예외 {e.GetType().Name}: {e.Message}");
                Debug.LogException(e);
            }
            r.Checked = string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
            return Done(who, r);
        }

        static Report Done(string who, Report r)
        {
            foreach (var b in r.Blocking) Debug.LogError($"[GhostX] {who} 전 모델 반입 검사 — 빠짐: {b}");
            var sum = r.Summary().Replace("\n", " | ");
            if (r.Ok) Debug.Log($"[GhostX] {who} 전 {sum}");
            else Debug.LogError($"[GhostX] {who} 전 {sum}");
            return r;
        }

        // ------------------------------------------------------------------ 몬스터

        static string CheckMobs(string work, GameData data, Report r)
        {
            var need = MobModelImporter.RequiredModels(data);
            var cat = MobModelImporter.Load();
            var lack = need.Where(m => !MobModelImporter.HasModel(cat, m)).ToList();
            var importable = lack.Where(m => File.Exists(MobModelImporter.SourceOf(work, m))).ToList();
            bool stale = cat == null || cat.UpscaleVersion != ModelUpscale.Version;
            if (importable.Count > 0 || stale)
            {
                MobModelImporter.Import(silent: true);
                cat = MobModelImporter.Load();
                r.Imported.Add(importable.Count > 0 ? $"몹 모델 {importable.Count}종 ({string.Join(", ", importable.Take(10))}{(importable.Count > 10 ? " …" : "")})" : "몹 카탈로그 업스케일 짝 갱신");
            }
            var placed = new HashSet<int>(data.Spawns.Select(s => s.MonsterId));
            var usedBy = data.Monsters.Values.Where(m => placed.Contains(m.Id)).GroupBy(m => m.Model ?? "").ToDictionary(g => g.Key,g => string.Join("/", g.Select(m => $"{m.Id} {m.Name}").Take(3)));
            foreach (var m in need.Where(m => !MobModelImporter.HasModel(cat, m)))
            {
                var src = MobModelImporter.SourceOf(work, m);
                var who = usedBy.TryGetValue(m, out var w) ? w : "?";
                if (!File.Exists(src) && KnownMissingMobModels.Contains(m)) { r.Allowed.Add($"몹 {m} ({who})"); continue; }
                var why = File.Exists(src) ? "반입했지만 카탈로그에 없음(임포트 실패 — Console 의 몹 모델 반입 Error)"
                    : MobModelImporter.OnlyInCn(work, m) ? "한국판 glb/Mob 에 없고 중국판에만 있음 (MobModelImporter 반입 경로 밖)"
                    : $"원작 glb 없음 ({src})";
                r.Blocking.Add($"몹 모델 {m} — 몬스터 {who}: {why} → 필드에서 초록 캡슐");
            }
            return $"몹 {need.Count}종";
        }

        // ------------------------------------------------------------------ 의상 (2026-11-30 — CostumeModelImporter)

        static string CheckCostumes(Report r)
        {
            if (!CostumeModelImporter.UpToDate())
            {
                CostumeModelImporter.Import(silent: true);
                r.Imported.Add("의상 모델");
            }
            var cat = CostumeModelImporter.Load();
            int n = cat != null ? cat.Entries.Count(e => e != null && e.Prefab != null) : 0;
            if (cat == null) r.Blocking.Add("의상 카탈로그(CostumeCatalog.asset)를 만들지 못함 → 의상을 입어도 기본 부위로 보임");
            return $"의상 {n}종";
        }

        // ------------------------------------------------------------------ NPC

        static string CheckNpcs(GameData data, Report r)
        {
            var npcs = data.Npcs.Values.Concat(data.MissionNpcs.Values).Where(n => n.Model.Length > 0).ToList();   // 미션 맵 NPC(mission_npcs.csv)도
            var need = npcs.Select(n => n.Model).Distinct().OrderBy(m => m).ToList();
            var cat = NpcModelImporter.Load();
            var lack = need.Where(m => cat?.Find(m)?.Prefab == null).ToList();
            if (lack.Count > 0)
            {
                NpcModelImporter.Import(silent: true);
                cat = NpcModelImporter.Load();
                r.Imported.Add($"NPC 모델 {lack.Count}종 ({string.Join(", ", lack.Take(10))}{(lack.Count > 10 ? " …" : "")})");
            }
            foreach (var m in need.Where(m => cat?.Find(m)?.Prefab == null))
            {
                var who = string.Join("/", npcs.Where(n => n.Model == m).Select(n => $"{n.Id} {n.Name}").Take(3));
                r.Blocking.Add($"NPC 모델 {m} — NPC {who}: 원작 glb 없음 또는 임포트 실패 (Console 의 NPC 모델 반입 Error) → 캡슐");
            }
            return $"NPC {need.Count}종";
        }

        // ------------------------------------------------------------------ 요괴병기 (본체 xp · 손 무기 xa/xb/xc)

        static string CheckWeapons(Report r)
        {
            var need = WeaponLook.AllModels().Where(m => !string.IsNullOrEmpty(m)).Distinct().OrderBy(m => m).ToList();
            if (need.Count == 0) { r.Blocking.Add("요괴병기 모델 목록이 비어 있음 (StreamingAssets/data/items.csv · Resources/GhostXData/armsinfo.txt 확인)"); return "요괴병기 모델 0종"; }
            var cat = WeaponModelImporter.Load();
            var lack = need.Where(m => !MobModelImporter.HasModel(cat, m)).ToList();
            bool stale = cat == null || cat.UpscaleVersion != ModelUpscale.Version;
            if (lack.Count > 0 || stale)
            {
                WeaponModelImporter.Import(silent: true);
                cat = WeaponModelImporter.Load();
                r.Imported.Add(lack.Count > 0 ? $"요괴병기 모델 {lack.Count}종 ({string.Join(", ", lack.Take(10))}{(lack.Count > 10 ? " …" : "")})" : "무기 카탈로그 업스케일 짝 갱신");
            }
            foreach (var m in need.Where(m => !MobModelImporter.HasModel(cat, m)))
                r.Blocking.Add($"요괴병기 모델 {m}: 원작 glb 없음 또는 임포트 실패 (data/arm_assets.csv · Console 의 무기 모델 반입 Error) → 그 부품 없이 그려짐");
            return $"요괴병기 모델 {need.Count}종";
        }

        // ------------------------------------------------------------------ 이벤트 장면 배우 모델 (QA-SCENE 2026-11-29, QA #29)
        // data/event_scene_actors.csv 의 MOBINFO · NPCINFO · CHAINFO(NPC 모습 nx%05d · 옷 i%d) 모델 → 장면 모델 카탈로그(Resources — 빌드에 들어감).
        // 빠지면 장면 배우가 캡슐(Error) — 예전엔 CHAINFO 를 플레이어 모델로 몰래 대체해 옥상 장면이 주인공 셋이었음.

        static string CheckSceneModels(Report r)
        {
            var need = QuestFxImporter.RequiredSceneModels();
            var cat = QuestFxImporter.LoadCatalog();
            var lack = need.Where(m => !MobModelImporter.HasModel(cat, m.key)).ToList();
            bool stale = cat == null || cat.UpscaleVersion != ModelUpscale.Version;
            if (lack.Any(m => File.Exists(m.glb)) || stale)
            {
                QuestFxImporter.ImportModels(true);
                cat = QuestFxImporter.LoadCatalog();
                r.Imported.Add(lack.Count > 0 ? $"장면 배우 모델 {lack.Count}종 ({string.Join(", ", lack.Select(m => m.key).Take(10))}{(lack.Count > 10 ? " …" : "")})" : "장면 모델 카탈로그 업스케일 짝 갱신");
            }
            foreach (var m in need.Where(m => !MobModelImporter.HasModel(cat, m.key)))
            {
                var model = m.key.Substring(m.key.IndexOf('/') + 1);
                if (!File.Exists(m.glb) && KnownMissingMobModels.Contains(model)) { r.Allowed.Add($"장면 몹 {m.key}"); continue; }
                r.Blocking.Add($"장면 배우 모델 {m.key}: " + (File.Exists(m.glb) ? "반입했지만 카탈로그에 없음(Console 의 이벤트 장면 모델 반입 Error)" : $"원작 glb 없음 ({m.glb}) — CHAINFO NPC 모습이면 python -I tools/data/gen_scene_cha_models.py") + " → 장면에서 캡슐");
            }
            return $"장면 배우 {need.Count}종";
        }

        // ------------------------------------------------------------------ 스킬 이펙트

        static string CheckSkillFx(Report r)
        {
            int n = SkillFxImporter.Import(true);
            if (n > 0) r.Imported.Add($"스킬 이펙트 새 파일 {n}개");
            int problems = SkillFxImporter.Check(true);
            if (problems < 0) r.Blocking.Add("스킬 이펙트 전수 검사를 못 함 (워크스페이스 · data/items·weapon_skills·skills.csv)");
            else if (problems > 0) r.Blocking.Add($"스킬 이펙트 못 찾음 {problems}건 (Console 의 '스킬 이펙트 못 찾음' Error 목록)");
            return "스킬 이펙트 전수";
        }
    }
}
