using System;

namespace PJ1.Simulation
{
    public sealed partial class TerrainMap
    {
        /// <summary>
        /// <see cref="TerrainGrid.From"/> 용: 칸 값들을 배열에서 바로 읽어 채운다 (칸마다 함수를 부르던 것보다 빠름, 512×512 맵에서 저장·지형 변화마다 쓰임).
        /// 값은 <see cref="this[int, int]"/>·<see cref="MountainLevelAt"/>·<see cref="IsBlocked"/>·<see cref="GateAt"/>·<see cref="WaterAt"/> 와 같다.
        /// </summary>
        internal void FillGrid(byte[] types, byte[] levels, byte[] blocked, byte[] gates, byte[] water)
        {
            int n = _cells.Length;
            for (int i = 0; i < n; i++)
            {
                var type = _cells[i];
                types[i] = (byte)type;
                levels[i] = type == TerrainType.Mountain ? (byte)Math.Clamp((int)_levels[i], 1, MaxMountainLevel) : (byte)0;
                blocked[i] = _blocked != null && _blocked[i] > 0 ? (byte)1 : (byte)0;
                byte v = _water != null && type == TerrainType.Valley ? _water[i] : (byte)0;
                water[i] = (v & BridgeBit) != 0 ? (byte)WaterKind.Bridge : v;
            }
            if (_gates != null) Array.Copy(_gates, gates, n);
            else Array.Clear(gates, 0, n);
        }
    }
}
