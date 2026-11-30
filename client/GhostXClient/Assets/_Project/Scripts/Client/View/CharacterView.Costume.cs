using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 의상 겉모습 (2026-11-30 사용자 요청 — 의상을 입으면 모습이 바뀌게). 근거 01.Rebuild/03.원작_동작_분석/38-의상_외형.md
    /// 원작(중국판 hmzy.exe 0x412800 · 0x4129d0): 의상 = 부위 모델 "i%d.smd"(아이템 번호 % 100000) 을 그 부위 자리에 갈아 끼움, 벗으면 캐릭터 기본 부위(+0x1df8 표).
    /// 모델 이름 i&lt;성별 1·2&gt;&lt;부위&gt;&lt;번호 3자리&gt; — 부위 1 얼굴 · 2 머리(모자 · 헤어) · 3 상의 · 4 하의 · 5 장갑 · 6 신발.
    /// 리메이크 캐릭터(룩뎁 _assembled_male/female = 부위마다 001)의 메시 이름도 같은 규칙 → 이름 셋째 글자로 부위를 찾아 메시 · 재질 · 뼈를 바꿈.
    /// 부위 모델 glb 는 원작 뼈대 이름 그대로라 캐릭터 뼈대에 이름으로 다시 붙임(애니메이션은 캐릭터 것 그대로).
    /// </summary>
    public sealed partial class CharacterView
    {
        sealed class PartBase { public Mesh Mesh; public Material[] Mats; public Transform[] Bones; public Transform Root; public Bounds Bounds; public string Name; }

        readonly Dictionary<int, SkinnedMeshRenderer> _partSmr = new Dictionary<int, SkinnedMeshRenderer>();
        readonly Dictionary<int, PartBase> _partBase = new Dictionary<int, PartBase>();
        readonly Dictionary<int, string> _partNow = new Dictionary<int, string>();
        Dictionary<string, Transform> _boneByName;
        static readonly HashSet<string> s_costumeMissingLogged = new HashSet<string>();

        /// <summary>의상 아이템 번호 → 원작 부위 모델 이름 (원작 0x412800)</summary>
        public static string CostumeModel(int itemId) => "i" + (itemId % 100000);

        static int PartOf(string model) => model != null && model.Length >= 6 && model[0] == 'i' && char.IsDigit(model[2]) ? model[2] - '0' : -1;

        void IndexParts()
        {
            if (_boneByName != null) return;
            _boneByName = new Dictionary<string, Transform>();
            var model = transform.Find("Model");
            if (model == null) return;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (!_boneByName.ContainsKey(t.name)) _boneByName[t.name] = t;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                int p = PartOf(smr.name);
                if (p < 2 || p > 6 || _partSmr.ContainsKey(p)) continue;
                _partSmr[p] = smr;
                _partBase[p] = new PartBase { Mesh = smr.sharedMesh, Mats = smr.sharedMaterials, Bones = smr.bones, Root = smr.rootBone, Bounds = smr.localBounds, Name = smr.name };
            }
        }

        /// <summary>
        /// 입은 의상 아이템 번호들(머리 · 상의 · 하의 · 장갑 · 신발 — 0 은 빈 칸)로 겉모습을 맞춤. 빈 부위는 캐릭터 기본 부위.
        /// 카탈로그에 그 모델이 없으면 모델마다 한 번 Error 후 기본 부위 (몰래 다른 모델로 바꾸지 않음)
        /// </summary>
        public void SetCostumes(IEnumerable<int> itemIds, ModelCatalog catalog)
        {
            if (Kind != GhostX.Shared.Net.EntityKind.Player) return;
            IndexParts();
            if (_partSmr.Count == 0) return;
            var want = new Dictionary<int, string>();
            if (itemIds != null)
                foreach (var id in itemIds)
                {
                    if (id <= 0) continue;
                    var m = CostumeModel(id);
                    int p = PartOf(m);
                    if (p >= 2 && p <= 6) want[p] = m;
                }
            foreach (var kv in _partSmr)
            {
                int p = kv.Key; var smr = kv.Value;
                want.TryGetValue(p, out var model);
                _partNow.TryGetValue(p, out var now);
                if (model == now) continue;
                var prefab = model != null && catalog != null ? catalog.Find(model) : null;
                if (model != null && prefab == null)
                {
                    if (s_costumeMissingLogged.Add(model))
                        Debug.LogError($"[GhostX] 의상 모델 {model} 이 의상 카탈로그에 없음 → 기본 부위로 보임 (메뉴 GhostX/Client/의상 모델 반입)");
                    model = null;
                }
                if (model == null) { RestorePart(p, smr); _partNow.Remove(p); continue; }
                if (ApplyPart(p, smr, prefab, model)) _partNow[p] = model; else { RestorePart(p, smr); _partNow.Remove(p); }
            }
        }

        /// <summary>
        /// 의상 뼈 → 캐릭터 뼈 (이름). 캐릭터 뼈대에 없는 보조 뼈(여자 의상 7종 — i23016 Bone04~12 · i23028 Girl_023 등)는
        /// 의상 모델의 부모 뼈 밑 자리(로컬 위치 · 회전 · 크기) 그대로 캐릭터 뼈대에 만들어 붙임 — 부모를 따라 움직임(그 뼈만의 애니메이션은 없음)
        /// </summary>
        Transform MapBone(Transform b)
        {
            if (_boneByName.TryGetValue(b.name, out var mine)) return mine;
            if (b.parent == null) return null;
            var parent = MapBone(b.parent);
            if (parent == null) return null;
            var go = new GameObject(b.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = b.localPosition; go.transform.localRotation = b.localRotation; go.transform.localScale = b.localScale;
            _boneByName[b.name] = go.transform;
            return go.transform;
        }

        void RestorePart(int p, SkinnedMeshRenderer smr)
        {
            if (!_partBase.TryGetValue(p, out var b)) return;
            smr.sharedMesh = b.Mesh; smr.sharedMaterials = b.Mats; smr.bones = b.Bones; smr.rootBone = b.Root; smr.localBounds = b.Bounds; smr.name = b.Name;
        }

        bool ApplyPart(int p, SkinnedMeshRenderer smr, GameObject prefab, string model)
        {
            var inst = Instantiate(prefab);
            inst.SetActive(false);
            try
            {
                if (_toon != null) ToToon(inst, _toon);
                SkinnedMeshRenderer src = null;
                foreach (var s in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { src = s; break; }
                if (src == null || src.sharedMesh == null) { Debug.LogError($"[GhostX] 의상 모델 {model} 에 스킨 메시가 없음 → 기본 부위"); return false; }
                var bones = new Transform[src.bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = src.bones[i];
                    var mine = b != null ? MapBone(b) : null;
                    if (mine == null)
                    {
                        Debug.LogError($"[GhostX] 의상 모델 {model} 의 뼈 {(b != null ? b.name : "null")} 를 캐릭터 뼈대에 붙이지 못함 → 기본 부위");
                        return false;
                    }
                    bones[i] = mine;
                }
                smr.sharedMesh = src.sharedMesh;
                smr.sharedMaterials = src.sharedMaterials;
                smr.bones = bones;
                smr.rootBone = src.rootBone != null && _boneByName.TryGetValue(src.rootBone.name, out var rb) ? rb : smr.rootBone;
                smr.localBounds = src.localBounds;
                smr.updateWhenOffscreen = true;
                smr.name = model;
                return true;
            }
            finally { Destroy(inst); }
        }
    }
}
