using System;
using System.Collections.Generic;

namespace PJ1.Simulation
{
    /// <summary>지형 성격 (게임 설정, docs/game-design.md 13-13).</summary>
    public enum TerrainStyle : byte { Balanced, Mountains, Plains }

    /// <summary>시작 자원 (게임 설정).</summary>
    public enum StartResources : byte { Normal, Low, High }

    /// <summary>게임 설정 값의 뜻 (사용자 결정 2026-12-23, docs/game-design.md 13-13, 수치는 임시값).</summary>
    public static class GameSetup
    {
        /// <summary>고를 수 있는 맵 크기 (칸). 640칸은 8,000기 성능을 확인한 뒤에 넣는다.</summary>
        public static readonly int[] MapSizes = { 384, 512 };

        /// <summary>지형 성격을 맵 생성 값에 반영한다. 균형은 기본값 그대로라 같은 시드면 예전과 같은 맵.</summary>
        public static MapGenOptions Apply(TerrainStyle style, MapGenOptions o)
        {
            switch (style)
            {
                case TerrainStyle.Mountains:
                    o.MountainShare = 0.26f;
                    o.MinWaterways = 2;   // 산이 많으면 협곡이 더 자주 생긴다
                    break;
                case TerrainStyle.Plains:
                    o.MountainShare = 0.07f;
                    o.ForestLevel = 0.57f;
                    o.MinWaterways = 2;
                    break;
            }
            return o;
        }

        /// <summary>시작 식량·나무·돌에 곱하는 값.</summary>
        public static float ResourceScale(StartResources r) => r == StartResources.Low ? 0.5f : r == StartResources.High ? 2f : 1f;

        /// <summary>
        /// 팀마다 서로 다른 색 번호를 정한다: 고른 값이 범위 안이고 앞 팀과 겹치지 않으면 그대로, 아니면 비어 있는 가장 작은 번호.
        /// </summary>
        public static int[] DistinctColors(IReadOnlyList<int> wanted, int teams, int paletteSize)
        {
            if (paletteSize < teams) throw new ArgumentException("색이 팀 수보다 적음");
            var used = new HashSet<int>();
            var result = new int[teams];
            for (int t = 0; t < teams; t++)
            {
                int c = wanted != null && t < wanted.Count ? wanted[t] : t;
                if (c < 0 || c >= paletteSize || used.Contains(c))
                    for (c = 0; used.Contains(c); c++) { }
                used.Add(c);
                result[t] = c;
            }
            return result;
        }
    }
}
