using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProperTime.Universe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProperTime.World
{
    /// <summary>
    /// 배경 하늘 = 게임 은하 모델이 실제로 생성한 별들 + 은하수(멀리 있는 수천억 개 별의 빛).
    /// 거리·광도·표면온도로 겉보기 V 등급과 색을 계산하고, 은하 좌표 → 황도 좌표로 변환해 배치한다.
    /// 즉 하늘에 보이는 별로 워프하면 바로 그 별에 도착한다.
    /// </summary>
    public static class StarfieldBuilder
    {
        public struct Stats
        {
            public int Scanned;    // 검사한 별 수
            public int Visible;    // 하늘에 그린 별 수
            public int VisibleGiants;
            public double Milliseconds;
        }

        private struct VisibleStar
        {
            public Vector3 Direction;
            public double Magnitude;
            public double Temperature;
            public bool Giant;
        }

        /// <summary>겉보기 V 등급 m = M_V + 5·log10(d / 10 pc)</summary>
        public static double ApparentMagnitude(double luminositySolar, double temperature, double distanceParsec) =>
            StarGenerator.AbsoluteVisualMagnitude(luminositySolar, temperature) + 5.0 * Math.Log10(distanceParsec / 10.0);

        /// <summary>메시로 만들기 전의 별 하늘 데이터. 백그라운드 스레드에서 계산할 수 있다.</summary>
        public sealed class SkyData
        {
            public List<Vector3> Vertices = new List<Vector3>();
            public List<Color> Colors = new List<Color>();
            public List<Vector2> Uv0 = new List<Vector2>();
            public List<Vector2> Uv1 = new List<Vector2>();  // (표면온도 K, 밝기) — 셰이더가 도플러 색 변화를 계산
            public List<int> Indices = new List<int>();
            public Stats Stats;
            public double3 ObserverParsec;
            public float RenderDistance;
        }

        /// <summary>태양 위치에서 본 하늘 (테스트·기본값)</summary>
        public static Mesh Build(GalaxyModel galaxy, double radiusParsec, double magnitudeLimit,
                                 float renderDistance, float pixelAngle, out Stats stats)
        {
            var data = Compute(galaxy, GalaxyModel.SunPositionParsec, radiusParsec, magnitudeLimit,
                               renderDistance, pixelAngle, includeSun: false);
            stats = data.Stats;
            return ToMesh(data);
        }

        public static Mesh ToMesh(SkyData d)
        {
            var mesh = new Mesh { name = "Starfield", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(d.Vertices);
            mesh.SetColors(d.Colors);
            mesh.SetUVs(0, d.Uv0);
            mesh.SetUVs(1, d.Uv1);
            mesh.SetTriangles(d.Indices, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * d.RenderDistance * 2.2f);
            return mesh;
        }

        /// <summary>
        /// 은하 안 임의의 위치(observer)에서 본 맨눈 하늘. 다른 별로 가면 가까운 별들의 위치가 바뀌고,
        /// 태양도 하늘의 별 하나가 된다 (includeSun).
        /// </summary>
        public static SkyData Compute(GalaxyModel galaxy, double3 observer, double radiusParsec, double magnitudeLimit,
                                      float renderDistance, float pixelAngle, bool includeSun)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double3 sun = observer;
            int3 min = GalaxyModel.SectorOf(sun - radiusParsec);
            int3 max = GalaxyModel.SectorOf(sun + radiusParsec);
            double sectorReach = radiusParsec + GalaxyModel.SectorSizeParsec;

            // x 슬라이스마다 병렬 처리 후 순서대로 합친다 (결과가 항상 같도록)
            int slices = max.x - min.x + 1;
            var perSlice = new List<VisibleStar>[slices];
            var scanned = new int[slices];
            Parallel.For(0, slices, sx =>
            {
                var list = new List<VisibleStar>();
                int x = min.x + sx;
                for (int y = min.y; y <= max.y; y++)
                for (int z = min.z; z <= max.z; z++)
                {
                    var sector = new int3(x, y, z);
                    if (math.distance(GalaxyModel.SectorCenter(sector), sun) > sectorReach) continue;
                    int count = galaxy.StarCountInSector(sector);
                    for (int i = 0; i < count; i++)
                    {
                        var star = galaxy.GetStar(sector, i, out double3 pos);
                        scanned[sx]++;
                        double dist = math.distance(pos, sun);
                        if (dist > radiusParsec || dist < 0.01) continue;
                        double m = ApparentMagnitude(star.Luminosity, star.Temperature, dist);
                        if (m > magnitudeLimit) continue;

                        list.Add(new VisibleStar
                        {
                            Direction = DirectionToUnity(pos - sun),
                            Magnitude = m,
                            Temperature = star.Temperature,
                            Giant = star.IsGiant,
                        });
                    }
                }
                perSlice[sx] = list;
            });

            var d = new SkyData { ObserverParsec = observer, RenderDistance = renderDistance };
            foreach (var n in scanned) d.Stats.Scanned += n;

            var all = new List<VisibleStar>();
            foreach (var list in perSlice) all.AddRange(list);
            if (includeSun)
            {
                double sunDist = math.distance(GalaxyModel.SunPositionParsec, observer);
                if (sunDist > 0.01)
                {
                    var s = StarCatalog.Sun.Star;
                    double m = ApparentMagnitude(s.Luminosity, s.Temperature, sunDist);
                    if (m <= magnitudeLimit)
                        all.Add(new VisibleStar
                        {
                            Direction = DirectionToUnity(GalaxyModel.SunPositionParsec - observer),
                            Magnitude = m, Temperature = s.Temperature,
                        });
                }
            }

            foreach (var s in all)
            {
                double flux = Math.Pow(10.0, -0.4 * (s.Magnitude - magnitudeLimit)); // 한계 등급 대비 밝기
                // 한계 등급 근처(대부분의 별)는 겨우 보이게, 1등성급만 번지게
                float sizePx = (float)Math.Min(1.3 + 0.6 * Math.Log10(flux), 6.0);
                float intensity = (float)Math.Min(0.1 * Math.Pow(flux, 0.6), 8.0);
                AddQuad(d, s.Direction * renderDistance, renderDistance * pixelAngle * sizePx,
                        TemperatureToColor(s.Temperature) * intensity, (float)s.Temperature, intensity);
                d.Stats.Visible++;
                if (s.Giant) d.Stats.VisibleGiants++;
            }
            d.Stats.Milliseconds = sw.Elapsed.TotalMilliseconds;
            return d;
        }

        private static Vector3 DirectionToUnity(double3 modelDelta) =>
            WorldSpace.ToUnity(math.normalize(CoordinateTransforms.ModelDeltaToEcliptic(modelDelta)));

        /// <summary>
        /// 은하수: 하늘 전체를 덮는 구 메시. 정점마다 그 방향의 은하 표면 밝기를 적분해 정점 색으로 넣는다.
        /// </summary>
        public static Mesh BuildMilkyWay(float renderDistance, float exposure, int lonSegments = 360, int latSegments = 180)
        {
            int w = lonSegments + 1, h = latSegments + 1;
            var vertices = new Vector3[w * h];
            var brightness = new double[w * h];
            var bulgeFrac = new double[w * h];

            Parallel.For(0, h, j =>
            {
                double lat = Math.PI * j / latSegments - Math.PI / 2;
                for (int i = 0; i < w; i++)
                {
                    double lon = 2 * Math.PI * i / lonSegments;
                    var dir = new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
                    int k = j * w + i;
                    vertices[k] = dir * renderDistance;
                    double3 gal = CoordinateTransforms.EclipticToGalactic(WorldSpace.FromUnity(dir));
                    brightness[k] = GalaxyModel.SkySurfaceBrightness(math.normalize(gal), out bulgeFrac[k]);
                }
            });

            double maxB = 0;
            foreach (var b in brightness) maxB = Math.Max(maxB, b);

            var colors = new Color[w * h];
            var uvs = new Vector2[w * h];
            var uv1 = new Vector2[w * h]; // (유효온도, −1): 셰이더의 도플러 색 이동용
            var diskColor = new Color(0.78f, 0.82f, 1.0f);   // 원반: 젊고 뜨거운 별이 섞여 약간 푸른빛
            var bulgeColor = new Color(1.0f, 0.86f, 0.66f);  // 팽대부: 늙은 별 → 노란빛
            for (int k = 0; k < colors.Length; k++)
            {
                // 대비를 키워 은하면 밖은 거의 검게 (실제 하늘의 은하수 밝기 비율은 수십 배)
                float v = (float)Math.Pow(brightness[k] / maxB, 1.4) * exposure;
                colors[k] = Color.Lerp(diskColor, bulgeColor, (float)bulgeFrac[k]).linear * v;
                uvs[k] = new Vector2(0.5f, 0.5f); // 별 셰이더의 원형 감쇠를 쓰지 않도록 중앙값
                uv1[k] = new Vector2(Mathf.Lerp(7000f, 4500f, (float)bulgeFrac[k]), -1f);
            }

            var indices = new int[lonSegments * latSegments * 6];
            int t = 0;
            for (int j = 0; j < latSegments; j++)
            for (int i = 0; i < lonSegments; i++)
            {
                int a = j * w + i, b = a + 1, c = a + w, d = c + 1;
                indices[t++] = a; indices[t++] = c; indices[t++] = b;
                indices[t++] = b; indices[t++] = c; indices[t++] = d;
            }

            var mesh = new Mesh { name = "MilkyWay", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.uv = uvs;
            mesh.uv2 = uv1;
            mesh.triangles = indices;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * renderDistance * 2.2f);
            return mesh;
        }

        private static void AddQuad(SkyData d, Vector3 center, float halfSize, Color color, float temperature, float intensity)
        {
            Vector3 n = center.normalized;
            Vector3 right = Vector3.Cross(n, Math.Abs(n.y) < 0.99f ? Vector3.up : Vector3.right).normalized * halfSize;
            Vector3 up = Vector3.Cross(right, n).normalized * halfSize;
            int b = d.Vertices.Count;
            d.Vertices.Add(center - right - up); d.Uv0.Add(new Vector2(0, 0));
            d.Vertices.Add(center + right - up); d.Uv0.Add(new Vector2(1, 0));
            d.Vertices.Add(center + right + up); d.Uv0.Add(new Vector2(1, 1));
            d.Vertices.Add(center - right + up); d.Uv0.Add(new Vector2(0, 1));
            for (int k = 0; k < 4; k++)
            {
                d.Colors.Add(color);
                d.Uv1.Add(new Vector2(temperature, intensity));
            }
            d.Indices.Add(b); d.Indices.Add(b + 1); d.Indices.Add(b + 2);
            d.Indices.Add(b); d.Indices.Add(b + 2); d.Indices.Add(b + 3);
        }

        /// <summary>흑체 색온도 → RGB (Tanner Helland 근사, 1000–40000 K). 선형 색공간으로 반환.</summary>
        public static Color TemperatureToColor(double kelvin)
        {
            double t = Math.Max(1000, Math.Min(40000, kelvin)) / 100.0;
            double r, g, b;
            if (t <= 66) r = 255;
            else r = 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            if (t <= 66) g = 99.4708025861 * Math.Log(t) - 161.1195681661;
            else g = 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            if (t >= 66) b = 255;
            else if (t <= 19) b = 0;
            else b = 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
            // sRGB → 선형 (스레드 안전한 순수 계산)
            return new Color(SrgbToLinear(r / 255.0), SrgbToLinear(g / 255.0), SrgbToLinear(b / 255.0));
        }

        private static float SrgbToLinear(double c)
        {
            c = Math.Max(0, Math.Min(1, c));
            return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
        }
    }
}
