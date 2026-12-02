using System;
using System.Collections.Generic;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 배포 안내 알림 · 10초 종료 (사용자 요청 2026-12-03 「사용자들에게 배포 공유를 맵 이동하는 것처럼 안내」).
    /// 운영 명령 server_command NOTICE_ALL · SHUTDOWN_NOTICE → 게임 서버가 접속자 전원에게 S2C_ServerNotice(Text = Prefix + 문장).
    /// 클라는 Prefix 로 알아보고 화면 가운데 위 알림(TownHud.Toast — 맵 이동 알림 자리 · 모양)에만 띄움 — 채팅 · 관리자 배너 X. 프로토콜 변경 없음.
    /// 원작에 없는 운영 기능(리메이크) — 문구는 사용자 지정(종료 안내) · 짧은 리메이크 문장(업로드 안내).
    /// </summary>
    public static class ServerOpsNotice
    {
        /// <summary>문장 머리 — 클라가 이걸로 배포 안내인지 알아보고 떼어 냄</summary>
        public const string Prefix = "[서버] ";

        /// <summary>종료 안내 문장 (사용자 지정 원문 그대로)</summary>
        public const string ShutdownText = "잠시 후 서버 배포로 인해 10초 뒤 강제 종료됩니다.";

        /// <summary>종료 안내 뒤 저장 · 접속 끊기까지 (사용자 지정 10초 — 화면 카운트다운은 없음)</summary>
        public const int ShutdownDelaySeconds = 10;

        /// <summary>끊을 때 S2C_Kick(ServerShutdown) 문구 — 클라 첫 화면에 남음</summary>
        public const string KickText = "서버 배포로 접속이 종료되었습니다. 잠시 후 다시 접속하면 하던 곳에서 이어집니다.";

        /// <summary>배포 종료 뒤 새 접속을 막는 동안 들어오려는 사람에게 (S2C_Kick ServerShutdown)</summary>
        public const string ClosedText = "서버 배포 중입니다. 잠시 후 다시 접속해 주세요.";

        /// <summary>배포 종료 뒤 이 시간 안에 서버가 바뀌지 않으면(배포 실패 등) 접속을 다시 받음 — 막힌 채 남지 않게</summary>
        public const int ReopenAfterMinutes = 10;

        /// <summary>운영 명령이 이보다 오래됐으면 실행 안 함 (배포 스크립트가 넣은 뒤 서버가 늦게 읽음 · 새 서버가 지난 명령을 읽음 — payload issuedAt, DB 시각)</summary>
        public const int StaleSeconds = 60;

        /// <summary>클라 알림 표시 시간(초) — 종료 안내가 끊길 때까지 보이게 10초</summary>
        public const float ShowSeconds = 10f;

        /// <summary>안내 문장 길이 상한 (server_command.payload → 화면 한 줄)</summary>
        public const int MaxLength = 100;

        public static string Wrap(string text) => Prefix + (text ?? "").Trim();

        public static bool Is(string text) => text != null && text.StartsWith(Prefix, StringComparison.Ordinal);

        public static string Strip(string text) => Is(text) ? text.Substring(Prefix.Length) : (text ?? "");

        /// <summary>issuedAt(유닉스 초, DB 시각)가 now 기준 StaleSeconds 보다 오래됐는지. issuedAt 이 없으면(0) 오래된 것으로 봄 — 시각 없는 명령은 실행 안 함</summary>
        public static bool Stale(long issuedAtUnix, long nowUnix) => issuedAtUnix <= 0 || nowUnix - issuedAtUnix > StaleSeconds;
    }

    /// <summary>
    /// 접속 이어하기 (사용자 요청 2026-12-03): 배포 종료(SHUTDOWN_NOTICE) · 서버 정상 종료(SIGTERM) 때 캐릭터마다 DB 에 넣지 않던 메모리 상태를
    /// player_resume_state(migration 035) 에 JSON 으로 남기고, 새 서버에서 다시 접속하면 그대로 이어 붙임. 복원 뒤 그 줄은 지움(1회용).
    /// 위치 · 레벨 · HP · GP · 원 · BP 는 원래 저장(SaveCharacter)이 `character` 에, 퀘스트 처치 수 · 상태는 character_quest 에 이미 있음 →
    /// 여기엔 그 밖의 것만: 미션 진행(방 · 몬스터 · 처치 · 보스 · 다시 돌기 · 경과 시간) · 시간 제한 퀘스트 남은 시간 · 입장권 문 · 요괴병기 패시브 버프.
    /// 시간은 모두 「남은 ms」로 저장 → 복원 시각 기준으로 다시 계산 = 서버가 꺼져 있던 시간은 빠짐.
    /// 근거 · 표: 01.Rebuild/00.설계/운영_배포안내_이어하기.md
    /// </summary>
    public static class ResumeStateRules
    {
        /// <summary>JSON 모양 번호 — 바뀌면 옛 줄은 Warn 로그 후 버림</summary>
        public const int Format = 1;

        /// <summary>이보다 오래된 상태는 버리고 원래 규칙(저장 맵 · 미션 시작 맵부터)으로 — Warn 로그</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

        /// <summary>시각 없음 · 끝없음(DateTime.MinValue/MaxValue) = −1</summary>
        public const long None = -1;

        public static bool Expired(DateTime savedAtUtc, DateTime nowUtc) => nowUtc - savedAtUtc > MaxAge || savedAtUtc - nowUtc > TimeSpan.FromMinutes(5);

        /// <summary>until 까지 남은 ms (지났으면 0). until 이 MinValue/MaxValue 면 None</summary>
        public static long Remain(DateTime until, DateTime now)
        {
            if (until == DateTime.MinValue || until == DateTime.MaxValue) return None;
            var ms = (until - now).TotalMilliseconds;
            return ms <= 0 ? 0 : (long)Math.Ceiling(ms);
        }

        /// <summary>Remain 의 반대: 복원 시각 + 남은 ms. None 이면 fallback (MinValue = 없음, MaxValue = 끝없음)</summary>
        public static DateTime Restore(long remainMs, DateTime now, DateTime fallback) =>
            remainMs < 0 ? fallback : now.AddMilliseconds(remainMs);
    }

    // ------------------------------------------------------------------ 저장 모양 (System.Text.Json — 공개 속성만)

    /// <summary>캐릭터 한 명의 이어하기 상태 (player_resume_state.state)</summary>
    public sealed class ResumeState
    {
        public int Format { get; set; } = ResumeStateRules.Format;
        public long CharId { get; set; }
        public DateTime SavedAtUtc { get; set; }
        /// <summary>저장한 서버 (protocol · dataVersion) — 기록용, 다르다고 버리지는 않음(복원 때 맵 · 몬스터 정의를 다시 검사)</summary>
        public string ServerVersion { get; set; } = "";
        /// <summary>배포 종료 · 서버 종료</summary>
        public string Reason { get; set; } = "";
        /// <summary>열린 입장권 문 (요천교 — 서버 메모리라 재시작 때 닫히던 것)</summary>
        public List<int> GateTickets { get; set; } = new List<int>();
        /// <summary>시간 제한 퀘스트 남은 시간 (진행 · 달성 상태만)</summary>
        public List<ResumeQuestTimer> QuestTimers { get; set; } = new List<ResumeQuestTimer>();
        /// <summary>요괴병기 패시브 버프 · 재발동 대기 (서버만 아는 효과)</summary>
        public ResumeArmBuffs? ArmBuffs { get; set; }
        /// <summary>끝나지 않은 미션 진행 안에 있었으면 (없으면 null)</summary>
        public ResumeMission? Mission { get; set; }
    }

    public sealed class ResumeQuestTimer
    {
        public int QuestId { get; set; }
        public long RemainMs { get; set; }
    }

    public sealed class ResumeCooldown
    {
        public int SkillId { get; set; }
        public long RemainMs { get; set; }
    }

    public sealed class ResumeArmBuffs
    {
        public long CritMs { get; set; }
        public float CritPct { get; set; }
        public long PhysMs { get; set; }
        public float PhysPct { get; set; }
        public long AllMs { get; set; }
        public float AllPct { get; set; }
        public long WallMs { get; set; }
        public List<ResumeCooldown> ReadyAt { get; set; } = new List<ResumeCooldown>();
    }

    /// <summary>
    /// 미션 진행 하나 (파티원마다 같은 내용이 각자 줄에 — RunKey 로 다시 하나로 묶음) + 이 캐릭터가 있던 방 · 자리.
    /// 클리어 · 실패가 정해진 진행은 넣지 않음(나갈 맵을 이미 `character` 에 저장함). 쓰러져 있던 사람도 넣지 않음(기존 규칙 — 다시 들어오면 마을 HP 50%).
    /// </summary>
    public sealed class ResumeMission
    {
        /// <summary>이 저장에서 진행마다 새로 만든 키 (같은 키 = 같은 진행)</summary>
        public string RunKey { get; set; } = "";
        public int MissionId { get; set; }
        /// <summary>미션 경과 시간 (결과 창 시간 · 퍼펙트 시간) — 저장 순간 값, 꺼진 시간 제외</summary>
        public long ElapsedMs { get; set; }
        public int PartySize { get; set; }
        /// <summary>[BOSS] 보스 방 바로 입장 진행 — 점수 · 기록 없음 그대로 (GameWorld.MissionBossEntry.cs, 12-03)</summary>
        public bool BossRush { get; set; }
        /// <summary>이 캐릭터의 방 · 자리</summary>
        public int MapId { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public short Dir { get; set; }
        public List<ResumeRoom> Rooms { get; set; } = new List<ResumeRoom>();
        public List<ResumeMissionStat> Stats { get; set; } = new List<ResumeMissionStat>();
        /// <summary>이 진행에서 잡은 보스 종류 (다중 보스 클리어 판정)</summary>
        public List<int> BossKills { get; set; } = new List<int>();
        public ResumeReplay? Replay { get; set; }
    }

    public sealed class ResumeRoom
    {
        public int MapId { get; set; }
        public bool Cleared { get; set; }
        public List<ResumeMonster> Monsters { get; set; } = new List<ResumeMonster>();
        public List<ResumeDrop> Drops { get; set; } = new List<ResumeDrop>();
    }

    public sealed class ResumeMonster
    {
        public int MonsterId { get; set; }
        /// <summary>그 맵 Spawns 안 순번 (−1 = 배치 없이 생긴 몬스터)</summary>
        public int SpawnIndex { get; set; } = -1;
        public float X { get; set; }
        public float Z { get; set; }
        public float HomeX { get; set; }
        public float HomeZ { get; set; }
        public short Dir { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public bool Dead { get; set; }
        /// <summary>죽은 몬스터 다시 나오기까지 (−1 = 안 나옴)</summary>
        public long RespawnMs { get; set; } = ResumeStateRules.None;
    }

    public sealed class ResumeDrop
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public int SourceMonsterId { get; set; }
        public List<long> Owners { get; set; } = new List<long>();
        public long OwnMs { get; set; }
        public long ExpireMs { get; set; }
    }

    public sealed class ResumeMissionStat
    {
        public long CharId { get; set; }
        public int Deaths { get; set; }
        public int Kills { get; set; }
        public int BossKills { get; set; }
        public int Combo { get; set; }
        public int MaxCombo { get; set; }
    }

    public sealed class ResumeReplay
    {
        public List<int> Used { get; set; } = new List<int>();
        public List<ResumeReplayKill> Kills { get; set; } = new List<ResumeReplayKill>();
        public List<int> VisitNoticed { get; set; } = new List<int>();
        public List<ResumeReplayGroup> GroupNoticed { get; set; } = new List<ResumeReplayGroup>();
    }

    public sealed class ResumeReplayKill
    {
        public int MapId { get; set; }
        public int MonsterId { get; set; }
        public int Count { get; set; }
    }

    public sealed class ResumeReplayGroup
    {
        public int Route { get; set; }
        public int Group { get; set; }
    }

#if NET
    /// <summary>JSON 읽기 · 쓰기 (서버 · 테스트 — Unity 빌드에는 없음)</summary>
    public static class ResumeStateCodec
    {
        static readonly System.Text.Json.JsonSerializerOptions Options = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };

        public static string Serialize(ResumeState s) => System.Text.Json.JsonSerializer.Serialize(s, Options);

        /// <summary>읽기. 형식이 틀리면 null + why</summary>
        public static ResumeState? Deserialize(string json, out string why)
        {
            why = "";
            try
            {
                var s = System.Text.Json.JsonSerializer.Deserialize<ResumeState>(json, Options);
                if (s == null) { why = "빈 JSON"; return null; }
                if (s.Format != ResumeStateRules.Format) { why = $"모양 번호 {s.Format} ≠ {ResumeStateRules.Format}"; return null; }
                return s;
            }
            catch (System.Text.Json.JsonException ex)
            {
                why = "JSON 형식 오류: " + ex.Message;
                return null;
            }
        }
    }
#endif
}
