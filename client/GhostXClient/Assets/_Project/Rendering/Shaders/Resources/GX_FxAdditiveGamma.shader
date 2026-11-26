// GX_FxAdditiveGamma — 원작 이펙트(pps/ppi blending_add) 전용 가산 셰이더.
//
// 원작 D3D9 는 감마 공간 프레임버퍼에서 SrcAlpha·One 가산: 화면(감마) = 배경(감마) + 색(감마) × 알파.
// Unity 프로젝트는 Linear 색공간이라 같은 값을 선형으로 더하면 밝은 배경 위에서 훨씬 약하고 채도가 낮아 보인다
// (예: 배경 감마 0.35 + 원작 흰색 알파 0.10 → 원작 0.452, 선형 가산 0.381).
// 그래서 URP 의 불투명 화면 복사본(_CameraOpaqueTexture, PC_RPAsset m_RequireOpaqueTexture = 1)을 읽어
//   결과 = 선형( 감마(배경) + 색 × 텍스처 × 알파 ) 를 만들고, 배경과의 차이만 Blend One One 으로 더한다.
// → 불투명 배경 위 한 겹은 원작 감마 가산과 같다. 이펙트끼리 겹친 부분은 각 겹을 불투명 배경 기준으로 더해서 근사(약간 약함).
// 색 = _FxColor (원작 color_graph 0~255 를 /255 한 감마 값, 변환 없이 SetVector), 알파 = _FxColor.a (alpha_graph /255).
// _GX_FxIntensity (전역, 기본 1) = 룩뎁에서 전체 이펙트 세기 조정용. 원작 느낌 그대로면 1.
Shader "GhostX/FxAdditiveGamma"
{
    Properties
    {
        _BaseMap("Texture", 2D) = "white" {}
        _FxColor("Color (gamma 0-1) / Alpha", Vector) = (1, 1, 1, 1)
        // 깊이 검사 (기본 LessEqual = 4). 몬스터 히트 이펙트(atkd_5_4·critical)는 Always(8):
        // 원작 영상 xcsyicgiPtw 3:10.800~3:10.900 에서 별 섬광이 몬스터 몸 위에 그대로 보임 — 몸 가운데(y+1m)에 나오는 판이 몸에 가려지면 안 됨
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "FxAdditiveGamma"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"   // LinearToSRGB / SRGBToLinear (Core.hlsl 에는 없음)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _FxColor;
            CBUFFER_END

            float _GX_FxIntensity;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                // 텍스처는 sRGB 로 반입 → 샘플은 선형. 원작은 감마 값 그대로 곱했으므로 감마로 되돌림
                half3 texG = LinearToSRGB(tex.rgb);
                float k = _GX_FxIntensity > 0.0 ? _GX_FxIntensity : 1.0;
                // 원작 SrcAlpha·One: 색 × 알파 (알파 = 원작 alpha_graph × 텍스처 알파). 한 번만 곱한다
                half3 addG = saturate(_FxColor.rgb * texG * (_FxColor.a * tex.a) * k);

                float2 suv = GetNormalizedScreenSpaceUV(IN.positionCS);
                half3 bgLin = saturate(SampleSceneColor(suv));
                half3 bgG = LinearToSRGB(bgLin);
                half3 outLin = SRGBToLinear(saturate(bgG + addG));
                return half4(max(outLin - bgLin, 0.0), 0.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
