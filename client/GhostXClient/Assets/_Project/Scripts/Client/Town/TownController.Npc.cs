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
    /// - 말 걸기: talk_range(추정 3 m) 안이면 원작 안내 「D 대화한다」(출구 안내와 같은 칸) → D 로 대화창(dlg.xml).
    /// - 대화창 선택지: [요괴병기] → 요괴병기 메뉴 연성 탭(CubePanel), [상점]·[BP상점] → 상점 창(shop.xml) → 서버 C2S_ShopBuy.
    /// - 대화창·상점 창이 열려 있으면 이동 잠금 (추정).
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
        }

        readonly List<NpcView> _npcs = new List<NpcView>();
        NpcView _talkNpc;
        NpcDialogPanel _dlg;
        ShopPanel _shop;

        bool NpcUiOpen => (_dlg != null && _dlg.Visible) || (_shop != null && _shop.Visible) || ArmMenuOpen;   // 요괴병기 메뉴(전체 화면 창)도 이동 잠금

        void InitNpcs()
        {
            if (Hud == null || ClientData.Data == null) return;
            _dlg = new NpcDialogPanel(Hud.UiRoot) { OnChoose = ChooseNpc };
            _shop = new ShopPanel(Hud.UiRoot, () => (S != null ? S.Gold : 0, S != null ? S.Bp : 0))
            {
                OnBuy = (npc, code, item, count) =>
                {
                    Debug.Log($"[GhostX] 상점 구입 요청: NPC {npc} 선택지 {code} 아이템 {item} ×{count}");
                    _pump.Send(new C2S_ShopBuy { NpcId = npc, Code = code, ItemId = item, Count = count });
                },
            };
            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => (prev != null && prev()) || NpcUiOpen;
            }
            if (InDungeon) return;
            foreach (var n in ClientData.Data.Npcs.Values)
                if (n.MapId == _mapId) SpawnNpc(n);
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
            pos.y = GroundHeight.Sample(n.X, n.Z, n.Y);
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
            // 대화 동작이 끝나면 대기로
            foreach (var nv in _npcs)
                if (nv.TalkUntil > 0f && Time.time >= nv.TalkUntil && nv.Anim != null && nv.Anim["NA_WAIT"] != null)
                {
                    nv.TalkUntil = -1f;
                    nv.Anim.CrossFade("NA_WAIT", 0.2f);
                }
            // 말 걸 수 있는 NPC (가장 가까운 것, 수평 거리 ≤ talk_range)
            NpcView best = null;
            if (!InDungeon && S != null && !S.Dead && _meView != null)
            {
                var p = _meView.transform.position;
                float bestD = float.MaxValue;
                foreach (var nv in _npcs)
                {
                    float dx = p.x - nv.Def.X, dz = p.z - nv.Def.Z, d = dx * dx + dz * dz;
                    if (d <= nv.Def.TalkRange * nv.Def.TalkRange && d < bestD) { bestD = d; best = nv; }
                }
            }
            _talkNpc = best;
        }

        /// <summary>D 키: 말 걸 NPC 가 있으면 대화창을 열고 true (출구 밖일 때만 TownController.Exits 가 부름)</summary>
        bool TryTalkNpc()
        {
            if (NpcUiOpen) return true;   // 창이 열려 있으면 D 를 먹기만 함
            if (_talkNpc == null || _dlg == null) return false;
            var n = _talkNpc;
            Debug.Log($"[GhostX] NPC 대화: {n.Def.Name} (번호 {n.Def.Id}) · 내 레벨 {S.Level}");
            _dlg.Open(n.Def, S.Level);
            if (n.Anim != null && n.Anim["NA_TALK"] != null)
            {
                n.Anim.CrossFade("NA_TALK", 0.2f);
                n.TalkUntil = Time.time + n.Anim["NA_TALK"].length;
            }
            else if (n.Anim != null) Debug.LogError($"[GhostX] NPC {n.Def.Name} 모델에 대화 동작 NA_TALK 이 없음");
            return true;
        }

        /// <summary>대화창 선택지 → 기능 (원작 제목 머리말 기능, 중국판 exe 0x70e7b0)</summary>
        void ChooseNpc(NpcDef npc, NpcDialogDef d)
        {
            switch (d.Kind)
            {
                case "petmenu":   // [요괴병기] → 요괴병기 메뉴 (원작 0x494fd0(1)). 처음 탭 = 관리 (exe 0x7aa790(1) 이 관리 단추를 누른 상태로 — 18-요괴병기_메뉴.md)
                    _dlg.Close();
                    OpenArmMenu(npc);
                    break;
                case "petbank":   // [요괴병기창고] → 창고 칸 늘리기 확인 (원작 기능 7 → 패킷 0xfc9, 문구 s_01972~74)
                    _dlg.Close();
                    AskBankExpand(npc);
                    break;
                case "shop":
                case "bpshop":
                    _dlg.Close();
                    _inv?.SetVisible(false);
                    _shop.Open(npc, d);
                    break;
                default:
                    Debug.LogError($"[GhostX] NPC 선택지 종류 '{d.Kind}' 를 처리하는 곳이 없음 ({npc.Name} {d.Code})");
                    break;
            }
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
            _ => "알 수 없는 사유",
        };

        bool HandleNpc(object msg)
        {
            if (!(msg is S2C_ShopResult r)) return false;
            if (S != null) { S.Gold = r.Gold; S.Bp = r.Bp; }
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
    }
}
