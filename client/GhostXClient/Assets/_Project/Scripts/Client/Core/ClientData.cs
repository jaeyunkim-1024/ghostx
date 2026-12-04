using System.IO;
using GhostX.Shared.Data;
using UnityEngine;

namespace GhostX.Client
{
    /// <summary>
    /// 정적 데이터 (StreamingAssets/data/*.csv — GhostX.Shared 빌드 때 data/ 에서 복사됨).
    /// 서버와 같은 로더라 GameData.Version(dataVersion)도 같은 값 → Hello 에 실어 보냄.
    /// </summary>
    public static class ClientData
    {
        static GameData _data;

        public static GameData Data
        {
            get
            {
                if (_data != null) return _data;
                var dir = Path.Combine(Application.streamingAssetsPath, "data");
                _data = GameData.Load(name =>
                {
                    var p = Path.Combine(dir, name);
                    return File.Exists(p) ? File.ReadAllText(p) : null;
                });
                Debug.Log($"[GhostX] 정적 데이터 로드 dataVersion {_data.ShortVersion} ({dir})");
                return _data;
            }
        }

        /// <summary>요괴병기 이름 (원작 이름). 캐릭터에는 계열을 붙여 보이지 않는다 — 한 사람이 여러 계열 병기를 가짐</summary>
        public static string WeaponName(int itemId) =>
            itemId != 0 && Data.Items.TryGetValue(itemId, out var it) ? it.Name : "맨손";

        public static string FamilyName(int familyId) =>
            Data.Families.TryGetValue(familyId, out var f) ? f.Name : "-";

        /// <summary>
        /// 이동 속도 m/s = 기본 × 계열 배율. 탑승(계열 4) 합체 중이면 기본 × 1.6 (#59, 원작 0x421dad — Shared MountRules, 서버 이동 검사와 같은 값)
        /// </summary>
        public static float MoveSpeed(int familyId, bool armed = false)
        {
            var mul = Data.Families.TryGetValue(familyId, out var f) ? f.MoveMul : 1f;
            return GhostX.Shared.Rules.MountRules.RunSpeed(Data.Player.MoveSpeed * mul, Data.Player.MoveSpeed, familyId, armed);
        }

        /// <summary>대쉬 이동 속도 m/s = 평소 속도 × 2, 탑승 합체 중이면 기본 × 2 (1.6 배 없음 — 원작 0x421e70, Shared MountRules.DashSpeed · 서버 이동 검사와 같은 값)</summary>
        public static float DashSpeed(int familyId, bool armed)
        {
            var mul = Data.Families.TryGetValue(familyId, out var f) ? f.MoveMul : 1f;
            return GhostX.Shared.Rules.MountRules.DashSpeed(Data.Player.MoveSpeed * mul, Data.Player.MoveSpeed, familyId, armed);
        }
    }
}
