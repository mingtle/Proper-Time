using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProperTime.Physics;
using ProperTime.Universe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProperTime.World
{
    /// <summary>
    /// 쿼드트리 LOD 행성 지형.
    /// 정육면체의 6면을 각각 4분할 트리로 나누고, 카메라에 가까운 조각일수록 더 깊게 쪼갠다.
    /// 지구 기준 최대 깊이 17 → 조각 한 변 약 76 m, 정점 간격 약 2.4 m.
    ///
    /// - 정점 좌표는 조각 중심 기준(float)이고 조각 위치는 double로 계산 → 행성 표면에서도 떨림 없음
    /// - 메시 데이터는 백그라운드 스레드에서 계산하고, 메인 스레드는 업로드만 한다
    /// - LOD 경계의 틈은 "스커트"(가장자리를 안쪽으로 내린 띠)로 가린다
    /// </summary>
    public sealed class PlanetTerrainRenderer : IDisposable
    {
        private const int Segments = 32;
        /// <summary>LOD 분할 기준 (설정의 지형 디테일). 클수록 멀리까지 세밀하다</summary>
        public static double SplitFactor = 2.2;
        /// <summary>바위·나무 밀도 배율 (설정의 지형 디테일). 새로 만드는 조각부터 적용</summary>
        public static float ScatterMultiplier = 1f;
        private const int MaxConcurrentBuilds = 12;

        private static readonly double3[] FaceNormals =
        {
            new double3(0, 0, 1), new double3(0, 0, -1), new double3(1, 0, 0),
            new double3(-1, 0, 0), new double3(0, 1, 0), new double3(0, -1, 0),
        };

        private sealed class Node
        {
            public int Face, Depth;
            public double U0, V0, Size;      // 면 위 [0,1] 좌표 범위
            public double3 CenterDir;
            public double3 Origin;           // 메시 원점 (천체 고정 좌표, m)
            public double3 LodCenter;        // 실제 지형 높이를 반영한 조각 중심 (LOD 거리 계산용)
            public Node[] Children;
            public Mesh Mesh;
            public bool Building;
            public float LastSplitTime;
            public Matrix4x4[][] Scatter;    // 종류별 지표 소품 (조각 기준 오브젝트 좌표). 가장 세밀한 조각만
        }

        /// <summary>
        /// 지표 소품 설정: 바위·나무를 가까운(가장 세밀한) 조각에만 결정론적으로 배치한다.
        /// 밀도는 [개/km²]. 물리 충돌은 없다 (보이기만 함).
        /// </summary>
        public sealed class ScatterSettings
        {
            public double RockDensity = 4000;      // 바위
            public double TreeDensity = 0;         // 나무 (지구형 식생 지역)
            public Material RockMaterial, TrunkMaterial, FoliageMaterial;
        }

        private sealed class MeshData
        {
            public Node Node;
            public Vector3[] Vertices, Normals, Directions;
            public Vector2[] Terrain;
            public Vector3[] Detail;
            public int[] Indices;
            public Matrix4x4[][] Scatter;
        }

        private readonly CelestialBody _body;
        private readonly ITerrain _terrain;
        private readonly Material _material;
        private readonly int _maxDepth;
        private readonly Node[] _roots = new Node[6];
        private readonly ConcurrentQueue<MeshData> _completed = new ConcurrentQueue<MeshData>();
        private readonly List<Node> _drawList = new List<Node>();
        private readonly List<Node> _wanted = new List<Node>();
        private int _building;
        private RenderParams _renderParams;
        private readonly ScatterSettings _scatter;
        private RenderParams _rockParams, _trunkParams, _foliageParams;
        private readonly List<Matrix4x4>[] _instanceLists = { new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>() };
        private const int ScatterKinds = 5; // 바위 4종 + 나무 1종
        private const double DetailPeriod = 4096; // 셰이더 미세 무늬 좌표의 반복 주기 [m]

        public int DrawnChunks => _drawList.Count;
        public int PendingBuilds => _building;
        public int MaxDrawnDepth { get; private set; }

        public PlanetTerrainRenderer(CelestialBody body, Material material, ScatterSettings scatter = null, double targetChunkSize = 80)
        {
            _body = body;
            _scatter = scatter;
            if (scatter != null)
            {
                _rockParams = new RenderParams(scatter.RockMaterial) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
                if (scatter.TrunkMaterial != null)
                {
                    _trunkParams = new RenderParams(scatter.TrunkMaterial) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
                    _foliageParams = new RenderParams(scatter.FoliageMaterial) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
                }
            }
            _terrain = body.Terrain;
            _material = material;
            double faceEdge = body.Radius * Math.PI / 2;
            _maxDepth = Math.Max(1, (int)Math.Ceiling(Math.Log(faceEdge / targetChunkSize, 2)));
            _renderParams = new RenderParams(material)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
            };

            for (int f = 0; f < 6; f++)
            {
                _roots[f] = CreateNode(f, 0, 0, 0, 1);
                Upload(BuildMeshData(_roots[f])); // 최상위 6조각은 즉시 생성
            }
        }

        private Node CreateNode(int face, int depth, double u0, double v0, double size)
        {
            var n = new Node { Face = face, Depth = depth, U0 = u0, V0 = v0, Size = size };
            n.CenterDir = FacePointToDirection(face, u0 + size * 0.5, v0 + size * 0.5);
            n.Origin = n.CenterDir * _body.Radius;
            // 고지대(화성 해발 5 km 등)에서도 발밑 조각이 가깝다고 판단되도록 실제 높이를 반영
            _terrain.Sample(n.CenterDir, 4, out double h, out _);
            n.LodCenter = n.CenterDir * (_body.Radius + (_terrain.HasOcean ? Math.Max(h, 0) : h));
            return n;
        }

        private static double3 FacePointToDirection(int face, double u, double v)
        {
            double3 up = FaceNormals[face];
            double3 a = new double3(up.y, up.z, up.x);
            double3 b = math.cross(up, a);
            double3 p = up + (2 * u - 1) * a + (2 * v - 1) * b;
            // 정육면체 → 구 (모서리 몰림을 줄이는 매핑)
            double x2 = p.x * p.x, y2 = p.y * p.y, z2 = p.z * p.z;
            return math.normalize(new double3(
                p.x * Math.Sqrt(1 - y2 / 2 - z2 / 2 + y2 * z2 / 3),
                p.y * Math.Sqrt(1 - x2 / 2 - z2 / 2 + x2 * z2 / 3),
                p.z * Math.Sqrt(1 - x2 / 2 - y2 / 2 + x2 * y2 / 3)));
        }

        private double NodeEdgeMeters(Node n) => _body.Radius * Math.PI / 2 * n.Size;

        /// <summary>
        /// 매 프레임 호출. cameraBodyFixed = 카메라(우주선)의 천체 고정 좌표 [m].
        /// worldScale·worldPosition·rotation = 천체를 유니티 공간에 놓는 변환 (WorldSpace 압축 포함).
        /// </summary>
        public void Update(double3 cameraBodyFixed, Func<double3, Vector3> bodyFixedToUnity, Quaternion rotation, float scale)
        {
            while (_completed.TryDequeue(out var data))
            {
                Upload(data);
                _building--;
            }

            _drawList.Clear();
            _wanted.Clear();
            MaxDrawnDepth = 0;
            double camDist = math.length(cameraBodyFixed);
            double3 camDir = cameraBodyFixed / camDist;
            // 지평선 각도: 이보다 먼 조각은 행성 뒤에 숨어 보이지 않는다
            double horizon = Math.Acos(Math.Min(1.0, _body.Radius / Math.Max(camDist, _body.Radius + 1)));
            foreach (var root in _roots) Visit(root, cameraBodyFixed, camDir, horizon);

            // 가까운 조각부터 생성 요청
            _wanted.Sort((a, b) =>
                math.distancesq(a.LodCenter, cameraBodyFixed).CompareTo(math.distancesq(b.LodCenter, cameraBodyFixed)));
            foreach (var n in _wanted)
            {
                if (_building >= MaxConcurrentBuilds) break;
                n.Building = true;
                _building++;
                var node = n;
                Task.Run(() =>
                {
                    try { _completed.Enqueue(BuildMeshData(node)); }
                    catch (Exception e) { Debug.LogException(e); _completed.Enqueue(new MeshData { Node = node }); }
                });
            }

            foreach (var l in _instanceLists) l.Clear();
            foreach (var n in _drawList)
            {
                var m = Matrix4x4.TRS(bodyFixedToUnity(n.Origin), rotation, Vector3.one * scale);
                Graphics.RenderMesh(_renderParams, n.Mesh, 0, m);
                if (n.Scatter != null && scale > 0.999f)
                    for (int k = 0; k < ScatterKinds; k++)
                        foreach (var local in n.Scatter[k]) _instanceLists[k].Add(m * local);
            }
            if (_scatter == null) return;
            var rocks = MeshFactory.Rocks;
            for (int k = 0; k < 4; k++) DrawInstanced(_rockParams, rocks[k], _instanceLists[k]);
            if (_scatter.TrunkMaterial != null)
            {
                DrawInstanced(_trunkParams, MeshFactory.TreeTrunk, _instanceLists[4]);
                DrawInstanced(_foliageParams, MeshFactory.TreeFoliage, _instanceLists[4]);
            }
        }

        private static void DrawInstanced(RenderParams rp, Mesh mesh, List<Matrix4x4> list)
        {
            for (int start = 0; start < list.Count; start += 1000)
                Graphics.RenderMeshInstanced(rp, mesh, 0, list, Math.Min(1000, list.Count - start), start);
        }

        private void Visit(Node n, double3 cam, double3 camDir, double horizon)
        {
            // 지평선 너머 조각은 건너뜀 (조각의 각 크기만큼 여유)
            double nodeAngle = Math.PI / 4 * n.Size * 1.5 + 0.02;
            double angle = Math.Acos(math.clamp(math.dot(n.CenterDir, camDir), -1, 1));
            if (n.Depth > 0 && angle > horizon + nodeAngle) return;

            double edge = NodeEdgeMeters(n);
            double dist = math.distance(cam, n.LodCenter) - edge * 0.75;
            bool wantSplit = n.Depth < _maxDepth && dist < edge * SplitFactor;

            if (wantSplit)
            {
                if (n.Children == null)
                {
                    double h = n.Size * 0.5;
                    n.Children = new[]
                    {
                        CreateNode(n.Face, n.Depth + 1, n.U0, n.V0, h),
                        CreateNode(n.Face, n.Depth + 1, n.U0 + h, n.V0, h),
                        CreateNode(n.Face, n.Depth + 1, n.U0, n.V0 + h, h),
                        CreateNode(n.Face, n.Depth + 1, n.U0 + h, n.V0 + h, h),
                    };
                }
                bool ready = true;
                foreach (var c in n.Children)
                {
                    if (c.Mesh == null)
                    {
                        ready = false;
                        if (!c.Building) _wanted.Add(c);
                    }
                }
                if (ready)
                {
                    n.LastSplitTime = Time.time;
                    foreach (var c in n.Children) Visit(c, cam, camDir, horizon);
                    return;
                }
            }
            else if (n.Children != null && Time.time - n.LastSplitTime > 3f && !AnyBuilding(n))
            {
                // 멀어진 지 3초 지난 자식 조각들은 메모리 해제
                foreach (var c in n.Children) Release(c);
                n.Children = null;
            }

            if (n.Mesh != null)
            {
                _drawList.Add(n);
                MaxDrawnDepth = Math.Max(MaxDrawnDepth, n.Depth);
            }
        }

        private static bool AnyBuilding(Node n)
        {
            if (n.Building) return true;
            if (n.Children != null) foreach (var c in n.Children) if (AnyBuilding(c)) return true;
            return false;
        }

        private static void Release(Node n)
        {
            if (n.Children != null) foreach (var c in n.Children) Release(c);
            if (n.Mesh != null) UnityEngine.Object.Destroy(n.Mesh);
            n.Mesh = null;
            n.Children = null;
        }

        // ---------------- 메시 생성 (백그라운드 스레드) ----------------

        private MeshData BuildMeshData(Node node)
        {
            const int s = Segments;
            int stride = s + 3; // 법선 계산용 테두리 한 줄씩 포함
            var pos = new double3[stride * stride];
            var heights = new double[stride * stride];
            var moist = new double[stride * stride];
            var dirs = new double3[stride * stride];
            // 모든 LOD 단계가 같은 높이 함수(최대 디테일)를 쓴다: 이웃 조각의 경계 높이가 일치하고
            // 물리(착륙 판정)와도 정확히 같은 지면이 된다. (깊이별로 디테일을 줄이면 수백 m 계단이 생긴다)
            const int octaves = TerrestrialTerrain.MaxDetailOctaves;
            bool ocean = _terrain.HasOcean;

            for (int j = 0; j < stride; j++)
            for (int i = 0; i < stride; i++)
            {
                double u = node.U0 + node.Size * (i - 1) / s;
                double v = node.V0 + node.Size * (j - 1) / s;
                double3 dir = FacePointToDirection(node.Face, u, v);
                _terrain.Sample(dir, octaves, out double h, out double m);
                int k = j * stride + i;
                heights[k] = h;
                moist[k] = m;
                dirs[k] = dir;
                double renderH = ocean ? Math.Max(h, 0) : h; // 바다는 해수면을 그린다
                pos[k] = dir * (_body.Radius + renderH);
            }

            int n1 = s + 1;
            int skirtCount = 4 * s;
            int vertexCount = n1 * n1 + 4 * n1;
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var terrainData = new Vector2[vertexCount];
            var directions = new Vector3[vertexCount];
            var detail = new Vector3[vertexCount];

            for (int j = 0; j <= s; j++)
            for (int i = 0; i <= s; i++)
            {
                int k = (j + 1) * stride + (i + 1);
                double3 du = pos[k + 1] - pos[k - 1];
                double3 dv = pos[k + stride] - pos[k - stride];
                double3 nrm = math.normalize(math.cross(du, dv));
                if (math.dot(nrm, dirs[k]) < 0) nrm = -nrm;
                int vi = j * n1 + i;
                vertices[vi] = ToObject(pos[k] - node.Origin);
                normals[vi] = ToObject(nrm);
                terrainData[vi] = new Vector2((float)heights[k], (float)moist[k]);
                directions[vi] = ToObject(dirs[k]);
                // 셰이더 미세 무늬용 좌표: 절대 위치(double)를 4096 m 주기로 접어 float 정밀도 유지 (1 m 이하 무늬 가능)
                double3 pk = pos[k];
                detail[vi] = ToObject(pk - DetailPeriod * math.floor(pk / DetailPeriod));
            }

            // 스커트: 가장자리 정점을 아래로 내린 복사본
            double skirtDepth = NodeEdgeMeters(node) * 0.05 + 20;
            int sv = n1 * n1;
            int[] edgeIndices = new int[4 * n1];
            for (int e = 0; e < n1; e++)
            {
                edgeIndices[e] = e;                         // 아래 (j=0)
                edgeIndices[n1 + e] = s * n1 + e;           // 위 (j=s)
                edgeIndices[2 * n1 + e] = e * n1;           // 왼쪽 (i=0)
                edgeIndices[3 * n1 + e] = e * n1 + s;       // 오른쪽 (i=s)
            }
            for (int e = 0; e < edgeIndices.Length; e++)
            {
                int src = edgeIndices[e];
                Vector3 d = directions[src];
                vertices[sv + e] = vertices[src] - d * (float)skirtDepth;
                normals[sv + e] = normals[src];
                terrainData[sv + e] = terrainData[src];
                directions[sv + e] = directions[src];
                detail[sv + e] = detail[src];
            }

            var indices = new List<int>(s * s * 6 + skirtCount * 12);
            for (int j = 0; j < s; j++)
            for (int i = 0; i < s; i++)
            {
                int a = j * n1 + i, b = a + 1, c = a + n1, d = c + 1;
                indices.Add(a); indices.Add(c); indices.Add(b);
                indices.Add(b); indices.Add(c); indices.Add(d);
            }
            // 감김 방향 확인: 첫 삼각형의 법선이 바깥(위)을 향하도록 (유니티는 시계 방향이 앞면)
            Vector3 tn = Vector3.Cross(vertices[n1] - vertices[0], vertices[1] - vertices[0]);
            bool flip = Vector3.Dot(tn, normals[0]) < 0;
            if (flip)
                for (int t = 0; t < indices.Count; t += 3) (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);

            // 스커트 띠: 양면으로 추가해 감김 방향에 상관없이 보이게
            for (int side = 0; side < 4; side++)
            for (int e = 0; e < s; e++)
            {
                int a = edgeIndices[side * n1 + e], b = edgeIndices[side * n1 + e + 1];
                int a2 = sv + side * n1 + e, b2 = a2 + 1;
                indices.Add(a); indices.Add(b); indices.Add(a2);
                indices.Add(b); indices.Add(b2); indices.Add(a2);
                indices.Add(a); indices.Add(a2); indices.Add(b);
                indices.Add(b); indices.Add(a2); indices.Add(b2);
            }

            return new MeshData
            {
                Node = node, Vertices = vertices, Normals = normals, Terrain = terrainData,
                Directions = directions, Detail = detail, Indices = indices.ToArray(),
                Scatter = _scatter != null && node.Depth >= _maxDepth - 1 ? BuildScatter(node) : null,
            };
        }

        /// <summary>
        /// 바위·나무 배치 (결정론적: 같은 조각이면 항상 같은 자리). 바위 크기는 작은 것이 훨씬 많은 거듭제곱 분포.
        /// 나무: 육지, 해발 2500 m 이하, 습한 곳, 사막(아열대) 제외.
        /// </summary>
        private Matrix4x4[][] BuildScatter(Node node)
        {
            var lists = new List<Matrix4x4>[ScatterKinds];
            for (int k = 0; k < ScatterKinds; k++) lists[k] = new List<Matrix4x4>();
            double edgeKm = NodeEdgeMeters(node) / 1000;
            var rng = new Core.DeterministicRandom(Core.Hash.Combine((ulong)(node.Face * 31 + node.Depth),
                (long)(node.U0 * (1L << 40)), (long)(node.V0 * (1L << 40)), 0x5CA7));
            bool ocean = _terrain.HasOcean;

            void Place(int kind, double scaleMin, double scaleMax, double exponent)
            {
                double u = node.U0 + rng.NextDouble() * node.Size, v = node.V0 + rng.NextDouble() * node.Size;
                double3 dir = FacePointToDirection(node.Face, u, v);
                _terrain.Sample(dir, TerrestrialTerrain.MaxDetailOctaves, out double h, out double moist);
                double yaw = rng.Range(0, 360);
                double size = scaleMin * Math.Pow(scaleMax / scaleMin, Math.Pow(rng.NextDouble(), exponent));
                if (ocean && h < 2) return;
                if (kind == 4)
                {
                    double lat = Math.Abs(dir.z);
                    bool dry = moist < 0.5 || Math.Abs(lat - 0.42) < 0.1;
                    if (h > 2500 || dry || lat > 0.8) return;
                }
                double3 p = dir * (_body.Radius + h) - node.Origin;
                Vector3 up = ToObject(dir);
                var rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, (float)yaw, 0);
                // 바위는 조금 묻힌다
                Vector3 pos = ToObject(p) - up * (kind < 4 ? (float)size * 0.25f : 0f);
                lists[kind].Add(Matrix4x4.TRS(pos, rot, Vector3.one * (float)size));
            }

            int rocks = rng.Poisson(_scatter.RockDensity * ScatterMultiplier * edgeKm * edgeKm);
            for (int i = 0; i < rocks; i++) Place(rng.RangeInt(0, 4), 0.25, 3.0, 2.5);
            int trees = rng.Poisson(_scatter.TreeDensity * ScatterMultiplier * edgeKm * edgeKm);
            for (int i = 0; i < trees; i++) Place(4, 6, 22, 1.0);

            var result = new Matrix4x4[ScatterKinds][];
            for (int k = 0; k < ScatterKinds; k++) result[k] = lists[k].ToArray();
            return result;
        }

        /// <summary>천체 고정 좌표(z-up) → 메시 오브젝트 좌표(y-up): y/z 교환</summary>
        private static Vector3 ToObject(double3 v) => new Vector3((float)v.x, (float)v.z, (float)v.y);

        private void Upload(MeshData d)
        {
            d.Node.Building = false;
            if (d.Vertices == null) return;
            var mesh = new Mesh { name = $"Terrain {d.Node.Face}/{d.Node.Depth}", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = d.Vertices;
            mesh.normals = d.Normals;
            mesh.SetUVs(0, d.Terrain);
            mesh.SetUVs(2, d.Directions);
            mesh.SetUVs(3, d.Detail);
            mesh.triangles = d.Indices;
            mesh.RecalculateBounds();
            d.Node.Mesh = mesh;
            d.Node.Scatter = d.Scatter;
        }

        public void Dispose()
        {
            foreach (var r in _roots) Release(r);
        }
    }
}
