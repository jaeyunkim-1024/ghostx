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

        // 0x01xx 필드·이동
        public const ushort EnterMap = 0x0101;
        public const ushort MapReady = 0x0102;
        public const ushort EntitySpawn = 0x0103;
        public const ushort EntityDespawn = 0x0104;
        public const ushort Move = 0x0105;
        public const ushort EntityMoveBatch = 0x0106;
        public const ushort MoveCorrect = 0x0107;
        public const ushort EntityRenamed = 0x0108;

        // 0x02xx 전투
        public const ushort UseSkill = 0x0201;
        public const ushort SkillCast = 0x0202;
        public const ushort DamageBatch = 0x0203;
        public const ushort EntityDie = 0x0204;
        public const ushort Revive = 0x0205;
        public const ushort Respawn = 0x0206;
        public const ushort ExpGain = 0x0207;
        public const ushort LevelUp = 0x0208;
        public const ushort SkillWarning = 0x0209;
        public const ushort SkillFail = 0x020A;
        public const ushort SelfStats = 0x020B;

        // 0x03xx 아이템
        public const ushort DropSpawn = 0x0301;
        public const ushort DropDespawn = 0x0302;
        public const ushort Pickup = 0x0303;
        public const ushort InventoryDelta = 0x0304;
        public const ushort Equip = 0x0305;
        public const ushort Unequip = 0x0306;
        public const ushort UseItem = 0x0307;
        public const ushort GoldDelta = 0x0308;
        public const ushort ItemResult = 0x0309;
        public const ushort DiscardItem = 0x030A;
        public const ushort SetQuickslot = 0x030B;
        public const ushort EquipChanged = 0x030C;
        public const ushort SetArmed = 0x030D;
        public const ushort ArmedChanged = 0x030E;

        // 0x04xx 파티
        public const ushort PartyInvite = 0x0401;
        public const ushort PartyInvited = 0x0402;
        public const ushort PartyAnswer = 0x0403;
        public const ushort PartyLeave = 0x0404;
        public const ushort PartyKick = 0x0405;
        public const ushort PartyState = 0x0406;
        public const ushort PartyResult = 0x0407;

        // 0x06xx 던전
        public const ushort DungeonEnterReq = 0x0601;
        public const ushort DungeonEnterResult = 0x0602;
        public const ushort DungeonClear = 0x0603;
        public const ushort DungeonLeave = 0x0604;

        // 0x05xx 채팅
        public const ushort Chat = 0x0501;
        public const ushort ChatBroadcast = 0x0502;
        public const ushort SystemNotice = 0x0503;

        // 0x7Fxx 운영 알림
        public const ushort ServerNotice = 0x7F01;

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

            Add<S2C_EnterMap>(EnterMap);
            Add<C2S_MapReady>(MapReady);
            Add<S2C_EntitySpawn>(EntitySpawn);
            Add<S2C_EntityDespawn>(EntityDespawn);
            Add<C2S_Move>(Move);
            Add<S2C_EntityMoveBatch>(EntityMoveBatch);
            Add<S2C_MoveCorrect>(MoveCorrect);

            Add<C2S_UseSkill>(UseSkill);
            Add<S2C_SkillCast>(SkillCast);
            Add<S2C_DamageBatch>(DamageBatch);
            Add<S2C_EntityDie>(EntityDie);
            Add<C2S_Revive>(Revive);
            Add<S2C_Respawn>(Respawn);
            Add<S2C_ExpGain>(ExpGain);
            Add<S2C_LevelUp>(LevelUp);
            Add<S2C_SkillWarning>(SkillWarning);
            Add<S2C_SkillFail>(SkillFail);
            Add<S2C_SelfStats>(SelfStats);

            Add<S2C_DropSpawn>(DropSpawn);
            Add<S2C_DropDespawn>(DropDespawn);
            Add<C2S_Pickup>(Pickup);
            Add<S2C_InventoryDelta>(InventoryDelta);
            Add<C2S_Equip>(Equip);
            Add<C2S_Unequip>(Unequip);
            Add<C2S_UseItem>(UseItem);
            Add<S2C_GoldDelta>(GoldDelta);
            Add<S2C_ItemResult>(ItemResult);
            Add<C2S_DiscardItem>(DiscardItem);
            Add<C2S_SetQuickslot>(SetQuickslot);
            Add<S2C_EquipChanged>(EquipChanged);
            Add<C2S_SetArmed>(SetArmed);
            Add<S2C_ArmedChanged>(ArmedChanged);

            Add<C2S_PartyInvite>(PartyInvite);
            Add<S2C_PartyInvited>(PartyInvited);
            Add<C2S_PartyAnswer>(PartyAnswer);
            Add<C2S_PartyLeave>(PartyLeave);
            Add<C2S_PartyKick>(PartyKick);
            Add<S2C_PartyState>(PartyState);
            Add<S2C_PartyResult>(PartyResult);

            Add<C2S_DungeonEnterReq>(DungeonEnterReq);
            Add<S2C_DungeonEnterResult>(DungeonEnterResult);
            Add<S2C_DungeonClear>(DungeonClear);
            Add<C2S_DungeonLeave>(DungeonLeave);

            Add<S2C_EntityRenamed>(EntityRenamed);
            Add<S2C_ServerNotice>(ServerNotice);

            Add<C2S_Chat>(Chat);
            Add<S2C_ChatBroadcast>(ChatBroadcast);
            Add<S2C_SystemNotice>(SystemNotice);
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
