using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 큐브·요혼 아이콘 (원작 icon_item 시트). 어느 칸인지는 표가 정한다: 리메이크 id → data/cubes.csv · souls.csv 의
    /// origin·orig_id·png("열 행") → 시트 icon_item_0(행/11+1), 칸 46px (원작 rebatemsg.xml 요혼 칸 icon_item_02 230,92~368,138 로 확인).
    /// 원작 번호로 시트를 바로 찾지 않는다 (id_remap 규칙). 검사: tools/data/check_cube_assets.py. 근거 14-큐브_요혼.md
    /// </summary>
    public static class CubeAssets
    {
        const int Cell = 46, RowsPerSheet = 11;
        static readonly HashSet<int> s_errored = new HashSet<int>();

        /// <summary>큐브·요혼·생성 재료·GX-Seed 면 원작 아이콘, 아니면 null (다른 아이템은 아직 아이콘 표가 없음)</summary>
        public static Sprite Icon(int itemId)
        {
            var d = ClientData.Data;
            string png = null, origin = null;
            if (d.Cubes.TryGetValue(itemId, out var c)) { png = c.Png; origin = c.Origin; }
            else if (d.Souls.TryGetValue(itemId, out var s)) { png = s.Png; origin = s.Origin; }
            else if (d.ItemIcons.TryGetValue(itemId, out var ic)) { png = ic.Png; origin = ic.Origin; }   // arm_items.csv (18-요괴병기_메뉴.md)
            else return null;
            var p = (png ?? "").Split(' ');
            if (p.Length != 2 || !int.TryParse(p[0], out var col) || !int.TryParse(p[1], out var row))
            {
                if (s_errored.Add(itemId)) Debug.LogError($"[GhostX] 큐브·요혼 {itemId} 아이콘 칸 '{png}' 이 '열 행' 형식이 아님 (cubes.csv·souls.csv)");
                return null;
            }
            if (origin != "KR" && origin != "CN")
            {
                if (s_errored.Add(itemId)) Debug.LogError($"[GhostX] 아이템 {itemId} 출처 '{origin}' 를 모름 (KR/CN)");
                return null;
            }
            // 중국판 출신 = 중국판 시트 (import_hud_assets.py 가 cn_icon_item_XX 로 반입 — 조용히 한국판 시트로 대신하지 않음)
            var sheet = $"{(origin == "CN" ? "cn_" : "")}icon_item_{row / RowsPerSheet + 1:00}";
            int r = row % RowsPerSheet;
            return HudArt.Crop(sheet, col * Cell, r * Cell, col * Cell + Cell, r * Cell + Cell);   // 없으면 HudArt 가 Error
        }
    }
}
