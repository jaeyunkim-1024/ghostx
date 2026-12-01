using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using GhostX.Server.Core.Auth;
using GhostX.Shared.Api;

namespace GhostX.Api.Tests;

[Collection("api")]
public class ApiFlowTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _f;
    public ApiFlowTests(ApiFactory f) => _f = f;

    static async Task<ApiError> Err(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<ApiError>())!;

    [DbFact]
    public async Task Register_create_enter_delete_full_flow()
    {
        var http = await _f.RegisteredClientAsync();

        var empty = await http.GetFromJsonAsync<CharacterListResponse>("/characters");
        Assert.Equal(3, empty!.MaxSlots);
        Assert.Empty(empty.Characters);

        // 생성 = 이름·성별만 → 모두 로렐라이(10001) 장착, HP = 1220 × 1.00 · GP 490 (원작 HUD 직선 Lv1 — 19 문서)
        var res = await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 1, Name = "대검전사", Gender = 1, AppearanceId = 2 });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var ch = (await res.Content.ReadFromJsonAsync<CharacterSummary>())!;
        Assert.Equal(1, ch.FamilyId);
        Assert.Equal(10001, ch.WeaponItemId);
        Assert.Equal(1, ch.Level);
        Assert.Equal(11, ch.MapId);   // 새 캐릭터 = 튜토리얼 시작 맵 11 돌연변이 1관 (C1 2026-11-29, 11 문서 — 예전 120 쇼핑타운)
        Assert.Equal(1220, _f.Scalar<int>("SELECT hp FROM `character` WHERE char_id = @id", new { id = ch.Id }));
        Assert.Equal(490, _f.Scalar<int>("SELECT mp FROM `character` WHERE char_id = @id", new { id = ch.Id }));
        Assert.Equal(10, _f.Scalar<int>("SELECT count FROM character_item WHERE char_id = @id AND item_id = 100010001", new { id = ch.Id }));   // 시작 지급 = 원작 삼각김밥 ×10 (QA-43 — 예전 2001)
        Assert.Equal(3, _f.Scalar<int>("SELECT COUNT(*) FROM character_skill WHERE char_id = @id", new { id = ch.Id }));

        var list = await http.GetFromJsonAsync<CharacterListResponse>("/characters");
        Assert.Single(list!.Characters);

        // 입장 티켓: 게임 서버 쪽 검증으로 계정·캐릭터가 나와야 함
        var enter = await (await http.PostAsync($"/characters/{ch.Id}/enter", null)).Content.ReadFromJsonAsync<EnterResponse>();
        Assert.Equal(7777, enter!.Port);
        var ticket = await new GxTokens(ApiFactory.JwtKey).ValidateTicketAsync(enter.Ticket);
        Assert.NotNull(ticket);
        Assert.Equal(ch.Id, ticket!.CharId);

        // 삭제 → 슬롯은 바로 비고, 이름은 7일 동안 잡혀 있음
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/characters/{ch.Id}")).StatusCode);
        Assert.Empty((await http.GetFromJsonAsync<CharacterListResponse>("/characters"))!.Characters);
        var sameName = await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 1, Name = "대검전사", Gender = 0 });
        Assert.Equal(HttpStatusCode.Conflict, sameName.StatusCode);
        Assert.Equal(ApiErrorCodes.NameTaken, (await Err(sameName)).Code);
        var reuseSlot = await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 1, Name = "새캐릭", Gender = 0 });
        Assert.Equal(HttpStatusCode.Created, reuseSlot.StatusCode);

        // 7일 지나면 이름 풀림
        _f.Sql("UPDATE `character` SET deleted_at = NOW() - INTERVAL 8 DAY WHERE char_id = @id", new { id = ch.Id });
        var again = await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 2, Name = "대검전사", Gender = 1 });
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [DbFact]
    public async Task Slot_and_input_rules()
    {
        var http = await _f.RegisteredClientAsync();
        Assert.Equal(HttpStatusCode.Created, (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "하나" })).StatusCode);

        var taken = await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "둘째" });
        Assert.Equal(ApiErrorCodes.SlotTaken, (await Err(taken)).Code);

        foreach (var bad in new[]
        {
            new CreateCharacterRequest { Slot = 3, Name = "슬롯밖" },
            new CreateCharacterRequest { Slot = 1, Name = "a" },
            new CreateCharacterRequest { Slot = 1, Name = "띄어 쓰기" },
            new CreateCharacterRequest { Slot = 1, Name = "성별이상", Gender = 2 },
       })
        {
            var r = await http.PostAsJsonAsync("/characters", bad);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
    }

    [DbFact]
    public async Task Other_accounts_character_is_invisible()
    {
        var a = await _f.RegisteredClientAsync();
        var b = await _f.RegisteredClientAsync();
        var ch = (await (await a.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "주인있음" })).Content.ReadFromJsonAsync<CharacterSummary>())!;

        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/characters/{ch.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/characters/{ch.Id}/enter", null)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<CharacterListResponse>("/characters"))!.Characters);
    }

    /// <summary>
    /// 캐릭터 선택 로비 = 입은 의상 그대로 (2026-12-01 피드백). 목록 Costumes = EquipRules.CostumeSlots 순서(머리 · 상의 · 하의 · 장갑 · 신발), 빈 칸 0.
    /// 원작 캐릭터 목록도 캐릭터마다 장비 칸을 보냄 (중국판 hmzy.exe 0x581a87). 가방(container 0)에 있는 옷 · 다른 캐릭터 옷은 안 섞임
    /// </summary>
    [DbFact]
    public async Task Character_list_has_worn_costumes()
    {
        var http = await _f.RegisteredClientAsync();
        var male = (await (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "의상남" + Random.Shared.Next(1000, 9999), Gender = 0 })).Content.ReadFromJsonAsync<CharacterSummary>())!;
        var female = (await (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 1, Name = "의상여" + Random.Shared.Next(1000, 9999), Gender = 1 })).Content.ReadFromJsonAsync<CharacterSummary>())!;
        Assert.Equal(new[] { 0, 0, 0, 0, 0 }, male.Costumes);   // 생성 직후 = 의상 없음 (기본 옷)

        _f.Sql("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@id, 10012004, 1, 11, 1), (@id, 20013001, 1, 12, 1), (@id, 20013002, 0, 40, 1)", new { id = male.Id });
        _f.Sql("INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@id, 10022004, 1, 11, 1)", new { id = female.Id });

        var list = (await http.GetFromJsonAsync<CharacterListResponse>("/characters"))!.Characters;
        Assert.Equal(new[] { 10012004, 20013001, 0, 0, 0 }, list.Single(c => c.Id == male.Id).Costumes);
        Assert.Equal(new[] { 10022004, 0, 0, 0, 0 }, list.Single(c => c.Id == female.Id).Costumes);
    }

    [DbFact]
    public async Task Online_character_cannot_be_deleted()
    {
        var http = await _f.RegisteredClientAsync();
        var ch = (await (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "접속중" })).Content.ReadFromJsonAsync<CharacterSummary>())!;
        _f.Sql("UPDATE account a JOIN `character` c ON c.account_id = a.account_id SET a.online_char_id = c.char_id WHERE c.char_id = @id", new { id = ch.Id });
        var r = await http.DeleteAsync($"/characters/{ch.Id}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ApiErrorCodes.CharacterOnline, (await Err(r)).Code);
    }

    /// <summary>원작 s_01798 "크루에 소속된 캐릭터는 삭제할 수 없습니다." (26-거래_친구_마켓_크루.md §7)</summary>
    [DbFact]
    public async Task Crew_member_cannot_be_deleted()
    {
        var http = await _f.RegisteredClientAsync();
        var ch = (await (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "크루원" + Random.Shared.Next(1000, 9999) })).Content.ReadFromJsonAsync<CharacterSummary>())!;
        _f.Sql("INSERT INTO crew (name) VALUES (@n)", new { n = "삭제" + ch.Id });
        _f.Sql("INSERT INTO crew_member (char_id, crew_id, grade) SELECT @id, crew_id, 1 FROM crew WHERE name = @n", new { id = ch.Id, n = "삭제" + ch.Id });
        var r = await http.DeleteAsync($"/characters/{ch.Id}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ApiErrorCodes.CrewMember, (await Err(r)).Code);
        _f.Sql("DELETE FROM crew_member WHERE char_id = @id", new { id = ch.Id });
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/characters/{ch.Id}")).StatusCode);
    }

    [DbFact]
    public async Task Email_code_rules()
    {
        var http = _f.CreateClient();
        var email = ApiFactory.NewEmail();
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email =email })).StatusCode);

        var tooSoon = await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email =email });
        Assert.Equal((HttpStatusCode)429, tooSoon.StatusCode);
        Assert.Equal(ApiErrorCodes.TooSoon, (await Err(tooSoon)).Code);

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email ="not-an-email" })).StatusCode);

        // 대문자로 와도 같은 계정 (소문자로 정규화)
        var reg = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = ApiFactory.Invite, Email =email.ToUpperInvariant(), Code = _f.Mail.LastCode(email), Password = "password123", Name = "대문자" });
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);

        var dup = await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email =email });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal(ApiErrorCodes.EmailTaken, (await Err(dup)).Code);
    }

    [DbFact]
    public async Task Wrong_code_five_times_expires_it()
    {
        var http = _f.CreateClient();
        var email = ApiFactory.NewEmail();
        await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email =email });
        var right = _f.Mail.LastCode(email);
        var wrong = right == "000000" ? "111111" : "000000";

        for (int i = 0; i < 5; i++)
        {
            var r = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = ApiFactory.Invite, Email =email, Code = wrong, Password = "password123", Name = "틀림" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        var late = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = ApiFactory.Invite, Email =email, Code = right, Password = "password123", Name = "늦음" });
        Assert.Equal(ApiErrorCodes.CodeExpired, (await Err(late)).Code);

        // 만료 시간 지난 코드
        var email2 = ApiFactory.NewEmail();
        await http.PostAsJsonAsync("/auth/email-code", new EmailCodeRequest { InviteCode = ApiFactory.Invite, Email =email2 });
        _f.Sql("UPDATE email_verification SET expires_at = NOW() - INTERVAL 1 SECOND WHERE email = @e", new { e = email2 });
        var expired = await http.PostAsJsonAsync("/auth/register", new RegisterRequest { InviteCode = ApiFactory.Invite, Email =email2, Code = _f.Mail.LastCode(email2), Password = "password123", Name = "만료" });
        Assert.Equal(ApiErrorCodes.CodeExpired, (await Err(expired)).Code);
    }

    [DbFact]
    public async Task Login_rules()
    {
        var email = ApiFactory.NewEmail();
        await _f.RegisteredClientAsync(email, "rightpass1");
        var http = _f.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/auth/login", new LoginRequest { Email = email, Password = "rightpass1" })).StatusCode);

        var wrong = await http.PostAsJsonAsync("/auth/login", new LoginRequest { Email = email, Password = "wrongpass1" });
        var noUser = await http.PostAsJsonAsync("/auth/login", new LoginRequest { Email = "nobody@test.local", Password = "whatever12" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal((await Err(wrong)).Message, (await Err(noUser)).Message);   // 가입 여부 노출 안 함

        _f.Sql("UPDATE account SET status = 1 WHERE email = @email", new { email });
        var disabled = await http.PostAsJsonAsync("/auth/login", new LoginRequest { Email = email, Password = "rightpass1" });
        Assert.Equal(HttpStatusCode.Forbidden, disabled.StatusCode);

        // 비밀번호는 BCrypt work 11 로 저장
        Assert.StartsWith("$2", _f.Scalar<string>("SELECT password_hash FROM account WHERE email = @email", new { email }));
        Assert.Contains("$11$", _f.Scalar<string>("SELECT password_hash FROM account WHERE email = @email", new { email }));
    }

    [DbFact]
    public async Task Characters_require_access_token_not_ticket()
    {
        var anon = _f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/characters")).StatusCode);

        var http = await _f.RegisteredClientAsync();
        var ch = (await (await http.PostAsJsonAsync("/characters", new CreateCharacterRequest { Slot = 0, Name = "티켓주인" })).Content.ReadFromJsonAsync<CharacterSummary>())!;
        var enter = (await (await http.PostAsync($"/characters/{ch.Id}/enter", null)).Content.ReadFromJsonAsync<EnterResponse>())!;

        // 입장 티켓으로는 API 를 못 부름 (용도가 다름)
        var withTicket = _f.CreateClient();
        withTicket.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", enter.Ticket);
        Assert.Equal(HttpStatusCode.Unauthorized, (await withTicket.GetAsync("/characters")).StatusCode);

        // 반대로 access 토큰은 티켓으로 통과하지 않음
        var access = http.DefaultRequestHeaders.Authorization!.Parameter!;
        Assert.Null(await new GxTokens(ApiFactory.JwtKey).ValidateTicketAsync(access));
    }
}
