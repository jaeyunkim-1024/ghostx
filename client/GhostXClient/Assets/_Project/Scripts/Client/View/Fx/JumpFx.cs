using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 원작 점프·착지 이펙트 (JUMP2). 근거: 01.Rebuild/03.원작_동작_분석/33-2단_점프.md §4·§7 (중국판 hmzy.exe — 한국판과 같은 엔진).
    ///  - 점프(1단·2단 모두): 이펙트 종류 8 = eff_char_jump 를 "Bip01 Footsteps" 에 (점프 함수 0x422344 → 0x429df0(8) → 0x42a1b5)
    ///  - 착지: 이펙트 종류 3 = eff_char_footdust 를 "Bip01 Footsteps" 에 (착지 0x42299c → 0x429df0(3) → 0x42a0da).
    ///    바닥 종류가 물(+0x1f98 = 1, 추정)이면 c_foot_wave 지만 리메이크엔 바닥 종류 자료가 없어 footdust 만
    /// 2단 점프는 공중에서 나가므로 모델(점프 높이만큼 오른 Model) 안의 발 뼈를 따라감 → 공중 발밑에서 터짐 (원작은 캐릭터 위치 자체가 오름)
    /// </summary>
    public static class JumpFx
    {
        public const string Jump = "eff_char_jump", Land = "eff_char_footdust";

        /// <summary>반입 목록 (에디터 HitFxImporter 가 같이 반입)</summary>
        public static IEnumerable<string> ImportNames()
        {
            yield return Jump;
            yield return Land;
        }

        public static void PlayJump(CharacterView v) => Play(Jump, v);
        public static void PlayLand(CharacterView v) => Play(Land, v);

        static readonly HashSet<string> s_missing = new HashSet<string>();

        static void Play(string name, CharacterView v)
        {
            if (v == null) return;
            var fx = OriginalFx.Play(name, Feet(v.transform));
            if (fx == null && s_missing.Add(name))
                Debug.LogError($"[GhostX] 점프 이펙트 {name} 재생 실패 (반입 안 됨) → 메뉴 GhostX/Client/원작 타격 이펙트 반입");
        }

        /// <summary>원작 기준 뼈 "Bip01 Footsteps" (없으면 모델 원점, 모델도 없으면 캐릭터 루트)</summary>
        static Transform Feet(Transform root)
        {
            var model = root.Find("Model");
            if (model == null) return root;
            var f = FindDeep(model, "Bip01 Footsteps");
            return f != null ? f : model;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }
    }
}
