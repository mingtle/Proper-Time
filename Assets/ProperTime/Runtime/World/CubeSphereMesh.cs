using UnityEngine;
using UnityEngine.Rendering;

namespace ProperTime.World
{
    /// <summary>
    /// 정육면체를 부풀린 단위 구(반지름 1). 유니티 기본 Sphere보다 정점이 고르게 분포하고,
    /// 각 면을 나중에 쿼드트리 LOD 지형 조각으로 쪼개기 쉽다 (2단계 행성 지형의 기반).
    /// </summary>
    public static class CubeSphereMesh
    {
        private static readonly Vector3[] Faces =
        {
            Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back,
        };

        public static Mesh Create(int resolution = 96)
        {
            int vertsPerFace = (resolution + 1) * (resolution + 1);
            var vertices = new Vector3[vertsPerFace * 6];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[resolution * resolution * 6 * 6];
            int t = 0;

            for (int f = 0; f < 6; f++)
            {
                Vector3 up = Faces[f];
                Vector3 axisA = new Vector3(up.y, up.z, up.x);
                Vector3 axisB = Vector3.Cross(up, axisA);
                int baseIndex = f * vertsPerFace;

                for (int y = 0; y <= resolution; y++)
                for (int x = 0; x <= resolution; x++)
                {
                    int i = baseIndex + y * (resolution + 1) + x;
                    Vector2 p = new Vector2(x, y) / resolution;
                    Vector3 c = up + (p.x - 0.5f) * 2f * axisA + (p.y - 0.5f) * 2f * axisB;
                    vertices[i] = SpherifyEven(c);
                    uvs[i] = p;

                    if (x < resolution && y < resolution)
                    {
                        triangles[t++] = i;
                        triangles[t++] = i + resolution + 2;
                        triangles[t++] = i + resolution + 1;
                        triangles[t++] = i;
                        triangles[t++] = i + 1;
                        triangles[t++] = i + resolution + 2;
                    }
                }
            }

            var mesh = new Mesh { name = "CubeSphere", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.normals = vertices; // 단위 구는 위치 = 법선
            mesh.RecalculateTangents();
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return mesh;
        }

        /// <summary>정육면체 점을 구 위로 옮기되 면 모서리에 정점이 몰리지 않게 하는 매핑.</summary>
        private static Vector3 SpherifyEven(Vector3 p)
        {
            float x2 = p.x * p.x, y2 = p.y * p.y, z2 = p.z * p.z;
            return new Vector3(
                p.x * Mathf.Sqrt(1f - y2 / 2f - z2 / 2f + y2 * z2 / 3f),
                p.y * Mathf.Sqrt(1f - x2 / 2f - z2 / 2f + x2 * z2 / 3f),
                p.z * Mathf.Sqrt(1f - x2 / 2f - y2 / 2f + x2 * y2 / 3f));
        }
    }
}
