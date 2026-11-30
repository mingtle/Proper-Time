// 물리 기반 대기 산란 (단일 산란, 레일리 + 미).
// 하늘이 파란 이유(짧은 파장일수록 강하게 산란, λ⁻⁴)와 노을이 붉은 이유(긴 경로에서 파란빛 소멸)를
// 실제 산란 계수와 대기 밀도 분포(지수 감소, 스케일 높이)로 계산한다.
//
// 오브젝트 공간 단위 = 대기 바깥 반지름 = 1. 계수들은 C#에서 이 단위로 변환해서 넘긴다.
Shader "ProperTime/Atmosphere"
{
    Properties
    {
        _PlanetRadius ("Planet Radius (atmosphere radii)", Float) = 0.99
        _RayleighBeta ("Rayleigh Beta (per atmosphere radius)", Vector) = (37, 87, 214, 0)
        _RayleighH ("Rayleigh Scale Height", Float) = 0.00124
        _MieBeta ("Mie Beta", Vector) = (136, 136, 136, 0)
        _MieH ("Mie Scale Height", Float) = 0.000186
        _MieG ("Mie Anisotropy g", Float) = 0.76
        _SunIntensity ("Sun Intensity", Float) = 20
        // 대기 밖에서는 앞면(Back 컬링), 안에서는 뒷면(Front 컬링)을 그린다.
        // 밖에서 뒷면을 그리면 행성 반대편 면이 카메라 최대 거리 밖으로 잘려 대기가 사라진다.
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Atmosphere"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            ZWrite Off
            ZTest Always
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _PlanetRadius, _RayleighH, _MieH, _MieG, _SunIntensity;
                float4 _RayleighBeta, _MieBeta;
            CBUFFER_END

            #define VIEW_SAMPLES 16
            #define LIGHT_SAMPLES 8

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                return OUT;
            }

            bool RaySphere(float3 ro, float3 rd, float r, out float t0, out float t1)
            {
                float b = dot(ro, rd);
                float c = dot(ro, ro) - r * r;
                float d = b * b - c;
                t0 = 0; t1 = 0;
                if (d < 0) return false;
                float s = sqrt(d);
                t0 = -b - s;
                t1 = -b + s;
                return true;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 camWS = GetCameraPositionWS();
                float3 rdWS = normalize(IN.positionWS - camWS);
                float scale = length(float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[2].x));

                float3 ro = TransformWorldToObject(camWS);
                float3 rd = normalize(TransformWorldToObjectDir(rdWS));

                float t0, t1;
                if (!RaySphere(ro, rd, 1.0, t0, t1) || t1 <= 0) return 0;
                float tStart = max(t0, 0);
                float tEnd = t1;

                float p0, p1;
                if (RaySphere(ro, rd, _PlanetRadius, p0, p1) && p0 > 0) tEnd = min(tEnd, p0);

                // 앞에 있는 물체(우주선 등)까지만 산란을 누적
                float2 uv = IN.positionCS.xy / _ScaledScreenParams.xy;
                float eyeDepth = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float3 camFwd = -UNITY_MATRIX_V[2].xyz;
                float sceneDist = eyeDepth / max(dot(rdWS, camFwd), 1e-4);
                tEnd = min(tEnd, sceneDist / scale);
                if (tEnd <= tStart) return 0;

                float3 L = normalize(TransformWorldToObjectDir(GetMainLight().direction));
                float3 betaR = _RayleighBeta.xyz;
                float3 betaM = _MieBeta.xyz;

                float seg = (tEnd - tStart) / VIEW_SAMPLES;
                float odR = 0, odM = 0;
                float3 sumR = 0, sumM = 0;

                [loop] for (int i = 0; i < VIEW_SAMPLES; i++)
                {
                    float3 p = ro + rd * (tStart + seg * (i + 0.5));
                    float h = length(p) - _PlanetRadius;
                    float dR = exp(-h / _RayleighH) * seg;
                    float dM = exp(-h / _MieH) * seg;
                    odR += dR;
                    odM += dM;

                    // 이 지점까지 햇빛이 지나온 경로의 광학 깊이
                    float l0, l1;
                    RaySphere(p, L, 1.0, l0, l1);
                    float lseg = l1 / LIGHT_SAMPLES;
                    float lR = 0, lM = 0;
                    bool shadowed = false;
                    [loop] for (int j = 0; j < LIGHT_SAMPLES; j++)
                    {
                        float3 q = p + L * (lseg * (j + 0.5));
                        float hl = length(q) - _PlanetRadius;
                        if (hl < 0) { shadowed = true; break; } // 행성 그림자 (밤)
                        lR += exp(-hl / _RayleighH) * lseg;
                        lM += exp(-hl / _MieH) * lseg;
                    }
                    if (shadowed) continue;

                    float3 tau = betaR * (odR + lR) + betaM * 1.1 * (odM + lM);
                    float3 attenuation = exp(-tau);
                    sumR += attenuation * dR;
                    sumM += attenuation * dM;
                }

                float mu = dot(rd, L);
                float phaseR = 3.0 / (16.0 * PI) * (1.0 + mu * mu);
                float g = _MieG;
                float g2 = g * g;
                float phaseM = 3.0 / (8.0 * PI) * ((1.0 - g2) * (1.0 + mu * mu))
                               / ((2.0 + g2) * pow(max(1.0 + g2 - 2.0 * g * mu, 1e-4), 1.5));

                float3 color = _SunIntensity * (sumR * betaR * phaseR + sumM * betaM * phaseM);
                return half4(color, 0);
            }
            ENDHLSL
        }
    }
}
