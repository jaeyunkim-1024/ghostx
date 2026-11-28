// GhostX 툰 셰이더 (URP 17 / Unity 6.3)
// - 원작(2010) 레시피: N·L -> 64px 램프(cartoon.bmp) x 텍스처, 클립공간 법선 밀어내기 검은 윤곽선
// - 원작풍+ (렌더 기준 §6-1): 위 + 실제 그림자(자기·바닥) + 약한 SSAO. 림 라이트/블룸/그늘 밝히기 없음.
// - 대부분의 값은 RenderProfileApplier 가 Shader.SetGlobal* 로 넣는 전역값(_GX_*)을 쓴다.
//   머티리얼별로는 _RampShift / _OutlineOn / _OutlineWidthMul / _ReceiveShadows 만 덮어쓴다.
// - 전역값이 아직 없으면(_GX_Ready == 0, 예: 에디터에서 Applier 없음) 원작 램프 근사값으로 그린다.
Shader "GhostX/GX_Toon"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)

        [Toggle(_ALPHATEST_ON)] _AlphaClip("Alpha Clip", Float) = 0
        _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2

        [Header(Per material overrides (global profile values are multiplied or added))]
        _RampShift("Ramp Shift (add)", Range(-0.5, 0.5)) = 0
        [ToggleUI] _OutlineOn("Outline On", Float) = 1
        _OutlineWidthMul("Outline Width Multiplier", Range(0, 4)) = 1
        [ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1
        // 원작 맵 개체 강조 (퀘스트 조사 지점 가까이 — 중국판 hmzy.exe 0x557340 → 그리기 플래그 0x100 → 0x674810:
        // 텍스처 단계 0 COLOROP ADDSMOOTH(텍스처, TFACTOR 0xff0000ff)) = 텍스처 + 파랑 − 텍스처×파랑. 평소 0 (아무 변화 없음). 런타임 MaterialPropertyBlock 으로만
        [HideInInspector] _GxAddSmooth("Add Smooth (original highlight)", Color) = (0, 0, 0, 0)
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    // ---- 머티리얼 값 (SRP Batcher: 모든 패스에서 동일해야 함) ----
    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4  _BaseColor;
        half   _Cutoff;
        half   _RampShift;
        half   _OutlineOn;
        half   _OutlineWidthMul;
        half   _ReceiveShadows;
        half4  _GxAddSmooth;
    CBUFFER_END

    TEXTURE2D(_BaseMap);    SAMPLER(sampler_BaseMap);

    // ---- 프로파일 전역값 (RenderProfileApplier 가 설정) ----
    TEXTURE2D(_GX_RampTex);
    float  _GX_Ready;          // 1 = Applier 가 값을 넣음
    float4 _GX_RampParams;     // x: 0=램프 텍스처 1=단계(step)  y: 1=원작 감마 곱(D3D9)  z: 경계 이동  w: N·L 배율
    float4 _GX_StepParams;     // x: 경계 위치  y: 부드러움  z: 그늘 값  w: 밝음 값
    float4 _GX_ShadowTint;     // 그늘 색조 (흰색 = 없음)
    float4 _GX_AmbientColor;   // 환경광 (rgb, 이미 세기 곱함). 기준값 0
    float4 _GX_LightParams;    // x: SSAO 적용 세기(직접광 항)  y: 추가 광원 세기
    float4 _GX_OutlineColor;
    float4 _GX_OutlineParams;  // x: 켜기  y: 두께(px, 1080p 기준)  z: 거리 감쇠 지수(0=화면 고정, 0.5=원작)  w: 기준 거리(m)
    float4 _GX_OutlineClamp;   // x: 최소 px  y: 최대 px  z: 룩뎁 기준 카메라 1/tan(fov/2) (0 = 화각 보정 안 함, 옛 방식)

    half GX_Ramp(half u, half matShift)
    {
        float4 rp = _GX_Ready > 0.5 ? _GX_RampParams : float4(0, 1, 0, 1);
        float x = saturate(u * rp.w + rp.z + matShift);
        half r;
        if (_GX_Ready < 0.5)
        {
            // cartoon.bmp 근사: 0.443(113/255) -> 0.992(253/255), u≈0.62 이후 평탄
            r = lerp(0.443h, 0.992h, saturate(x / 0.62));
        }
        else if (rp.x < 0.5)
        {
            r = SAMPLE_TEXTURE2D(_GX_RampTex, sampler_LinearClamp, float2(x, 0.5)).r;
        }
        else
        {
            float4 sp = _GX_StepParams;
            r = lerp(sp.z, sp.w, smoothstep(sp.x - sp.y, sp.x + sp.y + 1e-4, x));
        }
        // 원작(D3D9)은 감마 공간에서 텍스처 x 램프를 곱했다 -> 선형 공간에서는 램프^2.2 를 곱해야 같은 화면
        if (rp.y > 0.5)
            r = PositivePow(r, 2.2);
        return r;
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "IgnoreProjector" = "True"
        }
        LOD 300

        // ------------------------------------------------------------------
        // 본 셰이딩: 램프 툰 + 주광 그림자 + SSAO + (선택) 추가 광원
        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ToonVert
            #pragma fragment ToonFrag

            #pragma shader_feature_local _ALPHATEST_ON

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ToonVert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = (half3)TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = (half)ComputeFogFactor(pos.positionCS.z);
                return OUT;
            }

            half4 ToonFrag(Varyings IN, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                    clip(base.a - _Cutoff);
                #endif
                // 원작 개체 강조 = 텍스처 단계 ADDSMOOTH (a + b − a·b), 평소 _GxAddSmooth = 0 → 그대로
                base.rgb = base.rgb + _GxAddSmooth.rgb - base.rgb * _GxAddSmooth.rgb;

                float3 normalWS = normalize((float3)IN.normalWS);
                normalWS = IS_FRONT_VFACE(isFrontFace, normalWS, -normalWS);   // Cull Off 머티리얼(천·머리카락) 뒷면

                // 주광 + 그림자
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord, IN.positionWS, half4(1, 1, 1, 1));
                half shadow = lerp(1.0h, mainLight.shadowAttenuation, (half)_ReceiveShadows);
                half ndl = saturate(dot(normalWS, (float3)mainLight.direction));
                half u = ndl * shadow;                       // 원작: oT1.x = N·L  -> 램프 U
                half ramp = GX_Ramp(u, _RampShift);

                // SSAO: 환경광이 0 이므로 직접광(램프) 항에 약하게 곱한다 (Blender v2: mix 0.55)
                float2 screenUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                half ao = 1.0h;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ao = SampleAmbientOcclusion(screenUV);
                #endif
                half aoStrength = _GX_Ready > 0.5 ? (half)_GX_LightParams.x : 0.0h;
                ao = lerp(1.0h, ao, aoStrength);

                half3 tint = _GX_Ready > 0.5 ? (half3)_GX_ShadowTint.rgb : half3(1, 1, 1);
                half3 shadeTint = lerp(tint, half3(1, 1, 1), smoothstep(0.0h, 0.6h, u));

                half3 color = base.rgb * (ramp * ao) * shadeTint * mainLight.color;
                color += base.rgb * (half3)_GX_AmbientColor.rgb * ao;

                // 추가 광원 (단순: 거의 딱 끊기는 램버트)
                #if defined(_ADDITIONAL_LIGHTS)
                    half addStrength = _GX_Ready > 0.5 ? (half)_GX_LightParams.y : 1.0h;
                    InputData inputData = (InputData)0;
                    inputData.positionWS = IN.positionWS;
                    inputData.normalWS = normalWS;
                    inputData.normalizedScreenSpaceUV = screenUV;
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light addLight = GetAdditionalLight(lightIndex, IN.positionWS, half4(1, 1, 1, 1));
                        half andl = saturate(dot(normalWS, (float3)addLight.direction));
                        half atten = (half)addLight.distanceAttenuation * addLight.shadowAttenuation;
                        color += base.rgb * addLight.color * (atten * smoothstep(0.0h, 0.08h, andl) * addStrength);
                    LIGHT_LOOP_END
                #endif

                color = MixFog(color, IN.fogFactor);
                return half4(color, base.a);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 윤곽선: 역방향 셸(Cull Front). 원작 silhouetteshader.vs 와 같은 방식:
        // 클립공간에서 법선의 화면 방향(xy)으로만 밀고 z 는 그대로 둔다.
        // 두께 = px(1080p 기준) x (기준거리/깊이)^감쇠지수 (원작은 sqrt(z) 로 0.5 에 해당)
        // URP 는 "SRPDefaultUnlit" 패스를 불투명 그리기에서 함께 그린다.
        // ------------------------------------------------------------------
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OutlineVert
            #pragma fragment OutlineFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half   fogFactor  : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings OutlineVert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float4 op = _GX_Ready > 0.5 ? _GX_OutlineParams : float4(1, 2.5, 0.5, 10);
                float2 clampPx = _GX_Ready > 0.5 ? _GX_OutlineClamp.xy : float2(0.75, 8);

                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                float4 positionCS = TransformWorldToHClip(positionWS);

                float3 nCS = mul((float3x3)GetWorldToHClipMatrix(), normalWS);
                float2 dir = nCS.xy;
                float len = length(dir);
                dir = len > 1e-5 ? dir / len : float2(0, 0);

                float depth = max(positionCS.w, 1e-3);
                // 화면에 보이는 크기 기준: (이 카메라 1/tan(fov/2) / 깊이) ÷ (룩뎁 기준 카메라 1/tan(fov/2) / 기준 거리).
                // 룩뎁에서 맞춘 '캐릭터 크기 대비 선 굵기' 가 게임 카메라(화각·거리 다름)에서도 같게 유지됨.
                // z 가 0(옛 프로파일 적용기)이면 이 카메라 화각을 기준으로 봐서 예전 식(기준 거리/깊이)과 같음
                float projNow = abs(UNITY_MATRIX_P[1][1]);
                float useRef = step(0.5, _GX_Ready) * step(1e-4, _GX_OutlineClamp.z);
                float projRef = lerp(projNow, _GX_OutlineClamp.z, useRef);
                float distScale = pow(max((projNow / depth) / (projRef / max(op.w, 1e-3)), 1e-4), op.z);
                distScale = lerp(distScale, 1.0, unity_OrthoParams.w);   // 직교 카메라는 고정 px

                float4 screen = GetScaledScreenParams();
                float px = op.y * _OutlineWidthMul * distScale * (screen.y / 1080.0);
                px = clamp(px, clampPx.x, clampPx.y);

                float2 offsetNDC = dir * px * 2.0 / screen.xy;
                positionCS.xy += offsetNDC * positionCS.w;

                float enabled = op.x * _OutlineOn * step(1e-4, op.y * _OutlineWidthMul);
                // 끔: 모든 정점을 같은 점(클립 영역 밖)으로 -> 삼각형이 그려지지 않음
                OUT.positionCS = enabled > 0.5 ? positionCS : float4(2, 2, 2, 1);
                OUT.fogFactor = (half)ComputeFogFactor(positionCS.z);
                return OUT;
            }

            half4 OutlineFrag(Varyings IN) : SV_Target
            {
                half4 c = _GX_Ready > 0.5 ? (half4)_GX_OutlineColor : half4(0, 0, 0, 1);
                c.rgb = MixFog(c.rgb, IN.fogFactor);
                return half4(c.rgb, 1);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 그림자 생성
        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                OUT.positionCS = ApplyShadowClamping(positionCS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #if defined(_ALPHATEST_ON)
                    clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a * _BaseColor.a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 깊이 (깊이 텍스처 / 깊이 프리패스)
        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half DepthFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #if defined(_ALPHATEST_ON)
                    clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a * _BaseColor.a - _Cutoff);
                #endif
                return IN.positionCS.z;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 깊이 + 법선 (SSAO 소스 = Depth Normals)
        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalWS = (half3)NormalizeNormalPerVertex(TransformObjectToWorldNormal(IN.normalOS));
                return OUT;
            }

            void DepthNormalsFrag(
                Varyings IN
                , FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                #if defined(_ALPHATEST_ON)
                    clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a * _BaseColor.a - _Cutoff);
                #endif
                half3 n = NormalizeNormalPerPixel(IN.normalWS);
                n = IS_FRONT_VFACE(isFrontFace, n, -n);
                outNormalWS = half4(n, 0.0);
                #ifdef _WRITE_RENDERING_LAYERS
                    outRenderingLayers = EncodeMeshRenderingLayer();
                #endif
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
