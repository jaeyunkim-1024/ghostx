#if UNITY_EDITOR || DEVELOPMENT_BUILD

using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 자동 테스트(GhostX.AutoPlay, Claude 에디터 브리지)용 훅. 에디터·개발 빌드에서만.
    /// 게임 동작은 바꾸지 않고, 사람이 키를 누를 때와 같은 함수를 부른다.
    /// </summary>
    public sealed partial class TownController
    {
        public int DevMapId => _mapId;
        public bool DevInDungeon => InDungeon;
        public bool DevReady => _meView != null && S != null;
        public bool DevArmed => _meView != null && _meView.Armed;
        public Transform DevMe => _meView != null ? _meView.transform : null;
        public SessionStateView DevState => S == null ? default : new SessionStateView
        {
            Level = S.Level, Hp = S.Hp, MaxHp = S.MaxHp, Exp = S.Exp, Gold = S.Gold, Bp = S.Bp, Dead = S.Dead,
        };

        /// <summary>Tab 과 같음</summary>
        public void DevToggleArmed() => ToggleArmed();

        /// <summary>A 한 번과 같음 (기본 공격 연타 한 타)</summary>
        public void DevAttack() => TryUse(BasicAttack, notice: true);

        /// <summary>'던전 입장' 버튼과 같음 (포털 거리·파티 조건은 서버가 판정)</summary>
        public void DevRequestDungeon() => RequestDungeon();

        /// <summary>살아 있는 몬스터 수와 가장 가까운 몬스터 위치</summary>
        public int DevMonsterCount(out Vector3 nearest)
        {
            nearest = Vector3.zero;
            int n = 0;
            float best = float.MaxValue;
            var me = DevMe != null ? DevMe.position : Vector3.zero;
            foreach (var o in _others.Values)
            {
                if (o == null || o.Dead || o.Kind != GhostX.Shared.Net.EntityKind.Monster) continue;
                n++;
                float d = (o.transform.position - me).sqrMagnitude;
                if (d < best) { best = d; nearest = o.transform.position; }
            }
            return n;
        }

        public struct SessionStateView
        {
            public int Level, Hp, MaxHp;
            public long Exp, Gold, Bp;
            public bool Dead;
        }
    }
}
#endif
