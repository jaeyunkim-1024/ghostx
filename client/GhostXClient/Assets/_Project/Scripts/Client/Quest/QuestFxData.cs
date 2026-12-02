using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GhostX.Shared.Data;
using UnityEngine;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 퀘스트 트리거 연출 · 이벤트 장면 · 미션 안내 화살표 표 (클라 표시 전용 — 서버가 안 읽음, dataVersion 밖).
    /// 원본: tools/data/gen_quest_fx.py → data/quest_fx_triggers.csv · quest_fx_scenes.csv · event_scenes.csv · event_scene_cams.csv ·
    /// event_scene_actors.csv · event_scene_actions.csv · mission_guide.csv → StreamingAssets/data (GhostX.Shared 빌드가 복사).
    /// 조사 지점 위치는 서버와 같은 GameData.Quests[q].TriggerPoints (quest_trigger_points.csv). 근거 27-이벤트장면_트리거_연출.md
    /// 좌표는 전부 게임 좌표(원작 −x·−z 로 바꾼 값), 카메라 각은 원작 단위(65536 = 360°).
    /// </summary>
    public static class QuestFxData
    {
        // ------------------------------------------------------------------ 자료 모양
        public sealed class CamKey
        {
            /// <summary>캐릭터 발 기준 더하기 (게임 좌표). (0,0,0) = 그 순간 카메라 자리</summary>
            public Vector3 Pos;
            /// <summary>(위아래, 좌우, 돌기) 원작 단위. (0,0,0) = 그 순간 카메라 각</summary>
            public Vector3 Rot;
            public float T;
        }

        /// <summary>trigger_cfg 의 ready/success 요소 하나</summary>
        public sealed class TrigElem
        {
            public int Quest;
            public bool Ready;   // false = success
            public string Kind = "", Name = "";
            public int Obj;
            /// <summary>ARGB (상위 바이트 = 불투명도). success 의 1 = 개체 동작 OBJ_ON</summary>
            public uint Alpha;
            public Vector3 Pos;
            public Vector3 Shake;
            public float Time;
            public int Index;
            public readonly List<CamKey> Keys = new List<CamKey>();
        }

        public sealed class Actor
        {
            public int Id;
            /// <summary>USRINFO · MOBINFO · NPCINFO · OBJINFO · CHAINFO</summary>
            public string Kind = "";
            public int Face;
            public string Model = "", ModelSrc = "", Parts = "";
            public int Arms, ArmsRemake;
            /// <summary>USRINFO = 원작 끝 숫자(뜻 미확인) · CHAINFO = 원작 +0x35 남자 1 / 여자 0 (첫 칸 &lt; 20000, 중국판 exe 0x4f1ae1 — QA-SCENE)</summary>
            public int Flag;
        }

        public sealed class Act
        {
            public int Seq;
            public float T;
            public int Actor;
            /// <summary>TXT EFT SND SKC MMOT USR MOB NPC CHA</summary>
            public string Kind = "";
            public string Verb = "", Text = "";
            public bool HasPos;
            public Vector3 P;
            public bool HasN1, HasN2;
            public int N1, N2;
            public bool HasF1;
            public float F1;
        }

        public sealed class Scene
        {
            public int Id;
            public string Origin = "";
            public float SceneTime;
            public readonly List<float> CamT = new List<float>();
            public readonly List<Vector3> CamP = new List<Vector3>();
            public readonly List<Vector3> CamR = new List<Vector3>();
            public readonly List<Actor> Actors = new List<Actor>();
            public readonly List<Act> Acts = new List<Act>();
        }

        public sealed class Guide
        {
            public int Map, Quest, State, Dir;
            public float X0, X1, Z0, Z1;
            public bool HasY;
            public float Y0, Y1;
        }

        // ------------------------------------------------------------------ 표
        static bool s_loaded;
        static readonly Dictionary<int, List<TrigElem>> s_trig = new Dictionary<int, List<TrigElem>>();
        static readonly Dictionary<string, int> s_links = new Dictionary<string, int>();
        static readonly Dictionary<int, Scene> s_scenes = new Dictionary<int, Scene>();
        static readonly Dictionary<int, List<Guide>> s_guide = new Dictionary<int, List<Guide>>();
        static readonly List<string> s_missing = new List<string>();

        /// <summary>표가 하나라도 없으면 그 기능은 안 됨 (Error 로그는 Load 가 한 번)</summary>
        public static bool Ok { get { Load(); return s_missing.Count == 0; } }

        public static IReadOnlyList<TrigElem> Triggers(int quest)
        {
            Load();
            return s_trig.TryGetValue(quest, out var l) ? (IReadOnlyList<TrigElem>)l : Array.Empty<TrigElem>();
        }

        /// <summary>when = accept · finish · mission · trigger · map · bossclear. 없으면 0</summary>
        public static int SceneFor(string when, int key)
        {
            Load();
            return s_links.TryGetValue(when + ":" + key, out var s) ? s : 0;
        }

        /// <summary>
        /// 장면 연결의 조건 퀘스트 (quest_fx_scenes.csv cond_quest, QA-40): 0 = 조건 없음.
        /// map 줄 = 그 퀘스트를 받았거나 끝냈으면 안 틈 · bossclear 줄 = 그 퀘스트가 진행 중일 때만 (원작 = 안내 퀘스트 [0x88f400] 비교 — 0x5709c3 · 0x573881 · 0x5738ad)
        /// </summary>
        public static int CondQuestFor(string when, int key)
        {
            Load();
            return s_linkCond.TryGetValue(when + ":" + key, out var q) ? q : 0;
        }

        static readonly Dictionary<string, int> s_linkCond = new Dictionary<string, int>();

        /// <summary>
        /// QA-40: 그 방(맵)에 처음 들어갈 때 트는 장면들 (quest_fx_scenes.csv when enter — 원작 서버가 보내던 장면, 캐릭터마다 한 번).
        /// 장면 번호 순 · cond = 그 퀘스트를 받았거나 끝낸 뒤에만 (0 = 조건 없음)
        /// </summary>
        public static IReadOnlyList<(int scene, int cond)> EnterScenes(int mapId)
        {
            Load();
            return s_enter.TryGetValue(mapId, out var l) ? (IReadOnlyList<(int, int)>)l : Array.Empty<(int, int)>();
        }

        static readonly Dictionary<int, List<(int scene, int cond)>> s_enter = new Dictionary<int, List<(int scene, int cond)>>();

        /// <summary>
        /// #36 (12-02): 미션 클리어 장면 다음에 이어 트는 장면들 (quest_fx_scenes.csv 같은 미션 번호의 둘째 줄부터, 표 순서) — 미션 11 → es52 다음 es53(양호실 트위너)
        /// </summary>
        public static IReadOnlyList<int> MissionFollowScenes(int mission)
        {
            Load();
            return s_missionFollow.TryGetValue(mission, out var l) ? (IReadOnlyList<int>)l : Array.Empty<int>();
        }

        static readonly Dictionary<int, List<int>> s_missionFollow = new Dictionary<int, List<int>>();

        /// <summary>
        /// QA-40: 장면 전용 무대 맵 (data/scene_stage_maps.csv — 원작 0x553290 처럼 장면 동안만 그 맵을 불러와 그 위에서 틂). 없으면 0 = 지금 맵.
        /// 표가 없으면 Error 한 번 · 0 (다른 연출은 그대로 — 이 표는 Ok 판정에 넣지 않음)
        /// </summary>
        public static int StageMapOf(int sceneId)
        {
            Load();
            if (s_stage == null)
            {
                s_stage = new Dictionary<int, int>();
                var path = Path.Combine(Application.streamingAssetsPath, "data", "scene_stage_maps.csv");
                if (!File.Exists(path)) Debug.LogError($"[GhostX] 장면 무대 맵 표가 없음: {path} → 무대 맵 없이 지금 맵에서 틂 (tools/data/gen_quest_fx.py → Shared 빌드로 복사)");
                else
                {
                    try { foreach (var r in CsvTable.Parse("scene_stage_maps.csv", File.ReadAllText(path)).Rows) s_stage[r.Int("scene")] = r.Int("stage_map"); }
                    catch (Exception e) { Debug.LogError($"[GhostX] 장면 무대 맵 표를 못 읽음: {e.Message} → 지금 맵에서 틂"); }
                }
            }
            return s_stage.TryGetValue(sceneId, out var m) ? m : 0;
        }

        static Dictionary<int, int> s_stage;

        public static Scene GetScene(int id)
        {
            Load();
            return s_scenes.TryGetValue(id, out var s) ? s : null;
        }

        public static IEnumerable<int> SceneIds { get { Load(); return s_scenes.Keys; } }

        public static IReadOnlyList<Guide> GuideOf(int map)
        {
            Load();
            return s_guide.TryGetValue(map, out var l) ? (IReadOnlyList<Guide>)l : Array.Empty<Guide>();
        }

        static CsvTable Table(string name)
        {
            var path = Path.Combine(Application.streamingAssetsPath, "data", name);
            if (!File.Exists(path)) { s_missing.Add(name); return null; }
            try { return CsvTable.Parse(name, File.ReadAllText(path)); }
            catch (Exception e)
            {
                Debug.LogError($"[GhostX] 퀘스트 연출 표 {name} 를 못 읽음: {e.Message}");
                s_missing.Add(name);
                return null;
            }
        }

        static float F(string s) => s.Length == 0 ? 0f : float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static int I(string s) => s.Length == 0 ? 0 : int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture);

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            try { LoadAll(); }
            catch (Exception e) { Debug.LogError($"[GhostX] 퀘스트 연출 표 읽기 실패 (연출이 안 나옴): {e.Message}"); s_missing.Add("(읽기 실패)"); }
            if (s_missing.Count > 0)
                Debug.LogError($"[GhostX] 퀘스트 연출 표 없음: {string.Join(", ", s_missing)} → python -I tools/data/gen_quest_fx.py 후 dotnet build server/src/GhostX.Shared. 퀘스트 연출·이벤트 장면·안내 화살표가 안 나옴");
            else
                Debug.Log($"[GhostX] 퀘스트 연출 표: 트리거 퀘스트 {s_trig.Count} · 장면 {s_scenes.Count} · 장면 연결 {s_links.Count} · 안내 맵 {s_guide.Count}");
        }

        static void LoadAll()
        {
            var t = Table("quest_fx_triggers.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    var e = new TrigElem
                    {
                        Quest = r.Int("quest"), Ready = r.Str("phase") == "ready", Kind = r.Str("kind"), Name = r.Str("name"),
                        Obj = I(r.Str("obj")), Alpha = r.Str("alpha").Length == 0 ? 0u : uint.Parse(r.Str("alpha"), CultureInfo.InvariantCulture),
                        Pos = new Vector3(F(r.Str("x")), F(r.Str("y")), F(r.Str("z"))),
                        Shake = new Vector3(F(r.Str("v1")), F(r.Str("v2")), F(r.Str("v3"))),
                        Time = F(r.Str("time")), Index = I(r.Str("index")),
                    };
                    var keys = r.Str("keys");
                    if (keys.Length > 0)
                        foreach (var k in keys.Split('|'))
                        {
                            var v = k.Split(' ');
                            if (v.Length != 7) { Debug.LogError($"[GhostX] {r.Where}: 카메라 키 칸 수 {v.Length} (7 이어야 함) → 그 키 뺌"); continue; }
                            e.Keys.Add(new CamKey { Pos = new Vector3(F(v[0]), F(v[1]), F(v[2])), Rot = new Vector3(F(v[3]), F(v[4]), F(v[5])), T = F(v[6]) });
                        }
                    if (!s_trig.TryGetValue(e.Quest, out var l)) s_trig[e.Quest] = l = new List<TrigElem>();
                    l.Add(e);
                }

            t = Table("quest_fx_scenes.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    var key = r.Str("when") + ":" + r.Int("key");
                    if (r.Str("when") == "enter")
                    {
                        // QA-40: 무대 방 첫 입장 장면 — 한 방에 여럿 (번호 작은 것부터)
                        if (!s_enter.TryGetValue(r.Int("key"), out var el)) s_enter[r.Int("key")] = el = new List<(int, int)>();
                        el.Add((r.Int("scene"), r.HasColumn("cond_quest") ? r.Int("cond_quest") : 0));
                        el.Sort((a, b) => a.scene.CompareTo(b.scene));
                        continue;
                    }
                    if (r.Str("when") == "mission" && s_links.ContainsKey(key))
                    {
                        // #36: 같은 미션 둘째 줄부터 = 클리어 장면 다음에 이어 틂 (표 순서)
                        if (!s_missionFollow.TryGetValue(r.Int("key"), out var fl)) s_missionFollow[r.Int("key")] = fl = new List<int>();
                        fl.Add(r.Int("scene"));
                        continue;
                    }
                    if (s_links.ContainsKey(key)) Debug.LogError($"[GhostX] {r.Where}: 장면 연결 {key} 중복 → 앞 줄 씀");
                    else
                    {
                        s_links[key] = r.Int("scene");
                        if (r.HasColumn("cond_quest")) s_linkCond[key] = r.Int("cond_quest");
                    }
                }

            t = Table("event_scenes.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    var s = new Scene { Id = r.Int("scene"), Origin = r.Str("origin"), SceneTime = r.Float("scenetime") };
                    s_scenes[s.Id] = s;
                }

            t = Table("event_scene_cams.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    if (!s_scenes.TryGetValue(r.Int("scene"), out var s)) continue;
                    s.CamT.Add(r.Float("time"));
                    s.CamP.Add(new Vector3(r.Float("x"), r.Float("y"), r.Float("z")));
                    s.CamR.Add(new Vector3(r.Int("pitch"), r.Int("yaw"), r.Int("roll")));
                }

            t = Table("event_scene_actors.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    if (!s_scenes.TryGetValue(r.Int("scene"), out var s)) continue;
                    s.Actors.Add(new Actor
                    {
                        Id = r.Int("actor"), Kind = r.Str("kind"), Face = I(r.Str("face")), Model = r.Str("model"), ModelSrc = r.Str("model_src"),
                        Parts = r.Str("parts"), Arms = I(r.Str("arms")), ArmsRemake = I(r.Str("arms_remake")), Flag = I(r.Str("flag")),
                    });
                }

            t = Table("event_scene_actions.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    if (!s_scenes.TryGetValue(r.Int("scene"), out var s)) continue;
                    var a = new Act
                    {
                        Seq = r.Int("seq"), T = r.Float("time"), Actor = r.Int("actor"), Kind = r.Str("kind"), Verb = r.Str("verb"), Text = r.Str("text"),
                    };
                    if (r.Str("x").Length > 0) { a.HasPos = true; a.P = new Vector3(r.Float("x"), r.Float("y"), r.Float("z")); }
                    if (r.Str("n1").Length > 0) { a.HasN1 = true; a.N1 = r.Int("n1"); }
                    if (r.Str("n2").Length > 0) { a.HasN2 = true; a.N2 = r.Int("n2"); }
                    if (r.Str("f1").Length > 0) { a.HasF1 = true; a.F1 = r.Float("f1"); }
                    s.Acts.Add(a);
                }
            // 원작 장면 갱신은 동작 줄 순서대로 BeginTime 이 지난 것을 실행 → 시각 순(같으면 줄 순)으로 정렬
            foreach (var s in s_scenes.Values) s.Acts.Sort((x, y) => x.T != y.T ? x.T.CompareTo(y.T) : x.Seq.CompareTo(y.Seq));

            t = Table("mission_guide.csv");
            if (t != null)
                foreach (var r in t.Rows)
                {
                    var g = new Guide
                    {
                        Map = r.Int("map"), Quest = r.Int("quest"), State = r.Int("state"), Dir = r.Int("dir"),
                        X0 = r.Float("x0"), X1 = r.Float("x1"), Z0 = r.Float("z0"), Z1 = r.Float("z1"),
                    };
                    if (r.Str("y0").Length > 0) { g.HasY = true; g.Y0 = r.Float("y0"); g.Y1 = r.Float("y1"); }
                    if (!s_guide.TryGetValue(g.Map, out var l)) s_guide[g.Map] = l = new List<Guide>();
                    l.Add(g);
                }
        }
    }
}
