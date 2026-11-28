using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// NPC 49명 배치·대사·상점 검사 (tools/data/gen_npcs.py · gen_npc_dialogs.py 가 만듦). 근거 01.Rebuild/03.원작_동작_분석/25-NPC_기능.md
    /// - 원작 배치 맵이 maps.csv 에 있는 NPC = 게임에 나타남 → 모델·인사말 필수, 마을 맵이어야 함.
    /// - 그 밖(map 0 = 배치 자료 없음, 아직 조립 안 된 맵) = 데이터만 — 모델·대사가 비어도 됨.
    /// - 상점 품목은 아이템 표에 아직 없는 원작 번호도 허용 (아이템 변환기 대기 — 서버·클라가 그 품목을 빼고 경고).
    /// </summary>
    public sealed partial class GameData
    {
        /// <summary>대사 선택지 종류 (원작 머리말 기능 — 중국판 exe 0x70e7b0). gen_npc_dialogs.py TAGS 와 같음</summary>
        public static readonly HashSet<string> NpcDialogKinds = new HashSet<string>
        {
            "say", "talk", "petmenu", "shop", "bpshop", "petbank", "enhance", "bagexpand", "marketreg", "market", "title",
            "soma", "storageexpand", "crewnew", "crewinfo", "storage", "heal", "jewel", "enter", "gift",
        };

        /// <summary>GameDataValidator 가 부름</summary>
        internal static void ValidateNpcs(GameData d, List<string> e)
        {
            foreach (var n in d.Npcs.Values)
            {
                string w = $"npcs.csv NPC {n.Id} {n.Name}";
                if (n.TalkRange <= 0) e.Add($"{w}: talk_range ≤ 0");
                if (n.Origin != "KR" && n.Origin != "CN") e.Add($"{w}: origin 은 KR/CN");
                if (n.Model.Length > 0 && n.ModelOrigin != "KR" && n.ModelOrigin != "CN") e.Add($"{w}: model_origin 은 KR/CN (모델 {n.Model})");
                if (n.Model.Length == 0 && n.ModelOrigin.Length > 0) e.Add($"{w}: 모델 없는데 model_origin {n.ModelOrigin}");
                if (d.Maps.TryGetValue(n.MapId, out var nm))
                {
                    // 지금 게임에 나타나는 NPC
                    if (nm.Kind == MapKind.Dungeon) e.Add($"{w}: 맵 {n.MapId} 은 마을 · 필드가 아님");   // 필드(원작 지역 맵)에도 원작 list_mapnpclist NPC 가 섬 (C7)
                    if (n.Model.Length == 0) e.Add($"{w}: 맵 {n.MapId} 에 나타나는데 model 비어 있음");
                    if (!n.Dialogs.Any(x => x.Code == 0)) e.Add($"npc_dialogs.csv NPC {n.Id}: 맵 {n.MapId} 에 나타나는데 인사말(code 0) 없음");
                }
                else if (n.MapId < 0) e.Add($"{w}: map {n.MapId} < 0");
                foreach (var dl in n.Dialogs)
                {
                    if (!NpcDialogKinds.Contains(dl.Kind)) e.Add($"npc_dialogs.csv NPC {n.Id} 선택지 {dl.Code}: 종류 '{dl.Kind}' 를 모름");
                    if (dl.Code != 0 && dl.ReqLv > dl.DelLv) e.Add($"npc_dialogs.csv NPC {n.Id} 선택지 {dl.Code}: reqlv {dl.ReqLv} > dellv {dl.DelLv}");
                    if (dl.Kind == "talk" && dl.Pages.Count == 0) e.Add($"npc_dialogs.csv NPC {n.Id} 선택지 {dl.Code}: [대화] 인데 페이지 없음");
                }
                foreach (var kv in n.Shops)
                {
                    string sw = $"npc_shops.csv NPC {n.Id} 상점 {kv.Key}";
                    var dl = n.Dialogs.FirstOrDefault(x => x.Code == kv.Key);
                    if (dl == null) e.Add($"{sw}: 그 번호 선택지가 npc_dialogs.csv 에 없음");
                    else if (dl.Kind != "shop" && dl.Kind != "bpshop") e.Add($"{sw}: 선택지 종류 {dl.Kind} 는 상점이 아님");
                    foreach (var it in kv.Value)
                    {
                        if (it.Price <= 0) e.Add($"{sw}: 아이템 {it.ItemId} 값 ≤ 0");
                        if (it.ItemId <= 0) e.Add($"{sw}: 아이템 번호 {it.ItemId}");
                        if (dl != null && (dl.Kind == "bpshop") != (it.Currency == ShopCurrency.Bp))
                            e.Add($"{sw}: 아이템 {it.ItemId} 화폐 {it.Currency} 가 선택지 종류 {dl.Kind} 와 안 맞음 (BP상점 = bp, 상점 = gold)");
                    }
                }
            }
            ValidateNpcFunctions(d, e);
        }
    }
}
