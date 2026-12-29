using System;
using System.IO;
using System.Linq;
using System.Text;
using PJ1.Simulation;

namespace PJ1.Presentation
{
    /// <summary>
    /// 저장 목록에 보일 정보 (사용자 결정 2026-12-26 "저장 목록 화면"). 저장 파일 맨 앞에 작은 머리글로 붙여, 판 전체를 풀지 않고 읽는다.
    /// 파일 = [표시 "PJ1H"][머리글 길이][머리글][<see cref="SaveGame"/> 이 만든 저장]. 뒤의 저장은 그대로라 저장 형식 번호와 상관없고,
    /// 머리글이 없는 예전 파일도 읽는다 (그때는 날짜와 형식 번호만 안다).
    /// </summary>
    public sealed class SaveInfo
    {
        const int Magic = 0x48314A50, BodyMagic = 0x53314A50;   // "PJ1H", "PJ1S"(SaveGame 의 표시)
        const int MaxHeader = 1 << 16;

        public string Name = "";
        public bool Auto;
        public DateTime SavedAtUtc;
        /// <summary>저장 형식 번호 (0 = 알 수 없음, 깨진 파일).</summary>
        public int Format;
        public int MapCells, Seed, Teams;
        public float Seconds;
        /// <summary>상대 AI 들의 난이도 (팀 번호 순).</summary>
        public AiDifficulty[] Difficulties = Array.Empty<AiDifficulty>();

        /// <summary>지형 성격 (모르면 null).</summary>
        public TerrainStyle? Terrain;

        /// <summary>맵·난이도·판 길이를 아는지 (머리글이 없는 예전 파일은 모름).</summary>
        public bool HasDetails => MapCells > 0;

        public static SaveInfo Of(PlaySession session, string name, bool auto) => new SaveInfo
        {
            Name = name,
            Auto = auto,
            SavedAtUtc = DateTime.UtcNow,
            Format = SaveGame.Version,
            MapCells = session.Map.Width,
            Seed = session.Seed,
            Teams = session.Teams,
            Terrain = session.Terrain,
            Seconds = session.GameTime,
            Difficulties = session.Ais.Where(a => a.Team != session.PlayerTeam).OrderBy(a => a.Team).Select(a => a.Difficulty).ToArray(),
        };

        /// <summary>저장 내용 앞에 머리글을 붙인다.</summary>
        public byte[] Wrap(byte[] body)
        {
            using var head = new MemoryStream();
            using (var w = new BinaryWriter(head, Encoding.UTF8, leaveOpen: true))
            {
                // 항목을 더할 때는 맨 뒤에만 더한다 (예전 게임은 모르는 뒤쪽을 건너뛴다)
                w.Write(Name ?? "");
                w.Write(Auto);
                w.Write(SavedAtUtc.Ticks);
                w.Write(Format);
                w.Write(MapCells);
                w.Write(Seed);
                w.Write(Teams);
                w.Write(Seconds);
                w.Write((byte)Difficulties.Length);
                foreach (var d in Difficulties) w.Write((byte)d);
                w.Write((sbyte)(Terrain.HasValue ? (int)Terrain.Value : -1));
            }
            using var file = new MemoryStream(body.Length + (int)head.Length + 8);
            using (var w = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true))
            {
                w.Write(Magic);
                w.Write((int)head.Length);
                w.Write(head.GetBuffer(), 0, (int)head.Length);
                w.Write(body);
            }
            return file.ToArray();
        }

        /// <summary>머리글을 뗀 저장 내용 (머리글이 없으면 그대로).</summary>
        public static byte[] Unwrap(byte[] file)
        {
            if (file.Length < 8 || BitConverter.ToInt32(file, 0) != Magic) return file;
            int start = BitConverter.ToInt32(file, 4);
            if (start < 0 || start > MaxHeader || start + 8 > file.Length) throw new InvalidDataException(Lang.T("저장 파일의 머리글이 깨짐"));
            var body = new byte[file.Length - start - 8];
            Buffer.BlockCopy(file, start + 8, body, 0, body.Length);
            return body;
        }

        /// <summary>파일 앞부분만 읽는다. 머리글이 없는 예전 파일의 날짜는 fileTimeUtc. 깨진 파일이면 Format 이 0.</summary>
        public static SaveInfo Read(Stream stream, DateTime fileTimeUtc)
        {
            var info = new SaveInfo { SavedAtUtc = fileTimeUtc };
            try
            {
                using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                int magic = r.ReadInt32(), next = r.ReadInt32();
                if (magic == BodyMagic) { info.Format = next; return info; }
                if (magic != Magic || next < 0 || next > MaxHeader) return info;
                var bytes = r.ReadBytes(next);
                if (bytes.Length != next) return info;
                using var h = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
                var read = new SaveInfo
                {
                    Name = h.ReadString(),
                    Auto = h.ReadBoolean(),
                    SavedAtUtc = new DateTime(h.ReadInt64(), DateTimeKind.Utc),
                    Format = h.ReadInt32(),
                    MapCells = h.ReadInt32(),
                    Seed = h.ReadInt32(),
                    Teams = h.ReadInt32(),
                    Seconds = h.ReadSingle(),
                };
                read.Difficulties = h.ReadBytes(h.ReadByte()).Select(b => (AiDifficulty)b).ToArray();
                int terrain = h.BaseStream.Position < h.BaseStream.Length ? h.ReadSByte() : -1;
                if (Enum.IsDefined(typeof(TerrainStyle), (TerrainStyle)terrain)) read.Terrain = (TerrainStyle)terrain;
                return read;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is FormatException) { return info; }
        }
    }
}
