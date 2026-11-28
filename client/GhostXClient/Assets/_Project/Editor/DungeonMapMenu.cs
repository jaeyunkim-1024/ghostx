using UnityEditor;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Map/던전 조립 — 원작 미션 1001 '악마의 발톱' 의 보스 방 map_10010004 (원작 xml 그대로, MapAssembler 와 같은 방식).
    /// 근거: 01.Rebuild/03.원작_동작_분석/05-던전_입장_흐름.md. 데이터 쪽 맵 id 도 같은 10010004 (data/maps.csv).
    /// 조립 뒤 GhostX/Client/씬 만들기 를 다시 실행하면 Dungeon 씬이 이 맵을 쓴다.
    /// </summary>
    public static class DungeonMapMenu
    {
        public const int DungeonMapId = 10010004;

        [MenuItem("GhostX/Map/던전 조립 (악마의 발톱 10010004)", priority = 2)]
        public static void AssembleDungeon() => MapAssembler.Assemble(DungeonMapId, interactive: true);

        /// <summary>
        /// 같은 미션 1001 의 입구 · 미궁 방 (MAPUI 2026-11-28, data/maps.csv 던전 행). 씬 만들기가 Dungeon_&lt;id&gt; 씬을 만들고 NetPump.DungeonSceneFor 가 고름.
        /// 10010002·0003 은 원작 xml 이 보스 방과 바이트까지 같지만 맵 번호(출구 표지 · 몬스터 · NPC)가 달라 따로 조립
        /// </summary>
        public static readonly int[] MissionRoomMapIds = { 10010001, 10010002, 10010003 };

        [MenuItem("GhostX/Map/미궁 방 조립 (악마의 발톱 입구 10010001 · 미궁 10010002 · 10010003)", priority = 2)]
        public static void AssembleMissionRooms()
        {
            int ok = 0;
            foreach (var id in MissionRoomMapIds) if (MapAssembler.Assemble(id, interactive: false)) ok++;
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 맵", $"미궁 방 {ok}/{MissionRoomMapIds.Length}개 조립. 다음: GhostX/Client/씬 만들기", "확인");
        }
    }
}
