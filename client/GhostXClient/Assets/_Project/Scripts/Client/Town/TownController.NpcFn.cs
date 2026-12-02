using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Client.Audio;
using GhostX.Client.Net;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// NPC 기능 창 등록 (창고·창고확장·가방확장·치유·아이템강화·소마분리·증폭옥생성·교환). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md §4~
    /// - 대화창 선택지 종류 → 창 (RegisterNpcFn — TownController.Npc.cs 의 기능 표). 창은 NpcFnPanels.cs (원작 xml 한 장씩).
    /// - 창이 열리면 가방도 같이 열림 (원작 창고 0x23a4 "창고·가방 함께"). 칸 올리기 = 가방 칸 왼쪽 클릭(또는 창에 끌어 놓기), 창고로 = 가방 칸 오른쪽 클릭.
    /// - 원작 안내 문구는 원작 msgbox(ArmMsgBox) 또는 위 가운데 시스템 메시지 — 문구는 원작 s_ 문자열 그대로 (주석에 번호).
    /// - 요청은 모두 NPC 번호 + 선택지 번호를 실음 → 서버가 거리·기능·레벨을 다시 확인 (GameWorld.NpcFn.cs · GameWorld.Storage.cs).
    /// 초기화는 InitNpcs, 매 프레임은 UpdateNpcs, 메시지는 HandleNpc 가 이어 부름.
    /// </summary>
    public sealed partial class TownController
    {
        StoragePanel _storage;
        SomaPanel _somaPanel;
        JewelPanel _jewel;
        EnchantPanel _enchant;
        /// <summary>NPC 기능 원작 메시지 상자 (창고 계약·확장 확인, 결과 안내)</summary>
        ArmMsgBox _fnMsg;

        /// <summary>S2C_StorageInfo 를 받았을 때 할 일 — [창고] = 창 열기, [창고확장] = 칸 수를 보고 확인 문구 (원작 클라는 칸 수를 이미 앎)</summary>
        enum StorageAskKind { None, Open, Expand }
        StorageAskKind _storageAsk;
        NpcDef _storageAskNpc;
        int _storageAskCode;

        IEnumerable<NpcXmlWindow> NpcFnWindows
        {
            get
            {
                if (_storage != null) yield return _storage;
                if (_somaPanel != null) yield return _somaPanel;
                if (_jewel != null) yield return _jewel;
                if (_enchant != null) yield return _enchant;
            }
        }

        /// <summary>NPC 기능 창·메시지 상자가 열려 있음 (이동 잠금 — 상점과 같게, 추정)</summary>
        bool NpcFnOpen => NpcFnWindows.Any(w => w.Visible) || (_fnMsg != null && _fnMsg.IsOpen);

        void InitNpcFunctions()
        {
            if (Hud == null) return;
            var root = Hud.UiRoot;
            // 아이템 설명창이 칸의 등급 · 노란 옵션 · 박힌 소마를 서버에 물음 (피드백 16 — Net/ItemExtraCache.cs)
            GhostX.Client.Net.ItemExtraCache.Send = uid => _pump.Send(new C2S_ItemOptionQuery { ItemUid = uid, Tip = true });
            _storage = new StoragePanel(root) { OnTakeOut = uid => SendStorageMove(uid, false) };
            _somaPanel = new SomaPanel(root)
            {
                OnQuery = uid => _pump.Send(new C2S_SomaQuery { NpcId = _somaPanel.Npc.Id, ItemUid = uid }),
                OnDetach = uid =>
                {
                    Debug.Log($"[GhostX] 소마 분리 요청: NPC {_somaPanel.Npc.Name} 선택지 {_somaPanel.Code} 옷 {uid}");
                    _pump.Send(new C2S_SomaDetach { NpcId = _somaPanel.Npc.Id, Code = _somaPanel.Code, ItemUid = uid });
                },
                OnMessage = t => _fnMsg.Ok(t),
                Equipped = () => S != null ? S.Items.Values.Where(i => i.Container == 1).ToList() : new List<ItemSlotInfo>(),
            };
            _jewel = new JewelPanel(root)
            {
                Have = id => (S != null ? S.CountInBag(id) : 0, StorageCount(id)),
                OnMake = (jewel, catalyst) =>
                {
                    Debug.Log($"[GhostX] 증폭옥 생성 요청: NPC {_jewel.Npc.Name} 선택지 {_jewel.Code} 증폭옥 {jewel} 촉매 {catalyst}");
                    _pump.Send(new C2S_JewelMake { NpcId = _jewel.Npc.Id, Code = _jewel.Code, JewelId = jewel, CatalystItemId = catalyst });
                },
            };
            _enchant = new EnchantPanel(root)
            {
                OnQueryOptions = uid => _pump.Send(new C2S_ItemOptionQuery { ItemUid = uid }),
                OnEnchant = (mode, item, rimae, line) =>
                {
                    Debug.Log($"[GhostX] 아이템 강화 요청: NPC {_enchant.Npc.Name} 선택지 {_enchant.Code} {(mode == 0 ? "추출" : "강화")} 장비 {item} 리매 {rimae} 줄 {line + 1}");
                    _pump.Send(new C2S_Enchant { NpcId = _enchant.Npc.Id, Code = _enchant.Code, Mode = mode, ItemUid = item, RimaeUid = rimae, Line = line });
                },
                OnMessage = t => _fnMsg.Ok(t),
            };
            _fnMsg = new ArmMsgBox(root);   // 창들 위에 뜨게 마지막에 만듦
            // 아이템 설명창 = 가방과 같은 ItemTip (GitHub #18): 창고 칸 · NPC 기능 창 칸(SetIcon) · 교환 보상 칸
            foreach (var w in NpcFnWindows) w.Viewer = () => S;
            _dlg.Viewer = () => S;
            // 창고 정렬 (GitHub #18 · 게시판 #56) — 가방 정렬과 같은 규칙, 서버가 창고 전체 재배치 → S2C_StorageResult OpSort
            _storage.OnSort = mode =>
            {
                if (_storage.Npc == null) return;
                Debug.Log($"[GhostX] 창고 정렬 요청: {(mode == GhostX.Shared.Rules.BagSortMode.Kind ? "종류별" : "수량순")}");
                _pump.Send(new C2S_StorageSort { NpcId = _storage.Npc.Id, Mode = (byte)mode });
            };

            RegisterNpcFn("storage", (npc, d) => { _dlg.Close(); AskStorage(npc, d.Code, StorageAskKind.Open); });         // [창고] 기능 0xc → 0x23a3
            // [창고확장] 기능 0x15 — 창고는 처음부터 90칸(결정 N1) → 원작 최대 문구 s_01401 (서버에 묻지 않음)
            RegisterNpcFn("storageexpand", (npc, d) => { _dlg.Close(); _fnMsg.Ok("더 이상의 창고 확장은\n불가능 합니다."); });
            RegisterNpcFn("bagexpand", (npc, d) => { _dlg.Close(); AskBagExpand(npc, d.Code); });                          // [가방확장] 기능 0x16
            RegisterNpcFn("heal", (npc, d) => { _dlg.Close(); Heal(npc, d.Code); });                                        // [치유] 기능 0xd
            RegisterNpcFn("soma", (npc, d) => { _dlg.Close(); OpenFnWindow(() => _somaPanel.Open(npc, d.Code)); });          // [소마분리] 기능 0xf
            RegisterNpcFn("jewel", (npc, d) => { _dlg.Close(); OpenFnWindow(() => _jewel.Open(npc, d.Code)); });             // [증폭옥생성] (한국판 전용)
            RegisterNpcFn("enhance", (npc, d) => { _dlg.Close(); OpenFnWindow(() => _enchant.Open(npc, d.Code)); });         // [아이템강화] 기능 0x10
            // [입장] 비샤포 16 「차원의 문을 여는 데는 많은 자원이 들지」 → 비용 물음 → 확인 → BP 를 내고 700 → 701 요천교 문 열기 (12-01 사용자 결정, 04 문서 §7-5)
            RegisterNpcFn("enter", (npc, d) => { _dlg.Close(); AskGateTicket(npc, d.Code); });

            // [아이템교환] %s (원작 클라가 list_exchange 줄을 선택지로 붙임, 기능 0x11) → [수락] → 0x2431
            _dlg.Exchanges = npc => ClientData.Data.ExchangesOf(npc.Id);
            _dlg.OnExchange = (npc, x) =>
            {
                Debug.Log($"[GhostX] 아이템 교환 요청: NPC {npc.Name}({npc.Id}) 교환 {x.Key} {x.Title}");
                _pump.Send(new C2S_NpcExchange { NpcId = npc.Id, Key = x.Key });
            };

            if (_inv != null)
            {
                // 창이 열려 있을 때 가방 칸 왼쪽 클릭 (또는 창으로 끌어 놓기) → 그 창 칸에 올리기
                _inv.OnBagPick = item =>
                {
                    foreach (var w in NpcFnWindows) if (w.Visible && w.PickBagItem(item)) return true;
                    return false;
                };
                // 창고가 열려 있을 때 가방 칸 오른쪽 클릭 → 창고로 (원작 이벤트 2, 묶음째)
                _inv.OnBagRightClick = item =>
                {
                    if (_shop != null && _shop.Visible) { AskShopSell(item); return true; }   // 상점이 열려 있으면 오른쪽 클릭 = 팔기 (피드백 14)
                    if (_storage == null || !_storage.Visible) return false;
                    SendStorageMove(item.ItemUid, true);
                    return true;
                };
                // 가방 소마 오른쪽 클릭 "결합: <옷>" → 확인(s_01489·s_01490) → 0x2445
                _inv.OnSomaAttach = (soma, cloth) =>
                {
                    Debug.Log($"[GhostX] 소마 결합 요청: 소마 {soma} → 옷 {cloth}");
                    _pump.Send(new C2S_SomaAttach { SomaUid = soma, ClothUid = cloth });
                };
            }
            else Debug.LogError("[GhostX] 가방 창이 없어 NPC 기능 창에 아이템을 올릴 수 없음 (InitItems 순서 확인)");
        }

        /// <summary>창 하나만 (다른 NPC 기능 창·상점은 닫음) + 가방 같이 열기</summary>
        void OpenFnWindow(Action open)
        {
            foreach (var w in NpcFnWindows) w.Close();
            if (_shop != null && _shop.Visible) _shop.Close();
            _inv?.SetVisible(true);
            open();
        }

        int StorageCount(int itemId) => S == null ? 0 : S.Items.Values.Where(i => i.Container == NpcFnRules.StorageContainer && i.ItemId == itemId).Sum(i => i.Count);

        static string ItemName(int itemId) => itemId != 0 && ClientData.Data.Items.TryGetValue(itemId, out var d) ? d.Name : $"아이템 {itemId}";

        void UpdateNpcFunctions()
        {
            foreach (var w in NpcFnWindows) w.Tick();
            _fnMsg?.Tick();
        }

        // ------------------------------------------------------------------ 창고 · 확장

        void AskStorage(NpcDef npc, int code, StorageAskKind kind)
        {
            _storageAsk = kind; _storageAskNpc = npc; _storageAskCode = code;
            _pump.Send(new C2S_StorageOpen { NpcId = npc.Id, Code = code });
        }

        void SendStorageMove(long uid, bool toStorage)
        {
            if (_storage == null || _storage.Npc == null) return;
            _pump.Send(new C2S_StorageMove { NpcId = _storage.Npc.Id, ItemUid = uid, ToStorage = toStorage, ToSlot = -1 });
        }

        void OnStorageInfo(S2C_StorageInfo m)
        {
            var kind = _storageAsk; var npc = _storageAskNpc; int code = _storageAskCode;
            _storageAsk = StorageAskKind.None;
            if (npc == null || npc.Id != m.NpcId) ClientData.Data.Npcs.TryGetValue(m.NpcId, out npc);
            if (npc == null) { Debug.LogError($"[GhostX] 창고 응답의 NPC {m.NpcId} 가 NPC 표에 없음"); return; }
            if (m.Code == NpcFnCode.Ok)
            {
                if (S != null) foreach (var it in m.Items) S.Items[it.ItemUid] = it;
                if (kind == StorageAskKind.Expand) { AskStorageExpand(npc, code, m.Slots); return; }
                Debug.Log($"[GhostX] 창고 열기: NPC {npc.Name} · {m.Slots}칸 · 아이템 {m.Items.Count}개");
                OpenFnWindow(() => _storage.Open(npc, code, m.Slots, m.Items));
                return;
            }
            if (m.Code == S2C_StorageInfo.NoContract)
            {
                int id = npc.Id;
                if (kind == StorageAskKind.Expand) _fnMsg.Ok("먼저 창고를 개설해야 합니다.");   // s_01397
                else _fnMsg.YesNo("창고를 계약하는데, \n150원이 필요합니다.\n\n계약하시겠습니까?",               // s_01988
                    () => _pump.Send(new C2S_StorageContract { NpcId = id, Code = code }));
                return;
            }
            Debug.LogWarning($"[GhostX] 창고 열기 거절 ({NpcFnCodeText(m.Code)}): NPC {npc.Name}");
            _fnMsg.Ok($"#0x00000025 Error 코드 {m.Code}");   // s_01989
        }

        /// <summary>[창고확장]: 지금 칸 수 → 원작 확인 문구 (5000 s_01398 · 20000 s_01399 · 50000 s_01400, 다 늘렸으면 s_01401)</summary>
        void AskStorageExpand(NpcDef npc, int code, int slots)
        {
            long cost = NpcFnRules.NextStorageExpandCost(slots);
            if (cost < 0) { _fnMsg.Ok("더 이상의 창고 확장은\n불가능 합니다."); return; }   // s_01401
            int id = npc.Id;
            _fnMsg.YesNo($"창고 확장을 하는데\n{cost}원이 필요합니다.", () => _pump.Send(new C2S_NpcExpand { NpcId = id, Code = code, Bag = false }));
        }

        /// <summary>
        /// [가방확장]: 원작 1000원(s_01402) → 10000원(s_01403), 원작 최대 25칸. 리메이크 가방은 처음부터 최대 90칸(결정 N2)
        /// → 원작 클라 문구 "더 이상 가방 크기를 늘릴 수 없습니다."(s_01404). 아래 확인 문구 분기는 칸 수가 최대보다 작을 때만(지금은 안 탐)
        /// </summary>
        void AskBagExpand(NpcDef npc, int code)
        {
            int bag = SessionState.BagSlots;
            if (!NpcFnRules.BagExpandable(bag)) { _fnMsg.Ok("더 이상 가방 크기를 늘릴 수 없습니다."); return; }   // s_01404
            int id = npc.Id;
            // 원작 한 쪽 15 → 20 → 25칸 중 몇 번째 확장인지 (추정: 5칸씩)
            var text = bag <= 15 ? "가방 크기를 확장하는데,\n1000원이 필요합니다.\n\n확장하시겠습니까?" : "가방 크기를 확장하는데,\n10000원이 필요합니다.\n\n확장하시겠습니까?";
            _fnMsg.YesNo(text, () => _pump.Send(new C2S_NpcExpand { NpcId = id, Code = code, Bag = true }));
        }

        void OnStorageResult(S2C_StorageResult r)
        {
            if (S != null) { S.Gold = r.Gold; _inv?.Refresh(S); }
            switch (r.Op)
            {
                case S2C_StorageResult.OpContract:
                    if (r.Code == NpcFnCode.Ok) { GxAudio.Play("ui_shop_01"); _fnMsg.Ok("창고 이용 자격을 획득하였습니다."); }   // s_01588
                    else if (r.Code == S2C_StorageResult.NoContractGold) _fnMsg.Ok("소지 금액이 부족합니다.");                // s_01589
                    else { Debug.LogWarning($"[GhostX] 창고 계약 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"#0x00000025 Error 코드 {r.Code}"); }
                    return;
                case S2C_StorageResult.OpMove:
                    if (r.Code == NpcFnCode.Ok)
                    {
                        // 가방·창고 칸을 함께 고침 (서버가 DB 에 반영한 뒤의 칸 — 가방은 InventoryDelta 와 같은 경로)
                        OnInventoryDelta(new S2C_InventoryDelta { Reason = InventoryReason.NpcFn, Changed = r.Changed, Removed = r.Removed });
                        _storage?.Apply(r.Slots, r.Changed, r.Removed);
                        _jewel?.Refresh();
                    }
                    else if (r.Code == S2C_StorageResult.NoRoom) _fnMsg.Ok("옮길 공간이 부족합니다.");   // s_01407
                    else { Debug.LogWarning($"[GhostX] 창고 넣기·빼기 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"#0x00000025 Error 코드 {r.Code}"); }
                    return;
                case S2C_StorageResult.OpSort:
                    if (r.Code == NpcFnCode.Ok) _storage?.Apply(r.Slots, r.Changed, r.Removed);   // 자리가 바뀐 창고 칸만 (이미 정렬됐으면 빈 목록)
                    else if (r.Code == NpcFnCode.DbError) _fnMsg.Ok("창고를 정렬하지 못했습니다.");
                    else { Debug.LogWarning($"[GhostX] 창고 정렬 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"#0x00000025 Error 코드 {r.Code}"); }
                    return;
                case S2C_StorageResult.OpExpand:
                    if (r.Code == NpcFnCode.Ok)
                    {
                        _storage?.Apply(r.Slots, Enumerable.Empty<ItemSlotInfo>(), Enumerable.Empty<long>());
                        _fnMsg.Ok("창고 확장 완료.");   // s_01990
                        Debug.Log($"[GhostX] 창고 확장: {r.Slots}칸");
                    }
                    else if (r.Code == S2C_StorageResult.NoGold) _fnMsg.Ok("돈이 모자랍니다.");               // s_02081
                    else if (r.Code == S2C_StorageResult.Max) _fnMsg.Ok("더 이상 확장이 불가능 합니다.");     // s_01992
                    else if (r.Code == S2C_StorageInfo.NoContract) _fnMsg.Ok("먼저 창고를 개설해야 합니다."); // s_01397
                    else { Debug.LogWarning($"[GhostX] 창고 확장 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"창고 확장에러 #{r.Code}"); }   // s_01993
                    return;
                case S2C_StorageResult.OpBagExpand:
                    if (r.Code == S2C_StorageResult.NoGold) _fnMsg.Ok("돈이 모자랍니다.");                   // s_02081
                    else if (r.Code == S2C_StorageResult.Max) _fnMsg.Ok("더이상 확장이 불가능합니다.");      // s_01557
                    else
                    {
                        // 원작 성공·그 밖 문구 못 찾음 (리메이크 가방은 원작 최대 이상이라 서버가 늘 −2)
                        Debug.LogError($"[GhostX] 가방 확장 응답 ({NpcFnCodeText(r.Code)}) — 리메이크는 가방 확장 결정 전");
                        _fnMsg.Ok($"가방 확장 에러 #{r.Code}");
                    }
                    return;
            }
            Debug.LogError($"[GhostX] 창고 결과 종류 {r.Op} 를 모름");
        }

        // ------------------------------------------------------------------ 치유

        void Heal(NpcDef npc, int code)
        {
            if (S == null) return;
            // 원작 클라: HP·GP 가 둘 다 가득이면 요청을 보내지 않음 (안내 문구 없음)
            if (S.Hp >= S.MaxHp && S.Mp >= S.MaxMp) { Debug.Log($"[GhostX] 치유: HP·GP 가 가득 — 원작처럼 요청 안 보냄 ({npc.Name})"); return; }
            _pump.Send(new C2S_NpcHeal { NpcId = npc.Id, Code = code });
        }

        void OnNpcHealResult(S2C_NpcHealResult r)
        {
            if (r.Code != NpcFnCode.Ok) { Debug.LogWarning($"[GhostX] 치유 거절 ({NpcFnCodeText(r.Code)})"); return; }
            // 원작 0x17d7: "치유되었습니다."(s_01934) + c_levelup + buf_healhp (HP·GP 숫자는 같이 오는 S2C_SelfStats)
            CubeSystemMessage("치유되었습니다.", Color.white);
            GxAudio.Play("c_levelup");
            if (_meView != null && GhostX.Client.View.Fx.OriginalFx.Play("buf_healhp", _meView.transform) == null)
                Debug.LogError("[GhostX] 치유 이펙트(buf_healhp) 재생 실패 → 메뉴 GhostX/Client/원작 스킬 이펙트 반입 확인");
        }

        // ------------------------------------------------------------------ [입장] 입장권 문 (요천교 BP 입장)

        int _gateAskCode;

        /// <summary>[입장]: 서버에 비용 · 열림을 먼저 물음 (비용 = 서버 운영값 yocheon.entry.bp — 클라는 모름)</summary>
        void AskGateTicket(NpcDef npc, int code)
        {
            _gateAskCode = code;
            Debug.Log($"[GhostX] [입장] 비용 물음: NPC {npc.Name}({npc.Id}) 선택지 {code}");
            _pump.Send(new C2S_GateTicket { NpcId = npc.Id, Code = code, Buy = false });
        }

        /// <summary>
        /// [입장] 결과. 원작 [입장] 패킷 · 비용 · 결과 문구 자료 없음(한국판 exe 보호, 중국판에 기능 없음) → 확인 · 결과 문구는 원작 NPC 기능 문구 틀을 본뜬 리메이크 문구
        /// (확인 = 가방 확장 s_01402 「…하는데,\n%d원이 필요합니다.\n\n…하시겠습니까?」 틀, BP 부족 = 원작 상점 s_02063 「BP가 모자랍니다.」)
        /// </summary>
        void OnGateTicketResult(S2C_GateTicketResult r)
        {
            if (S != null) { S.Bp = r.Bp; _inv?.Refresh(S); }
            string toName = ClientData.Data.Maps.TryGetValue(r.ToMap, out var md) ? md.Name : $"맵 {r.ToMap}";
            switch (r.Code)
            {
                case NpcFnCode.Ok when !r.Buy:
                {
                    int npc = r.NpcId, code = _gateAskCode;
                    string cost = r.Cost > 0 ? $"{r.Cost:N0} BP가 필요합니다." : "비용이 들지 않습니다.";
                    _fnMsg.YesNo($"{toName}{Euro(toName)} 가는 차원의 문을 여는데,\n{cost}\n\n입장하시겠습니까?",   // 원작 s_01402 와 같은 4줄 (가진 BP 는 가방 아래)
                        () => _pump.Send(new C2S_GateTicket { NpcId = npc, Code = code, Buy = true }));
                    return;
                }
                case NpcFnCode.Ok:
                    GxAudio.Play("ui_shop_01");
                    Debug.Log($"[GhostX] [입장] 차원의 문 열림 → {toName} ({r.Cost:N0} BP, 남은 BP {r.Bp:N0})");
                    _fnMsg.Ok($"차원의 문이 열렸습니다.\n{toName}{Euro(toName)} 들어갈 수 있습니다.");
                    return;
                case S2C_GateTicketResult.AlreadyOpen:
                    _fnMsg.Ok($"차원의 문이 이미 열려 있습니다.\n{toName}{Euro(toName)} 들어갈 수 있습니다.");
                    return;
                case S2C_GateTicketResult.NoBp:
                    _fnMsg.Ok($"BP가 모자랍니다.\n(필요 {r.Cost:N0} BP · 가진 BP {r.Bp:N0})");   // 원작 상점 s_02063 + 리메이크 숫자
                    return;
                default:
                    Debug.LogWarning($"[GhostX] [입장] 거절 ({NpcFnCodeText(r.Code)}): NPC {r.NpcId}");
                    _fnMsg.Ok($"차원의 문을 열 수 없습니다. (코드 {r.Code})");
                    return;
            }
        }

        // ------------------------------------------------------------------ 결과 메시지

        bool HandleNpcFn(object msg)
        {
            switch (msg)
            {
                case S2C_GateTicketResult m: OnGateTicketResult(m); return true;
                case S2C_StorageInfo m: OnStorageInfo(m); return true;
                case S2C_StorageResult m: OnStorageResult(m); return true;
                case S2C_NpcHealResult m: OnNpcHealResult(m); return true;
                case S2C_SomaInfo m: _somaPanel?.Info(m); return true;
                case S2C_SomaResult m: OnSomaResult(m); return true;
                case S2C_ItemOptions m:
                    S?.Extras.Receive(m);              // 설명창 캐시 (강화 창이 물은 답도 같은 값)
                    if (!m.Tip) _enchant?.Options(m);  // 설명창이 물은 답은 강화 창에 안 보냄 (안내 문구가 다시 뜨지 않게)
                    return true;
                case S2C_EnchantResult m: OnEnchantResult(m); return true;
                case S2C_JewelResult m: OnJewelResult(m); return true;
                case S2C_NpcExchangeResult m: OnExchangeResult(m); return true;
            }
            return false;
        }

        void OnSomaResult(S2C_SomaResult r)
        {
            if (S != null) { S.Gold = r.Gold; if (r.Code == NpcFnCode.Ok) S.Extras.Forget(r.ClothUid); _inv?.Refresh(S); }   // 박힌 소마 · 옵션이 바뀜 → 설명창 다시 물음
            string soma = ItemName(r.SomaItemId), cloth = ItemName(r.ClothItemId);
            if (r.Detach)
            {
                // 원작 0x2448
                if (r.Code == NpcFnCode.Ok)
                {
                    GxAudio.Play("ui_perfect_clear"); GxAudio.Play("ui_detach_soma");
                    _fnMsg.Ok($"{soma}가\n추출 되었습니다.");   // s_02074
                    Debug.Log($"[GhostX] 소마 분리: {cloth} ← {soma}");
                }
                else if (r.Code == S2C_SomaResult.BagFull) _fnMsg.Ok("인벤토리에 공간이 없습니다.");   // s_02010
                else if (r.Code == S2C_SomaResult.NoGold) _fnMsg.Ok("돈이 모자랍니다.");              // s_02081
                else if (r.Code == NpcFnCode.BadRequest) _fnMsg.Ok("해제할 소마가 없습니다.");        // s_01520 (원작은 클라가 먼저 막음)
                else { Debug.LogWarning($"[GhostX] 소마 분리 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"Error Code: {r.Code}"); }
                return;
            }
            // 원작 0x2446 (가방에서 결합)
            if (r.Code == NpcFnCode.Ok)
            {
                GxAudio.Play("ask_3_0_0");
                _fnMsg.Ok($"{cloth}에\n{soma}이(가)\n결합되었습니다.");   // s_02070
                Debug.Log($"[GhostX] 소마 결합: {cloth} ← {soma}");
            }
            else if (r.Code == S2C_SomaResult.LevelHigh) _fnMsg.Ok("결합하고자하는 소마의 레벨이 사용자의 레벨보다 높습니다.");   // s_02071
            else { Debug.LogWarning($"[GhostX] 소마 결합 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok("소마가 결합에 실패하였습니다."); }   // s_02073
        }

        void OnEnchantResult(S2C_EnchantResult r)
        {
            if (S != null) { S.Gold = r.Gold; S.Extras.Forget(r.ItemUid); S.Extras.Forget(r.RimaeUid); _inv?.Refresh(S); }   // 옵션이 바뀜 → 설명창 다시 물음
            // 원작 0x244a
            string text;
            switch (r.Code)
            {
                case NpcFnCode.Ok: text = r.Mode == 0 ? "추출에 성공하였습니다." : "강화에 성공하였습니다."; GxAudio.Play("ui_perfect_clear"); break;   // s_02075 · s_02076
                case S2C_EnchantResult.Fail: text = "강화에 실패하여 능력치가 하락하였습니다."; break;          // s_02077
                case S2C_EnchantResult.NoGold: text = "소지금액이 부족합니다."; break;                          // s_01362
                case S2C_EnchantResult.BadType: text = "잘못된 아이템타입."; break;                             // s_02080
                case S2C_EnchantResult.BadLine: text = "능력치선택이 잘못되었습니다."; break;                   // s_02083
                case S2C_EnchantResult.NoDurability: text = "내구력이 소진되어 더이상 강화를 할수없습니다."; break;   // s_02084
                default:
                    if (r.Code == NpcFnCode.Decision) Debug.LogError("[GhostX] 리매 강화는 원작 숫자(성공 확률·상승·하락량·내구력)가 없어 사용자 결정 전 — 서버가 거절함 (25 문서 결정 필요)");
                    else Debug.LogWarning($"[GhostX] 아이템 강화 거절 ({NpcFnCodeText(r.Code)})");
                    text = "인챈트에러."; break;                                                                   // s_02085
            }
            _fnMsg.Ok(text);
        }

        void OnJewelResult(S2C_JewelResult r)
        {
            // 증폭옥 생성 결과 = 원작 패킷·문구 자료 없음 → 원작 NPC 기능 문구 틀을 본뜬 리메이크 문구 (25 문서 §4-6 · 09-결정_적용_수치.md N6):
            // 성공 = s_02074 "%s가\n추출 되었습니다." · s_02070 "…이(가)\n결합되었습니다." 모양, 가방 = 교환 s_02058 "가방공간이 부족하여 교환할 수 없습니다." 틀, 재료 = 창 글 "생성 재료"
            if (r.Code == NpcFnCode.Ok)
            {
                GxAudio.Play("ui_perfect_clear");
                _fnMsg.Ok($"{ItemName(r.ResultItemId)}이(가)\n생성되었습니다.");
                Debug.Log($"[GhostX] 증폭옥 생성: {r.JewelId} → {r.ResultItemId}");
            }
            else if (r.Code == S2C_NpcExchangeResult.NoItem) _fnMsg.Ok("생성 재료가 부족합니다.");
            else if (r.Code == S2C_NpcExchangeResult.BagFull) _fnMsg.Ok("가방공간이 부족하여 생성할 수 없습니다.");
            else if (r.Code == S2C_EnchantResult.NoGold) _fnMsg.Ok("소지 금액이 부족합니다.");   // s_01589 (data/tuning.csv jewel.cost > 0 일 때만)
            else { Debug.LogWarning($"[GhostX] 증폭옥 생성 거절 ({NpcFnCodeText(r.Code)})"); _fnMsg.Ok($"증폭옥 생성 실패 #{r.Code}"); }
            _jewel?.Refresh();
        }

        void OnExchangeResult(S2C_NpcExchangeResult r)
        {
            // 원작 0x2432 — 위 가운데 흰 시스템 메시지 (상점 결과와 같은 자리, 추정)
            switch (r.Code)
            {
                case NpcFnCode.Ok: GxAudio.Play("ui_shop_01"); CubeSystemMessage("아이템을 교환하였습니다.", Color.white); break;   // s_02057
                case S2C_NpcExchangeResult.NoItem: CubeSystemMessage("아이템이 부족하여 교환할 수 없습니다.", Color.white); break;   // s_00174
                case S2C_NpcExchangeResult.BagFull: CubeSystemMessage("가방공간이 부족하여 교환할 수 없습니다.", Color.white); break;   // s_02058
                default:
                    Debug.LogWarning($"[GhostX] 아이템 교환 거절 ({NpcFnCodeText(r.Code)}): NPC {r.NpcId} 교환 {r.Key}");
                    CubeSystemMessage($"교환실패. 에러코드 {r.Code}", Color.white); break;   // s_02059
            }
        }

        /// <summary>로그용 한글 사유 (NpcFnCode · 원작 결과 코드)</summary>
        static string NpcFnCodeText(sbyte c)
        {
            switch (c)
            {
                case NpcFnCode.Ok: return "성공";
                case NpcFnCode.TooFar: return "NPC 에서 너무 멂";
                case NpcFnCode.NoFunction: return "그 NPC 에 그 기능 없음·레벨 밖";
                case NpcFnCode.BadRequest: return "칸·번호 잘못됨";
                case NpcFnCode.Busy: return "다른 가방 작업 중";
                case NpcFnCode.Dead: return "쓰러진 상태";
                case NpcFnCode.DbError: return "DB 오류";
                case NpcFnCode.NotReady: return "아이템 표에 아직 없는 원작 아이템";
                case NpcFnCode.Level: return "레벨 조건";
                case NpcFnCode.Decision: return "원작 숫자 없음 — 결정 대기";
                default: return $"원작 결과 코드 {c}";
            }
        }
    }
}
