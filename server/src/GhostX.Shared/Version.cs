namespace GhostX.Shared
{
    /// <summary>
    /// 클라·서버 호환성 확인용 버전 (설계 06 §3-5: Hello/HelloAck 에서 비교, 다르면 Kick).
    /// </summary>
    public static class GxVersion
    {
        /// <summary>패킷 구조가 바뀔 때마다 올린다.</summary>
        public const int Protocol = 1;
    }
}
