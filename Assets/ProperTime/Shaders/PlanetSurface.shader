// 절차적 행성 표면. 3D 노이즈를 구면 방향에 직접 적용하므로 텍스처 이음매가 없고,
// 시드만 바꾸면 무한히 다른 행성이 나온다.
// _Type: 0 = 지구형(바다·대륙·기후대), 1 = 가스 거대행성(띠), 2 = 암석(크레이터 지대·바다 없음)
Shader "ProperTime/PlanetSurface"
{
    Properties
    {
        _Type ("Type (0 terrestrial, 1 gas giant, 2 barren)", Float) = 0
        _Seed ("Seed", Float) = 0
        _NoiseScale ("Noise Scale", Float) = 1.6
        _SeaLevel ("Sea Level", Float) = 0.53
        _OceanDeep ("Ocean Deep", Color) = (0.01, 0.04, 0.14, 1)
        _OceanShallow ("Ocean Shallow", Color) = (0.03, 0.16, 0.32, 1)
        _LandLow ("Land Low", Color) = (0.13, 0.27, 0.08, 1)
        _LandHigh ("Land High", Color) = (0.33, 0.28, 0.2, 1)
        _DryColor ("Dry / Desert", Color) = (0.72, 0.6, 0.4, 1)
        _SnowColor ("Snow / Ice", Color) = (0.92, 0.94, 0.97, 1)
        _IceLatitude ("Ice Latitude (sin)", Float) = 0.82
        _CloudCoverage ("Cloud Coverage", Range(0, 1)) = 0.5
        _CloudColor ("Cloud Color", Color) = (1, 1, 1, 1)
        _NightLights ("Night Lights", Range(0, 1)) = 0
        _Specular ("Ocean Specular", Range(0, 1)) = 0.5
        _BandColorA ("Band A", Color) = (0.88, 0.8, 0.68, 1)
        _BandColorB ("Band B", Color) = (0.65, 0.45, 0.32, 1)
        _UseTerrainData ("Use Terrain Vertex Data (LOD mesh)", Float) = 0
        _PlanetRadiusMeters ("Planet Radius [m]", Float) = 6371000
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _Type, _Seed, _NoiseScale, _SeaLevel, _IceLatitude, _CloudCoverage, _NightLights, _Specular;
            float _UseTerrainData, _PlanetRadiusMeters;
            float4 _OceanDeep, _OceanShallow, _LandLow, _LandHigh, _DryColor, _SnowColor, _CloudColor;
            float4 _BandColorA, _BandColorB;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 terrain : TEXCOORD0;   // LOD 지형: (높이 m, 습도)
                float3 dirBF : TEXCOORD2;     // LOD 지형: 행성 중심 기준 방향
                float3 detail : TEXCOORD3;    // LOD 지형: 절대 위치를 4096 m 주기로 접은 좌표 (미세 무늬용)
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 dirOS      : TEXCOORD2;
                float2 terrain    : TEXCOORD3;
                float3 detail     : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.dirOS = _UseTerrainData > 0.5 ? IN.dirBF : IN.positionOS.xyz;
                OUT.terrain = IN.terrain;
                OUT.detail = IN.detail;
                return OUT;
            }

            // ---- 값 노이즈 / fbm ----
            float hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float vnoise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                float3 u = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(lerp(hash13(i + float3(0, 0, 0)), hash13(i + float3(1, 0, 0)), u.x),
                         lerp(hash13(i + float3(0, 1, 0)), hash13(i + float3(1, 1, 0)), u.x), u.y),
                    lerp(lerp(hash13(i + float3(0, 0, 1)), hash13(i + float3(1, 0, 1)), u.x),
                         lerp(hash13(i + float3(0, 1, 1)), hash13(i + float3(1, 1, 1)), u.x), u.y), u.z);
            }

            float fbm(float3 p, int octaves)
            {
                float sum = 0, amp = 0.5, norm = 0;
                [loop] for (int i = 0; i < octaves; i++)
                {
                    sum += amp * vnoise(p);
                    norm += amp;
                    amp *= 0.5;
                    p = p * 2.03 + 17.1;
                }
                // 값 노이즈 fbm은 0.5 주변에 몰리므로 대비를 늘린다
                return saturate((sum / norm - 0.5) * 2.2 + 0.5);
            }

            // 4096 m 주기로 이어지는 값 노이즈 (격자 좌표를 주기로 접는다)
            float vnoiseP(float3 x, float period)
            {
                float3 i = floor(x);
                float3 f = x - i;
                float3 u = f * f * (3.0 - 2.0 * f);
                #define HP(o) hash13(fmod(i + o, period))
                return lerp(
                    lerp(lerp(HP(float3(0,0,0)), HP(float3(1,0,0)), u.x), lerp(HP(float3(0,1,0)), HP(float3(1,1,0)), u.x), u.y),
                    lerp(lerp(HP(float3(0,0,1)), HP(float3(1,0,1)), u.x), lerp(HP(float3(0,1,1)), HP(float3(1,1,1)), u.x), u.y), u.z);
                #undef HP
            }

            // 근거리 지면 기복 [m]: 8 m·2 m·0.5 m 주기 무늬를 겹친다 (자갈·흙더미 정도의 크기)
            float DetailHeight(float3 p)
            {
                return vnoiseP(p * 0.125, 512.0) * 0.8 + vnoiseP(p * 0.5, 2048.0) * 0.3 + vnoiseP(p * 2.0, 8192.0) * 0.08;
            }

            float3 rotateY(float3 v, float a)
            {
                float s = sin(a), c = cos(a);
                return float3(c * v.x + s * v.z, v.y, -s * v.x + c * v.z);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.dirOS);
                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetCameraPositionWS() - IN.positionWS);
                Light mainLight = GetMainLight();
                float3 L = mainLight.direction;
                float NdotL = dot(N, L);

                float3 seed = float3(_Seed * 17.13, _Seed * -9.71, _Seed * 5.37);
                float lat = abs(n.y);
                float3 albedo;
                float spec = 0;
                float3 emission = 0;

                // 근거리 미세 무늬 (약 30 m, 300 m 주기) — 표면 가까이에서 단조로움을 깨기 위함
                float3 fine = n * (_PlanetRadiusMeters / 30.0);
                float microDetail = vnoise(fine) * 0.5 + vnoise(fine * 0.1) * 0.5;

                if (_UseTerrainData > 0.5 && _Type < 0.5)
                {
                    // ---- 지구형 (LOD 지형 메시: 높이·습도가 정점에 들어 있음) ----
                    float height = IN.terrain.x;
                    float moist = IN.terrain.y;
                    float detail = fbm(n * _NoiseScale * 9.0 + seed * 1.3, 4);
                    float isLand = step(0.0, height);
                    float dry = 0;
                    if (isLand < 0.5)
                    {
                        float depth = saturate(-height / 4000.0);
                        albedo = lerp(_OceanShallow.rgb, _OceanDeep.rgb, sqrt(depth));
                        spec = _Specular;
                    }
                    else
                    {
                        float e = saturate(height / 4500.0);
                        float subtropic = 1.0 - saturate(abs(lat - 0.42) * 4.0);
                        dry = saturate((0.5 - moist) * 3.0 + subtropic * 0.15);
                        albedo = lerp(_LandLow.rgb, _LandHigh.rgb, saturate(e * 1.6));
                        albedo = lerp(albedo, _DryColor.rgb, dry);
                        float beach = 1.0 - saturate(height / 25.0);
                        albedo = lerp(albedo, _DryColor.rgb * 1.15, beach * 0.7);
                        // 급경사면은 흙·풀이 붙지 못해 바위가 드러난다
                        float3 upWS = normalize(TransformObjectToWorldDir(n));
                        float slope = 1.0 - saturate(dot(N, upWS));
                        albedo = lerp(albedo, float3(0.32, 0.29, 0.26), smoothstep(0.08, 0.2, slope));
                        albedo *= 0.6 + 0.8 * microDetail;
                        float snowLine = smoothstep(0.62, 0.75, e + (detail - 0.5) * 0.15 + lat * 0.5);
                        albedo = lerp(albedo, _SnowColor.rgb, snowLine);
                    }
                    float ice = smoothstep(_IceLatitude - 0.04, _IceLatitude + 0.04, lat + (detail - 0.5) * 0.12);
                    albedo = lerp(albedo, _SnowColor.rgb, ice);
                    spec *= 1.0 - ice;
                    float city = smoothstep(0.62, 0.75, vnoise(n * 260.0 + seed)) * vnoise(n * 23.0 + seed);
                    emission = _NightLights * isLand * (1.0 - ice) * (1.0 - dry) * city
                               * float3(1.0, 0.65, 0.3) * 2.5 * saturate(-NdotL * 6.0);
                }
                else if (_UseTerrainData > 0.5 && _Type > 1.5)
                {
                    // ---- 암석 천체 LOD: 높이 → 밝기, 습도 채널 = 용암 평원 비율 ----
                    float height = IN.terrain.x;
                    float maria = IN.terrain.y;
                    albedo = lerp(_LandHigh.rgb, _LandLow.rgb, maria);
                    albedo *= 0.75 + 0.25 * saturate(height / 6000.0 + 0.5) + 0.2 * (microDetail - 0.5);
                    float ice = smoothstep(_IceLatitude - 0.03, _IceLatitude + 0.03, lat);
                    albedo = lerp(albedo, _SnowColor.rgb, ice);
                }
                else if (_Type < 0.5)
                {
                    // ---- 지구형 ----
                    float h = fbm(n * _NoiseScale + seed, 7);
                    float detail = fbm(n * _NoiseScale * 9.0 + seed * 1.3, 4);
                    float isLand = step(_SeaLevel, h);
                    float dry = 0;

                    if (isLand < 0.5)
                    {
                        float depth = saturate((_SeaLevel - h) * 5.0);
                        albedo = lerp(_OceanShallow.rgb, _OceanDeep.rgb, depth);
                        spec = _Specular;
                    }
                    else
                    {
                        float e = saturate((h - _SeaLevel) * 4.0);
                        float moist = fbm(n * 2.7 + seed + 7.7, 4);
                        // 위도 15~35° 부근 아열대 고압대에 사막이 잘 생긴다
                        float subtropic = 1.0 - saturate(abs(lat - 0.42) * 4.0);
                        dry = saturate((0.42 - moist) * 4.0 + subtropic * 0.5 - 0.15);
                        albedo = lerp(_LandLow.rgb, _LandHigh.rgb, e);
                        albedo = lerp(albedo, _DryColor.rgb, dry);
                        albedo *= 0.8 + 0.4 * detail;
                        float snowLine = smoothstep(0.7, 0.85, e + (detail - 0.5) * 0.2);
                        albedo = lerp(albedo, _SnowColor.rgb, snowLine);
                    }

                    float ice = smoothstep(_IceLatitude - 0.04, _IceLatitude + 0.04, lat + (detail - 0.5) * 0.12);
                    albedo = lerp(albedo, _SnowColor.rgb, ice);
                    spec *= 1.0 - ice;

                    // 밤쪽 도시 불빛: 육지, 얼음 아님, 건조하지 않은 곳
                    float city = smoothstep(0.62, 0.75, vnoise(n * 260.0 + seed)) * vnoise(n * 23.0 + seed);
                    emission = _NightLights * isLand * (1.0 - ice) * (1.0 - dry) * city
                               * float3(1.0, 0.65, 0.3) * 2.5 * saturate(-NdotL * 6.0);
                }
                else if (_Type < 1.5)
                {
                    // ---- 가스 거대행성: 위도 띠 + 난류 ----
                    float warp = fbm(n * float3(2.0, 9.0, 2.0) + seed, 5);
                    float band = sin((n.y + (warp - 0.5) * 0.12) * _NoiseScale * 10.0) * 0.5 + 0.5;
                    float turb = fbm(n * 14.0 + seed + warp * 2.0, 4);
                    albedo = lerp(_BandColorA.rgb, _BandColorB.rgb, band) * (0.85 + 0.3 * turb);
                }
                else
                {
                    // ---- 암석 천체: 지형 + 어두운 평원(달의 바다) ----
                    float h = fbm(n * _NoiseScale * 2.0 + seed, 7);
                    float maria = smoothstep(0.42, 0.58, fbm(n * 1.3 + seed + 3.3, 4));
                    albedo = lerp(_LandHigh.rgb, _LandLow.rgb, maria) * (0.7 + 0.6 * h);
                    float ice = smoothstep(_IceLatitude - 0.03, _IceLatitude + 0.03, lat + (h - 0.5) * 0.1);
                    albedo = lerp(albedo, _SnowColor.rgb, ice);
                }

                // ---- 근거리 미세 지형 (LOD 지형, 400 m 이내) : 법선을 기울이고 밝기에 얼룩 ----
                if (_UseTerrainData > 0.5)
                {
                    float near = saturate(1.0 - length(GetCameraPositionWS() - IN.positionWS) / 400.0);
                    if (near > 0.001)
                    {
                        float3 p = IN.detail;
                        const float e = 0.25;
                        float h0 = DetailHeight(p);
                        float3 g = float3(DetailHeight(p + float3(e, 0, 0)) - h0, DetailHeight(p + float3(0, e, 0)) - h0,
                                          DetailHeight(p + float3(0, 0, e)) - h0) / e;
                        float3 gWS = TransformObjectToWorldDir(g, false);
                        float3 tangentGrad = gWS - dot(gWS, N) * N;
                        bool water = _Type < 0.5 && IN.terrain.x <= 0.0;
                        if (!water)
                        {
                            N = normalize(N - tangentGrad * 0.9 * near);
                            NdotL = dot(N, L);
                            albedo *= lerp(1.0, 0.7 + 0.6 * h0 / 1.18, near);
                        }
                        else
                        {
                            // 물결: 두 방향으로 흐르는 잔물결의 기울기로 법선을 흔든다
                            float t = _Time.y;
                            float3 q1 = p * 0.35 + float3(t * 0.6, 0, t * 0.4);
                            float3 q2 = p * 1.1 - float3(t * 0.9, 0, -t * 0.7);
                            const float ew = 0.3;
                            float w0 = vnoiseP(q1, 4096.0) + 0.5 * vnoiseP(q2, 4096.0);
                            float3 wg = float3(vnoiseP(q1 + float3(ew, 0, 0), 4096.0) + 0.5 * vnoiseP(q2 + float3(ew, 0, 0), 4096.0) - w0, 0,
                                               vnoiseP(q1 + float3(0, 0, ew), 4096.0) + 0.5 * vnoiseP(q2 + float3(0, 0, ew), 4096.0) - w0) / ew;
                            float3 wgWS = TransformObjectToWorldDir(wg, false);
                            N = normalize(N - (wgWS - dot(wgWS, N) * N) * 0.35 * near);
                            NdotL = dot(N, L);
                            // 비스듬히 볼수록 하늘을 비춘다 (프레넬)
                            float fres = pow(1.0 - saturate(dot(N, V)), 4.0);
                            albedo = lerp(albedo, float3(0.32, 0.5, 0.72) * saturate(dot(N, L) + 0.3), fres * 0.6 * near);
                            spec = lerp(spec, 1.2, near);
                        }
                    }
                }

                // ---- 구름 (천천히 회전) ----
                if (_CloudCoverage > 0.001)
                {
                    float3 cn = rotateY(n, _Time.y * 0.004);
                    float c = fbm(cn * 3.5 + seed + 11.0, 6);
                    c = smoothstep(1.0 - _CloudCoverage - 0.08, 1.0 - _CloudCoverage + 0.18, c);
                    c *= lerp(0.85, 1.0, step(0.99, _CloudCoverage)); // 얇은 구름은 살짝 비친다 (금성처럼 완전히 덮인 경우 제외)
                    // 구름은 지표에 칠한 무늬라서 가까이(지상·저고도)에서는 숨긴다. 진짜 구름 층은 이후 단계.
                    float viewDist = length(GetCameraPositionWS() - IN.positionWS);
                    c *= saturate((viewDist - 4000.0) / 30000.0);
                    albedo = lerp(albedo, _CloudColor.rgb * 0.9, c);
                    spec *= 1.0 - c;
                    emission *= 1.0 - c * 0.85;
                }

                // ---- 조명: 람베르트 + 바다 반사광 ----
                float diffuse = saturate((NdotL + 0.03) / 1.03);
                float3 H = normalize(L + V);
                float s = pow(saturate(dot(N, H)), 80.0) * spec * diffuse * 3.0;
                float3 color = albedo * mainLight.color * diffuse + s * mainLight.color + albedo * 0.004 + emission;
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes IN) { Varyings o; o.positionCS = TransformObjectToHClip(IN.positionOS.xyz); return o; }
            half frag(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
