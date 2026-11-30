using System;
using System.Collections.Generic;
using ProperTime.Core;
using Unity.Mathematics;

namespace ProperTime.Universe
{
    /// <summary>은하 안의 별 하나를 가리키는 주소. 태양(Sol)은 생성기 밖의 특별한 별.</summary>
    public struct StarRef
    {
        public int3 Sector;
        public int Index;
        public bool IsSun;
        public double3 PositionParsec;   // 은하 모델 좌표 [pc]
        public StarData Star;

        /// <summary>카탈로그 이름: SR 섹터x:섹터y:섹터z #번호 (주소만 알면 언제든 같은 별을 다시 생성할 수 있다)</summary>
        public string Name => IsSun ? "Sol" : $"SR {Sector.x}:{Sector.y}:{Sector.z} #{Index}";

        public bool SameAs(in StarRef other) =>
            IsSun ? other.IsSun : !other.IsSun && Sector.Equals(other.Sector) && Index == other.Index;
    }

    public static class StarCatalog
    {
        public static StarRef Sun => new StarRef
        {
            IsSun = true,
            PositionParsec = GalaxyModel.SunPositionParsec,
            Star = StarGenerator.FromMass(1.0, 0, 4.6e9),
        };

        /// <summary>중심에서 반지름 안의 모든 별 (태양 포함).</summary>
        public static List<StarRef> Query(GalaxyModel galaxy, double3 centerParsec, double radiusParsec, bool includeSun = true)
        {
            var result = new List<StarRef>();
            int3 min = GalaxyModel.SectorOf(centerParsec - radiusParsec);
            int3 max = GalaxyModel.SectorOf(centerParsec + radiusParsec);
            for (int x = min.x; x <= max.x; x++)
            for (int y = min.y; y <= max.y; y++)
            for (int z = min.z; z <= max.z; z++)
            {
                var sector = new int3(x, y, z);
                if (math.distance(GalaxyModel.SectorCenter(sector), centerParsec) > radiusParsec + GalaxyModel.SectorSizeParsec)
                    continue;
                int count = galaxy.StarCountInSector(sector);
                for (int i = 0; i < count; i++)
                {
                    var star = galaxy.GetStar(sector, i, out double3 pos);
                    if (math.distance(pos, centerParsec) > radiusParsec) continue;
                    result.Add(new StarRef { Sector = sector, Index = i, PositionParsec = pos, Star = star });
                }
            }
            if (includeSun && math.distance(GalaxyModel.SunPositionParsec, centerParsec) <= radiusParsec)
                result.Add(Sun);
            return result;
        }

        /// <summary>넓은 범위 검색 (병렬). filter를 통과한 별만 돌려준다. 결과 순서는 항상 같다.</summary>
        public static List<StarRef> QueryParallel(GalaxyModel galaxy, double3 centerParsec, double radiusParsec,
                                                  Func<StarData, bool> filter, bool includeSun = true)
        {
            int3 min = GalaxyModel.SectorOf(centerParsec - radiusParsec);
            int3 max = GalaxyModel.SectorOf(centerParsec + radiusParsec);
            int slices = max.x - min.x + 1;
            var perSlice = new List<StarRef>[slices];
            System.Threading.Tasks.Parallel.For(0, slices, sx =>
            {
                var list = new List<StarRef>();
                int x = min.x + sx;
                for (int y = min.y; y <= max.y; y++)
                for (int z = min.z; z <= max.z; z++)
                {
                    var sector = new int3(x, y, z);
                    if (math.distance(GalaxyModel.SectorCenter(sector), centerParsec) > radiusParsec + GalaxyModel.SectorSizeParsec)
                        continue;
                    int count = galaxy.StarCountInSector(sector);
                    for (int i = 0; i < count; i++)
                    {
                        var star = galaxy.GetStar(sector, i, out double3 pos);
                        if (math.distance(pos, centerParsec) > radiusParsec || !filter(star)) continue;
                        list.Add(new StarRef { Sector = sector, Index = i, PositionParsec = pos, Star = star });
                    }
                }
                perSlice[sx] = list;
            });
            var result = new List<StarRef>();
            foreach (var l in perSlice) result.AddRange(l);
            if (includeSun && math.distance(GalaxyModel.SunPositionParsec, centerParsec) <= radiusParsec)
                result.Add(Sun);
            return result;
        }

        /// <summary>은하 모델 좌표의 차이 [pc] → 항성계 좌표(황도 방향 기준) [m]</summary>
        public static double3 ModelDeltaToLocalMeters(double3 deltaParsec) =>
            CoordinateTransforms.ModelDeltaToEcliptic(deltaParsec) * Constants.Parsec;

        /// <summary>항성계 좌표 [m] → 은하 모델 좌표 차이 [pc]</summary>
        public static double3 LocalMetersToModelDelta(double3 localMeters) =>
            CoordinateTransforms.EclipticToModelDelta(localMeters / Constants.Parsec);
    }
}
