using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using GhostX.Client.Net;
using GhostX.Client.Quest;
using GhostX.Client.UI;
using GhostX.Client.UI.Hud;
using GhostX.Shared;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 인게임 [리포트] (사용자 요청 2026-12-04 — 원작에 없는 리메이크 기능).
    /// 자리 = 화면 왼쪽 아래 채팅창과 아래 가운데 물약(소모품) 칸 사이 (원작 HUD chat.xml 오른쪽 끝 ~ quick.xml 첫 칸 왼쪽 끝 가운데, 물약 칸과 같은 높이 가운데).
    /// 모양 = 빨간 칩(둥근 모서리 빨간 바탕 #D62E2E + 흰 글자 「리포트」 도현체, 마우스 올리면 조금 밝은 #EB4242 — 사용자 지정 12-04, 예전 남색 반투명 + 청록 줄은 없앰).
    /// 흐름: 누름 → 그 프레임 끝 화면을 찍음(창이 뜨기 전 화면) → 제목 · 진단 정보 · 최근 로그를 그 순간 값으로 잡아 둠 → 리포트 창(본문 · [보내기] [취소]).
    ///   [보내기] → 게임 서버에서 API 토큰 새로 받기(C2S_ApiTokenReq — 로그인한 그 계정) → API POST /feedback/form (분류 QA, 스크린샷 1장 JPEG).
    ///   성공 · 실패 = 화면 가운데 위 일시 알림(TownHud.Toast — 채팅 X). 실패는 Error 로그 + 창을 그대로 둠(쓴 글 유지, 다시 보내기).
    /// 제목 · 본문 규칙 = Shared ReportRules (미션 안 「미션 - 맵(id)」 · 밖 「진행 중 미션 - 맵(id)」 · 4000자 · 비밀값 · 주소 가림).
    /// 창이 열린 동안 키 = TownHud.TypingSources(창이 보이는 동안 내내 + 닫은 프레임 다음까지) → 이동 · 스킬 · 단축키 · Enter 채팅 · ESC 메뉴로 안 샘.
    /// 보호 (사용자 지정 12-04 — 「리포트 보낼 땐 몬스터와 상호작용, 공격 아무것도 없어야 해, NPC 와 대화할 때처럼」): 단추를 누른 순간 C2S_SafeState(Report) → 서버가
    /// 창이 닫힐 때까지(보내기 완료 · 취소 · Esc · 실패 후 닫기) 몬스터 상호작용 없음 · 내 공격 · 스킬 거절, 최대 180초(SafeStateRules.ReportMaxSeconds). 클라도 공격 입력 잠금(TownController.Combat).
    /// 맵 이동 · 끊김 · 쓰러짐이면 서버가 풂 (GameWorld.SafeState.cs).
    /// </summary>
    public sealed partial class TownController
    {
        Button _reportBtn;
        ReportPanel _report;
        int _reportClosedFrame = -10;
        bool _reportCapturing, _reportSending;
        /// <summary>리포트 보호(SafeKind.Report) 켬 알림을 보냄 — 끝 알림은 한 번만</summary>
        bool _reportSafe;

        /// <summary>리포트를 찍는 중 · 창이 열린 동안 (공격 입력 잠금 — TownController.Combat)</summary>
        bool ReportActive => _reportCapturing || (_report != null && _report.Visible);
        // 찍은 순간 값
        byte[] _reportJpg;
        string _reportTitle;
        List<string> _reportDiag, _reportLogs;

        /// <summary>보내는 중에 맵이 바뀌어(씬 다시 불러옴) 알림을 못 띄운 결과 — 다음 맵에서 띄움 (몰래 넘기지 않게)</summary>
        static (string text, bool ok)? s_reportPending;

        // 빨간 칩 + 흰 글자 (사용자 지정 12-04 — 「이상한 파란색 배경」 대신)
        static readonly Color ReportBg = new Color32(0xD6, 0x2E, 0x2E, 0xFF);        // #D62E2E
        static readonly Color ReportBgHover = new Color32(0xEB, 0x42, 0x42, 0xFF);   // #EB4242

        void InitReport()
        {
            if (Hud == null) return;
            var root = Hud.UiRoot;
            _reportBtn = new Button(OnReportClick) { name = "ReportButton", text = "리포트", focusable = false };
            var s = _reportBtn.style;
            s.position = Position.Absolute;
            s.backgroundColor = ReportBg;
            s.color = Color.white;
            s.borderLeftWidth = s.borderTopWidth = s.borderBottomWidth = s.borderRightWidth = 0;   // 둥근 모서리는 자리 잡을 때 배율로 (PlaceReportButton)
            s.marginLeft = s.marginRight = s.marginTop = s.marginBottom = 0;
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
            s.unityTextAlign = TextAnchor.MiddleCenter;
            s.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            s.unityTextOutlineWidth = 1f;
            s.visibility = Visibility.Hidden;   // 자리를 잡은 뒤 보임 (UpdateReport)
            _reportBtn.RegisterCallback<PointerEnterEvent>(_ => _reportBtn.style.backgroundColor = ReportBgHover);
            _reportBtn.RegisterCallback<PointerLeaveEvent>(_ => _reportBtn.style.backgroundColor = ReportBg);
            root.Add(_reportBtn);

            _report = new ReportPanel(root) { OnSend = SendReport, OnCancel = CloseReport };
            Hud.TypingSources.Add(() => _report != null && (_report.Visible || Time.frameCount <= _reportClosedFrame + 1));

            if (s_reportPending is { } p)
            {
                s_reportPending = null;
                ReportToast(p.text, p.ok);
            }
        }

        /// <summary>매 프레임 (TownController.Combat Update): 단추 자리 · 리포트 창 Esc</summary>
        void UpdateReport()
        {
            _report?.Tick();
            PlaceReportButton();
        }

        float _reportPlacedX = float.NaN, _reportPlacedY = float.NaN, _reportPlacedH = float.NaN;
        bool _reportPlaceErr;

        /// <summary>채팅창 오른쪽 끝과 물약 첫 칸 왼쪽 끝 사이 가운데, 물약 칸 높이 가운데 (원작 HUD 배율을 그대로 따름 — 물약 칸 46 원작 px 기준)</summary>
        void PlaceReportButton()
        {
            if (_reportBtn == null) return;
            var orig = Hud != null ? Hud.Original : null;
            Rect chat, slot;
            // 원작 창 뿌리(partition)는 크기 0 이라 실제 그림 칸으로 잼: 채팅 = 맨 아래 장식 띠 ID_CHAT_SPR_BACK(원작 385px — 채팅창에서 가장 넓은 칸), 물약 = 첫 칸
            var chatBack = orig?.Chat.Get("ID_CHAT_SPR_BACK") ?? orig?.Chat.Get("ID_CHAT_SPR_HISBACK");
            if (orig != null && orig.QuickSlots.Count > 0 && chatBack != null)
            {
                chat = chatBack.worldBound;
                slot = orig.QuickSlots[0].worldBound;
            }
            else
            {
                // 원작 HUD 그림이 없을 때(옛 임시 HUD) — 왼쪽 아래 임시 채팅 상자(폭 460 + 왼쪽 12) 오른쪽
                if (!_reportPlaceErr) { _reportPlaceErr = true; Debug.LogError("[GhostX] 원작 HUD(채팅 · 물약 칸)가 없어 [리포트] 단추를 임시 채팅 상자 오른쪽에 둠"); }
                float H = Hud.UiRoot.resolvedStyle.height;
                chat = new Rect(12, H - 260, 460, 220);
                slot = new Rect(chat.xMax + 200, H - 60, 46, 46);
            }
            if (float.IsNaN(chat.xMax) || float.IsNaN(slot.xMin) || slot.height <= 0) return;
            float k = slot.height / 46f;   // 원작 물약 칸 46px → 지금 화면 배율
            float h = Mathf.Round(30f * k), w = Mathf.Round(84f * k);
            float gapL = chat.xMax, gapR = slot.xMin;
            float x = gapR - gapL >= w + 8f ? (gapL + gapR - w) * 0.5f : gapL + 4f;
            float y = slot.center.y - h * 0.5f;
            x = Mathf.Round(x); y = Mathf.Round(y);
            if (x == _reportPlacedX && y == _reportPlacedY && h == _reportPlacedH) return;
            _reportPlacedX = x; _reportPlacedY = y; _reportPlacedH = h;
            var s = _reportBtn.style;
            s.left = x; s.top = y; s.width = w; s.height = h;
            s.fontSize = Mathf.Max(12f, Mathf.Round(17f * k));
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = Mathf.Round(6f * k);   // 칩 둥근 모서리
            s.visibility = Visibility.Visible;
        }

        // ---------------------------------------------------------------- 누름 → 찍기 → 창

        void OnReportClick()
        {
            if (_reportCapturing || _reportSending || (_report != null && _report.Visible)) return;
            if (S == null) return;
            _reportCapturing = true;
            ReportSafe(true);
            StartCoroutine(ReportCaptureRoutine());
        }

        /// <summary>리포트 창 동안 몬스터 상호작용 없음 (서버 GameWorld.SafeState.cs — 상한 · 쓰러짐 · 맵 이동은 서버가 판정)</summary>
        void ReportSafe(bool on)
        {
            if (on == _reportSafe || _pump == null) return;
            _reportSafe = on;
            _pump.Send(new GhostX.Shared.Net.C2S_SafeState { Kind = GhostX.Shared.Net.SafeKind.Report, On = on });
            Debug.Log(on ? "[GhostX] 리포트 보호 시작 알림 — 창이 닫힐 때까지 몬스터 상호작용 · 공격 없음" : "[GhostX] 리포트 보호 끝 알림 — 리포트 창 닫힘");
        }

        IEnumerator ReportCaptureRoutine()
        {
            yield return new WaitForEndOfFrame();   // 이 프레임을 다 그린 뒤 = 창이 뜨기 전 화면
            Texture2D shot = null;
            try
            {
                shot = ScreenCapture.CaptureScreenshotAsTexture();
                _reportJpg = EncodeReportShot(shot, out var info);
                // 제목 · 진단 · 로그도 이 순간 값으로 (본문 쓰는 동안 맵이 바뀌어도 찍은 화면과 맞게)
                _reportTitle = ReportTitle(out var mission, out bool inMission);
                _reportDiag = ReportDiag(mission, inMission, info);
                _reportLogs = ClientLogBuffer.Snapshot();
                Debug.Log($"[GhostX] 리포트: 화면 찍음 ({info}) · 제목 「{_reportTitle}」");
                _report.Open(_reportTitle);
            }
            catch (Exception e)
            {
                Debug.LogError($"[GhostX] 리포트: 화면을 찍지 못함 — 창을 열지 않음: {e}");
                ReportSafe(false);
                ReportToast("리포트 화면을 찍지 못했습니다. 다시 눌러 주세요.", false);
            }
            finally
            {
                if (shot != null) Destroy(shot);
                _reportCapturing = false;
            }
        }

        /// <summary>긴 변 1920px 이하 JPEG (품질 85, 3MB 넘으면 70) — API 한 장 3MB (FeedbackEndpoints.ImageBytesMax)</summary>
        static byte[] EncodeReportShot(Texture2D shot, out string info)
        {
            const int Side = 1920, Max = 3 * 1024 * 1024;
            Texture2D src = shot, scaled = null;
            int w = shot.width, h = shot.height;
            try
            {
                if (Mathf.Max(w, h) > Side)
                {
                    float k = (float)Side / Mathf.Max(w, h);
                    int tw = Mathf.Max(1, Mathf.RoundToInt(w * k)), th = Mathf.Max(1, Mathf.RoundToInt(h * k));
                    var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32);
                    var prev = RenderTexture.active;
                    Graphics.Blit(shot, rt);
                    RenderTexture.active = rt;
                    scaled = new Texture2D(tw, th, TextureFormat.RGB24, false);
                    scaled.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                    scaled.Apply();
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                    src = scaled;
                }
                var jpg = src.EncodeToJPG(85);
                if (jpg.Length > Max) jpg = src.EncodeToJPG(70);
                if (jpg.Length > Max) throw new InvalidOperationException($"스크린샷이 너무 큼 ({jpg.Length / 1024}KB > 3MB)");
                info = $"{w}×{h} → {src.width}×{src.height} JPEG {jpg.Length / 1024}KB";
                return jpg;
            }
            finally { if (scaled != null) Destroy(scaled); }
        }

        /// <summary>
        /// 자동 제목 (Shared ReportRules): 지금 미션 맵 안 = 「그 미션 - 맵(id)」, 미션 밖 = 「맵(id)」만 (12-04 사용자 확정 — 받은 퀘스트로 미션 추정 X)
        /// </summary>
        string ReportTitle(out GhostX.Shared.Data.MissionDef mission, out bool inMission)
        {
            var d = ClientData.Data;
            mission = ReportRules.CurrentMission(d, _mapId, System.Array.Empty<int>(), null, out inMission);
            return ReportRules.Title(mission, QuestNames.Map(_mapId), _mapId);
        }

        /// <summary>진단 정보 — 찍은 순간 값. 비밀값 · 서버 주소는 넣지 않음(넣더라도 ReportRules.Scrub 이 가림)</summary>
        List<string> ReportDiag(GhostX.Shared.Data.MissionDef mission, bool inMission, string shotInfo)
        {
            var d = ClientData.Data;
            var kst = DateTime.UtcNow.AddHours(9);
            var list = new List<string>
            {
                $"시각(KST): {kst:yyyy-MM-dd HH:mm:ss}",
                $"클라: {ReleaseVersion()} · 프로토콜 {GxVersion.Protocol} · 데이터 {d?.ShortVersion} · Unity {Application.unityVersion}",
                $"캐릭터: {S.Name} (Lv {S.Level}) · 캐릭터 번호 {S.CharId} · 계열 {S.FamilyId} · 요괴병기 {S.WeaponItemId}",
                $"맵: {QuestNames.Map(_mapId)}({_mapId}) · {MapKindText(S.MapKind)} · " + (mission == null ? "미션 없음" : $"{(inMission ? "미션 안" : "진행 중 미션")} {ReportRules.MissionLabel(mission)}"),
            };
            if (_meView != null)
            {
                var p = _meView.transform.position;
                list.Add($"좌표: x {p.x:F2} · y {p.y:F2} · z {p.z:F2} · 방향 {_meView.transform.eulerAngles.y:F0}° · 합체 {(_meView.Armed ? "예" : "아니오")} · 점프 {(_meView.IsJumping ? "예" : "아니오")}");
            }
            list.Add($"HP {S.Hp}/{S.MaxHp} · GP {S.Mp}/{S.MaxMp} · 쓰러짐 {(S.Dead ? "예" : "아니오")} · 파티 {(S.InParty ? $"{S.Party.Members.Count}명" : "없음")}");
            var log = QLog;
            if (log != null)
            {
                var ids = new List<int>(log.Active.Keys);
                ids.Sort();
                list.Add($"진행 중 퀘스트({ids.Count}): " + (ids.Count == 0 ? "없음" : string.Join(", ", ids.GetRange(0, Math.Min(ids.Count, 15)))) + (ids.Count > 15 ? " …" : ""));
            }
            list.Add($"화면: {Screen.width}×{Screen.height} {ScreenModeText(Screen.fullScreenMode)} · 스크린샷 {shotInfo}");
            list.Add($"PC: {SystemInfo.operatingSystem} · {SystemInfo.graphicsDeviceName} · 메모리 {SystemInfo.systemMemorySize}MB");
            return list;
        }

        /// <summary>배포 버전 = 게임 폴더 game_manifest.json 의 version · build (런처가 받은 것). 없으면(에디터 · 직접 빌드) 그렇다고 적음</summary>
        static string ReleaseVersion()
        {
            try
            {
                var p = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "game_manifest.json");
                if (!File.Exists(p)) return Application.isEditor ? "에디터" : "배포 정보 없음(game_manifest.json 없음)";
                var m = JsonUtility.FromJson<ReleaseInfo>(File.ReadAllText(p));
                return m != null && !string.IsNullOrEmpty(m.version) ? $"v{m.version} (빌드 {m.build})" : "배포 정보 없음(game_manifest.json 에 version 없음)";
            }
            catch (Exception e) { return $"배포 정보 읽기 실패({e.GetType().Name})"; }
        }

#pragma warning disable 0649   // JsonUtility 가 채움
        [Serializable] sealed class ReleaseInfo { public string version; public int build; }
#pragma warning restore 0649

        static string MapKindText(GhostX.Shared.Data.MapKind k) =>
            k == GhostX.Shared.Data.MapKind.Town ? "마을" : k == GhostX.Shared.Data.MapKind.Field ? "필드" : k == GhostX.Shared.Data.MapKind.Dungeon ? "던전(미션 방)" : $"종류 {(int)k}";

        static string ScreenModeText(FullScreenMode m) =>
            m == FullScreenMode.Windowed ? "창 모드" : m == FullScreenMode.FullScreenWindow ? "전체 화면 창" : m == FullScreenMode.ExclusiveFullScreen ? "전체 화면" : "최대화 창";

        // ---------------------------------------------------------------- 보내기

        void CloseReport()
        {
            _report?.Close();
            _reportClosedFrame = Time.frameCount;
            _reportJpg = null; _reportDiag = null; _reportLogs = null;
            ReportSafe(false);
        }

        async void SendReport(string userText)
        {
            if (_reportSending || _reportJpg == null) return;
            _reportSending = true;
            var title = _reportTitle;
            var body = ReportRules.Body(userText, _reportDiag, _reportLogs);
            var jpg = _reportJpg;
            _report.SetBusy("보내는 중…");
            string fail = null;
            long postId = 0;
            try
            {
                var (token, err) = await (_pump != null ? _pump.RequestApiTokenAsync() : System.Threading.Tasks.Task.FromResult<(string, string)>((null, "게임 서버와 연결이 없습니다.")));
                if (token == null) fail = err;
                else
                {
                    var r = await ApiClient.PostFeedbackReport(token, title, body, jpg);
                    if (r.Ok && r.Value != null) postId = r.Value.Id;
                    else fail = r.Error?.Message ?? $"서버 응답을 읽지 못했습니다. (HTTP {r.Status})";
                }
            }
            catch (Exception e) { fail = "보내는 중 오류: " + e.Message; Debug.LogException(e); }

            if (fail == null) Debug.Log($"[GhostX] 리포트 보냄: 피드백 게시판 QA 글 {postId} 「{title}」 (본문 {body.Length}자 · 스크린샷 {jpg.Length / 1024}KB)");
            else Debug.LogError($"[GhostX] 리포트 보내기 실패: {fail} (제목 「{title}」)");

            var text = fail == null ? $"리포트를 보냈습니다. (피드백 게시판 QA #{postId})" : $"리포트를 보내지 못했습니다: {fail}";
            if (this == null)   // 보내는 동안 맵이 바뀜 → 다음 맵에서 알림
            {
                s_reportPending = (text, fail == null);
                return;
            }
            _reportSending = false;
            if (fail == null) CloseReport();
            else _report?.SetFailed(text);
            ReportToast(text, fail == null);
        }

        /// <summary>결과 알림 = 화면 가운데 위 일시 알림 (맵 이동 · 퀘스트 안내 자리, 채팅 X) — 성공 노랑 · 실패 빨강</summary>
        void ReportToast(string text, bool ok) =>
            Hud?.Toast(text, ok ? MapMoveToastColor : UiKit.Error, ok ? TownHud.ToastQuestSeconds : 5f, TownHud.ToastQuestFont);
    }
}
