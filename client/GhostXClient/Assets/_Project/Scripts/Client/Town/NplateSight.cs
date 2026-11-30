using System;
using System.Collections.Generic;
using System.Diagnostics;
using GhostX.Client.View;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 머리 위 이름표(Lv · 이름 · HP 막대)의 가림 판정 (NPLATE, 03-몬스터_전투_UI.md §5-1).
    /// 원작(중국판 hmzy.exe, 같은 엔진): 이름표는 3D 판이고 그리는 함수 0x6d3a90 이 D3DRS_ZENABLE(7) 을 이름표 관리자 +0x2c 로 켬
    /// (판 기본 생성자 0x662330 이 +0x2c = 1) → 벽 등 앞에 있는 물체에 가려짐. 거리 조건은 그리는 함수에 없음.
    /// 리메이크 이름표는 화면 고정 크기 UI 라 깊이 판정이 없으므로, 카메라 → 이름표 자리 선분이 맵 지오메트리에 막히면 숨김(점 하나로 근사).
    /// 판정 콜라이더(불투명 맵 메시마다 자식 "이름표 시야 판정", 내장 층 2 Ignore Raycast — 이동 · 바닥(MapGround) 판정과 분리)는
    /// 맵 조립(MapAssembler.Build)에서 프리팹에 미리 붙임. 프리팹에 없으면 실행 중에 붙이고 Error 로 알림(맵 다시 조립 안내).
    /// </summary>
    public static class NplateSight
    {
        /// <summary>판정 전용 콜라이더 층 — 기본 레이(Physics.DefaultRaycastLayers)에서 빠지는 내장 층이라 다른 레이에 안 걸림</summary>
        public const int SightLayer = 2;   // "Ignore Raycast"
        public const string ColliderName = "이름표 시야 판정";
        /// <summary>다시 판정하는 간격 (프레임)</summary>
        const int RecheckFrames = 3;
        /// <summary>원작 이름 판 자리 = Bip01 Head + 0.1 (exe 0x6d3b3f). 리메이크는 지금 몸 최고점 + 0.1</summary>
        const float AnchorAboveTop = 0.1f;

        static int s_mapKey;
        static int s_mask;
        static readonly Dictionary<int, (int frame, bool ok)> s_cache = new Dictionary<int, (int, bool)>();

        public struct BuildStats { public int Made, Reused, TwoSided, Unreadable; }

        /// <summary>이름표를 보여도 되는가 (카메라에서 이름표 자리가 맵에 가려지지 않음). 맵 판정 자료가 없으면 true</summary>
        public static bool Visible(CharacterView v, Camera cam)
        {
            if (v == null || cam == null) return true;
            EnsureMap();
            if (s_mask == 0) return true;

            int id = v.GetInstanceID();
            int f = Time.frameCount;
            // 처음 보는 대상은 바로 판정, 그 뒤엔 RecheckFrames 마다 (처음 본 프레임이 제각각이라 자연히 엇갈림)
            if (s_cache.TryGetValue(id, out var c) && f >= c.frame && f - c.frame < RecheckFrames) return c.ok;

            var from = cam.transform.position;
            var to = v.transform.position + Vector3.up * (v.LiveBodyTop() + AnchorAboveTop);
            var d = to - from;
            float dist = d.magnitude;
            bool ok = dist < 0.05f || !Physics.Raycast(from, d / dist, dist - 0.05f, s_mask, QueryTriggerInteraction.Ignore);
            s_cache[id] = (f, ok);
            return ok;
        }

        /// <summary>
        /// 맵 루트 아래 불투명 메시마다 판정 콜라이더 자식을 붙임 (이미 있으면 건너뜀). 맵 조립(에디터)과 실행 중 대체가 같이 씀.
        /// 양면 재질(_Cull 0) 메시는 뒤집은 면을 더한 메시로 — 물리 레이는 뒷면을 안 맞히므로 (Physics.queriesHitBackfaces 기본 꺼짐).
        /// saveMesh: 새로 만든 양면 메시를 에셋으로 저장 (에디터 조립). null 이면 메모리에만.
        /// </summary>
        public static BuildStats AddColliders(GameObject root, Action<Mesh> saveMesh)
        {
            var st = new BuildStats();
            if (root == null) return st;
            int groundLayer = LayerMask.NameToLayer(GroundHeight.LayerName);
            var twoSided = new Dictionary<Mesh, Mesh>();
            // 꺼진 개체(원작 투명도 0 · 퀘스트 연출이 켬)도 포함 — 자식 콜라이더는 부모가 켜질 때 같이 켜짐
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || !Opaque(mr)) continue;   // 꺼진 렌더러(순백 경사로 판정 판 — 피드백 6) · 투명 판(창문·간판·그림자 데칼 스프라이트)은 가리지 않음
                if (mf.transform.Find(ColliderName) != null) continue;
                bool both = TwoSidedMat(mr);
                var own = mf.GetComponent<MeshCollider>();
                // 바닥 통메시 콜라이더(MapGround)는 앞면 판정으로 그대로 같이 씀 (양면 재질이면 뒷면 콜라이더만 더함)
                bool reuse = own != null && own.sharedMesh == mesh && mf.gameObject.layer == groundLayer;
                if (reuse) st.Reused++;
                if (reuse && !both) continue;
                if (!mesh.isReadable && !Application.isEditor) { st.Unreadable++; continue; }
                if (!reuse) AddCollider(mf.transform, mesh);
                if (both)
                {
                    // 뒷면은 따로 한 콜라이더 — 앞뒤를 한 메시에 넣으면 물리 메시 정리(중복 삼각형 제거)에서 지워질 수 있음
                    if (!twoSided.TryGetValue(mesh, out var back))
                    {
                        back = Flipped(mesh);
                        saveMesh?.Invoke(back);
                        twoSided[mesh] = back;
                    }
                    AddCollider(mf.transform, back);
                    st.TwoSided++;
                }
                st.Made++;
            }
            return st;
        }

        static void AddCollider(Transform parent, Mesh mesh)
        {
            var go = new GameObject(ColliderName);
            go.layer = SightLayer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        /// <summary>지금 맵(MapWalkArea.Current)이 바뀌었으면 판정 콜라이더 확인 (맵마다 한 번)</summary>
        static void EnsureMap()
        {
            var area = MapWalkArea.Current;
            int key = area != null ? area.GetInstanceID() : 0;
            if (key == s_mapKey) return;
            s_mapKey = key;
            s_cache.Clear();
            s_mask = 0;
            if (area == null) return;

            if (!HasBaked(area.gameObject))
            {
                // 몰래 대체하지 않음: 조립 때 붙었어야 할 판정이 프리팹에 없음 → Error 로 알리고 이번 실행만 붙임
                var sw = Stopwatch.StartNew();
                var st = AddColliders(area.gameObject, null);
                Debug.LogError($"[GhostX] 이름표 시야 판정: 맵 {area.MapId} 프리팹에 판정 콜라이더가 없음 — 'GhostX/Map/맵 일괄 조립 (여러 맵)…' 을 " +
                               $"'이미 프리팹이 있는 맵은 건너뛰기' 끄고 다시 실행하세요. 이번 실행만 {st.Made}개(양면 {st.TwoSided}) 붙임 ({sw.ElapsedMilliseconds}ms)");
                if (st.Unreadable > 0)
                    Debug.LogError($"[GhostX] 이름표 시야 판정: 맵 {area.MapId} 메시 {st.Unreadable}개가 읽기 불가(Read/Write 꺼짐)라 실행 중에 붙이지 못함 — 그 물체 너머 이름표는 가려지지 않음 (맵 다시 조립하면 해결)");
            }
            s_mask = 1 << SightLayer;
            int groundLayer = LayerMask.NameToLayer(GroundHeight.LayerName);
            if (groundLayer >= 0) s_mask |= 1 << groundLayer;
        }

        static bool HasBaked(GameObject root)
        {
            foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                if (mc.gameObject.layer == SightLayer && mc.gameObject.name == ColliderName) return true;
            return false;
        }

        static bool Opaque(MeshRenderer mr)
        {
            var mats = mr.sharedMaterials;
            if (mats == null || mats.Length == 0) return false;
            foreach (var m in mats)
                if (m == null || m.renderQueue >= 2500) return false;   // Transparent(2500) 이상 = 투명 판. 컷아웃(알파 잘라내기) 벽은 가리는 쪽으로 둠
            return true;
        }

        /// <summary>양면 재질 (GX_Toon _Cull 0 = 앞뒤 다 그림 — LookdevSampleImporter.ToToon 이 glTF doubleSided 에서 정함)</summary>
        static bool TwoSidedMat(MeshRenderer mr)
        {
            foreach (var m in mr.sharedMaterials)
                if (m != null && m.HasProperty("_Cull") && m.GetFloat("_Cull") == 0f) return true;
            return false;
        }

        /// <summary>감은 순서를 뒤집은 면만 (서브메시 전부 한 묶음, 판정 전용 — 양면 재질의 뒷면)</summary>
        static Mesh Flipped(Mesh src)
        {
            var verts = src.vertices;
            var tris = src.triangles;
            var all = new int[tris.Length];
            for (int k = 0; k + 2 < tris.Length; k += 3)
            {
                all[k] = tris[k];
                all[k + 1] = tris[k + 2];
                all[k + 2] = tris[k + 1];
            }
            var m = new Mesh { name = src.name + "_시야판정_뒷면" };
            m.indexFormat = verts.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.vertices = verts;
            m.triangles = all;
            m.RecalculateBounds();
            return m;
        }
    }
}
