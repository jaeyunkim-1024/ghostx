using System;
using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Client.View.Fx;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.UI
{
    /// <summary>
    /// UI 안 3D 무대 (공용): 원작 창 안에 3D 모델을 띄우는 곳(연성 창 마스코트·결과 요괴병기, 앞으로 요괴병기 속성창·관리창 등).
    /// 화면 밖 먼 곳에 무대 하나 + 전용 카메라 → RenderTexture → UI Toolkit 요소 배경. 투명 배경이라 원작 창 그림 위에 겹쳐 보임.
    /// 그래픽 = 게임과 같은 룩뎁 (GX_Toon + 외곽선, 원작 이펙트는 OriginalFx/GX_FxAdditiveGamma), 해상도는 화면 배율 × 2 (선명하게).
    /// 쓰는 법: var s = new UiStage("이름", 원작px 크기, toon); s.Bind(요소); var go = s.Add(prefab, 위치, 높이); UiStage.Play(go, "UI_YES");
    /// 다 쓰면 Dispose (창을 없앨 때).
    /// </summary>
    public sealed class UiStage : IDisposable
    {
        static int s_count;
        /// <summary>무대들은 지도와 겹치지 않게 아주 아래 (y −20000 부터 무대마다 100m 씩)</summary>
        const float StageY = -20000f;

        public readonly Camera Cam;
        public readonly Transform Root;
        public RenderTexture Texture { get; private set; }
        readonly Shader _toon;
        readonly Vector2 _px;
        readonly List<GameObject> _owned = new List<GameObject>();

        /// <param name="pxSize">원작 창 좌표 크기(px) — 렌더 해상도는 이 × 2 (고해상도)</param>
        /// <param name="viewHeight">카메라가 보는 세로 크기(m, 정사영)</param>
        public UiStage(string name, Vector2 pxSize, Shader toon, float viewHeight = 2f)
        {
            _toon = toon;
            _px = pxSize;
            var go = new GameObject("UiStage " + name);   // 씬 물체 — 씬을 바꾸면 같이 없어짐 (창도 씬마다 새로 만듦)
            Root = go.transform;
            Root.position = new Vector3(0f, StageY - 100f * s_count++, 0f);
            var camGo = new GameObject("Cam");
            camGo.transform.SetParent(Root, false);
            camGo.transform.localPosition = new Vector3(0f, viewHeight * 0.5f, -10f);
            Cam = camGo.AddComponent<Camera>();
            Cam.orthographic = true;
            Cam.orthographicSize = viewHeight * 0.5f;
            Cam.nearClipPlane = 0.1f; Cam.farClipPlane = 30f;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = new Color(0f, 0f, 0f, 0f);   // 투명 → 창 그림 위에 겹침
            Cam.depth = -50;
            Texture = new RenderTexture(Mathf.Max(16, (int)(pxSize.x * 2)), Mathf.Max(16, (int)(pxSize.y * 2)), 24, RenderTextureFormat.ARGB32)
            { name = "UiStage " + name, antiAliasing = 4 };
            Cam.targetTexture = Texture;
            Cam.aspect = pxSize.x / Mathf.Max(1f, pxSize.y);
            // 조명은 따로 두지 않음: 방향광은 거리와 상관없이 닿으므로 씬의 주 조명(룩뎁 프로필)을 그대로 받음.
            // (무대 전용 방향광을 더하면 게임 월드 전체 밝기·URP 주 조명 선택이 바뀜)
        }

        /// <summary>UI 요소의 배경을 이 무대로</summary>
        public void Bind(VisualElement e)
        {
            if (e == null) return;
            e.style.backgroundImage = Background.FromRenderTexture(Texture);
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        }

        /// <summary>정사영 화면 x(0~1)·아래쪽 y(m) 자리에 모델을 놓고 높이 height(m) 에 맞춤. 룩뎁 툰·외곽선 적용</summary>
        public GameObject Add(GameObject prefab, float x01, float height, float yaw = 180f, float baseY = 0f, float maxWidth = 0f)
        {
            if (prefab == null) return null;
            var go = UnityEngine.Object.Instantiate(prefab, Root, false);
            go.name = prefab.name;
            if (_toon != null) CharacterView.ToToon(go, _toon);
            else Debug.LogError("[GhostX] UI 3D 무대: 툰 셰이더가 없어 원본 재질로 그림");
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Fit(go, height, maxWidth);
            float halfW = Cam.orthographicSize * Cam.aspect;
            var b = Bounds(go);
            var p = go.transform.position;
            go.transform.position = new Vector3(Root.position.x + (x01 * 2f - 1f) * halfW - (b.center.x - p.x), Root.position.y + baseY - (b.min.y - p.y), Root.position.z);
            _owned.Add(go);
            return go;
        }

        /// <summary>
        /// 이미 만든 물체(예: CharacterView 캐릭터 — 의상을 갈아입혀야 해서 프리팹 복제로는 안 됨)를 무대에 들임. 원래 크기 그대로, 발(물체 원점)을
        /// 화면 x(0~1) · 아래에서 baseY(m) 자리에 둠 (게임 캐릭터는 원점 = 발, 바인드 포즈 경계 상자로 맞추면 동작 중 자세와 어긋나서 쓰지 않음).
        /// 툰 재질은 부른 쪽이 이미 입혔다고 봄 (CharacterView.Create 가 입힘). 다 쓰면 Remove 또는 Dispose 가 지움 (상점 입어보기 — 피드백 #33)
        /// </summary>
        public void Adopt(GameObject go, float x01, float yaw = 180f, float baseY = 0f)
        {
            if (go == null) return;
            go.transform.SetParent(Root, false);
            float halfW = Cam.orthographicSize * Cam.aspect;
            go.transform.localPosition = new Vector3((x01 * 2f - 1f) * halfW, baseY, 0f);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            if (!_owned.Contains(go)) _owned.Add(go);
        }

        public void Remove(GameObject go)
        {
            if (go == null) return;
            _owned.Remove(go);
            UnityEngine.Object.Destroy(go);
        }

        static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>경계 상자를 높이 height·너비 maxWidth(0 = 제한 없음) 안에 들어가게 정규화 (거대 보스형도 칸 안에)</summary>
        static void Fit(GameObject go, float height, float maxWidth)
        {
            var b = Bounds(go);
            if (b.size.y <= 1e-4f) return;
            float k = height / b.size.y;
            float w = Mathf.Max(b.size.x, b.size.z);
            if (maxWidth > 0f && w * k > maxWidth) k = maxWidth / w;
            go.transform.localScale *= k;
        }

        /// <summary>이름이 suffix 로 끝나는 원작 클립 재생 (예 "UI_ROULETTE", "XA_YES"). 길이(초), 없으면 0 + Error 한 번</summary>
        public static float Play(GameObject go, string suffix, WrapMode wrap)
        {
            var a = go != null ? go.GetComponentInChildren<Animation>(true) : null;
            if (a == null) { if (go != null) Debug.LogError($"[GhostX] UI 3D 무대: {go.name} 에 애니메이션이 없음 ({suffix})"); return 0f; }
            foreach (AnimationState s in a)
            {
                if (!s.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                s.wrapMode = wrap;
                a.Stop();
                s.time = 0f;
                a.Play(s.name);
                return s.length;
            }
            Debug.LogError($"[GhostX] UI 3D 무대: {go.name} 에 동작 {suffix} 가 없음");
            return 0f;
        }

        /// <summary>원작 이펙트(pps)를 무대 안 모델 위치에서 (빌보드는 무대 카메라를 봄, dress 메시도 바꿔 끼움)</summary>
        public OriginalFx PlayFx(string pps, GameObject at, Vector3 offset = default)
        {
            var fx = OriginalFx.Play(pps, at != null ? at.transform : Root, offset);
            if (fx == null) { Debug.LogError($"[GhostX] UI 3D 무대: 원작 이펙트 {pps} 를 못 읽음 (반입 확인)"); return null; }
            fx.BillboardCamera = Cam;
            fx.gameObject.AddComponent<StageFxMesh>();
            return fx;
        }

        sealed class StageFxMesh : MonoBehaviour
        {
            readonly HashSet<Transform> _done = new HashSet<Transform>();
            void LateUpdate() { foreach (Transform c in transform) if (_done.Add(c)) SkillFx.SwapMesh(c); }
        }

        public bool Active { set { if (Cam != null) Cam.enabled = value; } }

        public void Dispose()
        {
            foreach (var g in _owned) if (g != null) UnityEngine.Object.Destroy(g);
            _owned.Clear();
            if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
            if (Texture != null) { Texture.Release(); UnityEngine.Object.Destroy(Texture); Texture = null; }
        }
    }
}
