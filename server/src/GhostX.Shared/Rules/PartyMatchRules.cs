using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>파티매칭 결과 = 원작 번호 (중국판 exe 0x5bc710: 결과 + 0x13 → 표 0x5bd402). 문장은 한국어 열이 있는 원작 문장 (36 문서 §1-3)</summary>
    public enum PartyMatchCode : sbyte
    {
        Ok = 0,               // (신청됨 — 문장 없음, 진행창 알림 줄)
        Canceled = 1,         // 파티매칭이 취소되었습니다. (s_01335)
        NotApplied = -1,      // 파티매칭 신청중이 아닙니다. (s_01336)
        AlreadyApplied = -2,  // 이미 파티매칭을 신청중입니다. (s_01337)
        BadParty = -3,        // 파티 정보가 잘못되었습니다. (s_01338)
        LeaderOnly = -4,      // 파티중일때는 파티장만\n신청이 가능합니다. (s_01339)
        PartyFull = -5,       // 더이상 파티를 신청할 수 없습니다. (s_01340)
        Pending = -6,         // 현재 파티를 신청중이거나\n파티에 초대받은 상태입니다. (s_01341)
        Complete = -11,       // 파티 모집이 완료되었습니다. (s_01344)
        NoInfo = -15,         // 파티매칭 정보가 없습니다. (s_01345)
    }

    public static class PartyMatchRules
    {
        /// <summary>
        /// 모집 완료 인원. 원작 숫자 없음(서버 값) → 파티 최대 4명(원작 중국판 팀 목록도 이름 최대 4, 0x5bd6d4)으로 정함 — 결정 필요 (36 문서 §5-1)
        /// </summary>
        public const int FullCount = 4;

        /// <summary>원작 문장 (한국어 열 그대로, \n = 줄바꿈). 모르는 번호는 「파티매칭 에러: %d」(s_01346)</summary>
        public static string Text(sbyte code)
        {
            switch ((PartyMatchCode)code)
            {
                case PartyMatchCode.Ok: return "";
                case PartyMatchCode.Canceled: return "파티매칭이 취소되었습니다.";
                case PartyMatchCode.NotApplied: return "파티매칭 신청중이 아닙니다.";
                case PartyMatchCode.AlreadyApplied: return "이미 파티매칭을 신청중입니다.";
                case PartyMatchCode.BadParty: return "파티 정보가 잘못되었습니다.";
                case PartyMatchCode.LeaderOnly: return "파티중일때는 파티장만\n신청이 가능합니다.";
                case PartyMatchCode.PartyFull: return "더이상 파티를 신청할 수 없습니다.";
                case PartyMatchCode.Pending: return "현재 파티를 신청중이거나\n파티에 초대받은 상태입니다.";
                case PartyMatchCode.Complete: return "파티 모집이 완료되었습니다.";
                case PartyMatchCode.NoInfo: return "파티매칭 정보가 없습니다.";
                default: return $"파티매칭 에러: {code}";
            }
        }

        /// <summary>파티 초대 거절 문장 (신청 중일 때, s_01333)</summary>
        public const string NoInviteWhileMatching = "파티매칭 신청 중에는 초대할 수 없습니다.";
        /// <summary>[매칭신청 취소] 확인 상자 (s_01514)</summary>
        public const string CancelAsk = "파티매칭을 중지하시겠습니까?";

        /// <summary>진행창 위 알림 줄 (원작 u_00349 「미션 10 파티 매칭 신청 중」. 미궁은 이름 — 추정)</summary>
        public static string Waiting(GameData d, int missionId) =>
            missionId < 1000 ? $"미션 {missionId} 파티 매칭 신청 중"
            : $"{(d.Missions.TryGetValue(missionId, out var m) ? m.Title : $"미궁 {missionId}")} 파티 매칭 신청 중";

        /// <summary>창 목록 줄: 미션 = 「미션 %d. %s」(s_00458), 미궁(≥ 1000) = 이름 (원작 0x7d4000)</summary>
        public static string Row(MissionDef m) => m.Id < 1000 ? $"미션 {m.Id}. {m.Title}" : m.Title;

        /// <summary>
        /// 신청할 수 있는 미션 = 1차 미션 중 입장 맵이 조립된 것 (서버 MissionEntryMap 과 같은 규칙: 시작 맵, 미궁은 아무 방이나). 목록 기준은 추정 (36 문서 §3-3)
        /// </summary>
        public static bool Open(GameData d, MissionDef m) =>
            m.Phase == 1 && (d.MissionMapAssembled(m.StartMap) || (m.IsDungeon && m.Maps.Any(x => d.MissionMapAssembled(x.MapId))));

        /// <summary>창에 보일 미션 (번호 순)</summary>
        public static List<MissionDef> Listed(GameData d) => d.Missions.Values.Where(m => Open(d, m)).OrderBy(m => m.Id).ToList();

        /// <summary>
        /// 모집: 같은 미션 신청(먼저 온 순, 각 인원)을 앞에서부터 더해 FullCount 가 되는 묶음의 순번들. 넘치는 신청은 건너뜀.
        /// 가장 먼저 온 신청부터 시작해 못 채우면 그다음 신청부터 다시 (먼저 온 사람 우선, 추정). 못 채우면 null
        /// </summary>
        public static List<int> Pick(IReadOnlyList<int> sizes)
        {
            for (int start = 0; start < sizes.Count; start++)
            {
                var pick = new List<int>();
                int sum = 0;
                for (int i = start; i < sizes.Count; i++)
                {
                    if (sizes[i] <= 0 || sum + sizes[i] > FullCount) continue;
                    pick.Add(i);
                    sum += sizes[i];
                    if (sum == FullCount) return pick;
                }
            }
            return null;
        }
    }
}
