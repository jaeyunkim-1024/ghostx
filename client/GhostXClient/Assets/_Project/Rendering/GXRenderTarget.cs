using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Rendering
{
    /// <summary>
    /// 대상 분류 표시 (캐릭터/요괴병기/몬스터/NPC/맵/이펙트).
    /// 프로파일의 "대상별 덮어쓰기"(윤곽선 켜기·두께 배율·램프 경계 이동)를
    /// 하위 Renderer 들에 MaterialPropertyBlock 으로 넣는다. 머티리얼 에셋은 건드리지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    public class GXRenderTarget : MonoBehaviour
    {
        public RenderTargetCategory category = RenderTargetCategory.Character;

        private static readonly List<GXRenderTarget> s_All = new List<GXRenderTarget>();
        public static IReadOnlyList<GXRenderTarget> All => s_All;

        private static readonly int k_OutlineOn = Shader.PropertyToID("_OutlineOn");
        private static readonly int k_OutlineWidthMul = Shader.PropertyToID("_OutlineWidthMul");
        private static readonly int k_RampShift = Shader.PropertyToID("_RampShift");

        private Renderer[] _renderers;
        private MaterialPropertyBlock _mpb;

        private void OnEnable()
        {
            if (!s_All.Contains(this)) s_All.Add(this);
            _renderers = null;
        }

        private void OnDisable() => s_All.Remove(this);

        private void OnTransformChildrenChanged() => _renderers = null;

        public void Apply(TargetOverride o)
        {
            if (o == null) return;
            _renderers ??= GetComponentsInChildren<Renderer>(true);
            _mpb ??= new MaterialPropertyBlock();
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(k_OutlineOn, o.outlineEnabled ? 1f : 0f);
                _mpb.SetFloat(k_OutlineWidthMul, o.outlineWidthMul);
                _mpb.SetFloat(k_RampShift, o.rampShift);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
