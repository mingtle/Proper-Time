using System.Collections.Generic;
using ProperTime.Core;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.World
{
    /// <summary>절차적으로 만드는 작은 메시들: 바위, 나무, 원뿔.</summary>
    public static class MeshFactory
    {
        private static Mesh[] _rocks;
        private static Mesh _trunk, _foliage;

        /// <summary>바위 변형 4종: 정이십면체를 한 번 나눈 뒤 노이즈로 울퉁불퉁하게, 아래는 평평하게 (반지름 약 1)</summary>
        public static Mesh[] Rocks
        {
            get
            {
                if (_rocks != null) return _rocks;
                _rocks = new Mesh[4];
                for (int i = 0; i < 4; i++) _rocks[i] = CreateRock((ulong)(i * 7919 + 13));
                return _rocks;
            }
        }

        // 높이 1 기준 침엽수: 줄기 반지름 2%, 잎 반지름 최대 22% (높이 15 m 나무 → 줄기 0.3 m, 잎 폭 6.6 m)
        public static Mesh TreeTrunk => _trunk ??= CreateCone(6, 0.022f, 0.01f, 0.8f, false);
        public static Mesh TreeFoliage => _foliage ??= CreateFoliage();

        private static Mesh CreateRock(ulong seed)
        {
            // 정이십면체
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            var f = new List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
            };
            // 한 번 세분
            var cache = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (cache.TryGetValue(key, out int idx)) return idx;
                v.Add(((v[a] + v[b]) * 0.5f));
                cache[key] = v.Count - 1;
                return v.Count - 1;
            }
            var f2 = new List<int>();
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                f2.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            // 울퉁불퉁하게 + 납작하게 + 바닥 평평
            var stretch = new Vector3(1f + (seed % 3) * 0.2f, 0.6f + (seed % 5) * 0.06f, 1f);
            for (int i = 0; i < v.Count; i++)
            {
                var p = v[i].normalized;
                double n = Noise.Fbm(new double3(p.x, p.y, p.z) * 1.7, seed, 3);
                p *= 1f + (float)n * 0.45f;
                p = Vector3.Scale(p, stretch);
                if (p.y < -0.3f) p.y = -0.3f;
                v[i] = p;
            }
            // 각진 바위 느낌: 면마다 정점을 따로 (평면 셰이딩)
            var fv = new List<Vector3>();
            var fi = new List<int>();
            for (int i = 0; i < f2.Count; i++) { fv.Add(v[f2[i]]); fi.Add(i); }
            var mesh = new Mesh { name = "Rock" };
            mesh.SetVertices(fv);
            mesh.SetTriangles(fi, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>침엽수 잎: 원뿔 3단 (높이 0.3 ~ 1.0)</summary>
        private static Mesh CreateFoliage()
        {
            var combine = new List<CombineInstance>();
            float[] bottoms = { 0.2f, 0.45f, 0.68f };
            float[] radii = { 0.22f, 0.17f, 0.11f };
            for (int i = 0; i < 3; i++)
            {
                var cone = CreateCone(8, radii[i], 0f, 0.34f, true);
                combine.Add(new CombineInstance { mesh = cone, transform = Matrix4x4.Translate(new Vector3(0, bottoms[i], 0)) });
            }
            var mesh = new Mesh { name = "Foliage" };
            mesh.CombineMeshes(combine.ToArray(), true, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>원뿔대 (아래 반지름 r0 → 위 r1, 높이 h, y=0에서 위로). capped면 아래를 막는다.</summary>
        public static Mesh CreateCone(int segments, float r0, float r1, float h, bool capped)
        {
            var v = new List<Vector3>(); var idx = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(dir * r0);
                v.Add(dir * r1 + Vector3.up * h);
                if (i < segments)
                {
                    int b = i * 2;
                    idx.AddRange(new[] { b, b + 1, b + 2, b + 2, b + 1, b + 3 });
                }
            }
            if (capped)
            {
                int c = v.Count;
                v.Add(Vector3.zero);
                for (int i = 0; i < segments; i++) idx.AddRange(new[] { c, i * 2, i * 2 + 2 }); // 아래를 향한 면
            }
            var mesh = new Mesh { name = "Cone" };
            mesh.SetVertices(v);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
