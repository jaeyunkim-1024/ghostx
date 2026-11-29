using Dapper;
using GhostX.Shared.Net;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 관리자 명예칭호 명령 (2026-11-30 사용자 요청 — admin-server CharacterController /titles).
///   TITLE_GRANT {titleId, equip?} · TITLE_REMOVE {titleId} · TITLE_EQUIP {titleId (0 = 해제)}
/// 접속 중: 메모리 칭호 목록으로 계획 → 같은 트랜잭션(효과 + 명령 결과) → 메모리 · 칭호 목록 패킷 · 능력치 다시.
/// 오프라인: DB(character_title · character.title_id)만 — 다음 접속 때 InitEquip 이 읽음.
/// 자리 규칙은 게임 안 지급과 같음 (PlanTitleGrant — 목록이 차면 대기열, 대기열도 차면 가장 먼저 들어온 대기 칭호를 지움).
/// 장착은 목록(대기열 아님)에 있는 칭호만 — 장착을 같이 요청했는데 대기열로 들어가게 되면 지급도 하지 않고 실패(반만 되지 않게).
/// </summary>
public sealed partial class GameWorld
{
    sealed record DbTitle(int TitleId, int Standby);

    static int TitleIdOf(ServerCommandRow cmd, bool allowZero)
    {
        var id = (int?)Num(Payload(cmd), "titleId") ?? throw Bad("payload 에 titleId 가 없습니다.");
        if (id < 0 || (!allowZero && id == 0)) throw Bad($"칭호 번호가 올바르지 않습니다 ({id}).");
        return id;
    }

    static bool BoolOf(ServerCommandRow cmd, string name) =>
        Payload(cmd).TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;

    /// <summary>오프라인 캐릭터의 칭호 (받은 순서 — CharacterStore 와 같은 정렬), 캐릭터 행 잠금</summary>
    static async Task<(bool Alive, int Current, List<TitleInfo> Titles)> LockDbTitles(MySqlConnection c, MySqlTransaction t, long cid)
    {
        var cur = await c.QuerySingleOrDefaultAsync<int?>("SELECT title_id FROM `character` WHERE char_id = @cid AND deleted_at IS NULL FOR UPDATE", new { cid }, t);
        if (cur == null) return (false, 0, new());
        var rows = await c.QueryAsync<DbTitle>(
            "SELECT title_id AS TitleId, CAST(standby AS SIGNED) AS Standby FROM character_title WHERE char_id = @cid ORDER BY created_at, title_id FOR UPDATE", new { cid }, t);
        return (true, cur.Value, rows.Select(r => new TitleInfo { TitleId = r.TitleId, Standby = r.Standby != 0 }).ToList());
    }

    // ------------------------------------------------------------------ TITLE_GRANT

    void CmdTitleGrant(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var titleId = TitleIdOf(cmd, false);
        bool equip = BoolOf(cmd, "equip");
        if (!_data.Titles.TryGetValue(titleId, out var def)) throw Bad($"칭호 {titleId} 가 titles.csv 에 없습니다.");
        if (def.Unique) _log.LogWarning("관리자 지급: UNIQUE 명예칭호 {Title} {TitleName} (서버 전체 한 명 규칙은 검사 안 함)", titleId, def.Name);

        // 계획 (접속 중 · 오프라인 공용): 가진 칭호 목록 → 넣을 자리 · 장착 가능 여부
        (string? Error, bool Insert, bool Standby, int Dropped, bool SetCurrent) Plan(List<TitleInfo> titles, int current)
        {
            var have = titles.FirstOrDefault(t => t.TitleId == titleId);
            if (have != null)
            {
                if (!equip) return ($"이미 가진 칭호입니다: {def.Name}{(have.Standby ? " (대기열)" : "")}", false, false, 0, false);
                if (have.Standby) return ($"{def.Name} 은(는) 대기열에 있어 장착할 수 없습니다 — 게임에서 정식으로 올리거나 다른 칭호를 회수하세요.", false, false, 0, false);
                if (current == titleId) return ($"이미 장착 중인 칭호입니다: {def.Name}", false, false, 0, false);
                return (null, false, false, 0, true);
            }
            var plan = PlanTitleGrant(titles);
            if (plan.Full) return ("명예칭호 목록이 가득 찼습니다 (대기열 없음).", false, false, 0, false);
            if (equip && plan.Standby) return ($"명예칭호 목록이 가득 차 {def.Name} 이(가) 대기열로 들어가므로 장착할 수 없습니다 — 다른 칭호를 회수한 뒤 다시 하세요.", false, false, 0, false);
            return (null, true, plan.Standby, plan.Dropped, equip);
        }

        static async Task Apply(MySqlConnection c, MySqlTransaction t, long cid, int titleId, bool insert, bool standby, int dropped, bool setCurrent)
        {
            if (dropped != 0) await c.ExecuteAsync("DELETE FROM character_title WHERE char_id = @cid AND title_id = @dropped", new { cid, dropped }, t);
            if (insert) await c.ExecuteAsync("INSERT INTO character_title (char_id, title_id, standby) VALUES (@cid, @titleId, @sb)", new { cid, titleId, sb = standby ? 1 : 0 }, t);
            if (setCurrent) await c.ExecuteAsync("UPDATE `character` SET title_id = @titleId WHERE char_id = @cid", new { cid, titleId }, t);
        }

        string Describe(bool insert, bool standby, int dropped, bool setCurrent) =>
            (insert ? $"{def.Name} 지급{(standby ? " (목록이 가득 차 대기열로)" : "")}" : def.Name) +
            (setCurrent ? " · 장착" : "") + (dropped != 0 ? $" · 대기열 칭호 {dropped} 지움" : "");

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy || p.Equip.Granting.Contains(titleId)) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }
            var pl = Plan(p.Equip.Titles, p.Equip.TitleId);
            if (pl.Error != null) { Finish(cmd, done, false, pl.Error + " (접속 중)"); return; }
            p.InvBusy = true;
            p.Equip.Granting.Add(titleId);
            Finish(cmd, done, true, "", async (c, t) =>
            {
                await Apply(c, t, cid, titleId, pl.Insert, pl.Standby, pl.Dropped, pl.SetCurrent);
                return new WorkResult(true, "접속 중 — " + Describe(pl.Insert, pl.Standby, pl.Dropped, pl.SetCurrent));
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                p.Equip.Granting.Remove(titleId);
                if (!ok || !_players.TryGetValue(cid, out var q) || q != p) return;
                if (pl.Dropped != 0) p.Equip.Titles.RemoveAll(x => x.TitleId == pl.Dropped);
                if (pl.Insert)
                {
                    p.Equip.Titles.Add(new TitleInfo { TitleId = titleId, Standby = pl.Standby });
                    p.Session.Send(new S2C_TitleGained { Result = TitleGainOk, TitleId = titleId, Standby = pl.Standby, Dropped = pl.Dropped });
                }
                if (pl.SetCurrent) { p.Equip.TitleId = titleId; AfterCharStatsChange(p); }
                SendTitleList(p);
                p.Session.Send(new S2C_ServerNotice { Text = $"관리자가 명예칭호 「{def.Name}」을(를) {(pl.Insert ? "지급" : "장착")}했습니다." });
                _log.LogInformation("관리자 명예칭호: {Name} {Title} {TitleName} — {What}", p.Name, titleId, def.Name, Describe(pl.Insert, pl.Standby, pl.Dropped, pl.SetCurrent));
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, t) =>
        {
            var (alive, current, titles) = await LockDbTitles(c, t, cid);
            if (!alive) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var pl = Plan(titles, current);
            if (pl.Error != null) return new WorkResult(false, pl.Error + " (오프라인)");
            await Apply(c, t, cid, titleId, pl.Insert, pl.Standby, pl.Dropped, pl.SetCurrent);
            return new WorkResult(true, "오프라인 — " + Describe(pl.Insert, pl.Standby, pl.Dropped, pl.SetCurrent) + " (다음 접속 때 반영)");
        });
    }

    // ------------------------------------------------------------------ TITLE_REMOVE

    void CmdTitleRemove(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var titleId = TitleIdOf(cmd, false);
        var name = _data.Titles.TryGetValue(titleId, out var def) ? def.Name : $"칭호 {titleId} (titles.csv 에 없음)";

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy || p.Equip.Granting.Contains(titleId)) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }
            // titles.csv 에 없는 칭호는 접속 때 목록에서 빠지므로 메모리에 없을 수 있음 → DB 기준으로 지움
            bool wasCurrent = p.Equip.TitleId == titleId;
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, t) =>
            {
                var n = await c.ExecuteAsync("DELETE FROM character_title WHERE char_id = @cid AND title_id = @titleId", new { cid, titleId }, t);
                if (n == 0) return new WorkResult(false, $"가지고 있지 않은 칭호입니다: {name} (접속 중)");
                if (wasCurrent) await c.ExecuteAsync("UPDATE `character` SET title_id = 0 WHERE char_id = @cid", new { cid }, t);
                return new WorkResult(true, $"접속 중 — {name} 회수{(wasCurrent ? " (장착 중이던 것 — 해제)" : "")}");
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok || !_players.TryGetValue(cid, out var q) || q != p) return;
                p.Equip.Titles.RemoveAll(x => x.TitleId == titleId);
                if (wasCurrent) { p.Equip.TitleId = 0; AfterCharStatsChange(p); }
                SendTitleList(p);
                p.Session.Send(new S2C_ServerNotice { Text = $"관리자가 명예칭호 「{name}」을(를) 회수했습니다." });
                _log.LogInformation("관리자 명예칭호 회수: {Name} {Title}{Cur}", p.Name, titleId, wasCurrent ? " (장착 해제)" : "");
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, t) =>
        {
            var (alive, current, _) = await LockDbTitles(c, t, cid);
            if (!alive) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var n = await c.ExecuteAsync("DELETE FROM character_title WHERE char_id = @cid AND title_id = @titleId", new { cid, titleId }, t);
            if (n == 0) return new WorkResult(false, $"가지고 있지 않은 칭호입니다: {name} (오프라인)");
            bool wasCurrent = current == titleId;
            if (wasCurrent) await c.ExecuteAsync("UPDATE `character` SET title_id = 0 WHERE char_id = @cid", new { cid }, t);
            return new WorkResult(true, $"오프라인 — {name} 회수{(wasCurrent ? " (장착 중이던 것 — 해제)" : "")}");
        });
    }

    // ------------------------------------------------------------------ TITLE_EQUIP

    void CmdTitleEquip(ServerCommandRow cmd, TaskCompletionSource<bool> done)
    {
        var cid = CharIdOf(cmd);
        var titleId = TitleIdOf(cmd, true);
        string name = titleId == 0 ? "" : _data.Titles.TryGetValue(titleId, out var def) ? def.Name : throw Bad($"칭호 {titleId} 가 titles.csv 에 없습니다.");
        string what = titleId == 0 ? "장착 해제" : $"{name} 장착";

        string? Check(List<TitleInfo> titles, int current)
        {
            if (current == titleId) return titleId == 0 ? "장착한 칭호가 없습니다." : $"이미 장착 중인 칭호입니다: {name}";
            if (titleId == 0) return null;
            var have = titles.FirstOrDefault(t => t.TitleId == titleId);
            if (have == null) return $"가지고 있지 않은 칭호입니다: {name} — 먼저 지급하세요.";
            if (have.Standby) return $"{name} 은(는) 대기열에 있어 장착할 수 없습니다.";
            return null;
        }

        if (_players.TryGetValue(cid, out var p))
        {
            if (p.InvBusy || p.Equip.Granting.Count > 0) { Schedule(TimeSpan.FromMilliseconds(200), () => RunCommand(cmd, done)); return; }
            var err = Check(p.Equip.Titles, p.Equip.TitleId);
            if (err != null) { Finish(cmd, done, false, err + " (접속 중)"); return; }
            p.InvBusy = true;
            Finish(cmd, done, true, "", async (c, t) =>
            {
                await c.ExecuteAsync("UPDATE `character` SET title_id = @titleId WHERE char_id = @cid", new { cid, titleId }, t);
                return new WorkResult(true, "접속 중 — " + what);
            },
            (ok, _) =>
            {
                p.InvBusy = false;
                if (!ok || !_players.TryGetValue(cid, out var q) || q != p) return;
                p.Equip.TitleId = titleId;
                AfterCharStatsChange(p);
                SendTitleList(p);
                p.Session.Send(new S2C_ServerNotice { Text = titleId == 0 ? "관리자가 명예칭호 장착을 해제했습니다." : $"관리자가 명예칭호 「{name}」을(를) 장착했습니다." });
                _log.LogInformation("관리자 명예칭호 {What}: {Name} {Title}", titleId == 0 ? "해제" : "장착", p.Name, titleId);
            });
            return;
        }

        Finish(cmd, done, true, "", async (c, t) =>
        {
            var (alive, current, titles) = await LockDbTitles(c, t, cid);
            if (!alive) return new WorkResult(false, "캐릭터를 찾을 수 없습니다.");
            var err = Check(titles, current);
            if (err != null) return new WorkResult(false, err + " (오프라인)");
            await c.ExecuteAsync("UPDATE `character` SET title_id = @titleId WHERE char_id = @cid", new { cid, titleId }, t);
            return new WorkResult(true, "오프라인 — " + what + " (다음 접속 때 반영)");
        });
    }
}
