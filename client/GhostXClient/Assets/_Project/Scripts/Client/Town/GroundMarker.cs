using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 바닥 표시: 선택 대상 아래 노란 원, 보스 범위 공격 예고 빨간 원 (설계 §6-3 "1.5초 전 바닥 표시").
    /// GX_Toon 단색 얇은 원판 (윤곽선 끔). 예고 원은 시간이 지날수록 안쪽이 차오르고 끝나면 사라진다.
    /// </summary>
    public sealed class GroundMarker : MonoBehaviour
    {
        Transform _follow;
        Transform _fill;
        float _life, _age;
        float _radius;

        static GameObject Disc(Shader toon, Color color, string name, Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            if (parent != null) go.transform.SetParent(parent, false);
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (toon != null)
            {
                var m = new Material(toon);
                m.SetColor("_BaseColor", color);
                m.SetFloat("_OutlineOn", 0f);
                m.SetFloat("_ReceiveShadows", 0f);
                r.sharedMaterial = m;
            }
            return go;
        }

        /// <summary>대상을 따라다니는 선택 원</summary>
        public static GroundMarker Selection(Shader toon)
        {
            var go = Disc(toon, new Color(1f, 0.85f, 0.2f), "Target Ring (선택)", null);
            var gm = go.AddComponent<GroundMarker>();
            go.SetActive(false);
            return gm;
        }

        public void Follow(Transform t, float radius)
        {
            _follow = t;
            _radius = radius;
            gameObject.SetActive(t != null);
            transform.localScale = new Vector3(radius * 2.4f, 0.01f, radius * 2.4f);
        }

        /// <summary>범위 공격 예고 (delay 초 뒤 사라짐)</summary>
        public static GroundMarker Warning(Shader toon, Vector3 center, float radius, float delay)
        {
            var go = Disc(toon, new Color(0.45f, 0.05f, 0.05f), "Skill Warning (범위 예고)", null);
            go.transform.position = center + Vector3.up * 0.03f;
            go.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            var gm = go.AddComponent<GroundMarker>();
            gm._life = Mathf.Max(0.2f, delay);
            var fill = Disc(toon, new Color(0.95f, 0.15f, 0.1f), "Fill", go.transform);
            fill.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            fill.transform.localScale = new Vector3(0.01f, 1f, 0.01f);
            gm._fill = fill.transform;
            return gm;
        }

        void LateUpdate()
        {
            if (_follow != null)
            {
                var p = _follow.position;
                transform.position = new Vector3(p.x, p.y + 0.03f, p.z);
                return;
            }
            if (_life > 0f)
            {
                _age += Time.deltaTime;
                var t = Mathf.Clamp01(_age / _life);
                if (_fill != null) _fill.localScale = new Vector3(t, 1f, t);
                if (_age >= _life + 0.15f) Destroy(gameObject);
            }
        }
    }
}
