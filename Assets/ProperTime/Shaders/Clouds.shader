// 구름층: 지표보다 높은 곳(지구 약 8 km)에 떠 있는 얇은 구 껍질. 위(궤도)에서도 아래(지상)에서도 보인다.
// 덮임 정도는 3D 노이즈, 천천히 흐른다. 햇빛 쪽은 밝고, 밤쪽과 두꺼운 구름의 아래쪽은 어둡다.
Shader "ProperTime/Clouds"
{
    Properties
    {
        _Coverage ("Coverage", Range(0, 1)) = 0.45
        _Seed ("Seed", Float) = 1
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Drift ("Drift speed", Float) = 0.004
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Coverage, _Seed, _Drift;
                float4 _Color;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dirOS : TEXCOORD0; float3 positionWS : TEXCOORD1; float3 normalWS : TEXCOORD2; };

            Varyings vert(Attributes IN)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.dirOS = IN.positionOS.xyz;
                o.normalWS = TransformObjectToWorldNormal(normalize(IN.positionOS.xyz));
                return o;
            }

            float hash13(float3 p) { p = frac(p * 0.1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
            float vnoise(float3 x)
            {
                float3 i = floor(x); float3 f = frac(x); float3 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash13(i), hash13(i + float3(1,0,0)), u.x), lerp(hash13(i + float3(0,1,0)), hash13(i + float3(1,1,0)), u.x), u.y),
                            lerp(lerp(hash13(i + float3(0,0,1)), hash13(i + float3(1,0,1)), u.x), lerp(hash13(i + float3(0,1,1)), hash13(i + float3(1,1,1)), u.x), u.y), u.z);
            }
            float fbm(float3 p, int oct)
            {
                float s = 0, a = 0.5, n = 0;
                [loop] for (int i = 0; i < oct; i++) { s += a * vnoise(p); n += a; a *= 0.5; p = p * 2.03 + 17.1; }
                return saturate((s / n - 0.5) * 2.2 + 0.5);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.dirOS);
                float a = _Time.y * _Drift;
                float s = sin(a), c = cos(a);
                float3 cn = float3(c * n.x + s * n.z, n.y, -s * n.x + c * n.z);
                float3 seed = float3(_Seed * 17.13 + 11, _Seed * -9.71 + 11, _Seed * 5.37 + 11);

                // 큰 구름 덩어리 + 가까이서 보이는 잔무늬 (카메라와 가까울수록 고주파를 더한다)
                float big = fbm(cn * 3.5 + seed, 7);
                float dist = length(GetCameraPositionWS() - IN.positionWS);
                float nearDetail = saturate(1.0 - dist / 60000.0);
                float fine = fbm(cn * 900.0 + seed * 3.1, 4);
                float d = big + (fine - 0.5) * 0.25 * nearDetail;
                float cov = smoothstep(1.0 - _Coverage - 0.06, 1.0 - _Coverage + 0.16, d);
                if (cov < 0.003) discard;

                Light sun = GetMainLight();
                float ndl = dot(normalize(IN.normalWS), sun.direction);
                float day = saturate(ndl * 3.0 + 0.15);
                float thick = saturate((d - (1.0 - _Coverage)) * 3.0);
                float3 col = _Color.rgb * sun.color * lerp(1.0, 0.65, thick) * day + _Color.rgb * 0.015;
                // 해가 낮을 때(지평선 근처) 붉은 노을빛
                col *= lerp(float3(1, 1, 1), float3(1.0, 0.62, 0.42), saturate(1.0 - abs(ndl) * 5.0) * day);
                return half4(col, cov * 0.92);
            }
            ENDHLSL
        }
    }
}
