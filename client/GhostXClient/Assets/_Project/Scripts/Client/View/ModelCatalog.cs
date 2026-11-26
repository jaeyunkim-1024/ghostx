using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 모델 이름 → 프리팹(원작 glb). 몬스터(MobCatalog: monsters.csv model 열, 예: m00062)와 요괴병기(WeaponCatalog: "KR/xp10001" 등)가 같이 씀.
    /// 메뉴 GhostX/Client/몹 모델 반입 · 무기 모델 반입 이 원작 glb 를 리포 밖 폴더로 복사하고 이 에셋을 채운다.
    /// 에셋이 없거나 모델이 빠져 있으면 몬스터는 캡슐로 대신 그린다.
    ///
    /// 업스케일 텍스처 (2026-11-26): 반입기가 glb 안 원본 텍스처마다 03.업스케일 결과(Real-ESRGAN x4plus-anime)를 짝으로 넣어 둔다
    /// (Originals[i] ↔ Upscaled[i], 짝이 없으면 Upscaled[i] = null). CharacterView.ToToon 이 머티리얼을 툰으로 바꿀 때
    /// <see cref="HiRes"/> 로 업스케일판을 끼우므로 필드·UI 3D 무대·진화 장면 등 모든 곳에 똑같이 적용된다.
    /// </summary>
    [CreateAssetMenu(menuName = "GhostX/Model Catalog", fileName = "MobCatalog")]
    public sealed class ModelCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string Model;
            public GameObject Prefab;
            /// <summary>glb 안 원본 텍스처 (서브 에셋)</summary>
            public List<Texture2D> Originals = new List<Texture2D>();
            /// <summary>같은 순서의 업스케일판 (03.업스케일 반입본). 없으면 null</summary>
            public List<Texture2D> Upscaled = new List<Texture2D>();
        }

        public List<Entry> Entries = new List<Entry>();
        /// <summary>반입기의 업스케일 규칙 버전 (반입기가 올리면 자동 재반입)</summary>
        public int UpscaleVersion;

        Dictionary<string, GameObject> _map;

        public GameObject Find(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            if (_map == null)
            {
                _map = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in Entries)
                    if (e != null && !string.IsNullOrEmpty(e.Model) && e.Prefab != null) _map[e.Model] = e.Prefab;
                Register();
            }
            return _map.TryGetValue(model, out var p) ? p : null;
        }

        // ------------------------------------------------------------------ 업스케일 짝 (모든 카탈로그 공용)
        static readonly Dictionary<Texture, (Texture2D hd, string model)> s_up = new Dictionary<Texture, (Texture2D, string)>();
        static readonly HashSet<Texture> s_errored = new HashSet<Texture>();

        void OnEnable() => Register();

        void Register()
        {
            foreach (var e in Entries)
            {
                if (e?.Originals == null) continue;
                for (int i = 0; i < e.Originals.Count; i++)
                {
                    var o = e.Originals[i];
                    if (o == null) continue;
                    var hd = e.Upscaled != null && i < e.Upscaled.Count ? e.Upscaled[i] : null;
                    s_up[o] = (hd, e.Model);
                }
            }
        }

        /// <summary>
        /// 원본 저해상도 텍스처 → 업스케일판. 카탈로그 모델의 텍스처인데 업스케일판이 없으면 Error 1회 후 원본 그대로 (몰래 대체 금지 규칙).
        /// 카탈로그 밖 텍스처(캐릭터 룩뎁 샘플 등)는 그대로 돌려줌.
        /// </summary>
        public static Texture HiRes(Texture original)
        {
            if (original == null || !s_up.TryGetValue(original, out var v)) return original;
            if (v.hd != null) return v.hd;
            if (s_errored.Add(original))
                Debug.LogError($"[GhostX] 모델 {v.model} 의 텍스처 {original.name} 업스케일판 없음 → 원본 저해상도로 보임. 03.업스케일 결과를 만들고 메뉴 GhostX/Client/무기 모델 반입·몹 모델 반입 다시");
            return original;
        }
    }
}
