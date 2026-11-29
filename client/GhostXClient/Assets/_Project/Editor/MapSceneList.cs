using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 게임 맵 목록 = 서버와 같은 data/maps.csv (2026-11-29 C3 — 예전 하드코딩 목록 MapAssembler.IndoorTownMapIds · DungeonMapMenu.MissionRoomMapIds 대신).
    /// 씬 이름 규칙 (NetPump.TownSceneFor · DungeonSceneFor · FieldSceneFor 와 같음):
    ///   town 120 = Town · 그 밖 town = Town_&lt;id&gt; / dungeon 10010004 = Dungeon · 그 밖 dungeon = Dungeon_&lt;id&gt; / field = Field_&lt;id&gt; (C7 필드 맵 시스템).
    /// 씬 만들기(ClientSceneBuilder)는 프리팹이 조립된 맵만 씬을 만든다.
    /// </summary>
    public static class MapSceneList
    {
        public const int MainTownMapId = 120;
        public const int MainDungeonMapId = 10010004;

        public readonly struct Row
        {
            public readonly int Id;
            public readonly string Kind;   // town · dungeon · field (maps.csv kind 열 그대로, 소문자)
            public readonly string Name;
            public Row(int id, string kind, string name) { Id = id; Kind = kind; Name = name; }
        }

        public static string CsvPath => Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/maps.csv"));

        /// <summary>maps.csv 행 전부 (파일 순서). 없거나 읽을 수 없으면 Error 로그 후 빈 목록</summary>
        public static List<Row> Rows()
        {
            var rows = new List<Row>();
            var path = CsvPath;
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 게임 맵 목록 data/maps.csv 가 없음: {path} → 마을 · 던전 씬 목록이 비어 있음"); return rows; }
            int kindCol = -1, nameCol = -1;
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                var c = line.Split(',');
                if (c[0].Trim() == "id")
                {
                    for (int i = 0; i < c.Length; i++)
                    {
                        if (c[i].Trim() == "kind") kindCol = i;
                        if (c[i].Trim() == "name") nameCol = i;
                    }
                    continue;
                }
                if (kindCol < 0 || c.Length <= kindCol || !int.TryParse(c[0], out var id)) continue;
                rows.Add(new Row(id, c[kindCol].Trim().ToLowerInvariant(), nameCol >= 0 && c.Length > nameCol ? c[nameCol].Trim() : ""));
            }
            if (kindCol < 0) Debug.LogError($"[GhostX] data/maps.csv 머리 줄에 kind 열이 없음: {path}");
            return rows;
        }

        /// <summary>그 종류의 맵 번호 (kind = town · dungeon · field)</summary>
        public static int[] Ids(string kind)
        {
            var ids = new List<int>();
            foreach (var r in Rows()) if (r.Kind == kind) ids.Add(r.Id);
            return ids.ToArray();
        }

        /// <summary>
        /// 장면 전용 무대 맵 (QA-40 — data/scene_stage_maps.csv stage_map 열, 중복 없음). 맵 일괄 조립 game · stage 목록에 들어가고
        /// 씬 만들기가 맵마다 프리팹만 든 Stage_&lt;id&gt; 씬을 만든다 (클라 QuestFxStage 가 장면 동안 덧붙여 불러옴). 표가 없으면 Error 후 빈 목록
        /// </summary>
        public static List<int> StageMapIds()
        {
            var ids = new List<int>();
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/scene_stage_maps.csv"));
            if (!File.Exists(path)) { Debug.LogError($"[GhostX] 장면 무대 맵 표 data/scene_stage_maps.csv 가 없음: {path} (tools/data/gen_quest_fx.py)"); return ids; }
            int col = -1;
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                var c = line.Split(',');
                if (c[0].Trim() == "scene") { col = System.Array.IndexOf(c, "stage_map"); continue; }
                if (col < 0 || c.Length <= col || !int.TryParse(c[col].Trim(), out var id)) continue;
                if (!ids.Contains(id)) ids.Add(id);
            }
            return ids;
        }

        public static string StageSceneName(int id) => $"Stage_{id}";

        /// <summary>맵 하나의 씬 이름. 120 · 10010004 는 기본 씬(Town · Dungeon — 따로 만듦), 모르는 종류는 null</summary>
        public static string SceneName(int id, string kind)
        {
            switch (kind)
            {
                case "town": return id == MainTownMapId ? "Town" : $"Town_{id}";
                case "dungeon": return id == MainDungeonMapId ? "Dungeon" : $"Dungeon_{id}";
                case "field": return $"Field_{id}";
                default: return null;
            }
        }
    }
}
