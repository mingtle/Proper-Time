using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 레일(케플러 궤도) 위를 도는 천체. 행성끼리의 섭동은 무시하고 정해진 궤도로 움직인다
    /// (KSP 등에서 쓰는 방식). 대신 우주선은 모든 천체의 중력을 실제로 받는다.
    /// </summary>
    public sealed class CelestialBody
    {
        public string Name;
        public double GM;                 // [m³/s²]
        public double Radius;             // [m]
        public CelestialBody Parent;      // null이면 계의 중심(항성)
        public OrbitalElements Orbit;     // 부모 기준 궤도
        public UnityEngine.Color Color = UnityEngine.Color.gray;
        public bool IsStar;
        public RotationModel Rotation;    // WRate = 0 이면 자전 없음
        public double Temperature;        // 항성: 유효온도, 행성: 평형온도 [K]
        public object Metadata;           // 생성 원본 데이터 (예: Universe.PlanetData)

        /// <summary>해수면(기준면) 대기 밀도 [kg/m³]. 0이면 대기 없음.</summary>
        public double AtmosphereDensity;
        /// <summary>대기 밀도 스케일 높이 [m]: ρ(h) = ρ0·e^(−h/H)</summary>
        public double AtmosphereScaleHeight = 1;

        /// <summary>지형 높이 함수 (천체 고정 좌표의 단위 방향 → 기준 반지름 대비 높이 [m]). null이면 매끈한 구.</summary>
        public ITerrain Terrain;

        public double AtmosphereDensityAt(double altitude) =>
            AtmosphereDensity <= 0 ? 0 : AtmosphereDensity * Math.Exp(-Math.Max(altitude, 0) / AtmosphereScaleHeight);

        // ---- 자전 ----

        public void GetAxes(double t, out double3 x, out double3 y, out double3 z)
        {
            if (Rotation.IsValid)
            {
                Rotation.GetAxes(t, out x, out y, out z);
                return;
            }
            x = new double3(1, 0, 0);
            y = new double3(0, 1, 0);
            z = new double3(0, 0, 1);
        }

        /// <summary>천체 중심 기준 관성 좌표 → 천체 고정(자전하는) 좌표</summary>
        public double3 ToBodyFixed(double3 relative, double t)
        {
            GetAxes(t, out double3 x, out double3 y, out double3 z);
            return new double3(math.dot(relative, x), math.dot(relative, y), math.dot(relative, z));
        }

        /// <summary>천체 고정 좌표 → 천체 중심 기준 관성 좌표</summary>
        public double3 FromBodyFixed(double3 local, double t)
        {
            GetAxes(t, out double3 x, out double3 y, out double3 z);
            return local.x * x + local.y * y + local.z * z;
        }

        /// <summary>자전하는 표면(또는 함께 도는 대기)의 속도 ω × r</summary>
        public double3 RotationalVelocity(double3 relative) =>
            Rotation.IsValid ? math.cross(Rotation.AngularVelocity, relative) : double3.zero;

        /// <summary>지형 반영 표면 반지름 (바다는 해수면)</summary>
        public double SurfaceRadius(double3 bodyFixedDirection) =>
            Terrain == null ? Radius : Radius + Math.Max(Terrain.Height(bodyFixedDirection), 0);

        public double Mass => GM / Core.Constants.G;
        public double SurfaceGravity => GM / (Radius * Radius);
        public double EscapeVelocity => Kepler.EscapeSpeed(GM, Radius);

        /// <summary>
        /// 중력권(SOI) 반지름: r = a·(m/M)^(2/5) (라플라스).
        /// 이 안에서는 이 천체를 기준으로 궤도를 계산하는 게 더 정확하다.
        /// </summary>
        public double SphereOfInfluence =>
            Parent == null ? double.PositiveInfinity : Orbit.SemiMajorAxis * Math.Pow(GM / Parent.GM, 0.4);

        /// <summary>계 중심 기준 절대 위치·속도.</summary>
        public void GetState(double t, out double3 position, out double3 velocity)
        {
            if (Parent == null)
            {
                position = double3.zero;
                velocity = double3.zero;
                return;
            }
            Parent.GetState(t, out double3 pp, out double3 pv);
            Kepler.GetStateAt(Orbit, t, out double3 p, out double3 v);
            position = pp + p;
            velocity = pv + v;
        }

        public double3 GetPosition(double t)
        {
            GetState(t, out double3 p, out _);
            return p;
        }
    }

    /// <summary>항성계 하나 = 천체 목록.</summary>
    public sealed class PlanetarySystem
    {
        public readonly List<CelestialBody> Bodies = new List<CelestialBody>();

        public CelestialBody Add(CelestialBody b)
        {
            Bodies.Add(b);
            return b;
        }

        /// <summary>위치 r을 감싸는 가장 작은 중력권의 천체 (궤도 계산 기준 천체).</summary>
        public CelestialBody FindDominantBody(double3 r, double t)
        {
            CelestialBody best = null;
            double bestSoi = double.PositiveInfinity;
            foreach (var b in Bodies)
            {
                double soi = b.SphereOfInfluence;
                if (best != null && soi >= bestSoi) continue;
                if (double.IsPositiveInfinity(soi) || math.distance(r, b.GetPosition(t)) < soi)
                {
                    best = b;
                    bestSoi = soi;
                }
            }
            return best;
        }
    }
}
