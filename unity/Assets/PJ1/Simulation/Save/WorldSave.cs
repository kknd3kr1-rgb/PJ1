using System;
using System.IO;
using Unity.Collections;

namespace PJ1.Simulation
{
    // 판(PlaySession)·지형·시야의 저장

    public sealed partial class PlaySession
    {
        internal void SaveState(SaveWriter w)
        {
            w.Int(Teams);
            w.Int(UnitsPerTeam);
            w.Byte(PlayerTeam);
            w.Int(Seed);
            w.Bool(ColorIndices != null);
            if (ColorIndices != null) w.List(ColorIndices, w.Int);
            w.Float(_startOffset);
            w.Float(_accumulator);
            Map.SaveState(w);
            Battlefield.SaveState(w);
            w.List(_ais, ai => ai.SaveState(w));
            w.List(_explorers, e => e.SaveState(w));
        }

        /// <summary>저장한 판을 되살린다 (맵 생성·시작 배치는 건너뛴다).</summary>
        internal static PlaySession LoadFrom(SaveReader r)
        {
            int teams = r.Int();
            int unitsPerTeam = r.Int();
            byte playerTeam = r.Byte();
            int seed = r.Int();
            var colors = r.Bool() ? r.List(r.Int).ToArray() : null;
            float startOffset = r.Float();
            float accumulator = r.Float();
            var battlefield = new Battlefield(TerrainMap.LoadFrom(r));
            try
            {
                battlefield.LoadState(r);
                var session = new PlaySession(battlefield, teams, unitsPerTeam, playerTeam, seed, startOffset) { _accumulator = accumulator, ColorIndices = colors };
                session._ais.AddRange(r.List(() => TeamAi.LoadFrom(battlefield, r)));
                session._explorers.AddRange(r.List(() => ScoutExplorer.LoadFrom(battlefield, r)));
                r.Finish();
                return session;
            }
            catch
            {
                battlefield.Dispose();
                throw;
            }
        }

        PlaySession(Battlefield battlefield, int teams, int unitsPerTeam, byte playerTeam, int seed, float startOffset)
        {
            Battlefield = battlefield;
            Map = battlefield.Terrain;
            Teams = teams;
            UnitsPerTeam = unitsPerTeam;
            PlayerTeam = playerTeam;
            Seed = seed;
            _startOffset = startOffset;
        }
    }

    public sealed partial class TerrainMap
    {
        internal void SaveState(SaveWriter w)
        {
            w.Int(Width);
            w.Int(Height);
            w.Float(CellSize);
            w.Bytes(Array.ConvertAll(_cells, c => (byte)c));
            w.Bytes(_levels);
            w.Bytes(_blocked);
            w.Bytes(_gates);
            w.Bytes(_water);   // 물줄기·여울·다리 (설계 13-12)
            w.Int(BridgeVersion);
            w.Int(_version);
        }

        internal static TerrainMap LoadFrom(SaveReader r)
        {
            int width = r.Int(), height = r.Int();
            float cellSize = r.Float();
            var cells = r.Bytes();
            var levels = r.Bytes();
            var blocked = r.Bytes();
            var gates = r.Bytes();
            var water = r.Bytes();
            int bridges = r.Int();
            int n = checked(width * height);
            if (width <= 0 || height <= 0 || cells?.Length != n || levels?.Length != n
                || (blocked != null && blocked.Length != n) || (gates != null && gates.Length != n) || (water != null && water.Length != n))
                throw new InvalidDataException(Lang.T("저장한 지형 크기가 맞지 않음"));
            var map = new TerrainMap(width, height, cellSize) { _blocked = blocked, _gates = gates, _water = water, BridgeVersion = bridges };
            for (int i = 0; i < n; i++) map._cells[i] = (TerrainType)cells[i];
            Array.Copy(levels, map._levels, n);
            map._version = r.Int();
            return map;
        }
    }

    public sealed partial class VisionMap
    {
        // _sources·_cellRadius 는 갱신 때마다 처음부터 다시 채우므로 저장하지 않는다
        internal void SaveState(SaveWriter w)
        {
            w.Bytes(_state.ToArray());
            using (var visible = new NativeArray<int>(_visibleCells.AsArray(), Allocator.Temp))
            {
                visible.Sort();   // 순서는 뜻이 없다. 같은 상태면 같은 바이트가 되게
                w.Structs(visible);
            }
            w.Bool(RevealAll);
            w.Int(Version);
        }

        internal void LoadState(SaveReader r)
        {
            _state.CopyFrom(r.Bytes());
            using (var visible = r.Structs<int>(Allocator.Temp)) _visibleCells.CopyFrom(visible);
            RevealAll = r.Bool();
            Version = r.Int();
        }
    }
}
