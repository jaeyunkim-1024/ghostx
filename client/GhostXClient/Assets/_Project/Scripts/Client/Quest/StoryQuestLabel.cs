using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Quest
{
    /// <summary>
    /// 메인스토리 표시 (사용자 결정 2026-11-29, STORY). 메인스토리 퀘스트(QuestDef.Story — quests.csv story 열)는 제목 앞에 `[메인스토리]` 를 강조 색으로 붙인다.
    /// 제목 글자 색은 원작 규칙(권장 레벨 · 특수 빨강) 그대로 두고 태그만 색을 입힘. 원작엔 없는 리메이크 표시.
    /// 판정 · 색 근거: 01.Rebuild/00.설계/10-메인스토리_미션_구분.md (결정 7: 네온 마젠타 #FF5CD6).
    /// 쓰는 곳: 퀘스트 대화창 · 진행창 · 휴대폰 퀘스트 목록/상세 · NPC 대화 [퀘스트] 줄 · 수락/완료 채팅 · 미션 정보 창.
    /// </summary>
    public static class StoryQuestLabel
    {
        public const string Tag = "[메인스토리]";
        public const string Hex = "#FF5CD6";
        public static readonly Color TagColor = new Color(1f, 0x5C / 255f, 0xD6 / 255f, 1f);
        const string RichTag = "<color=" + Hex + ">" + Tag + "</color>";

        /// <summary>서식 해석 없는 글(원작 제목 — QuestRules.Plain 뒤)의 &lt; 를 그대로 보이게 (NpcDialogPanel.ToRich 와 같은 방식)</summary>
        public static string Esc(string s) => (s ?? "").Replace("<", "&lt;");

        /// <summary>태그 없는 제목 → 서식 글 (enableRichText 칸용). 메인스토리면 앞에 색 태그</summary>
        public static string Rich(QuestDef q, string plainTitle) => q != null && q.Story ? RichTag + " " + Esc(plainTitle) : Esc(plainTitle);

        /// <summary>서식 해석을 거칠 줄(NPC 대화 선택지 — ToRich 로 바뀜)에 넣을 글자 앞머리. 나중에 Colorize 가 색을 입힘</summary>
        public static string PlainPrefix(QuestDef q) => q != null && q.Story ? Tag + " " : "";

        /// <summary>이미 서식 글로 바뀐 줄의 `[메인스토리]` 글자에 색 입히기</summary>
        public static string Colorize(string rich) => string.IsNullOrEmpty(rich) ? rich ?? "" : rich.Replace(Tag, RichTag);

        /// <summary>원작 창(OriginalPanel)의 제목 칸에 퀘스트 제목 넣기 — 그 칸만 서식 해석을 켬(원작 textout 칸은 기본 끔). 넘침은 UIBIG 자동 축소가 맞춤</summary>
        public static void SetTitle(OriginalPanel p, string id, QuestDef q, string plainTitle)
        {
            if (p == null) return;
            var l = p.Get<Label>(id);
            if (l == null) { Debug.LogError($"[GhostX] 메인스토리 제목 칸 {id} 이 창에 없음"); return; }
            l.enableRichText = true;
            p.SetText(id, Rich(q, plainTitle));
        }

        /// <summary>원작 창 제목 칸에 미션 제목 넣기 (미션 정보 창) — 그 미션에 메인스토리 퀘스트(missioncode = 그 미션)가 있으면 태그</summary>
        public static void SetMissionTitle(OriginalPanel p, string id, GameData d, int missionId, string plainTitle)
        {
            if (p == null) return;
            var l = p.Get<Label>(id);
            if (l == null) { Debug.LogError($"[GhostX] 메인스토리 미션 제목 칸 {id} 이 창에 없음"); return; }
            l.enableRichText = true;
            p.SetText(id, MissionIsStory(d, missionId) ? RichTag + " " + Esc(plainTitle) : Esc(plainTitle));
        }

        static GameData s_for;
        static HashSet<int> s_storyMissions;

        /// <summary>원작 미션 줄기(missioncode = 그 미션) 퀘스트 중 메인스토리가 있는 미션 — 판정 규칙 1 (문서 10)</summary>
        public static bool MissionIsStory(GameData d, int missionId)
        {
            if (d == null || missionId == 0) return false;
            if (!ReferenceEquals(s_for, d) || s_storyMissions == null)
            {
                s_for = d;
                s_storyMissions = new HashSet<int>();
                foreach (var q in d.Quests.Values)
                    if (q.Story && q.Mission != 0) s_storyMissions.Add(q.Mission);
            }
            return s_storyMissions.Contains(missionId);
        }
    }
}
