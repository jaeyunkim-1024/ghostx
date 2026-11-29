using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x0608~0x0609 이벤트 장면 본 기록 (QA-40 2026-11-30). 근거 01.Rebuild/00.설계/QA_3-1/이벤트장면_원작대조.md §6
    // 원작에서 서버가 장면 번호를 보내 틀던 장면(중국판 exe 0x591dd5)은 리메이크가 "무대 방에 처음 들어갈 때 · 캐릭터마다 한 번" 틈 →
    // 본 장면은 서버 DB(character_scene, 마이그레이션 027)에 남기고 접속 때 목록으로 줌.

    public static partial class MessageRegistry
    {
        public const ushort SceneSeenList = 0x0608, SceneSeen = 0x0609;

        static void AddScene()
        {
            Add<S2C_SceneSeenList>(SceneSeenList);
            Add<C2S_SceneSeen>(SceneSeen);
        }
    }

    /// <summary>접속 때 이 캐릭터가 이미 본 장면 번호 목록</summary>
    [MemoryPackable]
    public partial class S2C_SceneSeenList
    {
        public List<int> Scenes { get; set; } = new List<int>();
    }

    /// <summary>한 번만 트는 장면을 틀기 시작함 → 서버가 본 기록에 남김 (응답 없음)</summary>
    [MemoryPackable]
    public partial class C2S_SceneSeen
    {
        public int SceneId { get; set; }
    }
}
