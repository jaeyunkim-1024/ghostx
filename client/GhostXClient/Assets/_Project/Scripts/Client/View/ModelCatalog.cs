using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 몬스터 모델 이름(monsters.csv model 열, 예: m00062) → 프리팹(원작 glb).
    /// 메뉴 GhostX/Client/몹 모델 반입 이 원작 glb 를 Art/Mobs(리포 밖) 로 복사하고 이 에셋을 채운다.
    /// 에셋이 없거나 모델이 빠져 있으면 캡슐로 대신 그린다.
    /// </summary>
    [CreateAssetMenu(menuName = "GhostX/Model Catalog", fileName = "MobCatalog")]
    public sealed class ModelCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string Model;
            public GameObject Prefab;
        }

        public List<Entry> Entries = new List<Entry>();

        Dictionary<string, GameObject> _map;

        public GameObject Find(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            if (_map == null)
            {
                _map = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in Entries)
                    if (e != null && !string.IsNullOrEmpty(e.Model) && e.Prefab != null) _map[e.Model] = e.Prefab;
            }
            return _map.TryGetValue(model, out var p) ? p : null;
        }
    }
}
