using System;
using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    /// <summary>
    /// 메시지 타입 ↔ msgId (설계 06 §3-4 대역). 새 메시지는 여기 한 줄 추가.
    /// 정적 목록이라 Unity IL2CPP 에서도 리플렉션 없이 동작.
    /// </summary>
    public static class MessageRegistry
    {
        // 0x00xx 시스템
        public const ushort Hello = 0x0001;
        public const ushort HelloAck = 0x0002;
        public const ushort Auth = 0x0003;
        public const ushort AuthResult = 0x0004;
        public const ushort Ping = 0x0005;
        public const ushort Pong = 0x0006;
        public const ushort Kick = 0x0007;

        static readonly Dictionary<ushort, Type> s_byId = new Dictionary<ushort, Type>();
        static readonly Dictionary<Type, ushort> s_byType = new Dictionary<Type, ushort>();

        static MessageRegistry()
        {
            Add<C2S_Hello>(Hello);
            Add<S2C_HelloAck>(HelloAck);
            Add<C2S_Auth>(Auth);
            Add<S2C_AuthResult>(AuthResult);
            Add<C2S_Ping>(Ping);
            Add<S2C_Pong>(Pong);
            Add<S2C_Kick>(Kick);
        }

        static void Add<T>(ushort id)
        {
            if (s_byId.ContainsKey(id)) throw new InvalidOperationException($"msgId 0x{id:X4} 중복");
            s_byId[id] = typeof(T);
            s_byType[typeof(T)] = id;
        }

        public static IReadOnlyDictionary<ushort, Type> All => s_byId;

        public static ushort IdOf(Type t) =>
            s_byType.TryGetValue(t, out var id) ? id : throw new InvalidOperationException($"등록 안 된 메시지 {t.Name}");

        public static bool TryGetType(ushort id, out Type type) => s_byId.TryGetValue(id, out type!);

        /// <summary>메시지 → (msgId, body)</summary>
        public static (ushort Id, byte[] Body) Serialize(object message)
        {
            var t = message.GetType();
            return (IdOf(t), MemoryPackSerializer.Serialize(t, message));
        }

        /// <summary>(msgId, body) → 메시지. 모르는 id 나 깨진 body 는 null</summary>
        public static object? Deserialize(ushort id, ReadOnlySpan<byte> body)
        {
            if (!s_byId.TryGetValue(id, out var t)) return null;
            try { return MemoryPackSerializer.Deserialize(t, body); }
            catch (MemoryPackSerializationException) { return null; }
        }
    }
}
