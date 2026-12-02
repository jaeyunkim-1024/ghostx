using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 내 퀘스트 기록 (클라 사본 — 원작 클라처럼 서버 값을 적기만 함, 22-퀘스트_시스템.md §3-2).
    /// 접속 때 S2C_QuestList 로 통째로, 그 뒤 수락·진행·완료·포기 결과로 고침. 씬(맵)이 바뀌어도 유지 — 로그인(SessionState)이 바뀌면 새로.
    /// NPC 퀘스트 목록·머리 위 표시·진행창 "받을 수 있는 퀘스트" 안내는 서버와 같은 공용 규칙(QuestRules.CanAccept)으로 클라가 계산
    /// (원작은 서버가 NPC 목록을 보냄 0x48606f — 서버가 최종 판정, 결과 코드는 원작 번호).
    /// </summary>
    public sealed class QuestLog : QuestRules.IQuestBook
    {
        static QuestLog s_cur;
        static SessionState s_owner;

        /// <summary>지금 로그인의 기록 (로그인이 바뀌면 빈 기록)</summary>
        public static QuestLog Of(SessionState s)
        {
            if (s_cur == null || !ReferenceEquals(s_owner, s)) { s_owner = s; s_cur = new QuestLog(); }
            return s_cur;
        }

        public bool Loaded { get; private set; }
        public byte[] Done = System.Array.Empty<byte>();
        public readonly Dictionary<int, QuestProgressInfo> Active = new Dictionary<int, QuestProgressInfo>();
        /// <summary>휴대폰으로 이미 제안받은(전화 온) 퀘스트 — 서버 기록(상태 2). 다시 자동으로 띄우지 않고 휴대폰 퀘스트 창 · NPC 대화에서 다시 받음</summary>
        public readonly HashSet<int> Offered = new HashSet<int>();
        /// <summary>서버 콘텐츠 단계 (운영값 content.phase — 1 = 1차 공통 + 한국판, 2 = 2차 중국판 전용까지). 이보다 큰 phase 퀘스트 · 미션은 목록에서 뺌 (진행 중인 것은 그대로)</summary>
        public int ContentPhase { get; private set; } = 1;
        /// <summary>지금 로그인의 콘텐츠 단계 — 기록을 새로 만들지 않고 읽기만 (아이템 설명창 「얻는 곳」 #31 — 남의 SessionState 로 Of 를 부르면 기록이 비워짐)</summary>
        public static int CurrentContentPhase => s_cur?.ContentPhase ?? 1;
        public bool InPhase(QuestDef q) => q.Phase <= ContentPhase;
        /// <summary>시간 제한 퀘스트 → 끝나는 시각 (Time.realtimeSinceStartup 기준, 서버 남은 초로 맞춤)</summary>
        readonly Dictionary<int, float> _deadline = new Dictionary<int, float>();
        /// <summary>기록이 바뀔 때마다 +1 (진행창·머리 위 표시 다시 그리기)</summary>
        public int Version { get; private set; }

        public void Apply(S2C_QuestList m)
        {
            Done = m.DoneBits ?? System.Array.Empty<byte>();
            Active.Clear();
            _deadline.Clear();
            foreach (var e in m.Active) Set(e);
            Offered.Clear();
            if (m.Offered != null) foreach (var id in m.Offered) Offered.Add(id);
            ContentPhase = m.ContentPhase > 0 ? m.ContentPhase : 1;
            Loaded = true;
            Version++;
        }

        public void Set(QuestProgressInfo e)
        {
            if (e == null) return;
            Active[e.QuestId] = e;
            Offered.Remove(e.QuestId);
            if (e.RemainSeconds >= 0) _deadline[e.QuestId] = Time.realtimeSinceStartup + e.RemainSeconds;
            else _deadline.Remove(e.QuestId);
            Version++;
        }

        public void Remove(int quest)
        {
            Active.Remove(quest);
            _deadline.Remove(quest);
            Version++;
        }

        /// <summary>전화 옴 / 휴대폰 퀘스트 포기 → 제안받은 퀘스트로</summary>
        public void AddOffered(int quest)
        {
            if (Offered.Add(quest)) Version++;
        }

        /// <summary>제안받았고 지금 받을 수 있는 휴대폰 퀘스트 (휴대폰 퀘스트 창 "전화 온 퀘스트" 묶음)</summary>
        public List<QuestDef> OfferedAcceptable(GameData d, int level)
        {
            var list = new List<QuestDef>();
            foreach (var id in Offered)
                if (d.Quests.TryGetValue(id, out var q) && InPhase(q) && Listed(QuestRules.CanAccept(d, q, level, this))) list.Add(q);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list;
        }

        public void MarkDone(int quest)
        {
            if (quest >= 1 && quest <= QuestRules.MaxQuestId) Done = QuestRules.SetDone((byte[])Done.Clone(), quest);
            Remove(quest);
        }

        /// <summary>시간 제한 퀘스트의 남은 초 (없으면 −1)</summary>
        public int Remain(int quest) =>
            _deadline.TryGetValue(quest, out var t) ? Mathf.Max(0, Mathf.CeilToInt(t - Time.realtimeSinceStartup)) : -1;

        /// <summary>진행 중인 시간 제한 퀘스트 (원작 동시 1개 −11 → 시계 quest_time 하나)</summary>
        public int TimedQuest()
        {
            foreach (var kv in Active)
                if (kv.Value.State != QuestState.Failed && _deadline.ContainsKey(kv.Key)) return kv.Key;
            return 0;
        }

        public QuestState State(int quest) => Active.TryGetValue(quest, out var e) ? e.State : QuestState.None;
        public byte Count(int quest, int slot) =>
            Active.TryGetValue(quest, out var e) && e.Counts != null && slot >= 1 && slot <= e.Counts.Length ? e.Counts[slot - 1] : (byte)0;

        // ---- QuestRules.IQuestBook (공용 수락 조건)
        public bool IsDone(int quest) => QuestRules.IsDone(Done, quest);
        public QuestState StateOf(int quest) => State(quest);
        public int ActiveCount => Active.Count;
        public bool HasTimed(GameData d)
        {
            foreach (var id in Active.Keys)
                if (d.Quests.TryGetValue(id, out var q) && q.TimeLimit > 0) return true;
            return false;
        }

        // ------------------------------------------------------------------ NPC 퀘스트 목록 (원작 0x486020: 상태 2 받을 수 있음 · 4 보고)

        /// <summary>
        /// 목록 · 머리 위 「!」 · 진행창 안내 · 휴대폰 「전화 온 퀘스트」에 보일 수락 판정 (이슈 #21, 2026-12-02):
        /// 받을 수 있음(Ok) + 다른 조건은 다 맞고 동시 진행 목록만 꽉 참(ListFull −16). 꽉 찬 퀘스트를 숨기면 원작 −16 문구
        /// 「퀘스트 목록이 꽉 찼습니다.」(s_01938)를 볼 일이 없어 퀘스트가 조용히 사라진 것처럼 보였음 → 보여 주고, 수락하면 서버가 −16 으로 거절(문구 = AcceptText)
        /// </summary>
        public static bool Listed(QuestAcceptResult r) => r == QuestAcceptResult.Ok || r == QuestAcceptResult.ListFull;

        /// <summary>이 NPC 에게서 지금 받을 수 있는 퀘스트 (NPC 수락 · 받는 맵 · 수락 조건 모두 맞음). 휴대폰 퀘스트는 전화로만</summary>
        public List<QuestDef> Offers(GameData d, NpcDef npc, int mapId, int level)
        {
            var list = new List<QuestDef>();
            if (!Loaded) return list;
            foreach (var q in d.Quests.Values)
            {
                if (q.Daily || !InPhase(q)) continue;   // 콘텐츠 단계 밖(2차 중국판 전용)은 새로 안 줌
                if (!QuestRules.NpcMatches(q.AcceptNpc, npc.Id, mapId)) continue;
                // 휴대폰 퀘스트는 전화가 온 뒤(거절했어도) 전화 건 NPC 에게서 다시 받음 (어느 맵에 서 있든), 일반 퀘스트는 받는 맵(activate_map)에서
                if (q.AcceptPhone ? !Offered.Contains(q.Id) : q.ActivateMap != mapId) continue;
                if (!Listed(QuestRules.CanAccept(d, q, level, this))) continue;
                list.Add(q);
            }
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list;
        }

        /// <summary>이 NPC 에게 보고할 수 있는 퀘스트 (상태 4, 완료 NPC, 휴대폰 보고·자동 완료 아님)</summary>
        public List<QuestDef> Reports(GameData d, NpcDef npc, int mapId)
        {
            var list = new List<QuestDef>();
            foreach (var kv in Active)
            {
                if (kv.Value.State != QuestState.Ready || !d.Quests.TryGetValue(kv.Key, out var q)) continue;
                if (q.FinishPhone || q.FinishAuto) continue;
                if (QuestRules.NpcMatches(q.FinishNpc, npc.Id, mapId)) list.Add(q);
            }
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list;
        }

        /// <summary>
        /// NPC 머리 위 NPCRecog 칸 (추정 — 원작 규칙 못 찾음, 22 §7-4): 보고 가능 = 노란 ? (2) · 받을 수 있음 = 노란 ! (0) · 진행 중 퀘스트의 완료 NPC = 회색 ? (1) · 없음 = −1
        /// </summary>
        public int RecogCell(GameData d, NpcDef npc, int mapId, int level)
        {
            if (!Loaded) return -1;
            if (Reports(d, npc, mapId).Count > 0) return 2;
            if (Offers(d, npc, mapId, level).Count > 0) return 0;
            foreach (var kv in Active)
                if (kv.Value.State == QuestState.Progress && d.Quests.TryGetValue(kv.Key, out var q) && !q.FinishPhone &&
                    QuestRules.NpcMatches(q.FinishNpc, npc.Id, mapId)) return 1;
            return -1;
        }
    }

    /// <summary>퀘스트 화면용 이름 (NPC · 맵) — 원작 번호(미션×10000 규칙 포함) → 이름</summary>
    public static class QuestNames
    {
        static readonly HashSet<int> s_missNpc = new HashSet<int>(), s_missMap = new HashSet<int>();

        /// <summary>
        /// NPC 이름: 원작 NPC 이름 표 npc_names.csv (번호 = 미션×10000 + 복제×1000 + 기본 → 기본 번호 = 번호 % 1000, GameData.NpcName).
        /// 없으면 Error 한 번 + "NPC 번호" (몰래 빈칸으로 두지 않음 — 지금 원작 자료에도 없는 번호는 중국판 1652 의 12060001 하나)
        /// </summary>
        public static string Npc(int id)
        {
            if (id <= 0) return "";
            var name = ClientData.Data.NpcName(id);
            if (!string.IsNullOrEmpty(name)) return name;
            if (s_missNpc.Add(id)) Debug.LogError($"[GhostX] 퀘스트 NPC {id} (기본 번호 {id % 1000}) 의 이름이 npc_names.csv 에 없음 → 'NPC {id}' 로 표시 (원작 NPC 표에도 없는 번호)");
            return $"NPC {id}";
        }

        /// <summary>맵 이름: maps.csv → 미션 맵 표(mission_maps.csv) → 원작 미니맵 표(list_minimap.xml, HudArt). 없으면 Error 한 번 + "맵 번호"</summary>
        public static string Map(int id)
        {
            var d = ClientData.Data;
            if (d.Maps.TryGetValue(id, out var m) && !string.IsNullOrEmpty(m.Name)) return m.Name;
            foreach (var mi in d.Missions.Values)
                foreach (var mm in mi.Maps)
                    if (mm.MapId == id && !string.IsNullOrEmpty(mm.Name)) return mm.Name;
            GhostX.Client.UI.Hud.HudArt.MinimapPic(id, out var nm);
            if (!string.IsNullOrEmpty(nm)) return nm;
            if (s_missMap.Add(id)) Debug.LogError($"[GhostX] 퀘스트 맵 {id} 의 이름을 maps.csv · mission_maps.csv · 원작 미니맵 표 어디에서도 못 찾음 → '맵 {id}' 로 표시");
            return $"맵 {id}";
        }
    }
}
