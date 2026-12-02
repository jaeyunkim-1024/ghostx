using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using GhostX.Client.View;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 마을 NPC (원작 그대로 — 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md).
    /// - 배치: data/npcs.csv (원작 list_mapnpclist 위치, 모델 = npcface n 번호). 원작 변환 glb + 업스케일 텍스처 + GX_Toon·외곽선(NpcCatalog).
    /// - 평소 NA_WAIT 반복, 대화를 열면 NA_TALK 한 번 (추정) 뒤 NA_WAIT.
    /// - 말 걸기: 원작 NPC 앞 상자(x ±1.5 · 앞 0.2~2.5 m, 중국판 exe 0x538840) 안이면 안내 「D 대화한다」(출구 안내와 같은 칸) → D 로 대화창(dlg.xml) + 대화 카메라
    ///   (TownController.NpcCam.cs, 32-NPC_대화_카메라.md). 원작의 자동 대화는 안 함 (사용자 결정 2026-11-28).
    /// - 대화창 선택지: [요괴병기] → 요괴병기 메뉴 연성 탭(CubePanel), [상점]·[BP상점] → 상점 창(shop.xml) → 서버 C2S_ShopBuy.
    /// - 대화창·상점·NPC 기능 창이 열려 있으면 이동 잠금 (추정). D 로 연 뒤 그 NPC 에서 이어 연 창(퀘스트 대화 · 마켓 등)까지는 NPC 대화 세션(TownController.NpcSession.cs, QA #42)이 카메라 · 안내 · 머리 표시를 함께 관리.
    /// 초기화·매 프레임·메시지는 TownController.Cube.cs 에서 이어 부름.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>NPC 모델 (메뉴 GhostX/Client/NPC 모델 반입). 씬 만들기 메뉴가 채움</summary>
        public NpcCatalog NpcCatalog;

        sealed class NpcView
        {
            public NpcDef Def;
            public CharacterView View;
            public Animation Anim;
            public float TalkUntil = -1f;
            /// <summary>대화 상자 높이 기준 (#53 — Shared NpcTalkRules.TalkFloorY, TownController.NpcCam TalkFloorOf 가 처음 한 번 계산)</summary>
            public float TalkFloorY;
            public bool TalkFloorReady;
        }

        readonly List<NpcView> _npcs = new List<NpcView>();
        NpcView _talkNpc;
        NpcDialogPanel _dlg;
        ShopPanel _shop;

        bool NpcUiOpen => (_dlg != null && _dlg.Visible) || (_shop != null && _shop.Visible) || ArmMenuOpen || NpcFnOpen;   // 요괴병기 메뉴(전체 화면 창)·NPC 기능 창(창고·소마·강화·증폭옥, TownController.NpcFn.cs)도 이동 잠금

        /// <summary>
        /// NPC 대화 선택지 종류(원작 머리말 기능 — 중국판 exe 0x70e7b0) → 여는 창. 기능마다 자기 partial 에서 RegisterNpcFn 으로 등록 (제노바 방식 일반화).
        /// 등록 안 된 종류(마켓·크루·명예칭호 등 이 리메이크에 아직 없는 원작 기능)는 대화창에서 흐리게. 표 = 25-NPC_기능.md
        /// </summary>
        readonly Dictionary<string, System.Action<NpcDef, NpcDialogDef>> _npcFns = new Dictionary<string, System.Action<NpcDef, NpcDialogDef>>();

        void RegisterNpcFn(string kind, System.Action<NpcDef, NpcDialogDef> open)
        {
            if (_npcFns.ContainsKey(kind)) Debug.LogError($"[GhostX] NPC 기능 '{kind}' 이 두 번 등록됨");
            _npcFns[kind] = open;
        }

        void InitNpcs()
        {
            if (Hud == null || ClientData.Data == null) return;
            _dlg = new NpcDialogPanel(Hud.UiRoot) { OnChoose = ChooseNpc, Works = k => _npcFns.ContainsKey(k),  };
            // 제노바 기능 (15-NPC_제노바.md · 18-요괴병기_메뉴.md)
            RegisterNpcFn("petmenu", (npc, d) => { _dlg.Close(); OpenArmMenu(npc); });         // [요괴병기] → 요괴병기 메뉴 (원작 0x494fd0(1), 처음 탭 관리)
            RegisterNpcFn("petbank", (npc, d) => { _dlg.Close(); AskBankExpand(npc); });       // [요괴병기창고] → 창고 칸 늘리기 (원작 기능 7, 패킷 0xfc9)
            RegisterNpcFn("shop", OpenShop);                                                    // [상점]
            RegisterNpcFn("bpshop", OpenShop);                                                  // [BP상점]
            InitNpcFunctions();   // 창고·치유·강화·소마·증폭옥·교환 (TownController.NpcFn.cs)
            _shop = new ShopPanel(Hud.UiRoot, () => (S != null ? S.Gold : 0, S != null ? S.Bp : 0))
            {
                Viewer = () => S,   // 설명창 레벨 · 성별 빨강 (피드백 8)
                OnBuy = (npc, code, item, count) =>
                {
                    Debug.Log($"[GhostX] 상점 구입 요청: NPC {npc} 선택지 {code} 아이템 {item} ×{count}");
                    _pump.Send(new C2S_ShopBuy { NpcId = npc, Code = code, ItemId = item, Count = count });
                },
                // 의류 상점 입어보기 창 (사용자 결정 12-01, 피드백 #33 — 원작에 없던 기능): 내 캐릭터 모델 + 의상 카탈로그
                Preview = new ShopCostumePreview(Hud.UiRoot, MalePrefab, FemalePrefab, ToonShader, CostumeCatalog),
            };
            Hud.TypingSources.Add(() => _shop != null && _shop.Visible && _shop.Typing);   // 상점 검색칸 · 개수 창 입력 중 게임 키 잠금 (피드백 #33)
            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => (prev != null && prev()) || NpcUiOpen || NpcTalkActive;   // 대화창 · NPC 창 · NPC 대화 세션(TownController.NpcSession.cs — 마켓 · 크루 등 이어 연 창 포함) 동안 이동 잠금 (대화 카메라가 얼굴 앞에 있는 동안 걷지 않게)
            }
            if (InDungeon) return;
            foreach (var n in ClientData.Data.Npcs.Values)
                if (n.MapId == _mapId) SpawnNpc(n);
        }

        /// <summary>원작 NPC 높이가 리메이크 바닥보다 이만큼 넘게 위면 원작 높이에 세움 (tools/maps/npc_bury_check.py 와 같은 값)</summary>
        const float NpcAboveFloorTol = 0.05f;

        /// <summary>
        /// NPC 발 높이. 원작은 list_mapnpclist npcposy 그대로 세움 — 카운터 · 단 · 지붕 위 NPC 의 y 가 그 물건 윗면과 맞음
        /// (히파히파 0.91 = 쇼핑타운 s_counter_01 윗면 0.92, 셰랍 9.0 = t_top_01 8.99 등 29명, npc_bury_check.py).
        /// 리메이크 MapGround 콜라이더는 바닥 메시(IsFloor)뿐이라 바닥으로 내리면 물건 속에 잠김 (2026-11-30 히파히파 파묻힘)
        /// → 바닥이 원작 높이보다 낮으면 원작 높이, 아니면(원작 높이 ≤ 바닥 — 바닥 판 몇 mm 올림 등) 바닥
        /// </summary>
        static float NpcSpawnY(NpcDef n)
        {
            float ground = GroundHeight.Sample(n.X, n.Z, n.Y);
            if (n.Y - ground > NpcAboveFloorTol)
            {
                Debug.Log($"[GhostX] NPC {n.Id} {n.Name}: 원작 높이 {n.Y:0.00}m 가 바닥 {ground:0.00}m 보다 위 (물건 위에 선 NPC) → 원작 높이에 세움");
                return n.Y;
            }
            return ground;
        }

        void SpawnNpc(NpcDef n)
        {
            var entry = NpcCatalog != null ? NpcCatalog.Find(n.Model) : null;
            if (entry == null || entry.Prefab == null)
                Debug.LogError($"[GhostX] NPC {n.Id} {n.Name} 모델 {n.Model} 이 NPC 카탈로그에 없음 → 캡슐로 표시. 메뉴 GhostX/Client/NPC 모델 반입 → 씬 만들기");
            // 몬스터와 같은 생성 경로(원작 glb → GX_Toon·외곽선, 대기 동작 = *_WAIT). 모델이 없으면 캡슐(위 Error 로그)
            var cat = ScriptableObject.CreateInstance<ModelCatalog>();
            if (entry != null && entry.Prefab != null) cat.Entries.Add(new ModelCatalog.Entry { Model = n.Model, Prefab = entry.Prefab });
            var info = new EntityInfo { EntityId = -n.Id, Kind = EntityKind.Npc, Name = n.Name, Model = n.Model, State = MoveState.Idle };
            var view = CharacterView.CreateMonster(info, cat, ToonShader, _entityRoot);
            view.gameObject.name = $"NPC {n.Id} {n.Name} ({n.Model})";
            var pos = new Vector3(n.X, 0f, n.Z);
            pos.y = NpcSpawnY(n);
            view.transform.SetPositionAndRotation(pos, CharacterView.DirToRotation(n.Dir));
            if (entry != null && entry.Prefab != null) NpcCatalog.UseUpscaled(view.gameObject, entry);
            var nv = new NpcView { Def = n, View = view, Anim = view.GetComponentInChildren<Animation>(true) };
            if (nv.Anim != null && nv.Anim["NA_WAIT"] != null) { nv.Anim["NA_WAIT"].wrapMode = WrapMode.Loop; nv.Anim.Play("NA_WAIT"); }
            else if (entry != null) Debug.LogError($"[GhostX] NPC {n.Name} 모델 {n.Model} 에 대기 동작 NA_WAIT 이 없음");
            _npcs.Add(nv);
            Hud.AddTag(view, TagStyle.Npc);
            Hud.SetTagText(view, TownHud.PlayerTagText(n.Name, 0));
            Debug.Log($"[GhostX] NPC 배치: {n.Name} (번호 {n.Id}, 모델 {n.Model}) 맵 {n.MapId} ({n.X:0.00}, {n.Z:0.00}) 방향 {n.Dir}");
        }

        void UpdateNpcs()
        {
            _dlg?.Tick();
            _shop?.Tick();
            UpdateNpcFunctions();   // NPC 기능 창 ESC (TownController.NpcFn.cs)
            // 대화 동작이 끝나면 대기로
            foreach (var nv in _npcs)
                if (nv.TalkUntil > 0f && Time.time >= nv.TalkUntil && nv.Anim != null && nv.Anim["NA_WAIT"] != null)
                {
                    nv.TalkUntil = -1f;
                    nv.Anim.CrossFade("NA_WAIT", 0.2f);
                }
            // 말 걸 NPC = 원작 NPC 앞 상자 안 (TownController.NpcCam.cs, 32-NPC_대화_카메라.md)
            UpdateNpcTalkBoxes();
            UpdateNpcTalkSession();   // NPC 대화 세션 끝 조건 — 이어 연 창이 모두 닫히면 카메라 · 안내 · 머리 표시 복귀 (TownController.NpcSession.cs, QA #42)
        }

        /// <summary>D 키: NPC 앞 상자 안이면 대화창 + 대화 카메라를 열고 true (출구 밖일 때만 TownController.Exits 가 부름)</summary>
        bool TryTalkNpc()
        {
            if (NpcUiOpen || NpcTalkActive) return true;   // 창이 열려 있거나 대화 세션 중이면 D 를 먹기만 함
            if (_talkNpc == null || _dlg == null) return false;
            OpenNpcTalk(_talkNpc);   // 대화창 · 대화 카메라 · NA_TALK (TownController.NpcCam.cs)
            return true;
        }

        /// <summary>대화창 선택지 → 기능 표(_npcFns)의 창 (원작 제목 머리말 기능, 중국판 exe 0x70e7b0)</summary>
        void ChooseNpc(NpcDef npc, NpcDialogDef d)
        {
            if (_npcFns.TryGetValue(d.Kind, out var open))
            {
                Debug.Log($"[GhostX] NPC 기능 열기: {npc.Name} (번호 {npc.Id}) 선택지 {d.Code} [{d.Kind}]");
                int sent = _pump != null ? _pump.SentCount : 0;
                open(npc, d);
                NpcSessionChose(d.Kind, _pump != null && _pump.SentCount != sent);   // 답장에서 창을 여는 선택지면 답장까지 대화 세션 유지 (QA #42)
            }
            else Debug.LogError($"[GhostX] NPC 선택지 종류 '{d.Kind}' 를 처리하는 곳이 없음 ({npc.Name} {d.Code}) — 대화창이 흐리게 그렸어야 함");
        }

        void OpenShop(NpcDef npc, NpcDialogDef d)
        {
            _dlg.Close();
            foreach (var w in NpcFnWindows) w.Close();   // NPC 기능 창은 하나만
            _shop.Open(npc, d);
            _inv?.SetVisible(true);   // 피드백 14: 가방도 같이 — 가방 칸 오른쪽 클릭 = 팔기 (NPC 기능 창과 같은 방식)
        }

        static string ShopText(ShopResultCode c)
        {
            switch (c)
            {
                case ShopResultCode.Ok: return "아이템을 구입했습니다.";             // s_02060
                case ShopResultCode.BagFull: return "빈 슬롯에만 넣을 수 있습니다.";  // s_02061 (원작 −6)
                case ShopResultCode.NoGold: return "소지금이 부족합니다.";            // s_01259 (원작 −10)
                case ShopResultCode.NoBp: return "BP가 모자랍니다.";                  // s_02063 (원작 −11)
                default: return $"#0x00000029 Error 코드 {(int)c}";                  // s_02064 (원작: 그 밖 코드)
            }
        }

        static string ShopCodeText(ShopResultCode c) => c switch
        {
            ShopResultCode.Ok => "성공",
            ShopResultCode.BagFull => "가방 칸 부족",
            ShopResultCode.NoGold => "소지금 부족",
            ShopResultCode.NoBp => "BP 부족",
            ShopResultCode.TooFar => "NPC 에서 너무 멂",
            ShopResultCode.NotSold => "파는 품목이 아님",
            ShopResultCode.BadCount => "개수 잘못됨",
            ShopResultCode.Busy => "다른 가방 작업 중",
            ShopResultCode.Dead => "쓰러진 상태",
            ShopResultCode.DbError => "DB 오류",
            ShopResultCode.CantSell => "팔 수 없는 아이템",
            _ => "알 수 없는 사유",
        };

        bool HandleNpc(object msg)
        {
            if (HandleNpcFn(msg)) { NpcSessionReplied(); return true; }   // NPC 기능 결과 (창고·치유·소마·강화·증폭옥·교환 — TownController.NpcFn.cs) · 대화 세션 답장 기다림 끝
            if (!(msg is S2C_ShopResult r)) return false;
            if (S != null) { S.Gold = r.Gold; S.Bp = r.Bp; }
            if (r.Sell)
            {
                // 피드백 14 팔기 결과: 성공 = 원작 s_02065 "아이템을 팔았습니다." (0x5a7e80), 실패 = 원작 s_00439 "아이템 판매에 실패하였습니다." · 팔 수 없음(리메이크 문구)
                if (r.Code == ShopResultCode.Ok) { Debug.Log($"[GhostX] 상점 팔기 성공: 아이템 {r.ItemId} ×{r.Count}"); GhostX.Client.Audio.GxAudio.Play("ui_shop_01"); }
                else Debug.LogWarning($"[GhostX] 상점 팔기 거절 ({ShopCodeText(r.Code)}): 아이템 {r.ItemId} ×{r.Count}");
                CubeSystemMessage(r.Code == ShopResultCode.Ok ? "아이템을 팔았습니다." : r.Code == ShopResultCode.CantSell ? "팔 수 없는 아이템입니다." : "아이템 판매에 실패하였습니다.", Color.white);
                _inv?.Refresh(S);
                _shop?.Refresh();
                return true;
            }
            if (r.Code == ShopResultCode.Ok)
            {
                Debug.Log($"[GhostX] 상점 구입 성공: 아이템 {r.ItemId} ×{r.Count}");
                GhostX.Client.Audio.GxAudio.Play("ui_shop_01");   // 원작 구입 성공 소리 (중국판 exe 0x5a7ac3)
            }
            else Debug.LogWarning($"[GhostX] 상점 구입 거절 ({ShopCodeText(r.Code)}): 아이템 {r.ItemId} ×{r.Count}");
            // 원작: 흰 시스템 메시지 (0x497fa0, 색 −1)
            CubeSystemMessage(ShopText(r.Code), Color.white);
            _inv?.Refresh(S);
            _shop?.Refresh();
            return true;
        }
    
        ConfirmBox _sellConfirm;

        /// <summary>
        /// 상점에 팔기 (피드백 14, 2026-11-30 사용자 요청): 상점 창이 열려 있을 때 가방 칸 오른쪽 클릭 → 확인 → C2S_ShopSell (묶음째 — 일부만 팔려면 Ctrl + 끌기로 나눈 뒤).
        /// 판매가 = ShopRules.SellPrice (원작 상점가 ÷ 2). 값 0 · 요괴병기 = 원작 문구 없음 → "팔 수 없는 아이템입니다."(리메이크)
        /// </summary>
        void AskShopSell(ItemSlotInfo item)
        {
            if (item == null || _shop == null || _shop.Npc == null) return;
            if (_sellConfirm == null) _sellConfirm = new ConfirmBox(Hud.UiRoot);
            var def = ClientData.Data.Items.TryGetValue(item.ItemId, out var d) ? d : null;
            long unit = def != null ? GhostX.Shared.Rules.ShopRules.SellPrice(def) : 0;
            if (unit <= 0) { _sellConfirm.Ask("팔 수 없는 아이템입니다.", null, okOnly: true); return; }
            long total = unit * item.Count;
            var name = def.Name + (item.Count > 1 ? $" {item.Count}개" : "");
            int npc = _shop.Npc.Id, code = _shop.Code; long uid = item.ItemUid; int count = item.Count;
            _sellConfirm.Ask($"{name}을(를)\n{InventoryPanel.Won(total)}에 파시겠습니까?", () =>
            {
                Debug.Log($"[GhostX] 상점 팔기 요청: NPC {npc} 선택지 {code} 아이템 {uid} ×{count} = {total}원");
                _pump.Send(new C2S_ShopSell { NpcId = npc, Code = code, ItemUid = uid, Count = count });
            });
        }
}
}
