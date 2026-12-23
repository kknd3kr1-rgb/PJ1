using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 미니맵 그림 만들기 (화면과 상관없는 순수 계산, 테스트 가능): 지형 색 → 안개(미탐색 검정, 탐색됨 어둡게) → 건물 네모·유닛 점.
    /// 그림은 북쪽(+y)이 위, 픽셀 (0,0) 이 맵 왼쪽 아래.
    /// </summary>
    public static class MinimapImage
    {
        public static readonly Color32 Unexplored = new Color32(0, 0, 0, 255);

        /// <summary>여울: 물보다 밝은 모래빛 (건널 곳이 미니맵에서 보이게).</summary>
        public static readonly Color32 FordColor = new Color32(0xd8, 0xd0, 0x9a, 255);

        /// <summary>지형 칸의 미니맵 색 (회화풍 지형과 비슷한 색, 산은 높을수록 밝게).</summary>
        public static Color32 TerrainColor(TerrainType type, int mountainLevel) => type switch
        {
            TerrainType.Field => new Color32(0x7f, 0xa8, 0x4e, 255),
            TerrainType.DirtRoad => new Color32(0xb3, 0x9a, 0x68, 255),
            TerrainType.PavedRoad => new Color32(0xc8, 0xc3, 0xb8, 255),
            TerrainType.Forest => new Color32(0x2f, 0x5c, 0x2a, 255),
            TerrainType.Mountain => Color32.Lerp(new Color32(0x7a, 0x6e, 0x58, 255), new Color32(0xc4, 0xbc, 0xae, 255), math.saturate(mountainLevel / 5f)),
            TerrainType.Cliff => new Color32(0x4a, 0x42, 0x3a, 255),
            TerrainType.Valley => new Color32(0x4c, 0x7e, 0xa8, 255),
            TerrainType.Canyon => new Color32(0x86, 0x70, 0x52, 255),
            _ => new Color32(255, 0, 255, 255),
        };

        /// <summary>그림 픽셀 (x, y) 가 보는 지형 칸.</summary>
        public static int2 CellOfPixel(TerrainMap map, int size, int x, int y)
            => new int2(math.min(map.Width - 1, (int)((x + 0.5f) * map.Width / size)), math.min(map.Height - 1, (int)((y + 0.5f) * map.Height / size)));

        /// <summary>지형만 칠한 바탕 (지형이 바뀔 때만 다시 만든다).</summary>
        public static void BuildBase(TerrainMap map, int size, Color32[] pixels)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var c = CellOfPixel(map, size, x, y);
                    pixels[y * size + x] = map.WaterAt(c.x, c.y) == WaterKind.Ford ? FordColor : TerrainColor(map[c.x, c.y], map.MountainLevelAt(c.x, c.y));
                }
        }

        /// <summary>바탕에 안개를 입힌다. vision 이 null 이면 모두 보인다.</summary>
        public static void ApplyFog(TerrainMap map, int size, Color32[] basePixels, VisionMap vision, Color32[] output)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (vision == null)
                    {
                        output[i] = basePixels[i];
                        continue;
                    }
                    var c = CellOfPixel(map, size, x, y);
                    var v = vision.At(c.x, c.y);
                    var b = basePixels[i];
                    output[i] = v == Visibility.Visible ? b
                              : v == Visibility.Explored ? new Color32((byte)(b.r / 2), (byte)(b.g / 2), (byte)(b.b / 2), 255)
                              : Unexplored;
                }
        }

        /// <summary>지면 위치 → 그림 픽셀 (맵 밖은 가장자리로).</summary>
        public static int2 PixelOf(TerrainMap map, int size, float2 ground)
        {
            var uv = (ground + new float2(map.HalfWidth, map.HalfHeight)) / new float2(2f * map.HalfWidth, 2f * map.HalfHeight);
            return math.clamp((int2)math.floor(uv * size), 0, size - 1);
        }

        /// <summary>그림 안 비율 위치 (0~1, 왼쪽 아래 원점) → 지면 위치.</summary>
        public static float2 GroundOf(TerrainMap map, float2 uv)
            => (math.saturate(uv) - 0.5f) * new float2(2f * map.HalfWidth, 2f * map.HalfHeight);

        /// <summary>픽셀 p 둘레 (2r+1)² 네모를 칠한다.</summary>
        public static void Square(Color32[] pixels, int size, int2 p, int r, Color32 color)
        {
            for (int y = math.max(0, p.y - r); y <= math.min(size - 1, p.y + r); y++)
                for (int x = math.max(0, p.x - r); x <= math.min(size - 1, p.x + r); x++)
                    pixels[y * size + x] = color;
        }

        /// <summary>유닛 점: 한 픽셀 (큰 맵에서도 8,000 기를 그대로 찍는다).</summary>
        public static void Dots(Color32[] pixels, int size, TerrainMap map, IEnumerable<(float2 Position, Color32 Color)> dots)
        {
            foreach (var d in dots)
            {
                var p = PixelOf(map, size, d.Position);
                pixels[p.y * size + p.x] = d.Color;
            }
        }
    }
}
