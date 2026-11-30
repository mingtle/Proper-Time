using System;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.World
{
    /// <summary>
    /// 물리 좌표(double, z-up, 항성 중심 기준 m) ↔ 유니티 렌더링 좌표(float, y-up) 변환.
    ///
    /// 1) 떠다니는 원점: Origin(보통 플레이어 위치)을 빼서 렌더링 좌표를 항상 0 근처로 유지 → float 떨림 제거.
    /// 2) 축척 공간: 먼 천체는 카메라 기준으로 축소해서 가까이 그린다. 카메라를 중심으로 한 균일 축소는
    ///    보이는 각크기가 완전히 같으므로 화면상으로는 구분이 안 된다. 그래서 태양(1억 5천만 km 거리)도
    ///    카메라 far plane 안에 들어온다.
    /// </summary>
    public static class WorldSpace
    {
        /// <summary>렌더링 원점의 물리 좌표 [m].</summary>
        public static double3 Origin;

        /// <summary>이 거리[m]까지는 실제 크기 그대로, 그 너머는 로그 압축.</summary>
        public const double LinearRange = 20000.0;

        public static double CompressDistance(double d) =>
            d <= LinearRange ? d : LinearRange * (1.0 + Math.Log(d / LinearRange));

        public static Vector3 ToUnity(double3 p) => new Vector3((float)p.x, (float)p.z, (float)p.y);
        public static double3 FromUnity(Vector3 v) => new double3(v.x, v.z, v.y);

        /// <summary>
        /// 천체 고정 좌표축(물리 좌표의 y, z축) → 유니티 회전.
        /// 메시 오브젝트 좌표 = 천체 고정 좌표의 y/z 교환 (x, z, y) 이므로
        /// 오브젝트 +Y = 자전축 북극(z), 오브젝트 +Z = 천체 y축.
        /// </summary>
        public static Quaternion ToUnityRotation(double3 bodyY, double3 bodyZ) =>
            Quaternion.LookRotation(ToUnity(bodyY), ToUnity(bodyZ));

        /// <summary>
        /// 반지름 radius인 구(단위 구 메시)를 물리 위치에 배치한다.
        /// 표면까지의 거리를 기준으로 압축해서, 가까운 표면은 정확한 크기로 보인다.
        /// </summary>
        /// <param name="visualRadius">메시 크기 (대기 껍질처럼 본체보다 큰 경우). 축척은 본체 radius 기준으로 계산해
        /// 같은 천체의 여러 레이어(지표·대기)가 정확히 겹치게 한다. 음수면 radius와 같다.</param>
        /// <summary>반지름 radius 천체의 표면 거리 기준 축척 (가까우면 1).</summary>
        public static double ScaleFactor(double3 worldPosition, double radius)
        {
            double surface = math.length(worldPosition - Origin) - radius;
            return surface > LinearRange ? CompressDistance(surface) / surface : 1.0;
        }

        public static void Place(Transform t, double3 worldPosition, double radius, double visualRadius = -1)
        {
            double3 rel = worldPosition - Origin;
            double s = ScaleFactor(worldPosition, radius);
            t.position = ToUnity(rel * s);
            t.localScale = Vector3.one * (float)((visualRadius < 0 ? radius : visualRadius) * s);
        }
    }
}
