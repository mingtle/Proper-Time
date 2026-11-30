// 건설 미리보기: 반투명 단색 (설치 가능 = 초록, 불가 = 빨강)
Shader "ProperTime/Ghost"
{
    Properties { _Color ("Color", Color) = (0.3, 1, 0.4, 0.35) }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes IN)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return o;
            }
            half4 frag(Varyings IN) : SV_Target
            {
                float shade = 0.75 + 0.25 * saturate(dot(normalize(IN.normalWS), float3(0.3, 0.9, 0.2)));
                return half4(_Color.rgb * shade, _Color.a);
            }
            ENDHLSL
        }
    }
}
