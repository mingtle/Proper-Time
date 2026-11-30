// 엔진 화염 등 빛나는 반투명 효과. 정점 알파로 가장자리를 부드럽게 줄인다.
Shader "ProperTime/Additive"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (4, 2, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            Cull Off
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };

            Varyings vert(Attributes IN)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(IN.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.color = IN.color;
                o.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                o.viewWS = GetCameraPositionWS() - ws;
                return o;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 옆에서 볼수록(가장자리) 옅게 → 부피감 있는 화염
                float facing = abs(dot(normalize(IN.normalWS), normalize(IN.viewWS)));
                return half4(_Color.rgb * IN.color.a * facing * facing, 0);
            }
            ENDHLSL
        }
    }
}
