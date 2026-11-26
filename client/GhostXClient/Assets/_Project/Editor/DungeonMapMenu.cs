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
    }
}
