using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>퀘스트 한 개 (원작 Quest/&lt;id&gt;.xml — data/quests.csv). 근거 01.Rebuild/03.원작_동작_분석/22-퀘스트_시스템.md §2</summary>
    public sealed class QuestDef
    {
        public int Id;
        /// <summary>KR (출처 둘다·한국판, 1차) / CN (중국판, 2차)</summary>
        public string Origin = "";
        public int OrigId;
        public int Phase;
        public string Title = "";
        /// <summary>미션 퀘스트면 미션 번호 (0 = 필드 퀘스트)</summary>
        public int Mission;
        /// <summary>진행창에서 이 미션 안에 있을 때 보이게 할 미션 번호</summary>
        public int FieldMission;
        public bool MissionMain;
        public int ReqLevel;
        /// <summary>수락 최대 레벨 (0 = 제한 없음 — 한국판엔 태그 없음)</summary>
        public int EndLevel;
        /// <summary>권장 레벨 → 진행창 제목 색</summary>
        public int RecLevel;
        public int ReqQuest;
        /// <summary>이 퀘스트를 진행 중일 때만 받을 수 있음 (progressingquest)</summary>
        public int ProQuest;
        public int ActivateMap;
        public int AcceptNpc;
        /// <summary>휴대폰으로 받음 (그 맵에서 Delay 초 뒤 전화)</summary>
        public bool AcceptPhone;
        /// <summary>중국판 activate/phone = 4 (일일 퀘스트 "(일일퀘)", 2차). 하루 주기 규칙은 원작 클라에 없음 → 지금은 NPC 수락 일반 퀘스트처럼</summary>
        public bool Daily;
        public int Delay;
        public int LinkQuest;
        /// <summary>autoQstFlg — 다음 퀘스트 수락 대화 자동으로 띄우기</summary>
        public bool AutoNext;
        public bool Repeatable;
        /// <summary>진행창 제목 빨강 (보스·결전)</summary>
        public bool Special;
        public int FinishNpc;
        /// <summary>휴대폰으로 보고</summary>
        public bool FinishPhone;
        /// <summary>목표 달성 즉시 완료</summary>
        public bool FinishAuto;
        /// <summary>제한 시간 (초, 0 = 없음)</summary>
        public int TimeLimit;
        public long Exp;
        public long Money;
        public int MbMoney;
        /// <summary>선택 보상 개수 (0 = 아이템 전부)</summary>
        public int SelCount;
        /// <summary>목표 달성 순간 내 말풍선 (finish/MSG)</summary>
        public string FinishMsg = "";
        /// <summary>fieldquest.xml 에 있음 (진행창 "받을 수 있는 퀘스트" 안내)</summary>
        public bool GuideListed;
        /// <summary>메인스토리 (리메이크 표시 — 제목 앞 [메인스토리] 강조). quests.csv story 열, 판정 01.Rebuild/00.설계/10-메인스토리_미션_구분.md (사용자 결정 2026-11-29)</summary>
        public bool Story;
        /// <summary>원작 기간 한정 시즌 이벤트 퀘스트 (quests.csv event, QA-57 — 크리스마스 사슬): 새로 받을 수 없음 (QuestRules.CanAccept), 이미 받은 것은 그대로</summary>
        public bool Event;
        public readonly List<QuestObjectiveDef> Objectives = new List<QuestObjectiveDef>();
        public readonly List<QuestRewardDef> Rewards = new List<QuestRewardDef>();
        /// <summary>대사 종류(quest · accept · refuse · accept_sys · fail · finish · finish_sys) → 쪽 (page 순)</summary>
        public readonly Dictionary<string, List<QuestPageDef>> Dialogs = new Dictionary<string, List<QuestPageDef>>();
        /// <summary>type 4 목표의 조사 지점 (위치 없음 포함)</summary>
        public readonly List<QuestTriggerPointDef> TriggerPoints = new List<QuestTriggerPointDef>();

        public IReadOnlyList<QuestPageDef> Pages(string kind) =>
            Dialogs.TryGetValue(kind, out var l) ? (IReadOnlyList<QuestPageDef>)l : Array.Empty<QuestPageDef>();

        public QuestObjectiveDef? Objective(int slot) => Objectives.FirstOrDefault(o => o.Slot == slot);
    }

    public sealed class QuestObjectiveDef
    {
        public int Slot;
        /// <summary>1·11 처치 · 2 드롭 수집 · 3 NPC 대화 · 4 조사 · 6 맵 몬스터 · 12 콤보 · 15 요괴병기 합성</summary>
        public int Type;
        public int Code;
        /// <summary>type 2 드롭 확률 (만분율, 10000 = 100%)</summary>
        public int Prob;
        public int Count;
        public string Name = "";
        /// <summary>진행창·휴대폰 목표 줄 (dlgOrder 1쪽)</summary>
        public string OrderText = "";
    }

    public sealed class QuestRewardDef
    {
        public int Slot;
        public int ItemId;
        public int OrigItem;
        public int Count;
        public int AddType;
        public int AddValue;
        /// <summary>
        /// 원작 보상 고정 속성 (한국판 interface/list_quest_item.gml fixattr 8칸 "등급 줄수 종류 값 종류 값 종류 값", 빈 값 = 없음) — 피드백 18, 40 문서 §7.
        /// 지급 때 칸 등급 · 노란 옵션으로 저장(character_item_option)하고, 보상 칸 설명창도 이 값을 그림. 퀘스트 565 · 615 선택 보상 3칸이 이 값으로만 다름
        /// </summary>
        public string FixAttr = "";
        /// <summary>FixAttr 등급 (0 = 없음)</summary>
        public int FixGrade;
        /// <summary>FixAttr 노란 옵션 줄 (종류 1 이상만 — 종류 0 은 큐브 충전값으로 addvalue 와 같아 옵션 아님), 최대 3줄</summary>
        public readonly List<(int Type, int Value)> FixLines = new List<(int Type, int Value)>();
        /// <summary>칸에 저장할 등급 · 옵션이 있음</summary>
        public bool HasFix => FixGrade > 0 || FixLines.Count > 0;

        /// <summary>FixAttr 8칸 해석. 꼴이 틀리면 오류 문장 (null = 정상)</summary>
        public string? ParseFix()
        {
            FixGrade = 0; FixLines.Clear();
            var t = (FixAttr ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) return null;
            var n = new int[t.Length];
            for (int i = 0; i < t.Length; i++)
                if (!int.TryParse(t[i], out n[i])) return $"fixattr \"{FixAttr}\" 에 숫자 아닌 칸";
            if (n.Length != 8) return $"fixattr \"{FixAttr}\" 가 8칸이 아님";
            if (n[1] < 0 || n[1] > 3) return $"fixattr \"{FixAttr}\" 줄 수 {n[1]} (0~3)";
            FixGrade = n[0];
            for (int k = 0; k < n[1]; k++)
                if (n[2 + k * 2] > 0) FixLines.Add((n[2 + k * 2], n[3 + k * 2]));
            return null;
        }
    }

    public sealed class QuestPageDef
    {
        public int Page;
        /// <summary>그림 파일 (소문자, 빈 값 = 그림 없음)</summary>
        public string Pic = "";
        /// <summary>원작 source "x y w h"</summary>
        public string PicRect = "";
        public string Text = "";
    }

    public sealed class QuestTriggerPointDef
    {
        public int Quest;
        public int Code;
        public int MapId;
        /// <summary>false = 원작 자료에 위치 없음 (조사 불가)</summary>
        public bool HasPos;
        public float X, Y, Z;
        /// <summary>원작 triggertimesec 값 그대로</summary>
        public int TriggerTime;
        /// <summary>조사 걸리는 시간 (ms) = triggertimesec × 10 (단위 0.01초 추정 — 22 §3-4)</summary>
        public int TimeMs => TriggerTime * 10;
    }

    /// <summary>퀘스트 표 읽기·검사 (tools/data/gen_quests.py 가 만듦)</summary>
    public sealed partial class GameData
    {
        /// <summary>퀘스트 id → 정의 (quests.csv · quest_objectives.csv · quest_rewards.csv · quest_dialogs.csv · quest_trigger_points.csv)</summary>
        public Dictionary<int, QuestDef> Quests { get; } = new Dictionary<int, QuestDef>();

        /// <summary>대사 종류 (gen_quests.py DLG_KINDS)</summary>
        public static readonly HashSet<string> QuestDialogKinds = new HashSet<string> { "quest", "accept", "refuse", "accept_sys", "fail", "finish", "finish_sys" };
        /// <summary>목표 종류 (22 §3-1)</summary>
        public static readonly HashSet<int> QuestObjectiveTypes = new HashSet<int> { 1, 2, 3, 4, 6, 11, 12, 15 };

        /// <summary>보상 아이템이 items.csv 에 아직 없는 퀘스트 칸 (아이템 변환기 대기 — 검사 오류가 아니라 목록. 서버는 그 퀘스트 완료 때 Error 로그 + 거절)</summary>
        public List<(int Quest, int ItemId)> QuestMissingItems()
        {
            var l = new List<(int, int)>();
            foreach (var q in Quests.Values)
                foreach (var r in q.Rewards)
                    if (!Items.ContainsKey(r.ItemId)) l.Add((q.Id, r.ItemId));
            return l;
        }

        /// <summary>원작 NPC 기본 번호 → 이름 (data/npc_names.csv, tools/data/gen_npc_names.py — 한국판 이름 우선, 중국판 전용은 ko_final 한국어). 배치는 Npcs(npcs.csv)</summary>
        public Dictionary<int, string> NpcNames { get; } = new Dictionary<int, string>();

        /// <summary>
        /// 퀘스트·맵 NPC 번호 → 이름. 원작 번호 = 미션×10000 + 복제×1000 + 기본 번호 → 기본 = 번호 % 1000
        /// (중국판 list_mapnpclist: 같은 (번호 % 1000) 은 같은 npcface — 22-퀘스트_시스템.md §12). 없으면 null
        /// </summary>
        public string? NpcName(int id) => id > 0 && NpcNames.TryGetValue(id % 1000, out var n) ? n : null;

        /// <summary>
        /// 미션 맵 NPC (data/mission_npcs.csv · mission_npc_dialogs.csv, tools/data/gen_mission_npcs.py — 원작 list_mapnpclist 의 npc ≥ 10000 줄).
        /// 키 = 원작 번호(미션×10000 + 복제×1000 + 기본) — 퀘스트 accept/finish NPC 번호와 같음. 그 미션 맵(인스턴스 룸)에 섬. 마을 NPC 는 Npcs
        /// </summary>
        public Dictionary<int, NpcDef> MissionNpcs { get; } = new Dictionary<int, NpcDef>();

        /// <summary>마을 NPC(Npcs) 또는 미션 맵 NPC(MissionNpcs)</summary>
        public NpcDef? AnyNpc(int id) => Npcs.TryGetValue(id, out var n) || MissionNpcs.TryGetValue(id, out n) ? n : null;

        static void LoadQuests(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "npc_names.csv").Rows)
                d.Put(d.NpcNames, r.Int("id"), r.Str("name"), r);

            foreach (var r in Table(texts, "mission_npcs.csv").Rows)
            {
                var n = new NpcDef
                {
                    Id = r.Int("id"), Name = r.Str("name"), MapId = r.Int("map"), X = r.Float("x"), Y = r.Float("y"), Z = r.Float("z"), Dir = r.Float("dir"),
                    Model = r.StrOr("model", ""), ModelOrigin = r.StrOr("model_origin", ""), TalkRange = r.Float("talk_range"), Origin = r.Str("origin"), OrigId = r.Int("orig_id"),
                };
                if (n.Id < 10000) { d.LoadIssues.Add($"{r.Where}: 미션 NPC 번호 {n.Id} 가 10000 보다 작음 (마을 NPC 는 npcs.csv)"); continue; }
                d.Put(d.MissionNpcs, n.Id, n, r);
            }
            foreach (var r in Table(texts, "mission_npc_dialogs.csv").Rows)
            {
                int npc = r.Int("npc"), code = r.Int("code"), seq = r.Int("seq");
                if (!d.MissionNpcs.TryGetValue(npc, out var n)) { d.LoadIssues.Add($"{r.Where}: 미션 NPC {npc} 가 mission_npcs.csv 에 없음"); continue; }
                var dl = n.Dialogs.FirstOrDefault(x => x.Code == code);
                if (seq == 0)
                {
                    if (dl != null) { d.LoadIssues.Add($"{r.Where}: 미션 NPC {npc} 선택지 {code} 제목 중복"); continue; }
                    n.Dialogs.Add(new NpcDialogDef { Code = code, Kind = r.Str("kind"), ReqLv = r.Int("reqlv"), DelLv = r.Int("dellv"), Title = r.Str("text") });
                }
                else if (dl == null) d.LoadIssues.Add($"{r.Where}: 미션 NPC {npc} 선택지 {code} 의 제목 줄(seq 0)이 앞에 없음");
                else dl.Pages.Add(r.Str("text"));
            }

            foreach (var r in Table(texts, "quests.csv").Rows)
            {
                var q = new QuestDef
                {
                    Id = r.Int("id"), Origin = r.Str("origin"), OrigId = r.Int("orig_id"), Phase = r.Int("phase"), Title = r.Str("title"),
                    Mission = r.Int("mission"), FieldMission = r.Int("field_mission"), MissionMain = r.Int("mission_main") != 0,
                    ReqLevel = r.Int("req_level"), EndLevel = r.Int("end_level"), RecLevel = r.Int("rec_level"),
                    ReqQuest = r.Int("req_quest"), ProQuest = r.Int("pro_quest"), ActivateMap = r.Int("activate_map"),
                    AcceptNpc = r.Int("accept_npc"), AcceptPhone = r.Int("accept_phone") == 1, Daily = r.Int("accept_phone") == 4, Delay = r.Int("delay"),
                    LinkQuest = r.Int("link_quest"), AutoNext = r.Int("auto_next") != 0, Repeatable = r.Int("repeatable") != 0, Special = r.Int("special") != 0,
                    FinishNpc = r.Int("finish_npc"), FinishPhone = r.Int("finish_phone") != 0, FinishAuto = r.Int("finish_auto") != 0,
                    TimeLimit = r.Int("time_limit"), Exp = r.Int("exp"), Money = r.Int("money"), MbMoney = r.Int("mb_money"),
                    SelCount = r.Int("sel_count"), FinishMsg = r.Str("finish_msg"), GuideListed = r.Int("guide_listed") != 0,
                    Story = r.Int("story") != 0,
                    Event = r.HasColumn("event") && r.Int("event") != 0,   // QA-57
                };
                d.Put(d.Quests, q.Id, q, r);
            }

            foreach (var r in Table(texts, "quest_objectives.csv").Rows)
            {
                int qid = r.Int("quest");
                if (!d.Quests.TryGetValue(qid, out var q)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 가 quests.csv 에 없음"); continue; }
                var o = new QuestObjectiveDef
                {
                    Slot = r.Int("slot"), Type = r.Int("type"), Code = r.Int("code"), Prob = r.Int("prob"), Count = r.Int("count"),
                    Name = r.Str("name"), OrderText = r.Str("order_text"),
                };
                if (q.Objectives.Any(x => x.Slot == o.Slot)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 목표 칸 {o.Slot} 중복"); continue; }
                q.Objectives.Add(o);
            }

            foreach (var r in Table(texts, "quest_rewards.csv").Rows)
            {
                int qid = r.Int("quest");
                if (!d.Quests.TryGetValue(qid, out var q)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 가 quests.csv 에 없음"); continue; }
                var w = new QuestRewardDef
                {
                    Slot = r.Int("slot"), ItemId = r.Int("item"), OrigItem = r.Int("orig_item"), Count = r.Int("count"),
                    AddType = r.Int("addtype"), AddValue = r.Int("addvalue"), FixAttr = r.Str("fixattr"),
                };
                var fixErr = w.ParseFix();   // 원작 list_quest_item 고정 속성 (피드백 18)
                if (fixErr != null) d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 보상 칸 {w.Slot} {fixErr}");
                if (q.Rewards.Any(x => x.Slot == w.Slot)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 보상 칸 {w.Slot} 중복"); continue; }
                q.Rewards.Add(w);
            }

            foreach (var r in Table(texts, "quest_dialogs.csv").Rows)
            {
                int qid = r.Int("quest");
                if (!d.Quests.TryGetValue(qid, out var q)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 가 quests.csv 에 없음"); continue; }
                var kind = r.Str("kind");
                if (!q.Dialogs.TryGetValue(kind, out var list)) q.Dialogs[kind] = list = new List<QuestPageDef>();
                list.Add(new QuestPageDef { Page = r.Int("page"), Pic = r.Str("pic"), PicRect = r.Str("pic_rect"), Text = r.Str("text") });
            }

            foreach (var r in Table(texts, "quest_trigger_points.csv").Rows)
            {
                int qid = r.Int("quest");
                if (!d.Quests.TryGetValue(qid, out var q)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 가 quests.csv 에 없음"); continue; }
                var t = new QuestTriggerPointDef
                {
                    Quest = qid, Code = r.Int("code"), MapId = r.Int("map"), HasPos = r.Int("has_pos") != 0,
                    X = r.Float("x"), Y = r.Float("y"), Z = r.Float("z"), TriggerTime = r.Int("trigger_time"),
                };
                if (q.TriggerPoints.Any(x => x.Code == t.Code)) { d.LoadIssues.Add($"{r.Where}: 퀘스트 {qid} 조사 지점 code {t.Code} 중복"); continue; }
                q.TriggerPoints.Add(t);
            }

            foreach (var q in d.Quests.Values)
            {
                q.Objectives.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                q.Rewards.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                foreach (var l in q.Dialogs.Values) l.Sort((a, b) => a.Page.CompareTo(b.Page));
            }
        }

        /// <summary>GameDataValidator 가 부름. 보상 아이템이 items.csv 에 없는 것은 오류가 아님 (QuestMissingItems)</summary>
        internal static void ValidateQuests(GameData d, List<string> e)
        {
            foreach (var q in d.Quests.Values)
            {
                string w = $"quests.csv 퀘스트 {q.Id} {q.Title}";
                if (q.Origin != "KR" && q.Origin != "CN") e.Add($"{w}: origin 은 KR/CN");
                if (q.Phase != 1 && q.Phase != 2) e.Add($"{w}: phase 는 1/2");
                if (q.Id < 1 || q.Id > GhostX.Shared.Rules.QuestRules.MaxQuestId) e.Add($"{w}: id 는 1~{GhostX.Shared.Rules.QuestRules.MaxQuestId} (완료 비트셋 크기)");
                if (q.Objectives.Count == 0) e.Add($"{w}: 목표 없음");
                if (q.Objectives.Count > 3) e.Add($"{w}: 목표 칸이 3개를 넘음");
                if (q.FinishNpc == 0 && !q.FinishAuto) e.Add($"{w}: 완료 NPC 없음");
                if (!q.AcceptPhone && q.AcceptNpc == 0) e.Add($"{w}: 수락 NPC 없음");
                if (q.TimeLimit < 0 || q.Exp < 0 || q.Money < 0) e.Add($"{w}: time_limit·exp·money 음수");
                foreach (var col in new[] { (q.ReqQuest, "req_quest"), (q.ProQuest, "pro_quest"), (q.LinkQuest, "link_quest") })
                    if (col.Item1 != 0 && !d.Quests.ContainsKey(col.Item1)) e.Add($"{w}: {col.Item2} {col.Item1} 가 퀘스트 표에 없음");
                foreach (var o in q.Objectives)
                {
                    if (!QuestObjectiveTypes.Contains(o.Type)) e.Add($"{w}: 목표 {o.Slot} 종류 {o.Type} 를 모름");
                    if (o.Slot < 1 || o.Slot > 3) e.Add($"{w}: 목표 칸 {o.Slot} (1~3)");
                    if (o.Count < 0 || o.Count > 255) e.Add($"{w}: 목표 {o.Slot} 수 {o.Count} (0~255, 원작 1바이트)");
                    if (o.Type == 2 && (o.Prob < 0 || o.Prob > 10000)) e.Add($"{w}: 목표 {o.Slot} 확률 {o.Prob} (만분율 0~10000)");
                    if (o.Type == 4 && !q.TriggerPoints.Any(t => t.Code == o.Code)) e.Add($"quest_trigger_points.csv 퀘스트 {q.Id}: type 4 목표 code {o.Code} 의 줄 없음 (위치 없음도 has_pos 0 줄로)");
                }
                foreach (var t in q.TriggerPoints)
                    if (!q.Objectives.Any(o => o.Type == 4 && o.Code == t.Code)) e.Add($"quest_trigger_points.csv 퀘스트 {q.Id}: code {t.Code} 인 type 4 목표 없음");
                foreach (var r in q.Rewards)
                {
                    if (r.Count < 1) e.Add($"quest_rewards.csv 퀘스트 {q.Id} 칸 {r.Slot}: 개수 {r.Count}");
                    if (r.Slot < 1 || r.Slot > 3) e.Add($"quest_rewards.csv 퀘스트 {q.Id}: 칸 {r.Slot} (1~3)");
                    // 고정 속성 옵션 = 원작 노란 옵션 표 1~14 (EquipOpt) — 그 밖 종류는 설명창 · 능력치가 모름
                    foreach (var (t, _) in r.FixLines)
                        if (t > (int)GhostX.Shared.Rules.EquipOpt.DefRate) e.Add($"quest_rewards.csv 퀘스트 {q.Id} 칸 {r.Slot}: fixattr 옵션 종류 {t} (1~14)");
                    if (r.HasFix && r.Count != 1) e.Add($"quest_rewards.csv 퀘스트 {q.Id} 칸 {r.Slot}: fixattr 있는 보상은 1개여야 함 (칸마다 옵션 저장)");
                    if (r.HasFix && r.FixGrade > 0 && d.Items.TryGetValue(r.ItemId, out var fi) && fi.Stack > 1)
                        e.Add($"quest_rewards.csv 퀘스트 {q.Id} 칸 {r.Slot}: fixattr 있는 아이템 {r.ItemId} 이 겹쳐 쌓임 (옵션이 섞임)");
                }
                if (q.SelCount < 0 || (q.SelCount > 0 && q.SelCount > q.Rewards.Count)) e.Add($"{w}: sel_count {q.SelCount} > 보상 아이템 {q.Rewards.Count}");
                foreach (var k in q.Dialogs.Keys)
                    if (!QuestDialogKinds.Contains(k)) e.Add($"quest_dialogs.csv 퀘스트 {q.Id}: 대사 종류 '{k}' 를 모름");
            }
        }
    }
}
