using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 몬스터 피격 붉은 번쩍임 (2026-11-26, 영상 xcsyicgiPtw 3:08~3:15 분석 — 13-타격_연출_영상분석.md §6).
    ///
    /// 원작 (중국판 hmzy.exe, 같은 엔진):
    ///  - 몬스터가 데미지를 받으면(보통 피격 0x524c50 · 막기 0x524fc0 · 사망 0x5250c0 모두) 0x522c30 이 몸 타이머 +0x5bc 를 0.25초로 둠
    ///    (몬스터 종류 0x15 만 0.5초). 매 프레임 0x523900 이 시간만큼 줄임.
    ///  - 그리는 함수 0x522d70: 타이머가 0 이 아니면 0x522ed0 → 모델 그리기 0x5fe260 을 다른 플래그(0xe0, 평소 0x70)로 부름.
    /// 영상: 그 동안 몸 전체가 빨강으로 칠해짐 — 3:09.300 프레임 몸 #FD1303 · 그늘 #A20304 (노란 오리 몸이 통째로 빨강, 다리까지),
    ///   3:10.800~3:11.000 기본 공격도 머리·몸이 빨강·주황. → 플래그의 뜻 = 몸 색을 빨강으로 곱함 (추정: 플래그 비트의 정확한 뜻, 색은 영상 값)
    ///
    /// 구현: 몸 렌더러의 _BaseColor 를 MaterialPropertyBlock 으로 빨강을 곱한 값으로 0.25초 덮었다가 원래대로 (머티리얼은 건드리지 않음).
    /// 윤곽선(전역 색)은 그대로.
    /// </summary>
    public sealed class HitFlash : MonoBehaviour
    {
        /// <summary>원작 0x522c30: 0.25초 (몬스터 종류 0x15 는 0.5초 — 리메이크 몬스터에 해당 종류 없음)</summary>
        public const float Seconds = 0.25f;

        /// <summary>영상 3:09.300 몸 색 #FD1303 (노란 몸 → 빨강) — 원래 색에 곱함</summary>
        static readonly Color Tint = new Color(1f, 0.09f, 0.03f, 1f);

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static MaterialPropertyBlock s_mpb;
        static bool s_noRendererLogged;

        float _left;
        bool _on;
        readonly List<Renderer> _applied = new List<Renderer>();

        /// <summary>몬스터가 맞은 순간 (데미지 숫자와 같은 프레임)</summary>
        public static void Play(Transform mon)
        {
            if (mon == null) return;
            var f = mon.GetComponent<HitFlash>();
            if (f == null) f = mon.gameObject.AddComponent<HitFlash>();
            f.Begin();
        }

        void Begin()
        {
            _left = Seconds;
            Apply();
        }

        void Update()
        {
            if (!_on) return;
            _left -= Time.deltaTime;
            if (_left <= 0f) Clear();
        }

        void OnDisable() => Clear();

        void Apply()
        {
            s_mpb ??= new MaterialPropertyBlock();
            Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var mats = r.sharedMaterials;
                bool any = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !m.HasProperty(BaseColor)) continue;
                    var c = m.GetColor(BaseColor);
                    s_mpb.Clear();
                    s_mpb.SetColor(BaseColor, new Color(c.r * Tint.r, c.g * Tint.g, c.b * Tint.b, c.a));
                    r.SetPropertyBlock(s_mpb, i);
                    any = true;
                }
                if (any) _applied.Add(r);
            }
            _on = _applied.Count > 0;
            if (!_on && !s_noRendererLogged)
            {
                s_noRendererLogged = true;
                Debug.LogError($"[GhostX] 피격 붉은 번쩍임: {name} 에 _BaseColor 를 가진 몸 머티리얼이 없음 → 번쩍임 안 보임 (몬스터 툰 머티리얼 확인)");
            }
        }

        void Clear()
        {
            foreach (var r in _applied)
            {
                if (r == null) continue;
                int n = r.sharedMaterials.Length;
                for (int i = 0; i < n; i++) r.SetPropertyBlock(null, i);
            }
            _applied.Clear();
            _on = false;
        }
    }
}
