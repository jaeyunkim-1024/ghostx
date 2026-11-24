using System;
using System.Collections.Generic;
using GhostX.Rendering;
using UnityEngine;

namespace GhostX.Lookdev
{
    /// <summary>
    /// 프로파일 quality.textureSet (원본 / 업스케일 A / 업스케일 B) 에 맞춰 샘플 모델 머티리얼의 _BaseMap 을 바꾼다.
    /// 항목은 메뉴 'GhostX/Lookdev/샘플 모델 반입·배치' 가 채운다.
    /// A = realesrgan-x4plus-anime x4 결과 그대로, B = 같은 결과를 원본의 2배 해상도로 줄여 임포트 (메모리 대비 선명도 비교용).
    /// 플레이 종료 시 원본 텍스처로 되돌린다 (머티리얼 에셋이 바뀐 채로 남지 않게).
    /// </summary>
    public class LookdevTextureSets : MonoBehaviour
    {
        [Serializable]
        public class Entry
        {
            public Material material;
            public Texture original;
            public Texture upscaleA;
            public Texture upscaleB;
        }

        public List<Entry> entries = new List<Entry>();

        public TextureSetChoice Current { get; private set; } = TextureSetChoice.Original;

        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

        private void OnEnable()
        {
            RenderProfileApplier.Applied += OnApplied;
        }

        private void Start()
        {
            var a = RenderProfileApplier.Instance;
            if (a != null && a.Current != null) OnApplied(a.Current);
        }

        private void OnDisable()
        {
            RenderProfileApplier.Applied -= OnApplied;
            Set(TextureSetChoice.Original);
        }

        private void OnApplied(RenderProfileData d)
        {
            if (d == null) return;
            if (d.quality.textureSet != Current) Set(d.quality.textureSet);
        }

        public void Set(TextureSetChoice choice)
        {
            int missing = 0;
            foreach (var e in entries)
            {
                if (e == null || e.material == null) continue;
                Texture t = choice switch
                {
                    TextureSetChoice.UpscaleA => e.upscaleA,
                    TextureSetChoice.UpscaleB => e.upscaleB,
                    _ => e.original,
                };
                if (t == null) { missing++; t = e.original; }
                e.material.SetTexture(BaseMap, t);
            }
            Current = choice;
            if (missing > 0 && choice != TextureSetChoice.Original)
                Debug.Log($"[Lookdev] 텍스처 세트 {choice}: 업스케일 없는 텍스처 {missing}개는 원본 유지");
        }
    }
}
