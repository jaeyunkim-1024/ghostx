using System.Collections.Generic;
using GhostX.Client.Town;
using GhostX.Client.View;
using GhostX.Client.View.Fx;
using UnityEngine;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// QuestFx 구현 — 퀘스트 트리거 연출(trigger_cfg) · 이벤트 장면 · 미션 안내 화살표. 근거 27-이벤트장면_트리거_연출.md
    ///
    /// 상태는 정적(맵을 옮겨도 남음): 진행 중인 조사 퀘스트(ready), 이미 조사한 지점, 안내 상태, 기다리는 장면.
    /// 필드 씬(TownController.QuestFx.cs)이 Attach(문맥) → 매 프레임 Tick → 씬이 없어지면 Detach.
    ///
    /// 조사 지점 (원작 0x5851e0 → 0x53cfa0, 키 = 퀘스트×1000 + code):
    ///   지점이 그 맵에 있을 때 = code 0 → 지점에 trigger_0, code ≠ 0 → 지점 + (0,2,0) 에 trigger_2 · ready 적용(개체 투명도·이펙트·off).
    ///   원작은 이펙트 손잡이를 성공 때까지 보관 → 리메이크는 끝나면 다시 틀어 계속 보이게 (추정: 원작 이펙트 관리자의 반복 여부 미확인).
    /// 조사 성공 (0x53f4e0 · 0x53f5e0): code 0 이면 trigger_0 지우고 trigger_1 · ready 이펙트 지움 → escene 있으면 장면만 →
    ///   아니면 입력 잠금 + 경로 카메라(cam 키, 없으면 기본 3키) → eff(playtrans* = 변신 — 리메이크에 변신 없음, Error) → snd → shake → map.
    /// </summary>
    public static class QuestFxRunner
    {
        // ------------------------------------------------------------------ 정적 상태 (맵 사이 유지)
        static readonly HashSet<int> s_ready = new HashSet<int>();
        static readonly HashSet<int> s_doneKeys = new HashSet<int>();   // 조사 성공한 지점 (퀘스트×1000+code)
        static readonly Queue<int> s_pendingScenes = new Queue<int>();
        static int s_guideQuest, s_guideState;

        // ------------------------------------------------------------------ 씬 문맥
        static QuestFxContext s_ctx;
        static readonly Dictionary<int, PointFx> s_points = new Dictionary<int, PointFx>();
        static EventScenePlayer s_scene;
        static MissionGuideArrow s_arrow;

        // 조사 성공 경로 카메라
        static readonly List<float> s_camT = new List<float>();
        static readonly List<Vector3> s_camP = new List<Vector3>();
        static readonly List<Vector3> s_camR = new List<Vector3>();
        static float s_camStart = -10f, s_camEnd = -10f, s_lockUntil = -10f;
        static int s_camSeg;

        const float AngleUnit = OriginalPathCamera.AngleUnit;
        /// <summary>조사 지점 개체 위 trigger_2 높이 (0x53cfee~ +2.0)</summary>
        const float ObjMarkerUp = 2f;

        sealed class PointFx
        {
            public int Quest, Code;
            public Vector3 Pos;
            public string Marker;
            public Vector3 MarkerPos;
            public OriginalFx MarkerFx;
            public readonly List<(string name, Vector3 pos, OriginalFx fx)> ReadyFx = new List<(string, Vector3, OriginalFx)>();
            /// <summary>ready &lt;off&gt; — 가까이 갔을 때 개체 강조(0x557340) 안 함</summary>
            public bool NoHighlight;
        }

        public static bool Busy => (s_scene != null && !s_scene.Done) || s_starting || Time.time < s_lockUntil;

        // 이벤트 장면 화면 전환 (QA 37, 사용자 2026-11-29): 시작 = 페이드아웃 → 장면 만들기(첫 프레임 준비) → 페이드인,
        // 끝(시간 다 됨 · Esc) = 페이드아웃 → 정리(Finish) → 잠깐 뒤 페이드인. 맵 이동 페이드 중이거나 장면이 연달아 오면 ScreenFade.Transition 이 한 번으로 이음.
        /// <summary>장면 끝 페이드 뒤 걷기 전 잠깐 덮어 두는 시간 — 그 사이 다음 장면 · 맵 이동(튜토리얼 끝 등)이 오면 페이드 한 번으로 이어짐</summary>
        const float SceneEndHold = 0.1f;
        static bool s_starting, s_ending;
        static int s_fadeGen;   // 맵을 떠나면(Detach) 올려서, 늦게 도는 전환 콜백이 옛 맵 문맥을 건드리지 않게

        // ------------------------------------------------------------------ 서버 장면 보호 알림 (사용자 지정 2026-11-30 — 장면 동안 몬스터 상호작용 없음, C2S_SafeState)
        /// <summary>장면 보호 시작/끝을 서버에 보냄 (on, 장면 번호 — 0 = 장면 없는 잠금, 남은 예상 초). TownController.QuestFx 가 연결</summary>
        public static System.Action<bool, int, float> SendSafe;
        static bool s_safeSent;
        static int s_safeScene = -1;
        static QuestFxData.Scene s_startingScene;

        /// <summary>Busy 동안 서버가 알아야 할 (장면 번호, 남은 예상 초)</summary>
        static (int scene, float seconds) SafeInfo()
        {
            if (s_scene != null && !s_scene.Done) return (s_scene.SceneId, s_scene.Remaining);
            if (s_starting && s_startingScene != null) return (s_startingScene.Id, s_startingScene.SceneTime);
            return (0, Mathf.Max(0f, s_lockUntil - Time.time, s_camEnd - Time.time));
        }

        /// <summary>Tick 끝 · Detach: Busy 가 바뀌거나 장면 번호가 바뀌면 서버에 알림</summary>
        static void SyncSafe(bool busy)
        {
            if (busy)
            {
                var (scene, sec) = SafeInfo();
                if (s_safeSent && scene == s_safeScene) return;
                s_safeSent = true; s_safeScene = scene;
                if (SendSafe != null) SendSafe(true, scene, sec);
                else Debug.LogError($"[GhostX] 이벤트 장면 es{scene}: 서버 장면 보호 알림 길이 없음 (SendSafe 미연결) → 장면 중 몬스터에 맞을 수 있음");
                return;
            }
            if (!s_safeSent) return;
            s_safeSent = false;
            if (SendSafe != null) SendSafe(false, s_safeScene, 0f);
            s_safeScene = -1;
        }

        static void StartSceneFaded(QuestFxData.Scene sc)
        {
            s_starting = true;
            s_startingScene = sc;
            int gen = s_fadeGen;
            GhostX.Client.UI.ScreenFade.Transition(() =>
            {
                if (gen != s_fadeGen) return;   // 그 사이 맵을 떠남 (Detach 가 s_starting 을 풀었음)
                if (s_ctx == null) { s_starting = false; return; }
                // 장면 전용 무대 맵 (QA-40): 필요하면 불러온 뒤 시작 — 그동안 s_starting 유지(Busy)
                if (QuestFxStage.Begin(sc.Id, s_ctx.MapId, () =>
                    {
                        if (gen != s_fadeGen) { QuestFxStage.End(); return; }
                        s_starting = false;
                        if (s_ctx != null) s_scene = new EventScenePlayer(s_ctx, sc);
                    })) return;
                s_starting = false;
                s_scene = new EventScenePlayer(s_ctx, sc);
            });
        }

        static void EndSceneFaded()
        {
            if (s_ending || s_scene == null || s_scene.Done) return;
            s_ending = true;
            var sc = s_scene;
            GhostX.Client.UI.ScreenFade.Transition(() => { if (!sc.Done) sc.Finish(); QuestFxStage.End(); }, SceneEndHold);   // 무대 맵 내림 (QA-40)
        }

        /// <summary>장면이 돌거나 틀 차례를 기다리는 중 (맵 입장 장면 대기 포함) — 미션 결과는 이게 끝난 뒤 (원작: 보스 처치 장면 끝 → 0x4a8960 결과 요청, QA-40)</summary>
        public static bool ScenePending => Busy || s_pendingScenes.Count > 0 || s_mapScene != 0 || s_enterMap != 0;

        // ------------------------------------------------------------------ 무대 방 첫 입장 장면 (QA-40 — 원작 서버가 보내던 장면 0x591dd5, 캐릭터마다 한 번)
        /// <summary>서버가 준 본 장면 목록 (S2C_SceneSeenList — 로그인마다 새로). null = 아직 못 받음</summary>
        static HashSet<int> s_seen;
        /// <summary>본 장면을 서버에 알리기 (TownController.QuestFx 가 C2S_SceneSeen 으로 연결)</summary>
        public static System.Action<int> SendSeen;
        /// <summary>들어온 방 — 본 목록 · 퀘스트 기록을 받을 때까지 기다렸다가 고름 (0 = 없음)</summary>
        static int s_enterMap;
        static float s_enterSince;
        const float EnterWaitMax = 10f;

        public static void SetSeenScenes(IEnumerable<int> scenes)
        {
            s_seen = new HashSet<int>(scenes ?? System.Array.Empty<int>());
            Debug.Log($"[GhostX] 본 이벤트 장면 {s_seen.Count}개 (서버 기록)");
        }

        static void StartEnterScene(int mapId)
        {
            s_enterMap = QuestFxData.EnterScenes(mapId).Count > 0 ? mapId : 0;
            s_enterSince = Time.time;
        }

        /// <summary>그 방 첫 입장 장면 중 안 본 것 · 조건 맞는 것 하나 (번호 작은 것) — 원작은 서버가 보냄, 리메이크는 방 입장으로 (추정 · 대조표 §6)</summary>
        static void TickEnterScene()
        {
            if (s_enterMap == 0) return;
            var list = QuestFxData.EnterScenes(s_enterMap);
            bool needQuest = false;
            foreach (var (_, c) in list) if (c != 0) needQuest = true;
            if (s_seen == null || (needQuest && QuestStage(list[0].cond != 0 ? list[0].cond : 1) < 0))
            {
                if (Time.time - s_enterSince < EnterWaitMax) return;
                Debug.LogError($"[GhostX] 맵 {s_enterMap} 첫 입장 장면: {EnterWaitMax}초가 지나도 본 장면 목록/퀘스트 기록을 못 받음 → 이번 입장엔 안 틈");
                s_enterMap = 0;
                return;
            }
            int map = s_enterMap;
            s_enterMap = 0;
            foreach (var (s, c) in list)
            {
                if (s_seen.Contains(s)) continue;
                if (c != 0 && QuestStage(c) < 1) continue;
                s_seen.Add(s);
                if (SendSeen != null) SendSeen(s);
                else Debug.LogError($"[GhostX] 이벤트 장면 es{s}: 본 기록을 서버에 보낼 길이 없음 (SendSeen 미연결) → 다음 접속 때 다시 나올 수 있음");
                QueueScene(s, $"맵 {map} 첫 입장 (원작 서버 장면 — 캐릭터마다 한 번)");
                return;   // 한 번 들어올 때 하나 (같은 방 여럿이면 다음 입장 때)
            }
        }

        // ------------------------------------------------------------------ 맵 입장 장면 (QA-40)
        /// <summary>
        /// 원작 맵 셋업 0x56ea10 → 0x5709c3: 맵 10122(미션 1 루나의 방) = 줄 「4 0」(바로 입력 잠금) · 「7 3 7」(3초 뒤 잠금 풀고 es7 — 기지에서 깨어남,
        /// 루나 「우리와 함께 하고픈 맘이 나면 저를 다시 찾아 오세요」 → 퀘스트 1 「결심이 섰나요?」). 안내 퀘스트 [0x88f400] = 1 이면 줄을 안 넣음.
        /// 리메이크 = quest_fx_scenes.csv when map · cond_quest (그 퀘스트를 받았거나 끝냈으면 안 틈 — 원작 안내 퀘스트는 서버 패킷 순서에 달려 있어 확인 못 함, 추정)
        /// </summary>
        const float MapSceneDelay = 3f;
        static int s_mapScene, s_mapSceneQuest;
        static float s_mapSceneAt;

        /// <summary>퀘스트 상태 0 = 안 받음 · 1 = 진행 중(진행 · 달성) · 2 = 완료. 문맥이 없으면 -1</summary>
        static int QuestStage(int q) => s_ctx != null && s_ctx.QuestStage != null ? s_ctx.QuestStage(q) : -1;

        static void StartMapScene(int mapId)
        {
            int s = QuestFxData.SceneFor("map", mapId);
            if (s == 0) return;
            int q = QuestFxData.CondQuestFor("map", mapId);
            int st = q != 0 ? QuestStage(q) : 0;
            if (st > 0) { Debug.Log($"[GhostX] 맵 {mapId} 입장 장면 es{s}: 퀘스트 {q} 를 이미 받음/끝냄 → 안 틈 (원작 0x5709c3 안내 퀘스트 조건)"); return; }
            if (st < 0) Debug.LogError($"[GhostX] 맵 {mapId} 입장 장면 es{s}: 퀘스트 상태를 알 수 없음(문맥 QuestStage 없음) → 3초 뒤 다시 확인");
            s_mapScene = s; s_mapSceneQuest = q;
            s_mapSceneAt = Time.time + MapSceneDelay;
            s_lockUntil = Mathf.Max(s_lockUntil, s_mapSceneAt);   // 「4 0」 입력 잠금 → 「7 3 N」 에서 풂
            Debug.Log($"[GhostX] 맵 {mapId} 입장 → {MapSceneDelay}초 입력 잠금 뒤 이벤트 장면 es{s} (원작 맵 입장 줄 4 0 · 7 3 {s})");
        }

        static void TickMapScene()
        {
            if (s_mapScene == 0 || Time.time < s_mapSceneAt) return;
            int s = s_mapScene, q = s_mapSceneQuest;
            s_mapScene = 0;
            int st = q != 0 ? QuestStage(q) : 0;
            if (st > 0) { Debug.Log($"[GhostX] 맵 입장 장면 es{s}: 기다리는 동안 퀘스트 {q} 를 받음 → 안 틈"); return; }
            if (st < 0) Debug.LogError($"[GhostX] 맵 입장 장면 es{s}: 퀘스트 {q} 상태를 끝내 모름 → 원작 기본(안내 퀘스트 ≠ {q})대로 틈");
            QueueScene(s, "맵 입장 (원작 0x5709c3)");
        }

        /// <summary>
        /// 보스 처치 장면 (QA-40, 원작 0x5735b0): 미션 끝 알림 0x58a(0) → 지금 방(맵) 번호 표 → 장면 → 끝나면 결과 요청(0x4a8960 = 0x1f43). 표 23줄 = quest_fx_scenes.csv when bossclear.
        /// 리메이크 = S2C_DungeonClear(그 방 보스 처치) 때 부르고, 미션 결과 창은 장면이 끝난 뒤 (TownController.Mission). 틀었으면 true
        /// </summary>
        public static bool BossCleared(int mapId)
        {
            int s = QuestFxData.SceneFor("bossclear", mapId);
            if (s == 0) return false;
            int q = QuestFxData.CondQuestFor("bossclear", mapId);
            if (q != 0)
            {
                int st = QuestStage(q);
                if (st < 0) { Debug.LogError($"[GhostX] 방 {mapId} 보스 처치 장면 es{s}: 퀘스트 {q} 상태를 알 수 없음 → 안 틈"); return false; }
                if (st != 1) { Debug.Log($"[GhostX] 방 {mapId} 보스 처치 장면 es{s}: 퀘스트 {q} 진행 중이 아님 → 안 틈 (원작 안내 퀘스트 조건 0x573881 · 0x5738ad)"); return false; }
            }
            QueueScene(s, $"방 {mapId} 보스 처치 (원작 0x5735b0)");
            return true;
        }

        /// <summary>지금 안내 상태 (진행창 · 개발 창용)</summary>
        public static (int quest, int state) Guide => (s_guideQuest, s_guideState);

        // ------------------------------------------------------------------ 진입점 (QuestFx)

        public static void Accepted(int q)
        {
            int s = QuestFxData.SceneFor("accept", q);
            if (s != 0) QueueScene(s, $"퀘스트 {q} 수락");
        }

        public static void Ready(int q)
        {
            if (!s_ready.Add(q)) return;
            if (s_ctx != null) ApplyReady(q);
        }

        public static void Success(int q, int code)
        {
            if (s_ctx == null) { Debug.LogError($"[GhostX] 퀘스트 {q} 조사 성공 연출: 필드 씬이 없어 못 틈"); return; }
            PointFx pt = null;
            foreach (var p in s_points.Values)
                if (p.Quest == q && (code < 0 || p.Code == code)) { pt = p; break; }
            int c = pt != null ? pt.Code : code;
            if (c >= 0) s_doneKeys.Add(q * 1000 + c);
            RunSuccess(q, pt);
            if (pt != null) RemovePoint(pt);
        }

        public static void Finished(int q)
        {
            ClearQuest(q);
            int s = QuestFxData.SceneFor("finish", q);
            if (s != 0) QueueScene(s, $"퀘스트 {q} 완료");
        }

        public static void Removed(int q) => ClearQuest(q);

        /// <summary>
        /// 미션 클리어 장면 (원작 0x49b0e0 표 — 미션 1 → es9 「루나: 역시 대단해」 · 3 → es21 「트위너: 수고하셨습니다」 …, 표의 장면은 전부 클리어 · 보스 처치 뒤 대사).
        /// 원작에서 0x49b0e0 을 부르는 곳은 0x48b570 한 곳 = 미션 클리어 보상 상자 창(item_chest_dice · 패킷 0x1f4a → 0x59c430 → 창 0x48b480)을 닫을 때 (QA-FLOW 2026-11-29 확인).
        /// 예전엔 "미션 입장 장면"으로 잘못 읽어 미션 1 시작(튜토리얼 직후 루나의 방)에 쇼핑타운 상인들이 고맙다고 인사하는 장면이 나왔음 (QA #33).
        /// 리메이크엔 보상 상자 창이 없어 결과 창 → 랭킹2 를 닫을 때 부름 (TownController.Mission — 자리 추정)
        /// </summary>
        public static void MissionCleared(int m, int mapId)
        {
            int s = QuestFxData.SceneFor("mission", m);
            if (s == 0) return;
            // 미션 1·10·28·29 는 장면 전에 0x553290(맵 120·906·235·26) = 맵 불러오기(11 문서 §1-2 의 0x553290(11, 1) 과 같은 함수) — 그 맵 무대의 장면
            // (es9 좌표 · 카메라 = 맵 120 쇼핑타운, 장면 끝 0x557720 갈래 9 가 맵 120 의 원작 (21, 0, 14) 에 세움).
            // QA-SCENE 2026-11-29 (QA #30): 지금 방에서 틀면 카메라가 무대 맵 좌표를 찍어 배경 · 배우 없이 회색 → 리메이크는 맵을 따로 불러오지 않으므로
            //   무대 맵(미션 방은 원래 맵 = 번호 % 10000)에 들어갈 때까지 기다렸다가 틈. 미션 1 은 클리어 뒤 귀환 맵(ok_map 120)이 곧 무대.
            // QA-40: 장면 전용 무대 맵이 있는 장면(미션 10 → 906 · 29 → 26, data/scene_stage_maps.csv)은 바로 틂 — 그 맵을 장면 동안 불러옴(QuestFxStage, 원작 0x553290)
            // #36 (12-02): 클리어 장면 다음에 이어 트는 장면(미션 11 → es53 양호실 트위너) — 각자 무대 맵이 있으면 QuestFxStage 가 불러옴
            var follow = QuestFxData.MissionFollowScenes(m);
            if (QuestFxData.StageMapOf(s) != 0)
            {
                QueueScene(s, $"미션 {m} 클리어 (무대 맵 {QuestFxData.StageMapOf(s)} 불러옴)");
                foreach (var f in follow) QueueScene(f, $"미션 {m} 클리어 장면 es{s} 다음");
                return;
            }
            int stage = StageMapOfMission(m);
            if (stage != 0 && MapBase(mapId) != stage)
            {
                bool exists = false;
                foreach (var id in GhostX.Client.ClientData.Data.Maps.Keys) if (MapBase(id) == stage) { exists = true; break; }
                if (!exists) { Debug.LogError($"[GhostX] 미션 {m} 클리어 장면 es{s}: 원작 무대 맵 {stage} 이 리메이크 맵 표에 없음 → 장면을 못 틈 (맵 조립 필요 — 대조표 이벤트장면_원작대조.md)"); return; }
                // s_stageScenes 는 뒤에서부터 꺼내므로 뒤따르는 장면을 먼저(거꾸로) 넣고 클리어 장면을 마지막에 → 클리어 장면 · 뒤따르는 장면 순으로 틂
                for (int i = follow.Count - 1; i >= 0; i--) s_stageScenes.Add((follow[i], stage));
                s_stageScenes.Add((s, stage));
                Debug.Log($"[GhostX] 미션 {m} 클리어 → 이벤트 장면 es{s} 은 원작 무대 맵 {stage} 장면 — 그 맵에 들어가면 틈 (지금 맵 {mapId})");
                return;
            }
            QueueScene(s, $"미션 {m} 클리어");
            foreach (var f in follow) QueueScene(f, $"미션 {m} 클리어 장면 es{s} 다음");
        }

        /// <summary>미션 클리어 장면의 원작 무대 맵 (0x49b153 · 0x49b234 · 0x49b39a · 0x49b3cf 의 0x553290 인자), 없으면 0 = 지금 맵</summary>
        public static int StageMapOfMission(int m) => GhostX.Shared.Rules.MissionRules.ClearStageMap(m);   // 서버 나가기 목적지와 같은 표 (Shared)

        /// <summary>원래 맵 번호 (미션 방 = 미션×10000 + 원래 맵 → % 10000)</summary>
        static int MapBase(int id) => id >= 10000 ? id % 10000 : id;

        /// <summary>무대 맵에 들어가길 기다리는 장면 (QA-SCENE — 맵을 옮겨도 남음)</summary>
        static readonly List<(int scene, int stage)> s_stageScenes = new List<(int, int)>();

        public static void SetGuide(int q, int state)
        {
            s_guideQuest = q; s_guideState = state;
        }

        /// <summary>장면 틀기 (퀘스트 연결 · 개발 창). 지금 장면이 끝나면 차례로</summary>
        public static void PlayScene(int sceneId, string why) => QueueScene(sceneId, why);

        static void QueueScene(int sceneId, string why)
        {
            if (QuestFxData.GetScene(sceneId) == null) { Debug.LogError($"[GhostX] {why}: 이벤트 장면 {sceneId} 이 표에 없음 (event_scenes.csv)"); return; }
            Debug.Log($"[GhostX] {why} → 이벤트 장면 es{sceneId}");
            s_pendingScenes.Enqueue(sceneId);
        }

        static void ClearQuest(int q)
        {
            s_ready.Remove(q);
            s_doneKeys.RemoveWhere(k => k / 1000 == q);
            var rm = new List<PointFx>();
            foreach (var p in s_points.Values) if (p.Quest == q) rm.Add(p);
            foreach (var p in rm) RemovePoint(p);
        }

        // ------------------------------------------------------------------ 씬 붙이기

        public static void Attach(QuestFxContext ctx)
        {
            Detach();
            s_ctx = ctx;
            if (!QuestFxData.Ok) return;
            foreach (var q in s_ready) ApplyReady(q);
            s_arrow = new MissionGuideArrow(ctx.UiRoot, ctx.MapId);
            // 무대 맵에 들어오면 기다리던 클리어 장면 (QA-SCENE #30)
            for (int i = s_stageScenes.Count - 1; i >= 0; i--)
                if (s_stageScenes[i].stage == MapBase(ctx.MapId))
                {
                    QueueScene(s_stageScenes[i].scene, $"원작 무대 맵 {ctx.MapId} 도착");
                    s_stageScenes.RemoveAt(i);
                }
            StartMapScene(ctx.MapId);   // 맵 입장 장면 (QA-40, 원작 0x5709c3)
            StartEnterScene(ctx.MapId); // 무대 방 첫 입장 장면 (QA-40, 원작 서버 장면)
        }

        /// <summary>그 씬의 문맥일 때만 뗌 (다음 씬이 이미 붙였으면 그대로)</summary>
        public static void Detach(QuestFxContext owner)
        {
            if (owner != null && owner == s_ctx) Detach();
        }

        public static void Detach()
        {
            if (s_scene != null && !s_scene.Done) s_scene.Finish();
            s_scene = null;
            QuestFxStage.End();   // 무대 맵 내림 (QA-40)
            s_fadeGen++; s_starting = false; s_ending = false;   // 진행 중이던 장면 화면 전환 콜백은 무시 (QA 37)
            s_sel = null;   // 맵 개체는 씬과 함께 없어짐
            foreach (var p in s_points.Values) DestroyPointFx(p);
            s_points.Clear();
            s_arrow?.Dispose();
            s_arrow = null;
            s_camEnd = s_lockUntil = -10f;
            s_mapScene = 0;   // 맵 입장 장면은 그 맵에서만 (QA-40)
            s_enterMap = 0;
            s_ctx = null;
            s_startingScene = null;
            SyncSafe(false);   // 맵을 떠남 = 장면 보호 끝 (서버도 방을 떠날 때 풂)
        }

        public static void Tick(float dt)
        {
            if (s_ctx == null) return;
            TickMapScene();   // 맵 입장 장면 3초 대기 (QA-40)
            TickEnterScene(); // 무대 방 첫 입장 장면 (QA-40)
            // 장면
            if (s_scene != null)
            {
                // 건너뛰기 = Esc, 빌드 종류 상관없이 항상 (사용자 결정 U3 2026-11-28 — 원작엔 없음(추정)). 장면 끝과 같은 정리(Finish):
                // 배우·이펙트·자막 지움 · 진짜 캐릭터 다시 보임 · 카메라는 DriveCamera 가 false → 따라가는 카메라 복귀 · Busy 풀림(입력 잠금 해제) · 다음 장면 차례
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame && !s_scene.Done && !s_ending) { Debug.Log($"[GhostX] 이벤트 장면 es{s_scene.SceneId} 건너뜀 (Esc — 사용자 결정 U3)"); EndSceneFaded(); }
                s_scene.Tick(dt);
                if (s_scene.TimeUp) EndSceneFaded();   // 끝 = 페이드아웃 → Finish → 페이드인 (QA 37). 덮이는 동안은 마지막 화면 그대로
                if (s_scene.Done) { s_scene = null; s_ending = false; QuestFxStage.End(); }   // 무대 맵 내림 (QA-40, 이미 내렸으면 아무것도 안 함)
            }
            if (s_scene == null && !s_starting && s_pendingScenes.Count > 0 && Time.time >= s_lockUntil)
            {
                var sc = QuestFxData.GetScene(s_pendingScenes.Dequeue());
                if (sc != null) StartSceneFaded(sc);
            }
            UpdateSelection();
            // 조사 지점 표시 다시 틀기 (고른 개체 지점은 trigger_2 를 잠시 뺌)
            foreach (var p in s_points.Values)
            {
                if (p.MarkerFx == null && p.Marker != null && !(p == s_sel && p.Code != 0)) p.MarkerFx = OriginalFx.Play(p.Marker, null, p.MarkerPos);
                for (int i = 0; i < p.ReadyFx.Count; i++)
                    if (p.ReadyFx[i].fx == null) p.ReadyFx[i] = (p.ReadyFx[i].name, p.ReadyFx[i].pos, OriginalFx.Play(p.ReadyFx[i].name, null, p.ReadyFx[i].pos));
            }
            // 안내 화살표
            if (s_arrow != null)
            {
                var me = s_ctx.MeView != null ? s_ctx.MeView.transform.position : Vector3.zero;
                s_arrow.Tick(dt, s_guideQuest, s_guideState, me, Busy || s_ctx.MeView == null);
            }
            SyncSafe(Busy);   // 장면 · 장면 잠금 동안 서버 보호 (몬스터 상호작용 없음, 사용자 지정 2026-11-30)
        }

        /// <summary>FollowCamera.LateUpdate 첫머리 — 장면·조사 성공 카메라가 돌면 카메라 자리를 정하고 true (따라가는 카메라는 멈춤)</summary>
        public static bool DriveCamera(Transform cam)
        {
            if (s_ctx == null || cam == null) return false;
            if (s_scene != null && !s_scene.Done) return s_scene.CameraAt(cam);
            float t = Time.time - s_camStart;
            if (Time.time >= s_camEnd || s_camT.Count == 0) return false;
            OriginalPathCamera.Sample(t, s_camT, s_camP, s_camR, ref s_camSeg, out var p, out var r);
            cam.SetPositionAndRotation(p, OriginalPathCamera.GameRotation(r));
            return true;
        }

        // ------------------------------------------------------------------ 가까이 간 조사 지점 고르기 · 개체 강조 (원작 0x53ed90~0x53ef9e · 0x53f210)

        static PointFx s_sel;
        /// <summary>지점 범위 (0x53ee72): code 0 = 3.38 m, 개체 지점 = 0.68 m — x·z 축마다 따로, 높이 차 0.1 m</summary>
        const float RangeGround = 3.38f, RangeObj = 0.68f, RangeY = 0.1f;
        /// <summary>원작 하드코딩: 퀘스트 23 은 개체 79, 퀘스트 415 는 개체 112 도 같이 강조 (0x53ef47~0x53ef75 · 0x53f26a~0x53f295)</summary>
        static int ExtraHighlight(int quest) => quest == 23 ? 79 : quest == 415 ? 112 : 0;

        static void UpdateSelection()
        {
            if (s_ctx.MeView == null) return;
            var me = s_ctx.MeView.transform.position;
            if (s_sel != null)
            {
                // 고른 지점에서 벗어나면 (어느 축이든 범위 초과) 풀기 — 0x53edad~0x53ee0f
                float r = s_sel.Code == 0 ? RangeGround : RangeObj;
                bool stay = s_points.ContainsValue(s_sel) && Mathf.Abs(me.x - s_sel.Pos.x) <= r && Mathf.Abs(me.z - s_sel.Pos.z) <= r && Mathf.Abs(me.y - s_sel.Pos.y) <= RangeY;
                if (stay) return;
                Deselect();
            }
            foreach (var p in s_points.Values)
            {
                float r = p.Code == 0 ? RangeGround : RangeObj;
                if (Mathf.Abs(me.x - p.Pos.x) < r && Mathf.Abs(me.z - p.Pos.z) < r && Mathf.Abs(me.y - p.Pos.y) < RangeY) { Select(p); break; }
            }
        }

        static void Select(PointFx p)
        {
            s_sel = p;
            if (p.Code == 0) return;   // 0x53ef21: 개체 지점만 강조
            string who = $"퀘스트 {p.Quest} 조사 지점";
            if (!p.NoHighlight) QuestFxMap.SetHighlight(p.Code, true, who);   // <off> 면 안 함 (0x53ef2a)
            int extra = ExtraHighlight(p.Quest);
            if (extra != 0) QuestFxMap.SetHighlight(extra, true, who);
            // 고른 동안 trigger_2 표시는 뺌 → 풀 때 다시 (0x53f2e2 가 풀 때 trigger_2 를 새로 만듦 — 고를 때 지우는 곳은 추정)
            if (p.MarkerFx != null) { Object.Destroy(p.MarkerFx.gameObject); p.MarkerFx = null; }
        }

        static void Deselect()
        {
            var p = s_sel;
            s_sel = null;
            if (p == null || p.Code == 0) return;
            string who = $"퀘스트 {p.Quest} 조사 지점";
            QuestFxMap.SetHighlight(p.Code, false, who);
            int extra = ExtraHighlight(p.Quest);
            if (extra != 0) QuestFxMap.SetHighlight(extra, false, who);
        }

        // ------------------------------------------------------------------ ready

        static void ApplyReady(int q)
        {
            if (!ClientData.Data.Quests.TryGetValue(q, out var def)) { Debug.LogError($"[GhostX] 퀘스트 연출: 퀘스트 {q} 가 quests.csv 에 없음"); return; }
            var elems = QuestFxData.Triggers(q);
            foreach (var tp in def.TriggerPoints)
            {
                if (!tp.HasPos || tp.MapId != s_ctx.MapId) continue;
                int key = q * 1000 + tp.Code;
                if (s_points.ContainsKey(key) || s_doneKeys.Contains(key)) continue;
                var pos = new Vector3(tp.X, GroundHeight.Sample(tp.X, tp.Z, tp.Y), tp.Z);
                var p = new PointFx { Quest = q, Code = tp.Code, Pos = pos };
                // 0x53cfee~0x53d0a4: code 0 → trigger_0 지점에, 개체 지점 → trigger_2 지점 +2m
                p.Marker = tp.Code == 0 ? "trigger_0" : "trigger_2";
                p.MarkerPos = tp.Code == 0 ? pos : pos + Vector3.up * ObjMarkerUp;
                p.MarkerFx = OriginalFx.Play(p.Marker, null, p.MarkerPos);
                foreach (var e in elems)
                {
                    if (!e.Ready) continue;
                    switch (e.Kind)
                    {
                        case "map": QuestFxMap.SetAlpha(e.Obj != 0 ? e.Obj : tp.Code, e.Alpha, $"퀘스트 {q} 조사 지점 ready"); break;   // obj 0 = 그 지점 code (0x53d63f)
                        case "eff": p.ReadyFx.Add((e.Name, e.Pos, OriginalFx.Play(e.Name, null, e.Pos))); break;
                        case "off": p.NoHighlight = true; break;   // 속성은 원작도 안 읽음 (요소가 있으면 끔)
                        default: Debug.LogError($"[GhostX] 퀘스트 {q} ready 요소 <{e.Kind}> 는 원작 ready 에 없는 종류"); break;
                    }
                }
                s_points[key] = p;
                Debug.Log($"[GhostX] 퀘스트 {q} 조사 지점 code {tp.Code} 표시 (맵 {s_ctx.MapId} {pos.x:0.0},{pos.z:0.0})");
            }
        }

        static void DestroyPointFx(PointFx p)
        {
            if (p.MarkerFx != null) Object.Destroy(p.MarkerFx.gameObject);
            p.MarkerFx = null;
            foreach (var r in p.ReadyFx) if (r.fx != null) Object.Destroy(r.fx.gameObject);
            p.ReadyFx.Clear();
            p.Marker = null;
        }

        static void RemovePoint(PointFx p)
        {
            if (p == s_sel) Deselect();
            DestroyPointFx(p);
            s_points.Remove(p.Quest * 1000 + p.Code);
        }

        // ------------------------------------------------------------------ success

        static void RunSuccess(int q, PointFx pt)
        {
            var elems = QuestFxData.Triggers(q);
            if (pt != null && pt.Code == 0) OriginalFx.Play("trigger_1", null, pt.Pos);   // 0x53f517~0x53f579
            // escene 이 있으면 장면만 (0x53f607~0x53f623)
            foreach (var e in elems)
                if (!e.Ready && e.Kind == "escene" && e.Index != 0) { QueueScene(e.Index, $"퀘스트 {q} 조사 성공"); return; }

            // 입력 잠금 + 경로 카메라 (cam 이 없어도 기본 3키 — 0x53f8ad~0x53f9d8)
            QuestFxData.TrigElem cam = null;
            foreach (var e in elems) if (!e.Ready && e.Kind == "cam") { cam = e; break; }
            StartSuccessCamera(cam);

            int code = pt != null ? pt.Code : 0;
            foreach (var e in elems)
            {
                if (e.Ready) continue;
                switch (e.Kind)
                {
                    case "eff":
                        if (e.Name.StartsWith("playtrans"))
                        {
                            // 원작 0x53fa07: "playtrans%d" → 메시지 0x422(번호) → 화면 전환 0x5ef200(번호)
                            if (int.TryParse(e.Name.Substring("playtrans".Length), out var tn))
                                QuestFxTransition.Play(tn, s_ctx.Cam, s_ctx.UiRoot, $"퀘스트 {q} 조사 성공");
                            else Debug.LogError($"[GhostX] 퀘스트 {q} 조사 성공: {e.Name} 에 전환 번호가 없음 (원작 sscanf 실패 → 0 으로 보냄 — 전환 0 은 미해석)");
                        }
                        else if (OriginalFx.Play(e.Name, null, e.Pos) == null)
                            Debug.LogError($"[GhostX] 퀘스트 {q} 조사 성공 이펙트 {e.Name} 없음 → 메뉴 GhostX/Client/퀘스트 연출 반입");
                        break;
                    case "snd":
                    {
                        // pos (0,0,0) = 2D 음량 1 (0x548d70), 아니면 캐릭터 자리 3D (0x548dc0 — pos 값은 안 씀)
                        bool flat = e.Pos == Vector3.zero;
                        Vector3? at = flat || s_ctx.MeView == null ? (Vector3?)null : s_ctx.MeView.transform.position;
                        GhostX.Client.Audio.GxAudio.Play(e.Name, 1f, at);
                        break;
                    }
                    case "shake":
                        if (e.Time != 0f) QuestFxShake.Begin(s_ctx.Cam, e.Time, e.Shake, 120f);   // 0x667ff0(time, (120,120,120), val)
                        break;
                    case "map":
                    {
                        int obj = e.Obj != 0 ? e.Obj : code;
                        if (obj == 0) { Debug.LogError($"[GhostX] 퀘스트 {q} 조사 성공 map: 개체 0 인데 조사 지점도 없음"); break; }
                        if (e.Alpha == 1u) QuestFxMap.Motion(obj, "OBJ_ON", $"퀘스트 {q} 조사 성공");   // alpha 1 = 개체 동작 OBJ_ON (0x5572b0)
                        else QuestFxMap.SetAlpha(obj, e.Alpha, $"퀘스트 {q} 조사 성공");
                        break;
                    }
                    case "cam": case "escene": break;
                    default: Debug.LogError($"[GhostX] 퀘스트 {q} success 요소 <{e.Kind}> 는 원작 success 에 없는 종류"); break;
                }
            }
            Debug.Log($"[GhostX] 퀘스트 {q} 조사 성공 연출 (code {code}, 카메라 {(cam != null ? cam.Keys.Count + "키" : "기본 3키")}, 잠금 {s_lockUntil - Time.time:0.0}초)");
        }

        /// <summary>
        /// 원작 0x53f7c2~0x53f9d8: 키 pos (0,0,0) = 그 순간 카메라 자리, 아니면 캐릭터 발 + pos (월드 고정 더하기). rot (0,0,0) = 그 순간 카메라 각.
        /// 그 순간 각은 합체 카메라와 같은 처리(부호 있는 값 — FollowCamera.OnSummon), 키 각은 원작 값 그대로 (0x53f857). 잠금 = 마지막 키 + 0.2초. cam 없음 → (0 지금)·(2.0 발+(0,2,−3.8))·(2.8 지금), 잠금 3초.
        /// </summary>
        static void StartSuccessCamera(QuestFxData.TrigElem cam)
        {
            var camT = s_ctx.Cam != null ? s_ctx.Cam.transform : null;
            var feet = s_ctx.MeView != null ? s_ctx.MeView.transform.position : Vector3.zero;
            var nowPos = camT != null ? camT.position : feet;
            var e = camT != null ? camT.eulerAngles : Vector3.zero;
            var nowRot = new Vector3((int)(Mathf.DeltaAngle(0f, e.x) * AngleUnit), (int)(Mathf.DeltaAngle(FollowCamera.OriginalYaw, e.y) * AngleUnit), 0f);
            s_camT.Clear(); s_camP.Clear(); s_camR.Clear();
            float lockFor;
            if (cam != null && cam.Keys.Count > 0)
            {
                foreach (var k in cam.Keys)
                {
                    s_camT.Add(k.T);
                    s_camP.Add(k.Pos == Vector3.zero ? nowPos : feet + k.Pos);
                    s_camR.Add(k.Rot == Vector3.zero ? nowRot : k.Rot);   // 키 각은 그대로 (0x53f857~0x53f875 — 0x8000 처리는 그 순간 각에만)
                }
                lockFor = cam.Keys[cam.Keys.Count - 1].T + 0.2f;
            }
            else
            {
                // 원작 (0, 2, −3.8) → 게임 (0, 2, +3.8)
                s_camT.Add(0f); s_camP.Add(nowPos); s_camR.Add(nowRot);
                s_camT.Add(2.0f); s_camP.Add(feet + new Vector3(0f, 2f, 3.8f)); s_camR.Add(nowRot);
                s_camT.Add(2.8f); s_camP.Add(nowPos); s_camR.Add(nowRot);
                lockFor = 3f;
            }
            s_camSeg = 0;
            s_camStart = Time.time;
            s_camEnd = Time.time + s_camT[s_camT.Count - 1];
            s_lockUntil = Time.time + lockFor;
        }
    }
}
