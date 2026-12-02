using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GhostX.Rendering
{
    // =====================================================================
    // 렌더 프로파일 = 룩뎁에서 사용자가 정한 "확정값".
    // - ScriptableObject(RenderProfile) 안에 순수 데이터(RenderProfileData)를 담고,
    //   데이터는 JsonUtility 로 data/render_profile.json 에 그대로 저장/로드한다.
    // - 기본값 = 렌더 기준 §6-1 (프리셋 "원작풍+").
    // - 비교용 프리셋 "원작 재현(2010)" = 원작 레시피 (AA 없음, 실제 그림자/AO 없음).
    // - JSON 의 enum 값은 정수로 저장된다 (각 enum 주석 참고).
    // =====================================================================

    /// <summary>램프 종류. 0=원본 cartoon.bmp, 1=cartoon_dark.bmp, 2=단계(직접 지정)</summary>
    public enum RampSource { Original = 0, Dark = 1, CustomStep = 2 }

    /// <summary>램프 곱 방식. 0=원작 감마 곱(D3D9과 같은 화면), 1=선형 곱(Blender 비교 렌더와 같은 화면, 그늘이 더 밝음)</summary>
    public enum RampColorSpace { OriginalGamma = 0, Linear = 1 }

    /// <summary>톤매핑. 0=None(기준), 1=Neutral, 2=ACES</summary>
    public enum TonemapChoice { None = 0, Neutral = 1, ACES = 2 }

    /// <summary>후처리 AA. 0=없음, 1=FXAA, 2=SMAA, 3=TAA</summary>
    public enum PostAAChoice { None = 0, FXAA = 1, SMAA = 2, TAA = 3 }

    /// <summary>대상 분류 (대상별 덮어쓰기용). 0=캐릭터 1=요괴병기 2=몬스터 3=NPC 4=맵 5=이펙트</summary>
    public enum RenderTargetCategory { Character = 0, Yokai = 1, Monster = 2, Npc = 3, Map = 4, Effect = 5 }

    /// <summary>텍스처 세트. 0=원본, 1=업스케일 A, 2=업스케일 B (모델 반입 후 사용)</summary>
    public enum TextureSetChoice { Original = 0, UpscaleA = 1, UpscaleB = 2 }

    [Serializable]
    public class ToonSettings
    {
        [Tooltip("램프 종류")] public RampSource ramp = RampSource.Original;
        [Tooltip("원작 감마 곱(기준) / 선형 곱")] public RampColorSpace rampSpace = RampColorSpace.OriginalGamma;
        [Tooltip("밝음·그늘 경계 이동 (램프 U 에 더함)")] [Range(-0.5f, 0.5f)] public float rampShift = 0f;
        [Tooltip("N·L 배율 (클수록 경계가 앞당겨지고 단단해짐)")] [Range(0.25f, 4f)] public float rampScale = 1f;
        [Header("단계 램프 (ramp = CustomStep 일 때)")]
        [Range(0f, 1f)] public float stepThreshold = 0.3f;
        [Range(0f, 0.5f)] public float stepSoftness = 0.02f;
        [Range(0f, 1f)] public float stepShadow = 113f / 255f;
        [Range(0f, 1f)] public float stepLit = 253f / 255f;
        [Tooltip("그늘 색조 (흰색 = 원작 그대로)")] public Color shadowTint = Color.white;
        [Tooltip("SSAO 를 직접광(램프)에 곱하는 세기. Blender v2 = 0.55")] [Range(0f, 1f)] public float aoStrength = 0.55f;
        [Tooltip("추가 광원(점·스포트) 세기")] [Range(0f, 2f)] public float additionalLights = 1f;
    }

    [Serializable]
    public class OutlineSettings
    {
        public bool enabled = true;
        [Tooltip("두께 (px, 1080p 화면 기준. 해상도에 비례해 같은 굵기감)")] [Range(0f, 8f)] public float widthPx = 2.6f;
        public Color color = Color.black;
        [Tooltip("거리 감쇠 지수. 0=거리 무관 고정 px, 0.5=원작(sqrt), 1=월드 두께")] [Range(0f, 1f)] public float distanceFalloff = 0.5f;
        [Tooltip("이 거리(m)에서 widthPx 그대로")] [Range(1f, 50f)] public float referenceDistance = 11f;
        [Range(0f, 4f)] public float minWidthPx = 0.75f;
        [Range(1f, 16f)] public float maxWidthPx = 8f;
    }

    [Serializable]
    public class LightingSettings
    {
        [Tooltip("주광 회전 (오일러). 기본값 = 비교 렌더의 원본 광원 방향을 Unity 좌표로 옮긴 값")]
        public Vector3 mainLightEuler = new Vector3(40f, 145f, 0f);
        [Range(0f, 3f)] public float mainLightIntensity = 1f;
        public Color mainLightColor = Color.white;
        [Tooltip("환경광 색 (기준: 0 = 그늘을 띄우지 않음)")] public Color ambientColor = Color.white;
        [Range(0f, 1f)] public float ambientIntensity = 0f;
        public bool shadows = true;
        public bool softShadows = true;
        [Tooltip("1=Low 2=Medium 3=High")] [Range(1, 3)] public int softShadowQuality = 2;
        [Range(0f, 1f)] public float shadowStrength = 1f;
        [Range(5f, 150f)] public float shadowDistance = 40f;
    }

    [Serializable]
    public class PostSettings
    {
        public TonemapChoice tonemapping = TonemapChoice.None;
        [Range(-3f, 3f)] public float exposure = 0f;
        [Range(-100f, 100f)] public float saturation = 0f;
        [Range(-100f, 100f)] public float contrast = 0f;
        [Tooltip("기준 §6-1: 블룸 금지. allowBloom 이 false 면 Applier 가 항상 끈다 (L2 이펙트 확인용으로만 켬)")]
        public bool allowBloom = false;
        [Range(0f, 5f)] public float bloomIntensity = 0f;
        [Range(0f, 2f)] public float bloomThreshold = 0.9f;
        public bool ssao = true;
        [Tooltip("URP SSAO 세기")] [Range(0f, 4f)] public float ssaoIntensity = 0.6f;
        [Tooltip("URP SSAO 반경 (m). Blender v2 AO 거리 0.25")] [Range(0.05f, 2f)] public float ssaoRadius = 0.25f;
        [Range(0f, 1f)] public float vignette = 0f;
    }

    [Serializable]
    public class QualitySettingsData
    {
        [Range(0.5f, 2f)] public float renderScale = 1f;
        [Tooltip("1, 2, 4, 8")] public int msaa = 4;
        public PostAAChoice postAA = PostAAChoice.None;
        public TextureSetChoice textureSet = TextureSetChoice.UpscaleA;
        [Tooltip("256 ~ 4096")] public int shadowResolution = 2048;
        [Range(1, 4)] public int shadowCascades = 2;
    }

    [Serializable]
    public class CameraSettings
    {
        public Color background = new Color(0.53f, 0.60f, 0.66f, 1f);
        [Header("게임 시점 (원작 쿼터뷰 — 정확한 값 미확인, 조절해서 확정)")]
        [Range(10f, 90f)] public float fov = 35f;
        [Range(2f, 40f)] public float distance = 11f;
        [Range(0f, 89f)] public float pitch = 42f;
        [Range(-180f, 180f)] public float yaw = 180f;
        [Range(0f, 3f)] public float targetHeight = 1f;
    }

    /// <summary>
    /// 이펙트 크기 배율 — 사용자 결정(12-01, 피드백 #34 "딜 들어가는 이펙트 조금 키워서 볼 수 있게" · 사용자 메모 "타격 이펙트 + 스킬 이펙트도 좀 더 크게").
    /// 원작은 이펙트를 pps·ppi 크기 그대로 그림(중국판 hmzy.exe 이펙트 생성 0x41e620 · 0x52b950 에 크기 인자 없음 — 13 문서 §8) → 리메이크도 원작 크기였음.
    /// 이 값은 원작보다 키우는 그래픽 개선(룩뎁 영역). 입자 하나하나의 크기만 곱하고 위치 · 퍼짐 · 판정 범위 · 데미지는 그대로.
    /// 1 = 원작 크기. 플레이어 쪽 이펙트에만 적용(몬스터 공격 이펙트 · 캐릭터 피격 critical 은 원작 크기).
    /// </summary>
    [Serializable]
    public class EffectSizeSettings
    {
        [Tooltip("타격(히트) 이펙트 배율: 몬스터가 맞을 때 나오는 atkd_5_4 별 섬광 · 내 치명타 critical. 1 = 원작 크기")]
        [Range(0.5f, 3f)] public float hitFxScale = 1.3f;
        [Tooltip("요괴병기 스킬 이펙트 배율 (skills.csv fx, 5계열 × 남녀 전부 · 나·남 모두). 1 = 원작 크기")]
        [Range(0.5f, 3f)] public float skillFxScale = 1.3f;
        /// <summary>
        /// 사용자 결정(12-01 "기본 공격 및 스킬 궤적 = 좀 키워"): 기본 공격 휘두름 궤적 atk_&lt;계열&gt;_&lt;타&gt;_sl(점프 타 포함) · 대쉬 공격 궤적 atk_1_21_sl.
        /// 궤적은 캐릭터를 감싸는 메시라 입자 크기만 키우면 발밑 기준으로 위로 밀려 올라감 → 캐릭터 중심(루트 x·z, 골반 Bip01 높이) 기준으로
        /// 위치 · 크기 · 속도를 같이 곱해 바깥으로 비례해 커짐 (OriginalFx.ScaleAroundCaster). 요괴병기 스킬 궤적(ask_*_sl)은 skillFxScale 쪽.
        /// </summary>
        [Tooltip("기본 공격 휘두름 · 대쉬 공격 궤적 배율 (atk_*_sl, 5계열 × 남녀 · 나·남 모두, 캐릭터 중심 기준으로 커짐). 1 = 원작 크기")]
        [Range(0.5f, 3f)] public float trailFxScale = 1.3f;

        /// <summary>
        /// 몬스터가 받은 데미지 숫자 크기 배율 — 사용자 결정(12-02, GitHub #11 · 피드백 #34 정정 "딜 데미지 숫자를 크게", 시안 08-데미지_크기_시안 C안 ×1.8).
        /// 흰 기본 · 자홍 스킬 · 주황 치명타 · MISS · 내 GP 상승 (TownHud.ShowTargetNumber). 바탕값 = 16px × 1.02/1.25 = 13px → ×1.8 = 24px. 1 = 지금까지 크기
        /// </summary>
        [Tooltip("몬스터 데미지 숫자(흰·자홍·주황·MISS·GP) 크기 배율. 1 = 13px")]
        [Range(0.5f, 3f)] public float damageNumScale = 1.8f;
        /// <summary>캐릭터 체력 숫자(받은 피해 빨강 · HP 회복 초록, TownHud.ShowVitalNumber) 크기 배율 — 사용자 결정(12-02 #11): 캐릭터 수치는 그대로 → 1 (20px)</summary>
        [Tooltip("캐릭터 받은 피해(빨강) · HP 회복(초록) 숫자 크기 배율. 1 = 20px")]
        [Range(0.5f, 3f)] public float vitalNumScale = 1f;
    }

    [Serializable]
    public class TargetOverride
    {
        public RenderTargetCategory category = RenderTargetCategory.Character;
        public bool outlineEnabled = true;
        [Range(0f, 4f)] public float outlineWidthMul = 1f;
        [Range(-0.5f, 0.5f)] public float rampShift = 0f;

        public TargetOverride() { }
        public TargetOverride(RenderTargetCategory c) { category = c; }
    }

    [Serializable]
    public class RenderProfileData
    {
        public const int CurrentVersion = 1;
        public const string StandardName = "원작풍+";
        public const string Original2010Name = "원작 재현(2010)";

        public int version = CurrentVersion;
        public string presetName = StandardName;
        public string note = "렌더 기준 §6-1 (2026-11-23 확정)";

        public ToonSettings toon = new ToonSettings();
        public OutlineSettings outline = new OutlineSettings();
        public LightingSettings lighting = new LightingSettings();
        public PostSettings post = new PostSettings();
        public QualitySettingsData quality = new QualitySettingsData();
        public CameraSettings camera = new CameraSettings();
        /// <summary>이펙트 크기 배율 (사용자 결정 12-01, 피드백 #34). JSON 에 없으면 기본값 1.3</summary>
        public EffectSizeSettings effects = new EffectSizeSettings();
        public List<TargetOverride> overrides = new List<TargetOverride>();

        /// <summary>렌더 기준 §6-1 = "원작풍+" (기본값).</summary>
        public static RenderProfileData CreateStandard()
        {
            var d = new RenderProfileData();
            d.presetName = StandardName;
            d.note = "렌더 기준 §6-1: 선명도만 올림(MSAA·검은 윤곽선), 색 원본(톤매핑 None·보정 0), 원본 램프, 실제 그림자 + 약한 AO, 림·블룸·그늘 밝히기 없음";
            foreach (RenderTargetCategory c in Enum.GetValues(typeof(RenderTargetCategory)))
                d.overrides.Add(new TargetOverride(c));
            return d;
        }

        /// <summary>원작 2010 레시피 (A/B 비교용). 실제 그림자·AO·AA 없음, 윤곽선 조금 굵게.</summary>
        public static RenderProfileData CreateOriginal2010()
        {
            var d = CreateStandard();
            d.presetName = Original2010Name;
            d.note = "원작 2010 레시피: N·L→cartoon.bmp, 검은 실루엣 윤곽선(sqrt 거리), 실제 그림자 없음(원작은 원형 그림자 데칼), AO·AA 없음";
            d.toon.aoStrength = 0f;
            d.outline.widthPx = 3.0f;           // Blender 비교: 원작 0.0035 vs v2 0.0030 (v2 가 "조금 얇게")
            d.lighting.shadows = false;
            d.lighting.softShadows = false;
            d.post.ssao = false;
            d.quality.msaa = 1;
            d.quality.postAA = PostAAChoice.None;
            d.quality.textureSet = TextureSetChoice.Original;
            d.effects.hitFxScale = 1f;          // 원작 재현 = 원작 이펙트 크기 그대로
            d.effects.skillFxScale = 1f;
            d.effects.trailFxScale = 1f;
            d.effects.damageNumScale = 1f;      // 원작 재현 = 숫자 크기 배율 1
            d.effects.vitalNumScale = 1f;
            return d;
        }

        public RenderProfileData Clone() => JsonUtility.FromJson<RenderProfileData>(JsonUtility.ToJson(this));

        public string ToJson(bool pretty = true) => JsonUtility.ToJson(this, pretty);

        public static RenderProfileData FromJson(string json)
        {
            var d = CreateStandard();               // 누락 필드는 기준값 유지
            d.overrides.Clear();
            JsonUtility.FromJsonOverwrite(json, d);
            d.Sanitize();
            return d;
        }

        public static bool TryLoadFile(string path, out RenderProfileData data)
        {
            data = null;
            try
            {
                if (!File.Exists(path)) return false;
                data = FromJson(File.ReadAllText(path));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[GhostX.Rendering] 프로파일 읽기 실패: {path}\n{e.Message}");
                return false;
            }
        }

        public void SaveFile(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson(true) + "\n", new System.Text.UTF8Encoding(false));
        }

        public TargetOverride GetOverride(RenderTargetCategory c)
        {
            if (overrides == null) return null;
            for (int i = 0; i < overrides.Count; i++)
                if (overrides[i] != null && overrides[i].category == c) return overrides[i];
            return null;
        }

        public void Sanitize()
        {
            toon ??= new ToonSettings();
            outline ??= new OutlineSettings();
            lighting ??= new LightingSettings();
            post ??= new PostSettings();
            quality ??= new QualitySettingsData();
            camera ??= new CameraSettings();
            effects ??= new EffectSizeSettings();
            effects.hitFxScale = Mathf.Clamp(effects.hitFxScale, 0.5f, 3f);
            effects.skillFxScale = Mathf.Clamp(effects.skillFxScale, 0.5f, 3f);
            effects.trailFxScale = Mathf.Clamp(effects.trailFxScale, 0.5f, 3f);
            effects.damageNumScale = Mathf.Clamp(effects.damageNumScale, 0.5f, 3f);
            effects.vitalNumScale = Mathf.Clamp(effects.vitalNumScale, 0.5f, 3f);
            overrides ??= new List<TargetOverride>();
            foreach (RenderTargetCategory c in Enum.GetValues(typeof(RenderTargetCategory)))
                if (GetOverride(c) == null) overrides.Add(new TargetOverride(c));
            quality.msaa = quality.msaa >= 8 ? 8 : quality.msaa >= 4 ? 4 : quality.msaa >= 2 ? 2 : 1;
            quality.shadowResolution = Mathf.ClosestPowerOfTwo(Mathf.Clamp(quality.shadowResolution, 256, 4096));
            quality.shadowCascades = Mathf.Clamp(quality.shadowCascades, 1, 4);
            lighting.softShadowQuality = Mathf.Clamp(lighting.softShadowQuality, 1, 3);
            if (string.IsNullOrEmpty(presetName)) presetName = "이름 없음";
        }
    }

    /// <summary>
    /// 에셋 형태의 렌더 프로파일. 데이터는 <see cref="data"/>, JSON 은 data/render_profile.json.
    /// </summary>
    [CreateAssetMenu(menuName = "GhostX/Render Profile", fileName = "RenderProfile")]
    public class RenderProfile : ScriptableObject
    {
        public RenderProfileData data = RenderProfileData.CreateStandard();

        public string ToJson(bool pretty = true) => data.ToJson(pretty);

        public void LoadJson(string json) => data = RenderProfileData.FromJson(json);

        public static RenderProfile CreateRuntime(RenderProfileData d)
        {
            var p = CreateInstance<RenderProfile>();
            p.name = d.presetName;
            p.data = d;
            return p;
        }

        private void OnValidate() => data?.Sanitize();
    }

    /// <summary>원본 램프 값 (cartoon.bmp / cartoon_dark.bmp 64x1, R 채널, /255). 에셋을 못 읽을 때의 보조값.</summary>
    public static class OriginalRamps
    {
        // 02.Content/00.Blender/00.원본모델/raw/Shader/cartoon.bmp (한국판·중국판 동일 파일, SHA256 B2969025…)
        public static readonly byte[] Cartoon =
        {
            113,117,116,120,122,125,129,130,136,138,142,146,149,153,159,162,
            166,169,173,178,183,186,191,196,200,205,210,214,217,222,224,228,
            232,236,240,242,243,246,250,251,253,253,253,253,253,253,253,253,
            253,253,253,253,253,253,253,253,253,253,253,253,253,253,253,253
        };

        // 같은 폴더 cartoon_dark.bmp
        public static readonly byte[] CartoonDark =
        {
            82,87,92,98,103,106,109,112,113,116,118,119,120,120,120,120,
            120,120,120,120,122,123,125,126,128,130,132,133,136,136,139,140,
            143,143,144,146,147,148,148,149,150,150,150,150,151,151,151,151,
            151,151,151,151,151,151,151,151,151,151,151,151,151,151,151,151
        };
    }
}
