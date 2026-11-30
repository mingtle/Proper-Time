using ProperTime.Physics;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.World
{
    /// <summary>
    /// 대기 물리값 (SI 단위). 셰이더에는 "대기 바깥 반지름 = 1" 단위로 변환해서 넘긴다.
    /// </summary>
    public sealed class AtmosphereSettings
    {
        public double TopHeight = 60e3;                 // 대기 상단 고도 [m]
        public double RayleighScaleHeight = 8000;       // [m]
        public Vector3 RayleighBeta = new Vector3(5.8e-6f, 13.5e-6f, 33.1e-6f); // 해수면 산란계수 R,G,B [1/m]
        public double MieScaleHeight = 1200;            // [m]
        public Vector3 MieBeta = new Vector3(21e-6f, 21e-6f, 21e-6f);
        public float MieG = 0.76f;                      // 전방 산란 비대칭도
        public float SunIntensity = 12f;

        public double OuterRadius(double planetRadius) => planetRadius + TopHeight;

        public void ApplyTo(Material m, double planetRadius)
        {
            double ra = OuterRadius(planetRadius);
            m.SetFloat("_PlanetRadius", (float)(planetRadius / ra));
            m.SetVector("_RayleighBeta", RayleighBeta * (float)ra);
            m.SetFloat("_RayleighH", (float)(RayleighScaleHeight / ra));
            m.SetVector("_MieBeta", MieBeta * (float)ra);
            m.SetFloat("_MieH", (float)(MieScaleHeight / ra));
            m.SetFloat("_MieG", MieG);
            m.SetFloat("_SunIntensity", SunIntensity);
        }

        /// <summary>지구 표준 대기 (Bruneton &amp; Neyret 2008 등에서 쓰는 값).</summary>
        public static AtmosphereSettings Earth() => new AtmosphereSettings();
    }

    /// <summary>행성 표면 셰이더(ProperTime/PlanetSurface) 파라미터 묶음.</summary>
    public sealed class PlanetAppearance
    {
        public float Type;            // 0 지구형, 1 가스 거대행성, 2 암석
        public float Seed;
        public float NoiseScale = 1.6f;
        public float SeaLevel = 2f;   // 2 = 바다 없음
        public Color OceanDeep = new Color(0.01f, 0.04f, 0.14f);
        public Color OceanShallow = new Color(0.03f, 0.16f, 0.32f);
        public Color LandLow = new Color(0.13f, 0.27f, 0.08f);
        public Color LandHigh = new Color(0.33f, 0.28f, 0.2f);
        public Color DryColor = new Color(0.72f, 0.6f, 0.4f);
        public Color SnowColor = new Color(0.92f, 0.94f, 0.97f);
        public float IceLatitude = 2f; // 2 = 극관 없음
        public float CloudCoverage;
        public Color CloudColor = Color.white;
        public float NightLights;
        public float Specular;
        public Color BandA = new Color(0.88f, 0.8f, 0.68f);
        public Color BandB = new Color(0.65f, 0.45f, 0.32f);
        public AtmosphereSettings Atmosphere;

        public void ApplyTo(Material m)
        {
            m.SetFloat("_Type", Type);
            m.SetFloat("_Seed", Seed);
            m.SetFloat("_NoiseScale", NoiseScale);
            m.SetFloat("_SeaLevel", SeaLevel);
            m.SetColor("_OceanDeep", OceanDeep);
            m.SetColor("_OceanShallow", OceanShallow);
            m.SetColor("_LandLow", LandLow);
            m.SetColor("_LandHigh", LandHigh);
            m.SetColor("_DryColor", DryColor);
            m.SetColor("_SnowColor", SnowColor);
            m.SetFloat("_IceLatitude", IceLatitude);
            m.SetFloat("_CloudCoverage", CloudCoverage);
            m.SetColor("_CloudColor", CloudColor);
            m.SetFloat("_NightLights", NightLights);
            m.SetFloat("_Specular", Specular);
            m.SetColor("_BandColorA", BandA);
            m.SetColor("_BandColorB", BandB);
        }

        /// <summary>태양계 천체별 외형. 대기 값은 실제 관측값 기반(일부는 화면에 보이도록 근사).</summary>
        public static PlanetAppearance ForBody(CelestialBody body)
        {
            switch (body.Name)
            {
                case "Earth":
                    return new PlanetAppearance
                    {
                        Type = 0, Seed = 1, NoiseScale = 1.6f, SeaLevel = 0.53f, // 표면의 약 70%가 바다
                        IceLatitude = 0.86f, CloudCoverage = 0.42f, NightLights = 1f, Specular = 0.5f,
                        Atmosphere = AtmosphereSettings.Earth(),
                    };
                case "Mars":
                    return new PlanetAppearance
                    {
                        Type = 2, Seed = 4, NoiseScale = 1.2f, IceLatitude = 0.9f,
                        LandLow = new Color(0.32f, 0.14f, 0.07f), LandHigh = new Color(0.72f, 0.38f, 0.2f),
                        Atmosphere = new AtmosphereSettings
                        {
                            // 표면 기압이 지구의 0.6%인 CO₂ 대기 + 붉은 먼지 (먼지가 파란빛을 흡수)
                            TopHeight = 80e3, RayleighScaleHeight = 11100,
                            RayleighBeta = new Vector3(0.6e-6f, 1.0e-6f, 1.8e-6f),
                            MieScaleHeight = 11000, MieBeta = new Vector3(5e-6f, 3.2e-6f, 1.8e-6f), MieG = 0.65f,
                        },
                    };
                case "Venus":
                    return new PlanetAppearance
                    {
                        Type = 2, Seed = 5, CloudCoverage = 1f, CloudColor = new Color(0.93f, 0.84f, 0.62f),
                        Atmosphere = new AtmosphereSettings
                        {
                            TopHeight = 90e3, RayleighScaleHeight = 15900,
                            RayleighBeta = new Vector3(3e-6f, 6e-6f, 12e-6f),
                            MieScaleHeight = 6000, MieBeta = new Vector3(12e-6f, 10e-6f, 6e-6f), MieG = 0.7f,
                        },
                    };
                case "Moon":
                    return new PlanetAppearance
                    {
                        Type = 2, Seed = 7, NoiseScale = 1.5f,
                        LandLow = new Color(0.2f, 0.2f, 0.21f), LandHigh = new Color(0.55f, 0.54f, 0.52f),
                    };
                case "Mercury":
                    return new PlanetAppearance
                    {
                        Type = 2, Seed = 9, NoiseScale = 1.8f,
                        LandLow = new Color(0.28f, 0.26f, 0.25f), LandHigh = new Color(0.52f, 0.5f, 0.48f),
                    };
                case "Jupiter":
                    return new PlanetAppearance
                    {
                        Type = 1, Seed = 2, NoiseScale = 1.5f,
                        BandA = new Color(0.9f, 0.84f, 0.72f), BandB = new Color(0.62f, 0.42f, 0.3f),
                        Atmosphere = new AtmosphereSettings
                        {
                            TopHeight = 800e3, RayleighScaleHeight = 27000,
                            RayleighBeta = new Vector3(1.7e-6f, 4e-6f, 10e-6f),
                            MieScaleHeight = 20000, MieBeta = new Vector3(2e-6f, 2e-6f, 2e-6f),
                        },
                    };
                case "Saturn":
                    return new PlanetAppearance
                    {
                        Type = 1, Seed = 3, NoiseScale = 1.1f,
                        BandA = new Color(0.93f, 0.87f, 0.7f), BandB = new Color(0.78f, 0.66f, 0.46f),
                        Atmosphere = new AtmosphereSettings
                        {
                            TopHeight = 1200e3, RayleighScaleHeight = 59500,
                            RayleighBeta = new Vector3(1e-6f, 2.4e-6f, 6e-6f),
                            MieScaleHeight = 40000, MieBeta = new Vector3(1.5e-6f, 1.5e-6f, 1.5e-6f),
                        },
                    };
                default:
                    if (body.Metadata is Universe.PlanetData p) return ForGenerated(body, p);
                    return new PlanetAppearance { Type = 2, Seed = 1, LandHigh = body.Color };
            }
        }

        /// <summary>
        /// 생성된 행성의 외형: 종류·온도·대기로 결정.
        ///   뜨거운 목성(>900 K): 어두운 적갈색 / 목성형: 베이지 띠 / 차가운 얼음 거인: 메탄이 붉은빛을 흡수해 청록색
        ///   생명가능지대 + 질소 대기: 바다와 구름 / 그 외 암석: 온도에 따라 그을린 암석 ~ 얼음
        /// </summary>
        public static PlanetAppearance ForGenerated(CelestialBody body, Universe.PlanetData p)
        {
            var rng = new Core.DeterministicRandom(Core.Hash.Combine(p.Seed, 0x434F4CUL));
            float seed = (float)(p.Seed % 997) / 10f;
            double t = p.EquilibriumTemperature;
            var look = new PlanetAppearance { Seed = seed };

            if (p.Type == Universe.PlanetType.GasGiant || p.Type == Universe.PlanetType.IceGiant)
            {
                look.Type = 1;
                look.NoiseScale = (float)rng.Range(0.9, 1.8);
                if (t > 900) { look.BandA = new Color(0.45f, 0.25f, 0.18f); look.BandB = new Color(0.22f, 0.1f, 0.08f); }
                else if (t > 150 && p.Type == Universe.PlanetType.GasGiant)
                {
                    look.BandA = new Color(0.9f, 0.82f, 0.68f);
                    look.BandB = Color.Lerp(new Color(0.65f, 0.45f, 0.3f), new Color(0.8f, 0.7f, 0.5f), (float)rng.NextDouble());
                }
                else { look.BandA = new Color(0.55f, 0.8f, 0.85f); look.BandB = new Color(0.4f, 0.62f, 0.75f); }
                look.Atmosphere = new AtmosphereSettings
                {
                    TopHeight = body.Radius * 0.012, RayleighScaleHeight = body.Radius * 0.0004,
                    RayleighBeta = new Vector3(1.5e-6f, 3.6e-6f, 9e-6f) * (float)(6371e3 / body.Radius * 10),
                    MieScaleHeight = body.Radius * 0.0003, MieBeta = new Vector3(2e-6f, 2e-6f, 2e-6f) * (float)(6371e3 / body.Radius * 10),
                };
                return look;
            }

            bool oceanWorld = p.InHabitableZone && p.RetainsNitrogen;
            if (oceanWorld)
            {
                look.Type = 0;
                look.SeaLevel = 0.53f;
                look.Specular = 0.5f;
                look.CloudCoverage = (float)rng.Range(0.3, 0.6);
                // 차가운 쪽 생명가능지대일수록 극관이 크다
                look.IceLatitude = (float)math.clamp(0.95 - (300 - t) / 120.0, 0.45, 0.95);
                // 다른 광합성 색소: 붉은 별 주변 행성의 식물은 더 어두운 색일 수 있다
                look.LandLow = Color.Lerp(new Color(0.13f, 0.27f, 0.08f), new Color(0.22f, 0.12f, 0.1f), (float)rng.NextDouble() * 0.6f);
            }
            else
            {
                look.Type = 2;
                look.NoiseScale = (float)rng.Range(1.2, 2.0);
                if (t > 600) { look.LandLow = new Color(0.12f, 0.1f, 0.09f); look.LandHigh = new Color(0.35f, 0.27f, 0.22f); }
                else if (t < 180)
                {
                    look.LandLow = new Color(0.55f, 0.6f, 0.65f); look.LandHigh = new Color(0.85f, 0.88f, 0.92f);
                    look.IceLatitude = 0.3f;
                }
                else
                {
                    var rust = new Color(0.62f, 0.36f, 0.22f);
                    var gray = new Color(0.5f, 0.48f, 0.46f);
                    look.LandHigh = Color.Lerp(gray, rust, (float)rng.NextDouble());
                    look.LandLow = look.LandHigh * 0.45f;
                    look.IceLatitude = t < 250 ? 0.85f : 2f;
                }
                if (body.AtmosphereDensity > 5) look.CloudCoverage = 1f; // 금성형: 두꺼운 구름
            }

            if (body.AtmosphereDensity > 0)
            {
                // 레일리 산란 계수는 분자 수밀도(∝ 밀도)에 비례
                float scale = (float)(body.AtmosphereDensity / 1.225);
                look.Atmosphere = new AtmosphereSettings
                {
                    TopHeight = body.AtmosphereScaleHeight * 7.5,
                    RayleighScaleHeight = body.AtmosphereScaleHeight,
                    RayleighBeta = new Vector3(5.8e-6f, 13.5e-6f, 33.1e-6f) * Mathf.Clamp(scale, 0.05f, 3f),
                    MieScaleHeight = body.AtmosphereScaleHeight * 0.15,
                    MieBeta = Vector3.one * 21e-6f * Mathf.Clamp(scale, 0.05f, 3f),
                };
            }
            return look;
        }
    }
}
