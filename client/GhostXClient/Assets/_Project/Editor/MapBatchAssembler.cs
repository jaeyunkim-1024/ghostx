using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Map/맵 일괄 조립 — 여러 원작 맵을 한 번에 프리팹으로 (공통-6, 2026-11-28 MAPTOOL).
    /// 맵 하나는 기존 단일 조립 MapAssembler.Assemble 을 그대로 부른다 → 좌표 (−x, y, −z) · 회전 65536 = 360° · 개체키 1부터 ·
    /// 바닥 판 스프라이트·걷는 곳 윗면 판정 · z-fighting 분리 규칙이 단일 조립과 같다 (이미 조립된 120·121·124·128·129·10010004 결과도 같음).
    /// 결과물은 Art/Maps/ (원작 에셋, gitignore). 같은 목록을 오프라인으로 검사하는 도구: tools/maps/map_batch.py
    ///
    /// 목록 문법 (공백·쉼표·줄바꿈으로 나눔, tools/maps/map_batch.py 인자와 같은 뜻):
    ///   120 121          맵 번호
    ///   10010001-10010010 번호 구간 (원작 xml 이 있는 번호만)
    ///   m1001            미션 맵 = 맵 번호 / 10000 == 미션 번호 (10010004 = 1001 × 10000 + 4)
    ///   kr               1차 = master/map_xml.csv 출처 "둘다"·"한국판"
    ///   cn               2차 = 출처 "중국판"
    ///   game             data/maps.csv 에 들어간 맵 + 장면 전용 무대 맵(data/scene_stage_maps.csv — QA-40)
    ///   stage            장면 전용 무대 맵만 (1953 · 906 · 26 · 90155 · 290229)
    /// master/map_xml.csv model_available 이 N 이면 조립하지 않고 실패, "부분" 이면 조립은 하되 실패로 표시 (몰래 건너뛰지 않음).
    /// </summary>
    public sealed class MapBatchWindow : EditorWindow
    {
        string _list = "game";
        bool _skipAssembled;
        string _preview = "";
        string _last = "";
        Vector2 _scroll;

        [MenuItem("GhostX/Map/맵 일괄 조립 (여러 맵)…", priority = 10)]
        static void Open() => GetWindow<MapBatchWindow>(false, "맵 일괄 조립");

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "목록: 맵 번호 · 구간 a-b · 미션 mN · kr(1차 전체) · cn(2차 전체) · game(data/maps.csv)\n" +
                "맵마다 기존 단일 조립(MapAssembler)을 그대로 돌립니다. 결과는 Console 과 Logs/map_batch_*.txt.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("1차 전체 (kr)")) _list = "kr";
                if (GUILayout.Button("2차 전체 (cn)")) _list = "cn";
                if (GUILayout.Button("게임 맵 (game)")) _list = "game";
            }
            _list = EditorGUILayout.TextArea(_list, GUILayout.MinHeight(48));
            _skipAssembled = EditorGUILayout.ToggleLeft("이미 프리팹이 있는 맵은 건너뛰기 (결과표에 '건너뜀' 으로 남김)", _skipAssembled);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("목록 확인"))
                {
                    var ids = MapBatchAssembler.Resolve(_list, out var errs);
                    _preview = $"{ids.Count}개: {string.Join(" ", ids.Take(40))}{(ids.Count > 40 ? " …" : "")}" + (errs.Count > 0 ? "\n오류: " + string.Join(" · ", errs) : "");
                }
                GUI.enabled = !EditorApplication.isPlaying;
                if (GUILayout.Button("조립 시작"))
                {
                    var ids = MapBatchAssembler.Resolve(_list, out var errs);
                    if (errs.Count > 0) _preview = "오류: " + string.Join(" · ", errs);
                    else if (ids.Count == 0) _preview = "목록이 비었습니다.";
                    else if (GxDialog.DisplayDialog("맵 일괄 조립", $"맵 {ids.Count}개를 조립합니다. 오래 걸릴 수 있습니다 (진행 창에서 취소 가능).", "시작", "취소"))
                        _last = MapBatchAssembler.Run(ids, _skipAssembled);
                }
                GUI.enabled = true;
            }
            if (_preview.Length > 0) EditorGUILayout.HelpBox(_preview, MessageType.None);
            if (_last.Length > 0)
            {
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                EditorGUILayout.TextArea(_last);
                EditorGUILayout.EndScrollView();
            }
        }
    }

    public static class MapBatchAssembler
    {
        const string MasterRel = "02.Content/02.중국판_컨텐츠/master/map_xml.csv";
        static readonly string[] RawRels = { "02.Content/00.Blender/00.원본모델/raw/Map", "02.Content/00.Blender/02.중국판원본모델/raw/Map" };

        sealed class Meta { public string Source = "", ModelAvailable = "", Glb = "", Smd = ""; }

        sealed class Row
        {
            public int MapId; public string Phase = "?"; public string Status = "";
            public List<string> Fail = new List<string>(), Warn = new List<string>();
            public string Info = "";
        }

        static Dictionary<int, Meta> ReadMaster(string work)
        {
            var d = new Dictionary<int, Meta>();
            var path = Path.Combine(work, MasterRel);
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 맵 일괄 조립: master 표가 없음 {path}"); return d; }
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            var head = lines[0].TrimStart('﻿').Split(',');
            int iId = Array.IndexOf(head, "map_id"), iSrc = Array.IndexOf(head, "source"), iAv = Array.IndexOf(head, "model_available"),
                iGlb = Array.IndexOf(head, "glb_found"), iSmd = Array.IndexOf(head, "smd_objects");
            foreach (var line in lines.Skip(1))
            {
                var c = line.Split(',');
                if (c.Length <= Math.Max(iId, iAv) || !int.TryParse(c[iId], out var id)) continue;
                d[id] = new Meta { Source = c[iSrc], ModelAvailable = c[iAv], Glb = iGlb >= 0 ? c[iGlb] : "", Smd = iSmd >= 0 ? c[iSmd] : "" };
            }
            return d;
        }

        static HashSet<int> XmlIds(string work)
        {
            var s = new HashSet<int>();
            foreach (var rel in RawRels)
            {
                var dir = Path.Combine(work, rel);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "map_*.xml"))
                {
                    var m = Regex.Match(Path.GetFileName(f), @"^map_(\d+)\.xml$");
                    if (m.Success) s.Add(int.Parse(m.Groups[1].Value));
                }
            }
            return s;
        }

        /// <summary>data/mission_maps.csv 의 미션 n 맵 번호 (자기 xml 이 없는 미션 맵 포함 — C5 2026-11-29)</summary>
        static IEnumerable<int> MissionMapIds(int n)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/mission_maps.csv"));
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 맵 일괄 조립: data/mission_maps.csv 가 없음 {path}"); yield break; }
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.StartsWith("#")) continue;
                var c = line.Split(',');
                if (c.Length > 2 && int.TryParse(c[0], out var k) && k == n && int.TryParse(c[2], out var id)) yield return id;
            }
        }

        static List<int> GameMapIds()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/maps.csv"));
            var ids = new List<int>();
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 맵 일괄 조립: data/maps.csv 가 없음 {path}"); return ids; }
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.StartsWith("#") || line.StartsWith("id,") || line.Trim().Length == 0) continue;
                if (int.TryParse(line.Split(',')[0], out var id)) ids.Add(id);
            }
            return ids;
        }

        /// <summary>목록 문법(MapBatchWindow 설명) → 맵 번호 (순서 유지·중복 제거)</summary>
        public static List<int> Resolve(string text, out List<string> errors)
        {
            errors = new List<string>();
            var ids = new List<int>();
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null) { errors.Add("02.Content 폴더를 찾지 못함"); return ids; }
            var meta = ReadMaster(work);
            HashSet<int> every = null;
            HashSet<int> Every() => every ?? (every = XmlIds(work));
            foreach (var tok in Regex.Split(text ?? "", @"[\s,]+").Where(t => t.Length > 0))
            {
                var t = tok.ToLowerInvariant();
                Match m;
                if (t == "kr") ids.AddRange(meta.Where(kv => kv.Value.Source == "둘다" || kv.Value.Source == "한국판").Select(kv => kv.Key).OrderBy(x => x));
                else if (t == "cn") ids.AddRange(meta.Where(kv => kv.Value.Source == "중국판").Select(kv => kv.Key).OrderBy(x => x));
                else if (t == "game") { ids.AddRange(GameMapIds()); ids.AddRange(MapSceneList.StageMapIds()); }   // + 장면 전용 무대 맵 (QA-40)
                else if (t == "stage") ids.AddRange(MapSceneList.StageMapIds());   // 장면 전용 무대 맵만 (data/scene_stage_maps.csv, QA-40)
                else if ((m = Regex.Match(t, @"^m(\d+)$")).Success)
                {
                    int n = int.Parse(m.Groups[1].Value);
                    // 자기 xml 이 없는 미션 맵도 포함 (data/mission_maps.csv — C5 2026-11-29)
                    ids.AddRange(Every().Where(x => x >= 10000 && x / 10000 == n).Union(MissionMapIds(n)).Distinct().OrderBy(x => x));
                }
                else if ((m = Regex.Match(t, @"^(\d+)-(\d+)$")).Success)
                {
                    long lo = long.Parse(m.Groups[1].Value), hi = long.Parse(m.Groups[2].Value);
                    ids.AddRange(Every().Where(x => x >= lo && x <= hi).OrderBy(x => x));
                }
                else if (int.TryParse(t, out var id)) ids.Add(id);
                else errors.Add($"모르는 항목 '{tok}'");
            }
            var seen = new HashSet<int>();
            return ids.Where(seen.Add).ToList();
        }

        /// <summary>마지막 Run 의 실패 맵 수 (-1 = 조립 전에 멈춤). 바탕화면 원클릭 업데이트(ExternalBuildRequest)가 실패면 빌드 전에 멈추려고 읽음</summary>
        public static int LastFailed { get; private set; }

        /// <summary>목록을 차례로 조립하고 결과표(한글)를 Console·Logs/map_batch_*.txt 에 남긴다. 결과표 문자열을 돌려줌</summary>
        public static string Run(IList<int> ids, bool skipAssembled)
        {
            LastFailed = -1;
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                Debug.LogError("[GhostX] 맵 일괄 조립: 02.Content 폴더를 찾지 못함");
                return "02.Content 폴더를 찾지 못함";
            }
            var meta = ReadMaster(work);
            // QA 18: 2단계 콘텐츠(spawns · NPC 배치)가 늘어난 뒤 맵을 조립하는 시점 — 몹 · NPC · 요괴병기 모델 · 스킬 이펙트 반입 검사 → 빠진 것 자동 반입 (못 한 것은 Error)
            var gate = ModelImportGate.EnsureAll("맵 일괄 조립");
            var rows = new List<Row>();
            var t0 = DateTime.Now;
            bool cancelled = false;
            try
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    if (EditorUtility.DisplayCancelableProgressBar("GhostX 맵 일괄 조립", $"{i + 1}/{ids.Count} · map_{id}", i / (float)ids.Count))
                    {
                        cancelled = true;
                        break;
                    }
                    var row = new Row { MapId = id };
                    rows.Add(row);
                    // 자기 xml 이 없는 미션 맵(map_<id % 1000>.xml 을 씀, 원작 exe 0x553290 — C5 2026-11-29)은 그 xml 의 master 행
                    if (meta.TryGetValue(id, out var mt) || (id >= 1000 && id % 1000 != 0 && meta.TryGetValue(id % 1000, out mt)))
                    {
                        row.Phase = mt.Source == "중국판" ? "2차" : "1차";
                        // smd 0 = 3D 모델 없이 판 그림만 있는 맵(던전 「미궁」 보스 방 map_904 — yo_ground_01 · yo_back_02, 10010004 와 같은 그림)은 N 이어도 조립 (C4 2026-11-29)
                        if (mt.ModelAvailable == "N" && mt.Smd == "0") row.Warn.Add("판 그림만 있는 맵(master smd 0)");
                        else if (mt.ModelAvailable == "N")
                        {
                            row.Fail.Add("master 모델 없음(N) — 조립 안 함");
                            continue;
                        }
                        else if (mt.ModelAvailable != "Y") row.Fail.Add($"master 모델 일부({mt.ModelAvailable} {mt.Glb}/{mt.Smd})");
                    }
                    else row.Warn.Add("master 표에 없음");

                    if (skipAssembled && File.Exists(LookdevSampleImporter.ToFull(MapAssembler.PrefabPath(id))))
                    {
                        row.Status = "건너뜀";
                        row.Info = "이미 프리팹 있음";
                        continue;
                    }

                    bool ok = false;
                    try { ok = MapAssembler.Assemble(id, interactive: false); }
                    catch (Exception e)
                    {
                        row.Fail.Add($"조립 예외 {e.GetType().Name}: {e.Message}");
                        Debug.LogException(e);
                    }
                    var rep = MapAssembler.LastReport;
                    if (!ok && rep != null && rep.Error != null) row.Fail.Add("조립 못 함: " + rep.Error);
                    else if (!ok && row.Fail.All(f => !f.StartsWith("조립 예외", StringComparison.Ordinal))) row.Fail.Add("조립 못 함");
                    if (ok && rep != null)
                    {
                        if (rep.Missing.Count > 0) row.Fail.Add($"원작 파일 없음 {rep.Missing.Count}개 ({string.Join(", ", rep.Missing.Take(5))}{(rep.Missing.Count > 5 ? " …" : "")})");
                        if (rep.ZLeftGroups > 0 || rep.ZAfter > 0) row.Fail.Add($"z-fighting 남음 (삼각형쌍 {rep.ZAfter} · 개체쌍 {rep.ZLeftGroups})");
                        if (rep.Rects == 0) row.Fail.Add("걷는 사각형 0");
                        if (rep.CnFilled.Count > 0) row.Warn.Add($"중국판 파일로 채움 {rep.CnFilled.Count}개");
                        row.Info = $"배치 {rep.Placed} · 바닥 콜라이더 {rep.Floors} · 걷는 사각형 {rep.Rects} · z {rep.ZBefore}→{rep.ZAfter}{(rep.XmlFromCn ? " · 중국판 xml" : "")}";
                    }
                    // 맵 수백 개를 돌면 임포트한 메시·텍스처가 쌓임 → 가끔 비움
                    if ((i + 1) % 10 == 0) EditorUtility.UnloadUnusedAssetsImmediate();
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            foreach (var r in rows)
                if (r.Status.Length == 0) r.Status = r.Fail.Count > 0 ? "실패" : r.Warn.Count > 0 ? "경고" : "통과";

            var sb = new StringBuilder();
            sb.AppendLine($"맵 일괄 조립 {DateTime.Now:yyyy-MM-dd HH:mm} · 목록 {ids.Count}개 · 처리 {rows.Count}개{(cancelled ? " (사용자 취소)" : "")} · {(DateTime.Now - t0).TotalSeconds:0}초");
            sb.AppendLine($"통과 {rows.Count(r => r.Status == "통과")} · 경고만 {rows.Count(r => r.Status == "경고")} · 실패 {rows.Count(r => r.Status == "실패")} · 건너뜀 {rows.Count(r => r.Status == "건너뜀")}");
            var reasons = rows.SelectMany(r => r.Fail).Select(f => Regex.Replace(Regex.Replace(f, @"\s*[(—].*$", ""), @"\s*\d+개$", "")).GroupBy(x => x).OrderByDescending(g => g.Count());
            if (reasons.Any()) sb.AppendLine("실패 사유: " + string.Join(" · ", reasons.Select(g => $"{g.Key} {g.Count()}")));
            sb.AppendLine(gate.Summary());
            sb.AppendLine();
            sb.AppendLine("맵\t차수\t결과\t사유\t내용");
            foreach (var r in rows)
                sb.AppendLine($"{r.MapId}\t{r.Phase}\t{r.Status}\t{string.Join(" · ", r.Fail)}{(r.Warn.Count > 0 ? (r.Fail.Count > 0 ? " | " : "") + "경고: " + string.Join(" · ", r.Warn) : "")}\t{r.Info}");
            if (cancelled) sb.AppendLine($"(취소로 조립 안 한 맵 {ids.Count - rows.Count}개: {string.Join(" ", ids.Skip(rows.Count).Take(30))}{(ids.Count - rows.Count > 30 ? " …" : "")})");
            var text = sb.ToString();

            try
            {
                var logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs"));
                Directory.CreateDirectory(logDir);
                var file = Path.Combine(logDir, $"map_batch_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                File.WriteAllText(file, text, new UTF8Encoding(true));
                text += $"\n결과 파일: {file}";
            }
            catch (Exception e) { Debug.LogError($"[GhostX] 맵 일괄 조립: 결과 파일을 쓰지 못함 — {e.Message}"); }

            int failed = rows.Count(r => r.Status == "실패");
            LastFailed = failed + (cancelled ? ids.Count - rows.Count : 0);   // 취소로 조립 안 한 맵도 실패로 셈
            if (failed > 0) Debug.LogError($"[GhostX] 맵 일괄 조립: 실패 {failed}개 — 아래 결과표의 사유 확인\n{text}");
            else Debug.Log($"[GhostX] 맵 일괄 조립 완료\n{text}");
            GxDialog.DisplayDialog("GhostX 맵 일괄 조립",
                $"처리 {rows.Count}/{ids.Count}개 · 통과 {rows.Count(r => r.Status == "통과")} · 경고만 {rows.Count(r => r.Status == "경고")} · 실패 {failed}{(cancelled ? " (취소)" : "")}\n" +
                $"{(gate.Ok ? "모델 반입 검사 통과" : $"모델 반입 검사 문제 {gate.Blocking.Count}건 (Console Error)")}{(gate.Imported.Count > 0 ? " · 자동 반입: " + string.Join(" · ", gate.Imported) : "")}\n" +
                "자세한 표는 Console 과 Logs/map_batch_*.txt.\n게임 맵을 다시 조립했다면 GhostX/Client/씬 만들기 를 다시 실행하세요.", "확인");
            return text;
        }
    }
}
