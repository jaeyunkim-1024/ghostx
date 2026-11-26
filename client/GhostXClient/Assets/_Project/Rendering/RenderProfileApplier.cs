using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GhostX.Rendering
{
    /// <summary>
    /// 렌더 프로파일을 실제 화면에 적용한다. 게임 씬과 룩뎁 씬이 같은 코드를 쓴다.
    /// 적용 대상: 셰이더 전역값(_GX_*), 주광(Directional Light), URP Volume(톤매핑 None·색 보정·블룸 끔·비네트),
    ///           URP 에셋 품질(렌더 스케일·MSAA·그림자 거리/해상도/캐스케이드), SSAO 세기, 카메라(AA·배경·FOV), 대상별 덮어쓰기.
    /// 시작 시 StreamingAssets/data/render_profile.json 이 있으면 그 값을 쓴다 (없으면 profileAsset, 그것도 없으면 기준값).
    /// 에디터(플레이 아님)에서는 셰이더 전역값만 넣는다 (에셋·씬을 바꾸지 않음).
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(-100)]
    public class RenderProfileApplier : MonoBehaviour
    {
        public const string StreamingJsonRelativePath = "data/render_profile.json";

        [Header("프로파일")]
        [Tooltip("JSON 이 없을 때 쓰는 프로파일 에셋 (없으면 기준값 원작풍+)")]
        public RenderProfile profileAsset;
        [Tooltip("시작 시 StreamingAssets/data/render_profile.json 을 읽는다")]
        public bool loadJsonOnStart = true;

        [Header("적용 대상 (비우면 자동으로 찾음)")]
        public Light mainLight;
        public Camera targetCamera;
        [Tooltip("전역 Volume. 플레이 중에는 런타임 프로파일을 새로 만들어 넣는다")]
        public Volume volume;
        public bool applyCamera = true;
        public bool applyQuality = true;

        [Header("원본 램프 (Rendering/Ramps, 읽기 가능 상태로 임포트됨). 비우면 내장 값 사용")]
        public Texture2D rampOriginal;
        public Texture2D rampDark;

        public RenderProfileData Current { get; private set; }
        public static RenderProfileApplier Instance { get; private set; }

        /// <summary>프로파일이 적용될 때마다 호출 (텍스처 세트 전환 등 나중에 붙일 곳)</summary>
        public static event Action<RenderProfileData> Applied;

        private VolumeProfile _runtimeVolumeProfile;

        // ---------------- 수명 ----------------

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                Instance = this;
                return; // Awake/Start 에서 처리
            }
            Current ??= ResolveInitialData(false);
            ApplyShaderGlobals(Current, this);
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            Instance = this;
            Current = ResolveInitialData(loadJsonOnStart);
            Apply(Current);
        }

        private void OnDisable()
        {
            if (Instance == this) Instance = null;
#if UNITY_EDITOR
            if (Application.isPlaying) AssetStateBackup.Restore();
#endif
        }

        private void OnDestroy()
        {
            if (_runtimeVolumeProfile != null) DestroyImmediate(_runtimeVolumeProfile);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying || !isActiveAndEnabled) return;
            Current = ResolveInitialData(false);
            ApplyShaderGlobals(Current, this);
        }
#endif

        private RenderProfileData ResolveInitialData(bool tryJson)
        {
            if (tryJson)
            {
                var path = Path.Combine(Application.streamingAssetsPath, StreamingJsonRelativePath);
                if (RenderProfileData.TryLoadFile(path, out var fromJson))
                {
                    Debug.Log($"[GhostX.Rendering] 프로파일 로드: {path} ({fromJson.presetName})");
                    return fromJson;
                }
            }
            if (profileAsset != null && profileAsset.data != null) return profileAsset.data.Clone();
            return RenderProfileData.CreateStandard();
        }

        // ---------------- 공개 API ----------------

        /// <summary>프로파일 전체 적용 (플레이 중).</summary>
        public void Apply(RenderProfileData d)
        {
            if (d == null) return;
            d.Sanitize();
            Current = d;
            ResolveSceneRefs();

            ApplyShaderGlobals(d, this);
            ApplyLight(d, mainLight);
            ApplyTargets(d);
            ApplyAmbient(d);

            if (Application.isPlaying)
            {
                if (volume != null)
                {
                    if (_runtimeVolumeProfile == null)
                    {
                        _runtimeVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                        _runtimeVolumeProfile.name = "GX_RuntimeVolumeProfile";
                        _runtimeVolumeProfile.hideFlags = HideFlags.DontSave;
                    }
                    ApplyVolumeProfile(d, _runtimeVolumeProfile);
                    volume.sharedProfile = _runtimeVolumeProfile;
                    volume.isGlobal = true;
                    if (volume.priority < 100f) volume.priority = 100f;
                }
                if (applyQuality) ApplyPipelineQuality(d, d.post.ssao);
                if (applyCamera) ApplyCamera(d, targetCamera);
            }
            Applied?.Invoke(d);
        }

        /// <summary>현재 프로파일 다시 적용.</summary>
        public void Reapply() => Apply(Current ?? RenderProfileData.CreateStandard());

        /// <summary>A/B 분할 화면용: 카메라 하나를 그리기 직전에 그 카메라의 프로파일 값으로 바꿔 끼운다 (에셋 수준 값 제외).</summary>
        public void ApplyCameraScoped(RenderProfileData d, Camera cam)
        {
            if (d == null) return;
            ResolveSceneRefs();
            ApplyShaderGlobals(d, this);
            ApplyLight(d, mainLight);
            ApplyTargets(d);
            if (cam != null) ApplyCamera(d, cam, setFov: false);
        }

        public void ResolveSceneRefs()
        {
            if (mainLight == null)
            {
                mainLight = RenderSettings.sun;
                if (mainLight == null)
                {
                    foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                        if (l.type == LightType.Directional) { mainLight = l; break; }
                }
            }
            if (targetCamera == null) targetCamera = Camera.main;
            if (volume == null) volume = GetComponent<Volume>();
        }

        // ---------------- 셰이더 전역값 ----------------

        private static readonly int k_Ready = Shader.PropertyToID("_GX_Ready");
        private static readonly int k_RampTex = Shader.PropertyToID("_GX_RampTex");
        private static readonly int k_RampParams = Shader.PropertyToID("_GX_RampParams");
        private static readonly int k_StepParams = Shader.PropertyToID("_GX_StepParams");
        private static readonly int k_ShadowTint = Shader.PropertyToID("_GX_ShadowTint");
        private static readonly int k_Ambient = Shader.PropertyToID("_GX_AmbientColor");
        private static readonly int k_LightParams = Shader.PropertyToID("_GX_LightParams");
        private static readonly int k_OutlineColor = Shader.PropertyToID("_GX_OutlineColor");
        private static readonly int k_OutlineParams = Shader.PropertyToID("_GX_OutlineParams");
        private static readonly int k_OutlineClamp = Shader.PropertyToID("_GX_OutlineClamp");

        public static void ApplyShaderGlobals(RenderProfileData d, RenderProfileApplier owner = null)
        {
            if (d == null) return;
            var t = d.toon; var o = d.outline; var l = d.lighting;

            Shader.SetGlobalFloat(k_Ready, 1f);
            Shader.SetGlobalTexture(k_RampTex, GetRampTexture(t.ramp, owner));
            Shader.SetGlobalVector(k_RampParams, new Vector4(
                t.ramp == RampSource.CustomStep ? 1f : 0f,
                t.rampSpace == RampColorSpace.OriginalGamma ? 1f : 0f,
                t.rampShift, t.rampScale));
            Shader.SetGlobalVector(k_StepParams, new Vector4(t.stepThreshold, t.stepSoftness, t.stepShadow, t.stepLit));
            Shader.SetGlobalColor(k_ShadowTint, t.shadowTint);
            Color amb = l.ambientColor.linear * l.ambientIntensity;
            Shader.SetGlobalVector(k_Ambient, new Vector4(amb.r, amb.g, amb.b, 0f));
            Shader.SetGlobalVector(k_LightParams, new Vector4(d.post.ssao ? t.aoStrength : 0f, t.additionalLights, 0f, 0f));
            Shader.SetGlobalColor(k_OutlineColor, o.color);
            Shader.SetGlobalVector(k_OutlineParams, new Vector4(o.enabled ? 1f : 0f, o.widthPx, o.distanceFalloff, o.referenceDistance));
            // z = 룩뎁 기준 카메라(게임 시점 fov)의 1/tan(fov/2). 셰이더가 '화면에 보이는 크기' 비율로 선 굵기를 맞춤 → 게임 카메라 화각·거리가 달라도
            // 룩뎁에서 맞춘 캐릭터 대비 선 굵기가 유지됨 (2026-11-25, 원작 카메라 58°·4.9m 적용 후 선이 두꺼워진 문제)
            float refProj = 1f / Mathf.Tan(Mathf.Clamp(d.camera.fov, 1f, 179f) * 0.5f * Mathf.Deg2Rad);
            Shader.SetGlobalVector(k_OutlineClamp, new Vector4(o.minWidthPx, Mathf.Max(o.minWidthPx, o.maxWidthPx), refProj, 0f));
            // 텍스처 품질 (Unity 쪽 개선): 비스듬한 면·바닥이 뭉개지지 않게 이방성 필터를 모든 텍스처에 (glb 런타임 텍스처 포함)
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            Texture.SetGlobalAnisotropicFilteringLimits(8, 16);
        }

        // ---------------- 램프 텍스처 ----------------

        private static Texture2D s_RampOriginal, s_RampDark;

        /// <summary>선형(raw) 64x1 램프. 에셋이 읽기 가능하면 그 R 채널, 아니면 내장 원본 값.</summary>
        public static Texture2D GetRampTexture(RampSource src, RenderProfileApplier owner = null)
        {
            bool dark = src == RampSource.Dark;
            Texture2D cached = dark ? s_RampDark : s_RampOriginal;
            if (cached != null) return cached;

            Texture2D srcAsset = owner != null ? (dark ? owner.rampDark : owner.rampOriginal) : null;
            byte[] values = dark ? OriginalRamps.CartoonDark : OriginalRamps.Cartoon;
            if (srcAsset != null && srcAsset.isReadable)
            {
                try
                {
                    var px = srcAsset.GetPixels32();
                    int w = srcAsset.width;
                    if (px.Length >= w && w > 0)
                    {
                        values = new byte[w];
                        for (int i = 0; i < w; i++) values[i] = px[i].r;
                    }
                }
                catch (Exception) { /* 내장 값 사용 */ }
            }

            var tex = new Texture2D(values.Length, 1, TextureFormat.RGBA32, false, true)
            {
                name = dark ? "GX_Ramp_cartoon_dark (runtime)" : "GX_Ramp_cartoon (runtime)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            var cols = new Color32[values.Length];
            for (int i = 0; i < values.Length; i++) cols[i] = new Color32(values[i], values[i], values[i], 255);
            tex.SetPixels32(cols);
            tex.Apply(false, false);
            if (dark) s_RampDark = tex; else s_RampOriginal = tex;
            return tex;
        }

        /// <summary>램프 캐시 비우기 (램프 에셋을 바꿨을 때).</summary>
        public static void ClearRampCache()
        {
            if (s_RampOriginal != null) DestroyImmediate(s_RampOriginal);
            if (s_RampDark != null) DestroyImmediate(s_RampDark);
            s_RampOriginal = s_RampDark = null;
        }

        // ---------------- 그림자 기술 품질 (룩뎁 값 아님) ----------------

        /// <summary>법선 바이어스: 그림자를 만드는 메시를 법선 반대로 깎아 내는 양(텍셀 단위). 크면 다리·팔 그림자가 가늘어짐 (사용자: "그림자가 너무 가늘어")</summary>
        public const float ShadowNormalBias = 0.25f;
        /// <summary>깊이 바이어스(텍셀 단위). 크면 그림자가 발에서 떨어져 뜸(피터 패닝) — 줄무늬(acne)가 안 생기는 선에서 작게</summary>
        public const float ShadowDepthBias = 0.1f;
        /// <summary>그림자 2단계일 때 첫 단계가 덮는 비율. 게임 카메라가 캐릭터 뒤 4.9m 라 첫 단계를 좁혀(40m×0.25=10m → 0.15=6m) 캐릭터 둘레 해상도를 약 1.7배로</summary>
        public const float Cascade2Split = 0.15f;

        /// <summary>
        /// 룩뎁 값(광원 방향·그림자 농도·거리·해상도·단계 수)은 그대로 두고, 바이어스·단계 나눔 같은 기술 품질만 맞춘다.
        /// (그래픽 = 사용자 룩뎁 원칙: render_profile.json 은 건드리지 않음)
        /// </summary>
        public static void ApplyShadowQuality(UniversalRenderPipelineAsset asset)
        {
            if (asset == null) return;
            asset.shadowNormalBias = ShadowNormalBias;
            asset.shadowDepthBias = ShadowDepthBias;
            if (asset.shadowCascadeCount == 2) asset.cascade2Split = Cascade2Split;
        }

        // ---------------- 조명 ----------------

        public static void ApplyLight(RenderProfileData d, Light light)
        {
            if (light == null || d == null) return;
            var l = d.lighting;
            light.transform.rotation = Quaternion.Euler(l.mainLightEuler);
            light.intensity = l.mainLightIntensity;
            light.color = l.mainLightColor;
            light.shadows = !l.shadows ? LightShadows.None : (l.softShadows ? LightShadows.Soft : LightShadows.Hard);
            light.shadowStrength = l.shadowStrength;
            var add = light.GetUniversalAdditionalLightData();
            if (add != null) add.softShadowQuality = (SoftShadowQuality)Mathf.Clamp(l.softShadowQuality, 1, 3);
        }

        public static void ApplyAmbient(RenderProfileData d)
        {
            if (!Application.isPlaying) return;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = d.lighting.ambientColor * d.lighting.ambientIntensity;
        }

        public static void ApplyTargets(RenderProfileData d)
        {
            var all = GXRenderTarget.All;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null) all[i].Apply(d.GetOverride(all[i].category));
        }

        // ---------------- 후처리 (Volume) ----------------

        public static void ApplyVolumeProfile(RenderProfileData d, VolumeProfile vp)
        {
            if (vp == null || d == null) return;
            var p = d.post;

            var tm = GetOrAdd<Tonemapping>(vp);
            tm.active = true;
            tm.mode.Override(p.tonemapping == TonemapChoice.ACES ? TonemappingMode.ACES
                : p.tonemapping == TonemapChoice.Neutral ? TonemappingMode.Neutral : TonemappingMode.None);

            var ca = GetOrAdd<ColorAdjustments>(vp);
            ca.active = true;
            ca.postExposure.Override(p.exposure);
            ca.saturation.Override(p.saturation);
            ca.contrast.Override(p.contrast);
            ca.hueShift.Override(0f);
            ca.colorFilter.Override(Color.white);

            // 기준 §6-1: 블룸 금지. allowBloom 이 아니면 세기 0 으로 강제 (에셋 기본 Volume 의 블룸도 덮어씀)
            var bl = GetOrAdd<Bloom>(vp);
            bl.active = true;
            bool bloomOn = p.allowBloom && p.bloomIntensity > 0f;
            bl.intensity.Override(bloomOn ? p.bloomIntensity : 0f);
            bl.threshold.Override(p.bloomThreshold);

            var vg = GetOrAdd<Vignette>(vp);
            vg.active = true;
            vg.intensity.Override(p.vignette);

            var mb = GetOrAdd<MotionBlur>(vp);
            mb.active = true;
            mb.intensity.Override(0f);
        }

        private static T GetOrAdd<T>(VolumeProfile vp) where T : VolumeComponent
        {
            if (!vp.TryGet(out T c)) c = vp.Add<T>(false);
            return c;
        }

        // ---------------- 카메라 ----------------

        public static void ApplyCamera(RenderProfileData d, Camera cam, bool setFov = true)
        {
            if (cam == null || d == null) return;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = d.camera.background;
            if (setFov) cam.fieldOfView = d.camera.fov;
            cam.allowMSAA = d.quality.msaa > 1;
            var add = cam.GetUniversalAdditionalCameraData();
            if (add == null) return;
            add.renderPostProcessing = true;
            add.antialiasing = d.quality.postAA switch
            {
                PostAAChoice.FXAA => AntialiasingMode.FastApproximateAntialiasing,
                PostAAChoice.SMAA => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                PostAAChoice.TAA => AntialiasingMode.TemporalAntiAliasing,
                _ => AntialiasingMode.None
            };
            add.antialiasingQuality = AntialiasingQuality.High;
        }

        // ---------------- URP 에셋 품질 ----------------

        public static UniversalRenderPipelineAsset ActivePipelineAsset =>
            GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

        /// <summary>
        /// URP 에셋 값(렌더 스케일·MSAA·그림자)과 SSAO 를 바꾼다. 에셋 공용이라 A/B 화면에서 따로 줄 수 없다.
        /// 에디터 플레이 중 바꾼 값은 플레이 종료(Applier 비활성) 때 원래대로 돌린다.
        /// </summary>
        public static void ApplyPipelineQuality(RenderProfileData d, bool ssaoActive)
        {
            var asset = ActivePipelineAsset;
            if (asset == null || d == null) return;
#if UNITY_EDITOR
            AssetStateBackup.Capture(asset);
#endif
            var q = d.quality;
            asset.renderScale = q.renderScale;
            asset.msaaSampleCount = q.msaa;
            asset.shadowDistance = d.lighting.shadowDistance;
            asset.mainLightShadowmapResolution = q.shadowResolution;
            asset.shadowCascadeCount = Mathf.Clamp(q.shadowCascades, 1, 4);
            ApplyShadowQuality(asset);

            foreach (var ssao in FindSsaoFeatures(asset))
            {
                if (ssao.isActive != ssaoActive) ssao.SetActive(ssaoActive);
                SsaoReflection.Set(ssao, d.post.ssaoIntensity, d.post.ssaoRadius);
            }
        }

        public static System.Collections.Generic.List<ScreenSpaceAmbientOcclusion> FindSsaoFeatures(UniversalRenderPipelineAsset asset)
        {
            var result = new System.Collections.Generic.List<ScreenSpaceAmbientOcclusion>();
            if (asset == null) return result;
            var list = asset.rendererDataList;
            for (int i = 0; i < list.Length; i++)
            {
                var rd = list[i];
                if (rd == null) continue;
                foreach (var f in rd.rendererFeatures)
                    if (f is ScreenSpaceAmbientOcclusion s) result.Add(s);
            }
            return result;
        }

        /// <summary>URP SSAO 설정은 internal 이라 리플렉션으로 세기·반경만 바꾼다. 실패하면 조용히 무시.</summary>
        internal static class SsaoReflection
        {
            private static FieldInfo s_Settings, s_Intensity, s_Radius;
            private static bool s_Init, s_Ok;

            private static void Init()
            {
                if (s_Init) return;
                s_Init = true;
                try
                {
                    const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                    s_Settings = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", bf);
                    var st = s_Settings?.FieldType;
                    s_Intensity = st?.GetField("Intensity", bf);
                    s_Radius = st?.GetField("Radius", bf);
                    s_Ok = s_Settings != null && s_Intensity != null && s_Radius != null;
                }
                catch (Exception) { s_Ok = false; }
                if (!s_Ok) Debug.LogWarning("[GhostX.Rendering] SSAO 세기/반경을 코드로 바꿀 수 없음 (URP 내부 변경). Renderer 에셋에서 직접 조절하세요.");
            }

            public static bool TryGet(ScreenSpaceAmbientOcclusion f, out float intensity, out float radius)
            {
                intensity = radius = 0f;
                Init();
                if (!s_Ok || f == null) return false;
                var s = s_Settings.GetValue(f);
                if (s == null) return false;
                intensity = (float)s_Intensity.GetValue(s);
                radius = (float)s_Radius.GetValue(s);
                return true;
            }

            public static void Set(ScreenSpaceAmbientOcclusion f, float intensity, float radius)
            {
                Init();
                if (!s_Ok || f == null) return;
                var s = s_Settings.GetValue(f);
                if (s == null) return;
                s_Intensity.SetValue(s, intensity);
                s_Radius.SetValue(s, radius);
            }
        }

#if UNITY_EDITOR
        /// <summary>에디터 플레이 중 바꾼 URP 에셋 값을 종료 때 되돌린다 (에셋 파일이 바뀌지 않도록).</summary>
        private static class AssetStateBackup
        {
            private static UniversalRenderPipelineAsset s_Asset;
            private static float s_RenderScale, s_ShadowDistance, s_NormalBias, s_DepthBias, s_Split2;
            private static int s_Msaa, s_ShadowRes, s_Cascades;
            private static readonly System.Collections.Generic.List<(ScreenSpaceAmbientOcclusion f, bool active, float i, float r, bool ok)> s_Ssao
                = new System.Collections.Generic.List<(ScreenSpaceAmbientOcclusion, bool, float, float, bool)>();

            public static void Capture(UniversalRenderPipelineAsset asset)
            {
                if (s_Asset != null) return;
                s_Asset = asset;
                s_RenderScale = asset.renderScale;
                s_Msaa = asset.msaaSampleCount;
                s_ShadowDistance = asset.shadowDistance;
                s_ShadowRes = asset.mainLightShadowmapResolution;
                s_Cascades = asset.shadowCascadeCount;
                s_NormalBias = asset.shadowNormalBias;
                s_DepthBias = asset.shadowDepthBias;
                s_Split2 = asset.cascade2Split;
                s_Ssao.Clear();
                foreach (var f in FindSsaoFeatures(asset))
                {
                    bool ok = SsaoReflection.TryGet(f, out var i, out var r);
                    s_Ssao.Add((f, f.isActive, i, r, ok));
                }
            }

            public static void Restore()
            {
                if (s_Asset == null) return;
                s_Asset.renderScale = s_RenderScale;
                s_Asset.msaaSampleCount = s_Msaa;
                s_Asset.shadowDistance = s_ShadowDistance;
                s_Asset.mainLightShadowmapResolution = s_ShadowRes;
                s_Asset.shadowCascadeCount = Mathf.Clamp(s_Cascades, 1, 4);
                s_Asset.shadowNormalBias = s_NormalBias;
                s_Asset.shadowDepthBias = s_DepthBias;
                s_Asset.cascade2Split = s_Split2;
                foreach (var e in s_Ssao)
                {
                    if (e.f == null) continue;
                    if (e.f.isActive != e.active) e.f.SetActive(e.active);
                    if (e.ok) SsaoReflection.Set(e.f, e.i, e.r);
                }
                s_Ssao.Clear();
                s_Asset = null;
            }
        }
#endif
    }
}
