using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// NPC 모델 이름(npcs.csv model 열, 예: n00004) → 프리팹(원작 변환 glb) + 업스케일 텍스처.
    /// 메뉴 GhostX/Client/NPC 모델 반입 (Editor/NpcModelImporter.cs) 이 02.Content/00.Blender 의 변환 glb·03.업스케일 텍스처를
    /// Art/Npcs(리포 밖) 로 복사하고 이 에셋을 채운다. 근거 01.Rebuild/03.원작_동작_분석/15-NPC_제노바.md
    /// </summary>
    public sealed class NpcCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string Model;
            public GameObject Prefab;
            /// <summary>glb 안 텍스처 이름(확장자 뺀 소문자, 예: n00004_00) 과 같은 이름의 업스케일 그림</summary>
            public List<Texture2D> Upscaled = new List<Texture2D>();
        }

        public List<Entry> Entries = new List<Entry>();

        public Entry Find(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            foreach (var e in Entries)
                if (e != null && string.Equals(e.Model, model, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        /// <summary>원본 저해상도 텍스처 → 업스케일판 (_BaseMap). 없으면 Error (몰래 원본 유지 금지 규칙)</summary>
        public static void UseUpscaled(GameObject go, Entry e)
        {
            var map = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in e.Upscaled) if (t != null) map[t.name] = t;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_BaseMap")) continue;
                    var cur = m.GetTexture("_BaseMap");
                    if (cur == null) continue;
                    var key = cur.name;
                    if (key.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) key = key.Substring(0, key.Length - 4);
                    if (map.TryGetValue(key, out var hd)) { if (cur != hd) m.SetTexture("_BaseMap", hd); }
                    else Debug.LogError($"[GhostX] NPC 모델 {e.Model} 업스케일 텍스처 없음: {key} — 원본 저해상도가 보임. 메뉴 GhostX/Client/NPC 모델 반입 다시");
                }
        }
    }
}
