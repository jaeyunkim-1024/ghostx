using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Client.Net
{
    /// <summary>
    /// 씬이 바뀌어도 유지되는 내 상태 (마을 ↔ 던전): 스탯·경험치·파티. NetPump 가 들고 있고 필드 씬이 읽고 고친다.
    /// </summary>
    public sealed class SessionState
    {
        public long CharId;
        public string Name = "";
        public int FamilyId;
        public short Level = 1;
        public long Exp;
        public long Need;
        public int Hp, MaxHp, Mp, MaxMp;
        public bool Dead;
        public int MapId;
        public MapKind MapKind = MapKind.Town;
        public S2C_PartyState Party = new S2C_PartyState();

        public bool InParty => Party != null && Party.PartyId != 0 && Party.Members.Count > 0;
        public bool IsLeader => InParty && Party.LeaderId == CharId;

        public static SessionState FromAuth(S2C_AuthResult a, GameData data)
        {
            var c = a.Character;
            var s = new SessionState
            {
                CharId = c.CharId, Name = c.Name, FamilyId = c.FamilyId, Level = c.Level, Exp = c.Exp,
                Hp = c.Hp, Mp = c.Mp, MapId = c.MapId,
            };
            s.MaxMp = (int)System.Math.Round(data.Player.Mp(c.Level));
            s.MaxHp = c.Hp;
            s.Need = System.Math.Max(0, data.ExpToNext(c.Level));
            return s;
        }
    }
}
