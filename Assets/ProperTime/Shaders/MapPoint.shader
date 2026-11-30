// 은하 지도의 별: 화면을 향하는 원형 점. 크기는 픽셀 단위 (줌과 무관하게 보이도록).
Shader "ProperTime/MapPoint"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "MapPoint"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;   // 점의 중심
                float4 color : COLOR;
                float2 uv : TEXCOORD0;          // 사각형 모서리 (0~1)
                float2 size : TEXCOORD1;        // x = 지름 [px]
            };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 centerVS = TransformWorldToView(TransformObjectToWorld(IN.positionOS.xyz));
                // 시점 공간에서 1픽셀의 크기
                float worldPerPixel = -centerVS.z * 2.0 / (_ScreenParams.y * UNITY_MATRIX_P[1][1]);
                float2 corner = IN.uv * 2.0 - 1.0;
                centerVS.xy += corner * IN.size.x * 0.5 * worldPerPixel;
                OUT.positionCS = TransformWViewToHClip(centerVS);
                OUT.color = IN.color;
                OUT.uv = corner;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float d = saturate(1.0 - length(IN.uv));
                return half4(IN.color.rgb * smoothstep(0.0, 0.5, d), 0);
            }
            ENDHLSL
        }
    }
}
