using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>증폭옥 종류 (원작 한국판 list_item.gml fixattr "1 종류 값" 의 종류 = 아이템 번호 끝에서 둘째 자리)</summary>
    public enum JewelKind : byte { None = 0, PhysAtk = 1, MagAtk = 2, PhysDef = 3, MagDef = 4 }

    /// <summary>증폭옥 장착 · 해제 결과 (서버 → S2C_ItemResult 문구, JewelRules.Text)</summary>
    public enum JewelCode : byte { Ok = 0, NotFound = 1, NotJewel = 2, BadSlot = 3, Level = 4, SameKind = 5, Full = 6, Busy = 7, Dead = 8, Empty = 9, BagFull = 10, DbError = 11 }

    /// <summary>증폭옥 한 종류 (원작 값 — 효과 비율 · 사용 레벨 범위 · 내구도)</summary>
    public sealed class JewelInfo
    {
        public int ItemId { get; set; }
        public JewelKind Kind { get; set; }
        /// <summary>1 하급 · 2 중급 · 3 중상급 · 4 상급 · 5 최상급 (아이템 번호 끝자리)</summary>
        public int Grade { get; set; }
        /// <summary>효과 = 그 능력치 × Permille / 1000 만큼 더함 (원작 fixattr 셋째 값 — 단위 ‰ 는 추정, 문서 18 §9)</summary>
        public int Permille { get; set; }
        /// <summary>사용 레벨 범위 (원작 attr 1 · 2번째, 양쪽 포함)</summary>
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        /// <summary>내구도 (원작 attr 마지막 값 = 퀘스트 보상 addtype 68 의 addvalue 와 같음)</summary>
        public int Durability { get; set; }
    }

    /// <summary>
    /// 증폭옥 장착 (GitHub #17 · 게시판 #55, 사용자 지정 12-02 「이번에 구현」). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md §9.
    /// 원작 확인: 한국판 G 창 phone_petinfo.xml 요괴병기 장비 3칸 PETEQUIP1~3(8459~8461) · 퀘스트 37 「요괴병기 슬롯에 넣기만 하면 … 어느 정도 사용하면 사라져」 ·
    /// 1247 「G키를 눌러 요괴병기 슬롯에 넣으면」 · 한국판 list_item.gml 증폭옥 240줄 comment 「요괴병기 슬롯에 장착하여 사용」 ·
    /// fixattr "1 종류 값 0 0"(usefix=1, 종류 1 물공 · 2 요공 · 3 물방 · 4 요방) · attr "최소레벨 최대레벨 0 내구도" ·
    /// 요병옥 comment 「… 경험치 등에는 내구도 깎이지 않음」(내구도 = 쓸 때마다 깎임) · 퀘스트 보상 addtype 68 = 내구도(1500 · 1000 · 200).
    /// 원작 자료 없음 → 추천안(원작과 가장 비슷한 쪽, 문서 18 §9 에 근거):
    ///   값 단위 = ‰(천분율 — 원작 크리티컬 · 방어율 옵션 값 1 = 0.1% 와 같은 단위) → 물공 · 요공 하급 20% ~ 최상급 100%, 물방 · 요방 20% ~ 50%.
    ///   캐릭터 공용 3칸(container 4) · 같은 종류는 한 칸만 · 레벨 범위 안일 때만 효과 · 내구도 = 쓸 때마다 1 (물공 = 내 타격마다, 요공 = 스킬 타격마다,
    ///   물방 · 요방 = 몬스터에게 맞을 때마다), 0 이 되면 사라짐.
    /// </summary>
    public static class JewelRules
    {
        /// <summary>character_item container — 요괴병기 슬롯(증폭옥) 칸 0~2</summary>
        public const byte Container = 4;
        public const int Slots = 3;
        /// <summary>원작 분류 18 (보석 — 증폭옥 · 요병옥)</summary>
        public const int ItemKind = 18;
        /// <summary>내구도는 메모리에서 깎고 이 횟수마다(또는 사라질 때 · 저장 때) DB 에 씀</summary>
        public const int SaveEvery = 10;
        /// <summary>원작 설명 (list_item.gml comment — 증폭옥 240줄 같은 글)</summary>
        public const string OrigComment = "요괴병기 슬롯에 장착하여 사용";

        // 원작 fixattr 값 (한국판 list_item.gml 240줄 전부 확인 — 레벨 띠 1~9 와 10~12(Lv50~)가 다름, 등급 1~5 순)
        static readonly int[] AtkLow = { 200, 350, 500, 650, 1000 }, AtkHigh = { 300, 475, 650, 825, 1000 };
        static readonly int[] DefLow = { 200, 250, 300, 350, 500 }, DefHigh = { 300, 350, 400, 450, 500 };

        /// <summary>원작 fixattr 효과 값 (아이템 번호 1800 BB K G — BB 레벨 띠 1~12, K 종류 1~4, G 등급 1~5). 증폭옥이 아니면 0</summary>
        public static int OrigPermille(int itemId)
        {
            if (itemId / 100000 != 1800) return 0;
            int band = itemId / 1000 % 100, kind = itemId / 10 % 10, grade = itemId % 10;
            if (band < 1 || band > 12 || kind < 1 || kind > 4 || grade < 1 || grade > 5) return 0;
            bool high = band >= 10;
            return kind <= 2 ? (high ? AtkHigh : AtkLow)[grade - 1] : (high ? DefHigh : DefLow)[grade - 1];
        }

        /// <summary>GameData 마다 한 번 계산 (데이터를 다시 읽으면 새 GameData → 새 표)</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameData, Dictionary<int, JewelInfo?>> s_cache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GameData, Dictionary<int, JewelInfo?>>();

        /// <summary>증폭옥이면 원작 값 (items.csv 분류 18 · attr + 번호 규칙). 요병옥(180000051) 등 그 밖 보석은 false</summary>
        public static bool TryGet(GameData data, int itemId, out JewelInfo info)
        {
            var map = s_cache.GetValue(data, _ => new Dictionary<int, JewelInfo?>());
            JewelInfo? found;
            lock (map)
            {
                if (!map.TryGetValue(itemId, out found)) { found = Build(data, itemId); map[itemId] = found; }
            }
            info = found ?? Empty;
            return found != null;
        }

        static readonly JewelInfo Empty = new JewelInfo();

        public static bool IsJewel(GameData data, int itemId) => TryGet(data, itemId, out _);

        static JewelInfo? Build(GameData data, int itemId)
        {
            int per = OrigPermille(itemId);
            if (per <= 0 || !data.Items.TryGetValue(itemId, out var d) || d.Kind != ItemKind) return null;
            var a = (d.OrigAttr ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (a.Length < 3 || !int.TryParse(a[0], out var lo) || !int.TryParse(a[1], out var hi) || !int.TryParse(a[a.Length - 1], out var dur) || lo > hi || dur <= 0) return null;
            return new JewelInfo { ItemId = itemId, Kind = (JewelKind)(itemId / 10 % 10), Grade = itemId % 10, Permille = per, MinLevel = lo, MaxLevel = hi, Durability = dur };
        }

        /// <summary>캐릭터 레벨이 사용 범위 안 (양쪽 포함)</summary>
        public static bool InLevel(JewelInfo j, int level) => level >= j.MinLevel && level <= j.MaxLevel;

        /// <summary>남은 내구도</summary>
        public static int Left(JewelInfo j, int used) => Math.Max(0, j.Durability - Math.Max(0, used));

        public static string KindName(JewelKind k) => k switch
        {
            JewelKind.PhysAtk => "물리공격력", JewelKind.MagAtk => "요력공격력", JewelKind.PhysDef => "물리방어력", JewelKind.MagDef => "요력방어력", _ => "",
        };

        /// <summary>
        /// 장착 검사. equipped = 칸(0~2) → 그 칸 증폭옥 아이템 번호(빈 칸 0, 길이 Slots). slot −1 = 빈 칸 자동(앞에서부터).
        /// 같은 종류는 한 칸만 (바꾸려는 칸의 것은 빼고 셈). 성공이면 넣을 칸
        /// </summary>
        public static JewelCode CheckEquip(GameData data, int itemId, int level, IReadOnlyList<int> equipped, int slot, out int toSlot)
        {
            toSlot = -1;
            if (!TryGet(data, itemId, out var j)) return JewelCode.NotJewel;
            if (slot < -1 || slot >= Slots) return JewelCode.BadSlot;
            if (!InLevel(j, level)) return JewelCode.Level;
            for (int s = 0; s < Slots && s < equipped.Count; s++)
            {
                if (s == slot || equipped[s] == 0) continue;
                if (TryGet(data, equipped[s], out var other) && other.Kind == j.Kind) return JewelCode.SameKind;
            }
            if (slot >= 0) { toSlot = slot; return JewelCode.Ok; }
            for (int s = 0; s < Slots; s++) if (s >= equipped.Count || equipped[s] == 0) { toSlot = s; return JewelCode.Ok; }
            return JewelCode.Full;
        }

        /// <summary>
        /// 능력치에 증폭옥 효과를 더함 (레벨 범위 안 · 내구도 남은 것만): 물공 = 물리공격(힘 몫 포함) × (1 + ‰/1000), 요공 = 요력공격 ×, 물방 = 물리방어 ×, 요방 = 요력방어 ×.
        /// 같은 종류가 여러 개 들어와도(검사를 거치지 않은 자료) 한 번만 — 가장 큰 값
        /// </summary>
        public static PlayerStats Apply(PlayerStats st, GameData data, int level, IEnumerable<(int ItemId, int Used)> jewels)
        {
            var best = new int[5];
            foreach (var (id, used) in jewels)
            {
                if (!TryGet(data, id, out var j) || !InLevel(j, level) || Left(j, used) <= 0) continue;
                best[(int)j.Kind] = Math.Max(best[(int)j.Kind], j.Permille);
            }
            float Mul(JewelKind k) => 1f + best[(int)k] / 1000f;
            float pa = Mul(JewelKind.PhysAtk);
            st.Atk *= pa;
            st.StrAtk *= pa;
            st.MagAtk *= Mul(JewelKind.MagAtk);
            // 사용자 확정 12-02: 요방옥은 일반(물리) 방어에도 적용 — 리메이크 전투(몬스터 → 캐릭터)는 요력방어를 안 씀.
            // 물방옥 + 요방옥 함께면 더함 (물리방어 × (1 + 물방 + 요방), 곱해 불어나지 않게). 요력방어 숫자도 그대로 오름
            st.Def *= 1f + (best[(int)JewelKind.PhysDef] + best[(int)JewelKind.MagDef]) / 1000f;
            st.MagDef *= Mul(JewelKind.MagDef);
            return st;
        }

        /// <summary>내가 몬스터를 한 번 때림 → 이 종류 내구도가 깎이나 (물공 = 모든 타격, 요공 = 요괴병기 스킬 타격 — 기본 공격 계열엔 요력 몫이 없음)</summary>
        public static bool WearsOnDeal(JewelKind k, bool basicAttack) => k == JewelKind.PhysAtk || (k == JewelKind.MagAtk && !basicAttack);

        /// <summary>몬스터에게 피해를 받음 → 물방 · 요방 내구도</summary>
        public static bool WearsOnHurt(JewelKind k) => k == JewelKind.PhysDef || k == JewelKind.MagDef;

        public static string Text(JewelCode c) => c switch
        {
            JewelCode.Ok => "",
            JewelCode.NotFound => "아이템을 찾을 수 없습니다.",
            JewelCode.NotJewel => "요괴병기 슬롯에는 증폭옥만 장착할 수 있습니다.",
            JewelCode.BadSlot => "잘못된 칸입니다.",
            JewelCode.Level => "사용 레벨이 맞지 않아 장착할 수 없습니다.",
            JewelCode.SameKind => "같은 종류의 증폭옥은 하나만 장착할 수 있습니다.",
            JewelCode.Full => "요괴병기 슬롯이 가득 찼습니다.",
            JewelCode.Busy => "잠시 후 다시 시도해 주세요.",
            JewelCode.Dead => "쓰러진 상태에서는 할 수 없습니다.",
            JewelCode.Empty => "빈 칸입니다.",
            JewelCode.BagFull => "가방이 가득 찼습니다.",
            JewelCode.DbError => "저장하지 못했습니다. 잠시 후 다시 시도해 주세요.",
            _ => "알 수 없는 오류입니다.",
        };
    }
}
