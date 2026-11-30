using Unity.Mathematics;

namespace ProperTime.Physics
{
    /// <summary>
    /// 행성 지형. 물리(착륙 판정)와 렌더링(LOD 메시)이 같은 함수를 쓰므로 보이는 곳에 정확히 착륙한다.
    /// </summary>
    public interface ITerrain
    {
        /// <summary>단위 방향(천체 고정 좌표) → 기준 반지름 대비 높이 [m]. 바다 밑은 음수.</summary>
        double Height(double3 direction);

        /// <summary>렌더링용: 높이와 함께 습도(0~1, 식생/사막 구분) 등 부가 정보.</summary>
        void Sample(double3 direction, int detailOctaves, out double height, out double moisture);

        /// <summary>바다가 있는가 (높이 0 = 해수면)</summary>
        bool HasOcean { get; }

        /// <summary>최대 높이 [m] (LOD·충돌 판정 범위 계산용)</summary>
        double MaxHeight { get; }
    }
}
