using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GhostX.Client.Net;
using GhostX.Shared.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>
    /// Boot 씬 화면: 로그인 / 가입(이메일 인증 코드) / 캐릭터 선택·생성·삭제·입장.
    /// 직업 없음 — 생성은 이름·성별·시작 요괴병기 계열 (외형은 0 고정, 프리셋은 나중).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class BootUI : MonoBehaviour
    {
        VisualElement _root, _center;
        Label _status;
        bool _busy;
        string _accountName = "";

        void Start()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _root.Clear();
            UiKit.SetKoreanFont(_root);
            _center = UiKit.ScrollCenter(_root);

            // 토큰이 남아 있으면(마을에서 끊겨 돌아온 경우) 바로 캐릭터 화면
            if (!string.IsNullOrEmpty(ApiClient.AccessToken)) ShowCharacters();
            else ShowLogin();

            if (!string.IsNullOrEmpty(NetPump.LastNotice))
            {
                SetStatus(NetPump.LastNotice, UiKit.Notice);
                NetPump.LastNotice = null;
            }
        }

        // ------------------------------------------------------------------ 공통

        VisualElement NewPanel(string title, float width = 420)
        {
            _center.Clear();
            var p = UiKit.Panel(width);
            p.Add(UiKit.Title(title));
            _center.Add(p);
            _status = UiKit.Line("", UiKit.Dim);
            _status.style.marginTop = 10;
            _status.style.minHeight = 20;
            return p;
        }

        void SetStatus(string text, Color color)
        {
            if (_status == null) return;
            _status.text = text;
            _status.style.color = color;
        }

        void ShowError(ApiError e) => SetStatus(e?.Message ?? "알 수 없는 오류", UiKit.Error);

        /// <summary>요청 중 중복 클릭 막기</summary>
        async void Run(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            try { await work(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                SetStatus("오류: " + e.Message, UiKit.Error);
            }
            finally { _busy = false; }
        }

        // ------------------------------------------------------------------ 로그인

        void ShowLogin(string email = "")
        {
            var p = NewPanel("GhostX 로그인");
            var emailF = UiKit.Field("이메일", maxLength: 254);
            emailF.value = email;
            var pwF = UiKit.Field("비밀번호", password: true);
            p.Add(emailF);
            p.Add(pwF);
            p.Add(UiKit.Btn("로그인", () => Run(async () =>
            {
                SetStatus("로그인 중…", UiKit.Dim);
                var r = await ApiClient.Login(emailF.value.Trim(), pwF.value);
                if (!r.Ok) { ShowError(r.Error); return; }
                ApiClient.AccessToken = r.Value.AccessToken;
                _accountName = r.Value.Name;
                ShowCharacters();
            }), primary: true));
            p.Add(UiKit.Btn("처음이면 가입하기", () => ShowRegister(emailF.value.Trim())));
            p.Add(_status);
        }

        // ------------------------------------------------------------------ 가입

        void ShowRegister(string email)
        {
            var p = NewPanel("가입");
            p.Add(UiKit.Line("이메일로 받은 6자리 코드를 넣어 주세요. 코드는 10분 동안 쓸 수 있습니다.", UiKit.Dim));
            var emailF = UiKit.Field("이메일", maxLength: 254);
            emailF.value = email;
            p.Add(emailF);
            p.Add(UiKit.Btn("인증 코드 받기", () => Run(async () =>
            {
                SetStatus("보내는 중…", UiKit.Dim);
                var r = await ApiClient.SendEmailCode(emailF.value.Trim());
                if (!r.Ok) { ShowError(r.Error); return; }
                SetStatus("메일을 보냈습니다. 받은 편지함(스팸함 포함)을 확인해 주세요.", UiKit.Notice);
            })));

            var codeF = UiKit.Field("인증 코드", maxLength: 6);
            var pwF = UiKit.Field("비밀번호", password: true);
            var pw2F = UiKit.Field("비밀번호 확인", password: true);
            var nameF = UiKit.Field("이름", maxLength: 20);
            p.Add(codeF); p.Add(pwF); p.Add(pw2F); p.Add(nameF);
            p.Add(UiKit.Line("비밀번호 8자 이상 · 이름 2~20자 (캐릭터 이름과 별개)", UiKit.Dim));

            p.Add(UiKit.Btn("가입", () => Run(async () =>
            {
                if (pwF.value != pw2F.value) { SetStatus("비밀번호 확인이 다릅니다.", UiKit.Error); return; }
                SetStatus("가입 중…", UiKit.Dim);
                var r = await ApiClient.Register(new RegisterRequest
                {
                    Email = emailF.value.Trim(), Code = codeF.value.Trim(), Password = pwF.value, Name = nameF.value.Trim(),
                });
                if (!r.Ok) { ShowError(r.Error); return; }
                ApiClient.AccessToken = r.Value.AccessToken;
                _accountName = r.Value.Name;
                ShowCharacters();
            }), primary: true));
            p.Add(UiKit.Btn("← 로그인으로", () => ShowLogin(emailF.value.Trim())));
            p.Add(_status);
        }

        // ------------------------------------------------------------------ 캐릭터

        void ShowCharacters()
        {
            var p = NewPanel(string.IsNullOrEmpty(_accountName) ? "캐릭터 선택" : $"{_accountName}님의 캐릭터", 520);
            var list = new VisualElement();
            p.Add(list);
            var bottom = UiKit.Row();
            var logout = UiKit.Btn("로그아웃", () =>
            {
                ApiClient.AccessToken = null;
                _accountName = "";
                ShowLogin();
            });
            logout.style.flexGrow = 1;
            bottom.Add(logout);
            p.Add(bottom);
            p.Add(_status);

            LoadCharacters(list);
        }

        /// <summary>목록 불러오기 — 다른 요청(Run) 안에서 불려도 돌도록 중복 방지 없이</summary>
        async void LoadCharacters(VisualElement list)
        {
            var status = _status;
            SetStatus("불러오는 중…", UiKit.Dim);
            ApiResult<CharacterListResponse> r;
            try { r = await ApiClient.ListCharacters(); }
            catch (Exception e) { Debug.LogException(e); SetStatus("오류: " + e.Message, UiKit.Error); return; }
            if (_status != status) return;   // 그 사이 다른 화면으로 바뀜
            if (!r.Ok)
            {
                if (r.Status == 401) { ApiClient.AccessToken = null; ShowLogin(); SetStatus("다시 로그인해 주세요.", UiKit.Notice); return; }
                ShowError(r.Error);
                return;
            }
            if (_status.text == "불러오는 중…") SetStatus("", UiKit.Dim);   // 만들기·삭제 안내는 남김
            var bySlot = r.Value.Characters.ToDictionary(c => c.Slot);
            for (int slot = 0; slot < r.Value.MaxSlots; slot++)
                list.Add(bySlot.TryGetValue(slot, out var c) ? CharacterCard(c) : EmptyCard(slot));
        }

        VisualElement Card()
        {
            var card = UiKit.Row();
            card.style.backgroundColor = new Color(1f, 1f, 1f, 0.05f);
            card.style.marginBottom = 8;
            card.style.paddingLeft = 10; card.style.paddingRight = 10; card.style.paddingTop = 6; card.style.paddingBottom = 6;
            card.style.borderTopLeftRadius = 6; card.style.borderTopRightRadius = 6; card.style.borderBottomLeftRadius = 6; card.style.borderBottomRightRadius = 6;
            return card;
        }

        VisualElement CharacterCard(CharacterSummary c)
        {
            var card = Card();
            var info = UiKit.Line($"{c.Name}   Lv.{c.Level}   {ClientData.FamilyName(c.FamilyId)}   {(c.Gender == 1 ? "여" : "남")}");
            info.style.flexGrow = 1;
            card.Add(info);

            var enter = UiKit.Btn("입장", () => Run(async () =>
            {
                SetStatus($"{c.Name} 입장 중…", UiKit.Dim);
                var r = await ApiClient.Enter(c.Id);
                if (!r.Ok) { ShowError(r.Error); return; }
                var fail = await NetPump.Instance.EnterAsync(r.Value);
                if (fail != null) SetStatus(fail, UiKit.Error);
                // 성공하면 NetPump 가 마을 씬을 불러옴
            }), primary: true);
            enter.style.width = 80; enter.style.marginLeft = 6;
            card.Add(enter);

            // 삭제: 한 번 더 눌러야 실행 (3초 안)
            Button del = null;
            float armedUntil = 0f;
            del = UiKit.Btn("삭제", () =>
            {
                if (Time.realtimeSinceStartup > armedUntil)
                {
                    armedUntil = Time.realtimeSinceStartup + 3f;
                    del.text = "정말?";
                    del.schedule.Execute(() => { if (del != null) del.text = "삭제"; }).StartingIn(3000);
                    return;
                }
                Run(async () =>
                {
                    var r = await ApiClient.DeleteCharacter(c.Id);
                    if (!r.Ok) { ShowError(r.Error); return; }
                    ShowCharacters();
                    SetStatus($"{c.Name} 을(를) 삭제했습니다. (이름은 7일 뒤에 다시 쓸 수 있습니다)", UiKit.Notice);
                });
            });
            del.style.width = 70; del.style.marginLeft = 6;
            card.Add(del);
            return card;
        }

        VisualElement EmptyCard(int slot)
        {
            var card = Card();
            var info = UiKit.Line($"빈 슬롯 {slot + 1}", UiKit.Dim);
            info.style.flexGrow = 1;
            card.Add(info);
            var make = UiKit.Btn("새 캐릭터", () => ShowCreate(slot));
            make.style.width = 110;
            card.Add(make);
            return card;
        }

        void ShowCreate(int slot)
        {
            var p = NewPanel($"새 캐릭터 (슬롯 {slot + 1})");
            var nameF = UiKit.Field("이름", maxLength: 12);
            p.Add(nameF);
            p.Add(UiKit.Line("한글·영문·숫자 2~12자", UiKit.Dim));

            var gender = new DropdownField("성별", new List<string> { "남", "여" }, 0);
            gender.labelElement.style.minWidth = 110; gender.labelElement.style.width = 110;
            p.Add(gender);

            var fams = ClientData.Data.Families.Values.OrderBy(f => f.Id).ToList();
            var family = new DropdownField("요괴병기 계열", fams.Select(f => f.Name).ToList(), 0);
            family.labelElement.style.minWidth = 110; family.labelElement.style.width = 110;
            p.Add(family);
            p.Add(UiKit.Line("직업 대신 장착한 요괴병기 계열이 전투 성격을 정합니다. 고른 계열의 기본 무기를 받습니다.", UiKit.Dim));

            p.Add(UiKit.Btn("만들기", () => Run(async () =>
            {
                SetStatus("만드는 중…", UiKit.Dim);
                var r = await ApiClient.CreateCharacter(new CreateCharacterRequest
                {
                    Slot = slot,
                    Name = nameF.value.Trim(),
                    Gender = gender.index,
                    AppearanceId = 0,
                    FamilyId = fams[Mathf.Max(0, family.index)].Id,
                });
                if (!r.Ok) { ShowError(r.Error); return; }
                ShowCharacters();
                SetStatus($"{r.Value.Name} 을(를) 만들었습니다.", UiKit.Notice);
            }), primary: true));
            p.Add(UiKit.Btn("취소", ShowCharacters));
            p.Add(_status);
        }
    }
}
