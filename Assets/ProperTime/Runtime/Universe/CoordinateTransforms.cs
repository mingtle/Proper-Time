using System;
using ProperTime.Core;
using Unity.Mathematics;

namespace ProperTime.Universe
{
    /// <summary>
    /// 천문 좌표계 변환 (모두 J2000).
    ///   은하 좌표: x = 은하 중심 방향, y = 은하 회전 방향(l = 90°), z = 은하 북극
    ///   적도 좌표: x = 춘분점, z = 천구 북극
    ///   황도 좌표: x = 춘분점, z = 황도 북극  ← 태양계 시뮬레이션이 쓰는 좌표계
    /// </summary>
    public static class CoordinateTransforms
    {
        // 적도 → 은하 회전 행렬 (Hipparcos, ESA 1997). 은하 → 적도는 이 행렬의 전치.
        private static readonly double[,] EqToGal =
        {
            { -0.0548755604162154, -0.8734370902348850, -0.4838350155487132 },
            {  0.4941094278755837, -0.4448296299600112,  0.7469822444972189 },
            { -0.8676661490190047, -0.1980763734312015,  0.4559837761750669 },
        };

        /// <summary>J2000 황도 경사각 ε = 23.4392911°</summary>
        public const double Obliquity = 23.4392911 * Constants.Deg2Rad;

        public static double3 GalacticToEquatorial(double3 g) => new double3(
            EqToGal[0, 0] * g.x + EqToGal[1, 0] * g.y + EqToGal[2, 0] * g.z,
            EqToGal[0, 1] * g.x + EqToGal[1, 1] * g.y + EqToGal[2, 1] * g.z,
            EqToGal[0, 2] * g.x + EqToGal[1, 2] * g.y + EqToGal[2, 2] * g.z);

        public static double3 EquatorialToEcliptic(double3 e)
        {
            double c = Math.Cos(Obliquity), s = Math.Sin(Obliquity);
            return new double3(e.x, c * e.y + s * e.z, -s * e.y + c * e.z);
        }

        public static double3 GalacticToEcliptic(double3 g) => EquatorialToEcliptic(GalacticToEquatorial(g));

        public static double3 EquatorialToGalactic(double3 e) => new double3(
            EqToGal[0, 0] * e.x + EqToGal[0, 1] * e.y + EqToGal[0, 2] * e.z,
            EqToGal[1, 0] * e.x + EqToGal[1, 1] * e.y + EqToGal[1, 2] * e.z,
            EqToGal[2, 0] * e.x + EqToGal[2, 1] * e.y + EqToGal[2, 2] * e.z);

        public static double3 EclipticToEquatorial(double3 e)
        {
            double c = Math.Cos(Obliquity), s = Math.Sin(Obliquity);
            return new double3(e.x, c * e.y - s * e.z, s * e.y + c * e.z);
        }

        public static double3 EclipticToGalactic(double3 e) => EquatorialToGalactic(EclipticToEquatorial(e));

        /// <summary>은하 경도 l, 위도 b [도] → 태양 기준 은하 좌표 단위 벡터</summary>
        public static double3 FromGalacticLB(double lDeg, double bDeg)
        {
            double l = lDeg * Constants.Deg2Rad, b = bDeg * Constants.Deg2Rad;
            return new double3(Math.Cos(b) * Math.Cos(l), Math.Cos(b) * Math.Sin(l), Math.Sin(b));
        }

        /// <summary>
        /// 은하 모델 좌표(은하 중심 원점, 태양이 +x 쪽) → 태양 기준 은하 좌표(x가 은하 중심을 향함).
        /// z축 기준 180° 회전이므로 오른손 좌표계가 유지된다.
        /// </summary>
        public static double3 GalaxyModelToHeliocentricGalactic(double3 modelParsec)
        {
            double3 d = modelParsec - GalaxyModel.SunPositionParsec;
            return new double3(-d.x, -d.y, d.z);
        }

        /// <summary>
        /// 은하 모델 좌표의 차이 벡터 → 황도 좌표 벡터 (길이 보존).
        /// 모든 항성계는 태양계 황도 좌표와 같은 방향의 축을 쓴다.
        /// </summary>
        public static double3 ModelDeltaToEcliptic(double3 d) => GalacticToEcliptic(new double3(-d.x, -d.y, d.z));

        public static double3 EclipticToModelDelta(double3 e)
        {
            double3 g = EclipticToGalactic(e);
            return new double3(-g.x, -g.y, g.z);
        }

        /// <summary>방향 벡터 → (적경 RA, 적위 Dec) [도]</summary>
        public static void ToRaDec(double3 equatorialDir, out double raDeg, out double decDeg)
        {
            double3 v = math.normalize(equatorialDir);
            raDeg = Math.Atan2(v.y, v.x) * Constants.Rad2Deg;
            if (raDeg < 0) raDeg += 360.0;
            decDeg = Math.Asin(v.z) * Constants.Rad2Deg;
        }
    }
}
