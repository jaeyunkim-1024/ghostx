using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.View.Fx
{
    /// <summary>
    /// 원작 스킬 이펙트 (FIX-D). skills.csv fx = 원작 effect/&lt;fx&gt;.pps (이름 규칙 ask_&lt;계열&gt;_&lt;스킬번호&gt;_sl — 중국판 list_skillinfo.xml eff2 "ask_1_8_1_sl" 와 같은 규칙).
    /// 재생은 공용 원작 이펙트 플레이어 OriginalFx 를 쓰고, 스킬에만 필요한 것을 여기서 정함:
    ///  1) 시전자 방향: 원작 pps·ppi 좌표는 시전자 기준(앞 = 원작 −z → 게임 +z). OriginalFx.Facing 에 시전할 때 방향을 넣으면
    ///     입자가 나올 때 그 방향으로 놓임 (원작 emit local / proc global). 2026-11-27 전에는 LateUpdate 에서 이미 놓인 입자를
    ///     매 프레임 다시 돌려서 빌보드 판이 옆을 보고(안 보임) 내딛는 동안 입자가 밀려났음
    ///  2) dress 메시: 원작 메시(glb/effect → Resources/GhostXFx/mesh) — OriginalFx 가 입자를 만들 때 직접 끼움(OriginalFx.DressMesh,
    ///     cylinder 변형 포함). SwapMesh 는 같은 메시를 다시 확인만 함 (UiStage 이펙트가 부름)
    ///  3) 첫 스킬 이펙트 확인 로그 (Console 한 번): 입자 수·실제로 화면에 그려졌는지 — 안 됐으면 Error
    /// 무엇을·언제·어디에 = 원작 데이터, 그리는 품질(셰이더·후처리)은 프로젝트 렌더 기준.
    /// </summary>
    public static class SkillFx
    {
        static readonly Dictionary<string, string> s_dress = new Dictionary<string, string>();
        static readonly HashSet<string> s_failed = new HashSet<string>();
        static bool s_firstLogged;

        /// <summary>시전자 방향으로 원작 이펙트 재생 (스킬·기본 공격 휘두름·몬스터 공격 공용). 실패하면 null (Error 는 OriginalFx 가 이름별 1회)</summary>
        public static OriginalFx Play(string fx, Transform caster)
        {
            if (string.IsNullOrEmpty(fx) || caster == null) return null;
            var ofx = OriginalFx.Play(fx.ToLowerInvariant(), caster);
            if (ofx == null) return null;
            ofx.Facing = Quaternion.Euler(0f, caster.eulerAngles.y, 0f);   // 시전할 때 방향 고정 (원작: 파동은 쏜 방향으로)
            return ofx;
        }

        /// <summary>요괴병기 스킬 이펙트 (skills.csv fx). 재생 실패는 스킬별로 Error 1회, 첫 성공 재생은 확인 로그 1회</summary>
        public static void PlaySkill(string fx, Transform caster, string skillName)
        {
            var ofx = Play(fx, caster);
            if (ofx == null)
            {
                if (s_failed.Add(fx ?? "")) Debug.LogError($"[GhostX] 스킬 이펙트 재생 실패: {skillName} ({fx}) → 이 스킬은 이펙트 없이 나감. 메뉴 GhostX/Client/원작 스킬 이펙트 반입 · 스킬 이펙트 전수 검사");
                return;
            }
            // 사용자 결정(12-01, 피드백 #34 "스킬 이펙트도 좀 더 크게"): 원작 크기 × 스킬 이펙트 배율 (룩뎁 프로필 effects.skillFxScale, 기본 1.3).
            // 요괴병기 스킬은 모두 여기(TownController.PlaySkillVisual — 나 · 남, 5계열 × 남녀, 동작 없는 특수 연출 포함)를 지남.
            // 스킬 휘두름 궤적(ask_*_sl 안의 궤적 메시)도 이 배율로 같이 커짐 (입자 크기만 — 위치 · 퍼짐 그대로, 12-01 결정 유지).
            // 몬스터 공격 이펙트(HitFx.MonsterAttack)는 SkillFx.Play 를 직접 불러 원작 크기 그대로. 기본 공격 휘두름 · 대쉬 궤적(atk_*_sl)은
            // SkillFx.Play 뒤 HitFx.ScaleTrail 로 trailFxScale (사용자 결정 12-01 "기본 공격 및 스킬 궤적 = 좀 키워")
            // 플레이어 쪽만 (skills.csv user=monster 스킬이 나중에 fx 를 가져도 몬스터 이펙트는 원작 크기)
            var cv = caster.GetComponent<CharacterView>();
            if (cv == null || cv.Kind == GhostX.Shared.Net.EntityKind.Player) ofx.SizeScale = OriginalFx.SkillSizeScale;
            if (s_firstLogged) return;
            s_firstLogged = true;
            ofx.gameObject.AddComponent<FirstSkillLog>().Name = $"{skillName} ({fx})";
        }

        /// <summary>입자의 dress 가 원작 메시면 그 메시인지 확인·끼움 (sprite… 는 사각판 그대로)</summary>
        internal static void SwapMesh(Transform c)
        {
            var mf = c.GetComponent<MeshFilter>();
            if (mf == null) return;
            var mesh = OriginalFx.DressMesh(DressOf(c.name));
            if (mesh != null && mf.sharedMesh != mesh) mf.sharedMesh = mesh;
        }

        static string DressOf(string ppi)
        {
            if (s_dress.TryGetValue(ppi, out var d)) return d;
            var e = OriginalFx.LoadEmitter(ppi);
            d = e != null ? e.Dress : null;
            s_dress[ppi] = d;
            return d;
        }

        /// <summary>첫 스킬 이펙트: 마지막 key 가 나오고 잠시 뒤(또는 이펙트가 끝날 때) 입자 수·화면에 그려진 프레임 수를 한 번 남김</summary>
        sealed class FirstSkillLog : MonoBehaviour
        {
            public string Name;
            float _t;
            bool _done;
            OriginalFx _fx;

            void Update()
            {
                if (_fx == null) _fx = GetComponent<OriginalFx>();
                _t += Time.deltaTime;
                if (_fx != null && _t >= _fx.LastKeyStart + 0.4f) { Report(); Destroy(this); }
            }

            void OnDestroy() => Report();   // 이펙트가 먼저 끝나면 그때 남김

            void Report()
            {
                if (_done) return;
                _done = true;
                int n = _fx != null ? _fx.SpawnCount : 0, v = _fx != null ? _fx.VisibleFrames : 0;
                if (n == 0)
                    Debug.LogError($"[GhostX] 스킬 이펙트 확인: {Name} 입자를 하나도 못 만듦 → 그림·스크립트 반입 확인 (메뉴 GhostX/Client/원작 스킬 이펙트 반입 · 스킬 이펙트 전수 검사)");
                else if (v == 0)
                    Debug.LogError($"[GhostX] 스킬 이펙트 확인: {Name} 입자 {n}개를 만들었지만 카메라에 한 번도 안 그려짐 (위치 {transform.position}) → 카메라 밖이거나 렌더러가 꺼짐");
                else
                    Debug.Log($"[GhostX] 스킬 이펙트 확인: 첫 스킬 {Name} 입자 {n}개 생성 · 화면에 그려진 입자 프레임 {v} · 맵 판보다 뒤에 그림(정렬 {OriginalFx.SortingOrder})");
            }
        }
    }
}
