// 배경 별 + 은하수. 정점 색(별의 색온도 × 밝기)을 가진 작은 사각형들을 둥글게 그린다.
//
// 상대론 효과 (_ShipBeta = 우주선 속도 / 광속, 유니티 월드 방향):
//  - 광행차: 별빛이 진행 방향으로 몰린다   n' = (n + [(γ−1)(n·u) + γβ]u) / (γ(1 + β n·u))
//  - 도플러: 앞쪽 별은 파랗게, 뒤쪽은 붉게  D = γ(1 + β cosθ),  관측 온도 T' = D·T
//  - 밝기: 광자 도착률·에너지 증가로 D³ 배
Shader "ProperTime/Starfield"
{
    SubShader
    {
        Tags { "RenderType" = "Background" "Queue" = "Background" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Starfield"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            Cull Off
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // 전역 (C#에서 설정)
            float _SkyVisibility;   // 낮의 대기 속에서는 별이 안 보인다
            float4 _ShipBeta;       // xyz = β 벡터

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 star : TEXCOORD1;  // 별: (표면온도 K, 밝기) / 은하수: (유효온도 K, -1)
            };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            float SrgbToLinear(float c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }

            // 흑체 색 (Tanner Helland 근사)
            float3 Blackbody(float kelvin)
            {
                // HLSL은 삼항 연산자의 양쪽을 모두 계산하므로, 선택되지 않는 쪽도 NaN(log 0, 음수^소수)이 나지 않게 보호
                float t = clamp(kelvin, 1000.0, 40000.0) / 100.0;
                float hot = max(t - 60.0, 1.0);
                float r = t <= 66.0 ? 255.0 : 329.698727446 * pow(hot, -0.1332047592);
                float g = t <= 66.0 ? 99.4708025861 * log(t) - 161.1195681661 : 288.1221695283 * pow(hot, -0.0755148492);
                float b = t >= 66.0 ? 255.0 : (t <= 19.0 ? 0.0 : 138.5177312231 * log(max(t - 10.0, 1.0)) - 305.0447927307);
                float3 c = saturate(float3(r, g, b) / 255.0);
                return float3(SrgbToLinear(c.r), SrgbToLinear(c.g), SrgbToLinear(c.b));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 p = IN.positionOS.xyz;
                float r = length(p);
                float3 n = p / r;
                float beta = length(_ShipBeta.xyz);
                float D = 1.0;
                if (beta > 1e-5)
                {
                    float3 u = _ShipBeta.xyz / beta;
                    float g = rsqrt(1.0 - beta * beta);
                    float c = dot(n, u);
                    D = g * (1.0 + beta * c);
                    // 광행차(방향 이동)는 별에만 적용한다. 은하수 구면 메시를 휘면 삼각형이 접혀
                    // 하얀 조각이 생기는 문제가 있어, 은하수는 밝기·색 변화만 준다.
                    if (IN.star.y >= 0)
                        n = normalize((n + ((g - 1.0) * c + g * beta) * u) / (g * (1.0 + beta * c)));
                }
                OUT.positionCS = TransformObjectToHClip(n * r);

                if (IN.star.y >= 0)
                {
                    // 점광원(별): 색온도 D배, 밝기 D³배
                    OUT.color = float4(Blackbody(IN.star.x * D) * IN.star.y * min(D * D * D, 60.0), 1);
                }
                else
                {
                    // 은하수(퍼진 빛): 원래 색에 같은 색온도 이동 비율을 곱한다. 화면이 하얗게 날아가지 않게 밝기 제한
                    // 퍼진 빛: 밝기만 D²로 바꾸고(제한) 색조는 원래 색에 약하게 섞는다
                    float warm = saturate(1.0 - D);   // 뒤쪽: 붉어짐
                    float cool = saturate(D - 1.0);   // 앞쪽: 푸르러짐
                    float3 tint = float3(1.0 - 0.3 * cool, 1.0 - 0.2 * warm - 0.1 * cool, 1.0 - 0.6 * warm);
                    OUT.color = float4(IN.color.rgb * tint * clamp(D * D, 0.0, 2.5), 1);
                }
                OUT.uv = IN.uv * 2.0 - 1.0;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float d = saturate(1.0 - length(IN.uv));
                float3 c = IN.color.rgb * d * d * _SkyVisibility;
                return half4(any(isnan(c)) ? 0 : c, 0);
            }
            ENDHLSL
        }
    }
}
