using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 요괴병기 계열 → 손에 드는 원작 무기 모델과 붙이는 방법.
    /// 근거: 02.Content/00.Blender/02-무기_부착_분석.md (중국판 list_armsinfo.xml 의 bone·pos·scale, 회전 보정 없음).
    /// MVP 무기 아이템(21{계열}{티어})은 원작 무기와 1:1 이 아니라서 계열마다 대표 원작 무기 하나를 쓴다 (임시):
    /// 세검 xa10001 · 이도 xa20001 + 왼손 xb20001 · 대검 xa30001 · 탑승 xa40001(뼈에 안 붙임, 캐릭터와 같은 원점) · 너클 xa50001.
    /// 모델은 메뉴 GhostX/Client/무기 모델 반입 이 Art/Weapons(리포 밖) 로 가져온다. 없으면 무기를 그리지 않는다.
    /// </summary>
    public static class WeaponLook
    {
        public sealed class Part
        {
            public string Model;
            /// <summary>캐릭터 뼈 이름 (빈 값 = 캐릭터 원점, 탑승)</summary>
            public string Bone;
            public Vector3 Pos;
            public Vector3 Scale = Vector3.one;
        }

        static readonly Dictionary<int, Part[]> s_byFamily = new Dictionary<int, Part[]>
        {
            { 1, new[] { new Part { Model = "xa10001", Bone = "Bip01 R Finger1", Pos = new Vector3(0f, 0f, 0.02f), Scale = new Vector3(0.8f, 0.9f, 0.8f) } } },
            { 2, new[]
                {
                    new Part { Model = "xa20001", Bone = "Bip01 R Finger1", Pos = new Vector3(0.02f, 0f, 0f), Scale = new Vector3(1.0f, 1.5f, 0.5f) },
                    new Part { Model = "xb20001", Bone = "Bip01 L Finger1", Pos = new Vector3(0.02f, 0f, 0f), Scale = new Vector3(0.5f, 1.5f, 0.5f) },
                }
            },
            { 3, new[] { new Part { Model = "xa30001", Bone = "Bip01 R Finger1", Pos = new Vector3(0.02f, 0f, 0f), Scale = new Vector3(1.0f, 1.0f, 1.3f) } } },
            { 4, new[] { new Part { Model = "xa40001", Bone = "", Pos = Vector3.zero, Scale = Vector3.one } } },
            { 5, new[] { new Part { Model = "xa50001", Bone = "Bip01 R Hand", Pos = new Vector3(0.05f, 0f, -0.03f), Scale = new Vector3(1.5f, 1.5f, 1.0f) } } },
        };

        public static IReadOnlyList<Part> For(int familyId) =>
            s_byFamily.TryGetValue(familyId, out var p) ? p : System.Array.Empty<Part>();

        /// <summary>반입 메뉴가 가져올 모델 목록</summary>
        public static IEnumerable<string> AllModels()
        {
            foreach (var kv in s_byFamily) foreach (var p in kv.Value) yield return p.Model;
        }
    }
}
