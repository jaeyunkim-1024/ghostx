using System.Collections.Generic;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 캐릭터 겉모습: 성별 모델(룩뎁 샘플 glb, 없으면 캡슐) + GX_Toon 머티리얼 + 대기/달리기 애니.
    /// 위치·회전은 LocalPlayer / RemotePlayer 가 이 오브젝트(루트)에 준다.
    /// </summary>
    public sealed class CharacterView : MonoBehaviour
    {
        public long EntityId;
        public string DisplayName;
        /// <summary>이름표 위치 (머리 위)</summary>
        public float NameHeight = 2.0f;

        Animation _anim;
        MoveState _state = (MoveState)255;

        /// <summary>glb 원본 머티리얼 → GX_Toon 변환 캐시 (같은 원본이면 같은 머티리얼 공유)</summary>
        static readonly Dictionary<Material, Material> s_toonCache = new Dictionary<Material, Material>();

        public static CharacterView Create(string name, EntityInfo info, GameObject malePrefab, GameObject femalePrefab, Shader toon, Transform parent)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            var view = root.AddComponent<CharacterView>();
            view.EntityId = info.EntityId;
            view.DisplayName = info.Name;

            var prefab = info.Gender == 1 ? femalePrefab : malePrefab;
            if (prefab != null)
            {
                var model = Instantiate(prefab, root.transform);
                model.name = "Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                if (toon != null) ToToon(model, toon);
                foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
                view._anim = model.GetComponentInChildren<Animation>(true);
            }
            else
            {
                // 샘플 모델이 없는 PC: 캡슐 (Art/LookdevSamples 는 리포 밖 — 메뉴 '샘플 모델 반입·배치' 로 생성)
                var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                cap.name = "Model (캡슐)";
                Destroy(cap.GetComponent<Collider>());
                cap.transform.SetParent(root.transform, false);
                cap.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                cap.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
                if (toon != null)
                {
                    var m = new Material(toon);
                    m.SetColor("_BaseColor", info.Gender == 1 ? new Color(0.85f, 0.3f, 0.4f) : new Color(0.25f, 0.35f, 0.7f));
                    cap.GetComponent<Renderer>().sharedMaterial = m;
                }
                view.NameHeight = 2.1f;
            }
            view.SetState(info.State);
            return view;
        }

        public void SetState(MoveState s)
        {
            if (s == _state) return;
            _state = s;
            AnimClipPicker.Play(_anim, s == MoveState.Run ? AnimKind.Run : AnimKind.Idle);
        }

        /// <summary>서버 방향(0~359, 0 = +Z, 시계 방향 = Unity Y 회전)</summary>
        public static Quaternion DirToRotation(float dir) => Quaternion.Euler(0f, dir, 0f);
        public static short RotationToDir(Quaternion q) => (short)(((Mathf.RoundToInt(q.eulerAngles.y) % 360) + 360) % 360);

        static readonly string[] BaseTexProps = { "baseColorTexture", "_BaseMap", "_MainTex" };
        static readonly string[] BaseColorProps = { "baseColorFactor", "_BaseColor", "_Color" };

        /// <summary>glTFast 머티리얼 → GX_Toon (룩뎁 LookdevSampleImporter.ToToon 과 같은 규칙, 런타임판)</summary>
        static void ToToon(GameObject model, Shader toon)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var s = src[i];
                    if (s == null) continue;
                    if (s.shader == toon) { dst[i] = s; continue; }
                    if (!s_toonCache.TryGetValue(s, out var m))
                    {
                        m = new Material(toon) { name = s.name + " (GX_Toon)" };
                        foreach (var p in BaseTexProps)
                            if (s.HasProperty(p) && s.GetTexture(p) != null) { m.SetTexture("_BaseMap", s.GetTexture(p)); break; }
                        foreach (var p in BaseColorProps)
                            if (s.HasProperty(p)) { m.SetColor("_BaseColor", s.GetColor(p)); break; }
                        bool clip = s.IsKeywordEnabled("_ALPHATEST_ON") || s.renderQueue >= 2450;
                        m.SetFloat("_AlphaClip", clip ? 1f : 0f);
                        m.SetFloat("_Cutoff", s.HasProperty("alphaCutoff") ? s.GetFloat("alphaCutoff") : 0.5f);
                        if (clip) m.EnableKeyword("_ALPHATEST_ON");
                        m.SetFloat("_OutlineOn", 1f);
                        s_toonCache[s] = m;
                    }
                    dst[i] = m;
                }
                r.sharedMaterials = dst;
            }
        }
    }
}
