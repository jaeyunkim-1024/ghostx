using Dapper;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 쪽지 (원작 휴대폰 메시지 탭 phone_msgtab31 받은 함 · phone_msgtab32 보내기, 패킷 9602 보내기 · 9606 아이템 받기). 근거 26 문서 §5
/// - 받는 사람이 접속해 있지 않아도 DB(character_mail)에 저장. 이름으로 보냄(삭제되지 않은 캐릭터).
/// - 첨부 1칸 (가방 아이템, 요괴병기 제외). 첨부 수수료 SocialRules.MailAttachFee (원작 숫자 없음 — 결정 필요).
/// - 자동 삭제: 글만 3일 (s_00394) · 아이템 31일 (s_00395) — 목록을 읽을 때·접속할 때 지난 것을 지움.
/// - 결과 코드 = 원작 9602 (exe 0x5a0ea0) · 9606 (0x5a1e20). item_log.reason 40 보냄 · 41 받음 (ref = mail_id)
/// </summary>
public sealed partial class GameWorld
{
    const int MailSendLogReason = 40, MailTakeLogReason = 41;

    static void MailResult(Player p, MailOp op, MailCode code, long mailId = 0) =>
        p.Session.Send(new S2C_MailResult { Op = op, Code = code, MailId = mailId });

    sealed class MailSent
    {
        public MailCode Code;
        public long MailId;
        public long ToId;
        public int Left;
        public int Unread;
    }

    void OnMailSend(Player p, C2S_MailSend m)
    {
        var text = SocialRules.CleanText(m.Text);
        if (text.Length == 0) { MailResult(p, MailOp.Send, MailCode.NoText); return; }               // s_01996
        if (text.Length > SocialRules.MailTextMax) { MailResult(p, MailOp.Send, MailCode.TooLong); return; }
        var to = (m.To ?? "").Trim();
        if (to.Length == 0) { MailResult(p, MailOp.Send, MailCode.NoTarget); return; }                 // s_02000
        if (string.Equals(to, p.Name, StringComparison.OrdinalIgnoreCase)) { MailResult(p, MailOp.Send, MailCode.Self); return; }   // s_01997
        if (p.InvBusy) { MailResult(p, MailOp.Send, _trades.ContainsKey(p.CharId) ? MailCode.InTrade : MailCode.Busy); return; }

        InvItem? item = null;
        int count = 0;
        long fee = 0;
        if (m.ItemUid != 0)
        {
            if (!p.Items.TryGetValue(m.ItemUid, out item) || item.Container != 0 || m.Count < 1 || m.Count > item.Count)
            { MailResult(p, MailOp.Send, MailCode.BadItem); return; }                                  // s_01998
            if (!SocialRules.Tradeable(_data.Items.TryGetValue(item.ItemId, out var d) ? d : null) || item.JewelUsed > 0)   // 쓴 증폭옥은 내구도를 못 옮겨 막음 (#17 추천안)
            { MailResult(p, MailOp.Send, MailCode.NotAttachable); return; }                            // s_01999
            count = m.Count;
            fee = SocialRules.MailAttachFee;
            if (p.Gold < fee) { MailResult(p, MailOp.Send, MailCode.NoFee); return; }                 // s_02002
        }

        p.Gold -= fee;
        long gold = p.Gold, charId = p.CharId;
        string fromName = p.Name;
        long uid = item?.Uid ?? 0; int itemId = item?.ItemId ?? 0, have = item?.Count ?? 0;
        byte enhance = item?.Enhance ?? 0; int soul = item?.Soul ?? 0;
        var now = DateTime.UtcNow;
        var expires = SocialRules.MailExpire(now, item != null);
        p.InvBusy = true;
        RunDb(p, "mail_send", async (c, tx) =>
        {
            var r = new MailSent();
            var toId = await c.ExecuteScalarAsync<long?>("SELECT char_id FROM `character` WHERE name = @to AND deleted_at IS NULL", new { to }, tx);
            if (toId == null) { r.Code = MailCode.NoTarget; return r; }
            r.ToId = toId.Value;
            await c.ExecuteAsync("DELETE FROM character_mail WHERE to_char_id = @toId AND expires_at < UTC_TIMESTAMP()", new { toId }, tx);
            var box = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mail WHERE to_char_id = @toId", new { toId }, tx);
            if (box >= SocialRules.MailBoxMax) { r.Code = MailCode.BoxFull; return r; }                // s_02001
            r.MailId = await c.ExecuteScalarAsync<long>(
                "INSERT INTO character_mail (to_char_id, from_char_id, from_name, text, item_id, count, enhance, soul, created_at, expires_at) " +
                "VALUES (@toId, @charId, @fromName, @text, @iid, @count, @enhance, @soul, @now, @expires); SELECT LAST_INSERT_ID();",
                new { toId, charId, fromName, text, iid = itemId == 0 ? (int?)null : itemId, count, enhance, soul, now, expires }, tx);
            if (uid != 0) r.Left = await TakeFromBag(c, tx, charId, uid, itemId, have, count, MailSendLogReason, r.MailId);
            if (fee != 0) await c.ExecuteAsync("UPDATE `character` SET gold = @gold WHERE char_id = @charId", new { gold, charId }, tx);
            r.Unread = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM character_mail WHERE to_char_id = @toId AND is_read = 0", new { toId }, tx);
            r.Code = MailCode.Ok;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            var r = result as MailSent;
            if (!ok || r == null || r.Code != MailCode.Ok)
            {
                p.Gold += fee;
                if (!ok) _log.LogError("쪽지 보내기 DB 실패: {From} → {To}", charId, to);
                MailResult(p, MailOp.Send, ok && r != null ? r.Code : MailCode.DbError);
                return;
            }
            if (uid != 0)
            {
                var delta = new S2C_InventoryDelta { Reason = InventoryReason.Mail };
                ApplyTakeMemory(p, uid, r.Left, delta);
                p.Session.Send(delta);
            }
            if (fee != 0) p.Session.Send(new S2C_GoldDelta { Delta = -fee, Gold = p.Gold });
            MailResult(p, MailOp.Send, MailCode.Ok, r.MailId);
            if (Online(r.ToId) is { } target) target.Session.Send(new S2C_MailArrived { Unread = r.Unread });   // s_00393 새 메시지 %d 개
            _log.LogInformation("쪽지: {From} → {To} (쪽지 {Mail}{Item})", fromName, to, r.MailId, uid != 0 ? $", 아이템 {itemId}×{count}" : "");
        });
    }

    void OnMailList(Player p)
    {
        var charId = p.CharId;
        RunDb(p, "mail_list", async (c, tx) =>
        {
            await c.ExecuteAsync("DELETE FROM character_mail WHERE to_char_id = @charId AND expires_at < UTC_TIMESTAMP()", new { charId }, tx);
            return (await c.QueryAsync<(long, string, string, DateTime, DateTime, int?, int, sbyte, sbyte)>(
                "SELECT mail_id, from_name, text, created_at, expires_at, item_id, count, enhance, is_read FROM character_mail WHERE to_char_id = @charId ORDER BY mail_id DESC",
                new { charId }, tx)).ToList();
        },
        (ok, result) =>
        {
            if (Online(charId) != p) return;
            if (!ok) { MailResult(p, MailOp.Delete, MailCode.DbError); return; }
            var msg = new S2C_MailList { AttachFee = SocialRules.MailAttachFee };
            foreach (var (id, from, text, at, exp, iid, cnt, enh, read) in (List<(long, string, string, DateTime, DateTime, int?, int, sbyte, sbyte)>)result!)
                msg.Mails.Add(new MailInfo
                {
                    MailId = id, FromName = from, Text = text, SentAt = UnixMs(at), ExpireAt = UnixMs(exp),
                    ItemId = iid ?? 0, Count = iid == null ? 0 : cnt, Enhance = (byte)enh, Read = read != 0,
                });
            p.Session.Send(msg);
        });
    }

    sealed class MailTaken
    {
        public MailCode Code;
        public List<ItemSlotInfo> Changed = new();
    }

    void OnMailTake(Player p, long mailId)
    {
        if (_trades.ContainsKey(p.CharId)) { MailResult(p, MailOp.Take, MailCode.InTrade, mailId); return; }   // s_02016 (−100)
        if (p.InvBusy) { MailResult(p, MailOp.Take, MailCode.Busy, mailId); return; }
        var charId = p.CharId;
        var bag = BagNoMergeView(p);   // 잠금(InvBusy) 동안 안 바뀜 · 옵션 있는 칸은 안 겹침 (피드백 14)
        p.InvBusy = true;
        RunDb(p, "mail_take", async (c, tx) =>
        {
            var r = new MailTaken();
            var row = await c.QuerySingleOrDefaultAsync<(int?, int, sbyte, int)?>(
                "SELECT item_id, count, enhance, soul FROM character_mail WHERE mail_id = @mailId AND to_char_id = @charId FOR UPDATE", new { mailId, charId }, tx);
            if (row == null || row.Value.Item1 == null || row.Value.Item2 <= 0) { r.Code = MailCode.NoItem; return r; }   // s_02004 · s_02009
            var (iid, cnt, enh, soul) = row.Value;
            var plan = PlanReceive(bag, iid!.Value, cnt, (byte)enh, soul);
            if (plan == null) { r.Code = MailCode.BagFull; return r; }                                 // s_02010 (−8)
            r.Changed = await ApplyReceive(c, tx, charId, iid.Value, (byte)enh, soul, plan, MailTakeLogReason, mailId);
            await c.ExecuteAsync("UPDATE character_mail SET item_id = NULL, count = 0, enhance = 0, soul = 0, is_read = 1 WHERE mail_id = @mailId", new { mailId }, tx);
            r.Code = MailCode.Ok;
            return r;
        },
        (ok, result) =>
        {
            p.InvBusy = false;
            if (Online(charId) != p) return;
            var r = result as MailTaken;
            if (!ok || r == null) { MailResult(p, MailOp.Take, MailCode.DbError, mailId); return; }
            if (r.Code == MailCode.Ok)
            {
                foreach (var it in r.Changed) p.Items[it.ItemUid] = InvItem.From(it);
                p.Session.Send(new S2C_InventoryDelta { Reason = InventoryReason.Mail, Changed = r.Changed });
            }
            MailResult(p, MailOp.Take, r.Code, mailId);   // s_02006 아이템을 받았습니다.
        });
    }

    void OnMailDelete(Player p, long mailId)
    {
        var charId = p.CharId;
        RunDb(p, "mail_delete", async (c, tx) =>
            (object?)await c.ExecuteAsync("DELETE FROM character_mail WHERE mail_id = @mailId AND to_char_id = @charId", new { mailId, charId }, tx),
        (ok, result) =>
        {
            if (Online(charId) != p) return;
            MailResult(p, MailOp.Delete, !ok ? MailCode.DbError : (int)result! == 1 ? MailCode.Ok : MailCode.NoItem, mailId);
        });
    }

    void OnMailRead(Player p, long mailId)
    {
        var charId = p.CharId;
        RunDb(p, "mail_read", async (c, tx) =>
            (object?)await c.ExecuteAsync("UPDATE character_mail SET is_read = 1 WHERE mail_id = @mailId AND to_char_id = @charId", new { mailId, charId }, tx),
        (_, _) => { });
    }
}
