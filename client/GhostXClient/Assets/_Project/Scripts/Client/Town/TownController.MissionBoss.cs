using System.Collections.Generic;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 미션 상세창 [BOSS] (2026-12-03 사용자 요청 — 원작에 없는 리메이크 개선, 23-원작_UI_창.md §4-1 · 30-미션_진행.md 기록).
    /// 클리어한 미션(다시 돌기 판정과 같은 데이터 = 클리어 퀘스트 완료)이고 보스 방을 정할 수 있을 때만 보임 (Shared MissionBossEntryRules.ButtonVisible — 서버 판정과 같음).
    /// 누르면 [시작]과 같은 길(파티장만)로 C2S_MissionStart { Boss = true } → 서버가 검증 후 보스 방부터 다시 돌기. 결과는 [시작]과 같은 S2C_DungeonEnterResult (거절 문구 · 입장 전환 그대로)
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>클리어했는데 보스 방을 못 정해 단추를 숨긴 미션 — Error 한 번만</summary>
        readonly HashSet<int> _bossHiddenLogged = new HashSet<int>();

        bool MissionBossVisible(MissionDef m)
        {
            var log = GhostX.Client.Quest.QuestLog.Of(S);
            if (MissionBossEntryRules.ButtonVisible(ClientData.Data, m, log.ContentPhase, q => log.IsDone(q))) return true;
            if (MissionBossEntryRules.Cleared(m, q => log.IsDone(q)) && MissionBossEntryRules.Find(ClientData.Data, m, out var why) == null && _bossHiddenLogged.Add(m.Id))
                Debug.LogError($"[GhostX] 미션 {m.Id} {m.Title}: 클리어했지만 보스 방을 정할 수 없어 [BOSS] 단추를 숨김 — {why}");
            return false;
        }

        void StartMissionBoss(int missionId)
        {
            if (S.InParty && !S.IsLeader) { _mapConfirm?.Ask("던전 입장은 파티장이 합니다.", null, null, okOnly: true); return; }
            _cityMap?.Close();
            Debug.Log($"[GhostX] 미션 [BOSS] 요청 → 미션 {missionId} 보스 방");
            _pump.Send(new C2S_MissionStart { MissionId = missionId, Boss = true });
        }
    }
}
