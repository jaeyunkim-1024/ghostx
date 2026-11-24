using System.Collections.Generic;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 바닥에 떨어진 아이템 하나 (S2C_DropSpawn). 원작 드롭 모델 대응을 찾지 못해 종류 색의 작은 상자가 돌며 떠 있다 (임시).
    /// 소유(막타 파티) 시간이 남아 있고 내 것이 아니면 어둡게. 클릭(트리거 콜라이더) 또는 Z 키로 줍기 — 판정은 서버.
    /// </summary>
    public sealed class DropView : MonoBehaviour
    {
        public long DropId;
        public int ItemId;
        public int Count;
        public string Label = "";
        readonly HashSet<long> _owners = new HashSet<long>();
        float _ownUntil;
        Renderer _box;
        Color _color;
        float _baseY;
        bool _shownLocked = true;

        public static DropView Create(DropInfo d, Shader toon, Transform parent)
        {
            var go = new GameObject($"Drop {d.DropId}");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<DropView>();
            v.DropId = d.DropId; v.ItemId = d.ItemId; v.Count = d.Count;
            foreach (var o in d.OwnerIds) v._owners.Add(o);
            v._ownUntil = d.OwnMsLeft > 0 ? Time.time + d.OwnMsLeft / 1000f : 0f;

            ClientData.Data.Items.TryGetValue(d.ItemId, out var def);
            v.Label = def != null ? (d.Count > 1 ? $"{def.Name} ×{d.Count}" : def.Name) : $"아이템 {d.ItemId}";
            v._color = InventoryPanel.TypeColor(def, d.ItemId);

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Box";
            Destroy(cube.GetComponent<Collider>());
            cube.transform.SetParent(go.transform, false);
            cube.transform.localScale = Vector3.one * 0.32f;
            v._box = cube.GetComponent<Renderer>();
            if (toon != null)
            {
                var m = new Material(toon);
                m.SetColor("_BaseColor", Color.Lerp(v._color, Color.white, 0.25f));
                v._box.sharedMaterial = m;
            }

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(0.9f, 0.9f, 0.9f);
            col.center = new Vector3(0f, 0.45f, 0f);

            v._baseY = GroundHeight.Sample(d.X, d.Z, 0f);
            go.transform.position = new Vector3(d.X, v._baseY, d.Z);
            return v;
        }

        /// <summary>지금 내가 주울 수 있는지 (소유 시간이 지났거나 내가 소유자)</summary>
        public bool CanTake(long me) => _owners.Count == 0 || Time.time >= _ownUntil || _owners.Contains(me);

        /// <summary>이름표 색이 바뀌어야 하면 true (잠김 ↔ 풀림)</summary>
        public bool LockChanged(long me, out bool locked)
        {
            locked = !CanTake(me);
            if (locked == _shownLocked) return false;
            _shownLocked = locked;
            return true;
        }

        void Update()
        {
            if (_box == null) return;
            var t = _box.transform;
            t.localRotation = Quaternion.Euler(20f, Time.time * 90f % 360f, 20f);
            t.localPosition = new Vector3(0f, 0.35f + Mathf.Sin(Time.time * 3f + DropId) * 0.06f, 0f);
        }
    }
}
