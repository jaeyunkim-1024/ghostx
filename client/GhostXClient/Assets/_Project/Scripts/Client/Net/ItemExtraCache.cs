using System;
using System.Collections.Generic;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Net
{
    /// <summary>
    /// 아이템 칸(item_uid)마다의 등급 · 노란 옵션 3줄 · 옷에 박힌 소마 — 아이템 설명창용 (피드백 16, 2026-11-30).
    /// 원작 설명창(중국판 exe 0x7245da~0x725aa4, 01.Rebuild/03.원작_동작_분석/40-아이템_설명창_능력치.md)은 아이템 +0x2a4 덩어리
    /// (옷 = 박힌 소마, 반지 · 목걸이 · 율패 · 소마 = 자기)의 등급(+0x511) · 옵션(+0x514~)을 그린다. 리메이크는 그 값이 서버 DB(character_item_option ·
    /// character_item_soma)에만 있어서, 설명창이 처음 그 칸을 볼 때 서버에 묻고(C2S_ItemOptionQuery.Tip) 받은 것을 여기 둔다.
    /// 칸이 바뀌면(소마 결합 · 분리 · 강화 · 칸이 없어짐 · 다른 아이템) 지우고 다시 묻는다.
    /// </summary>
    public sealed class ItemExtraCache
    {
        public sealed class Entry
        {
            /// <summary>등급 1 일반 ~ 5 전설 (0 = DB 줄 없음)</summary>
            public byte Grade;
            /// <summary>노란 옵션 (종류 0 줄은 뺌)</summary>
            public readonly List<(int Type, int Value)> Lines = new List<(int Type, int Value)>();
            /// <summary>옷에 박힌 소마 아이템 번호 (0 = 없음)</summary>
            public int SomaItemId;
        }

        /// <summary>
        /// 원작 보상 표 "번호 등급 종류 값 …"(list_mission rewardItem = list_item fixattr 꼴, 서버 GameWorld.GrantMissionRewards 와 같은 해석 — 옵션 3줄까지).
        /// 등급 · 옵션이 없으면 null (아이템 표 값만 보임)
        /// </summary>
        public static Entry FromOriginal(string raw)
        {
            var t = (raw ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length < 2) return null;
            var n = new int[t.Length - 1];
            for (int i = 0; i < n.Length; i++) int.TryParse(t[i + 1], out n[i]);
            var e = new Entry { Grade = (byte)Math.Max(0, Math.Min(255, n[0])) };
            for (int k = 0; k < 3 && 2 + k * 2 < n.Length; k++)
                if (n[1 + k * 2] != 0 && n[2 + k * 2] != 0) e.Lines.Add((n[1 + k * 2], n[2 + k * 2]));
            return e.Grade == 0 && e.Lines.Count == 0 ? null : e;
        }

        /// <summary>
        /// 퀘스트 보상 칸 고정 속성 (한국판 list_quest_item.gml fixattr → quest_rewards.csv fixattr, Shared QuestRewardDef.ParseFix — 서버 지급과 같은 값).
        /// 피드백 18: 퀘스트 565 · 615 선택 보상 3칸은 같은 아이템이고 이 등급 · 노란 옵션만 다름. 없으면 null (아이템 표 값만 보임)
        /// </summary>
        public static Entry FromQuestReward(GhostX.Shared.Data.QuestRewardDef rw)
        {
            if (rw == null || !rw.HasFix) return null;
            var e = new Entry { Grade = (byte)Math.Max(0, Math.Min(255, rw.FixGrade)) };
            foreach (var l in rw.FixLines) e.Lines.Add(l);
            return e;
        }

        /// <summary>서버에 묻기 (TownController.InitNpcFunctions 가 연결 — C2S_ItemOptionQuery { Tip = true })</summary>
        public static Action<long> Send;

        readonly Dictionary<long, Entry> _map = new Dictionary<long, Entry>();
        readonly HashSet<long> _pending = new HashSet<long>();
        /// <summary>묻는 중에 칸이 바뀐 것 — 늦게 온 옛 답은 버리고 다시 물음</summary>
        readonly HashSet<long> _stale = new HashSet<long>();
        bool _noSendLogged;

        /// <summary>새 값을 받음 (설명창이 떠 있으면 다시 그림)</summary>
        public event Action<long> Changed;

        /// <summary>받아 둔 값 (없으면 서버에 묻고 null — 답이 오면 Changed)</summary>
        public Entry Get(long uid)
        {
            if (uid == 0) return null;
            if (_map.TryGetValue(uid, out var e)) return e;
            if (_pending.Contains(uid)) return null;
            if (Send == null)
            {
                if (!_noSendLogged) Debug.LogError("[GhostX] 아이템 설명창: 서버에 옵션을 물을 연결이 없음 (ItemExtraCache.Send — TownController 초기화 전) → 박힌 소마 · 노란 옵션 줄 없이 보임");
                _noSendLogged = true;
                return null;
            }
            _pending.Add(uid);
            Send(uid);
            return null;
        }

        public bool IsPending(long uid) => _pending.Contains(uid);

        public void Receive(S2C_ItemOptions m)
        {
            _pending.Remove(m.ItemUid);
            if (_stale.Remove(m.ItemUid)) { Changed?.Invoke(m.ItemUid); return; }   // 다시 그리면 Get 이 새로 물음
            var e = new Entry { Grade = m.Grade, SomaItemId = m.SomaItemId };
            if (m.Lines != null)
                foreach (var l in m.Lines) if (l.Type != 0 && l.Value != 0) e.Lines.Add((l.Type, l.Value));
            _map[m.ItemUid] = e;
            Changed?.Invoke(m.ItemUid);
        }

        /// <summary>그 칸 값이 바뀌었을 수 있음 → 다음에 다시 물음</summary>
        public void Forget(long uid)
        {
            _map.Remove(uid);
            if (_pending.Contains(uid)) _stale.Add(uid);
        }
    }
}
