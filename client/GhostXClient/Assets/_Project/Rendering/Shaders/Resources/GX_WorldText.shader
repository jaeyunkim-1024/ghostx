// 월드 공간 글자 (포털 이름 등) — 깊이 판정 있음: 앞에 있는 캐릭터·벽에 가려진다 (원작 출구 이름 3D 글자, 영상 krgsaUzze2w 0:31 확인).
// - 글자 모양: Unity TextMesh 가 만든 메시 + 글꼴 아틀라스(Alpha8) 의 알파
// - Queue Transparent, ZWrite Off, ZTest LEqual: 불투명 물체(캐릭터·맵)가 쓴 깊이에 가려지고, 자기는 깊이를 안 써서 뒤 물체를 지우지 않음
// - 외곽선 사본은 renderQueue 를 1 낮춰(2999) 본문보다 먼저 그림 → 같은 거리라도 순서가 고정 (깜빡임 없음)
// - 툰 셰이더 외곽선 패스·조명·그림자와 무관한 Unlit. 색은 C# 에서 선형으로 바꿔 정점색으로 넘김 (Linear 프로젝트)
Shader "GhostX/WorldText"
{
    Properties
    {
        _MainTex ("Font Atlas", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "WorldText"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.color = IN.color;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                half a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv).a;
                return half4(IN.color.rgb, IN.color.a * a);
            }
            ENDHLSL
        }
    }
}
