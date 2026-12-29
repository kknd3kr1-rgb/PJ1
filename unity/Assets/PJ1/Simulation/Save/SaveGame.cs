using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 저장·불러오기 (docs/game-design.md 13-8). 판 하나를 바이트로 바꾸고 되돌린다. 파일 읽기·쓰기는 화면 쪽이 맡는다.
    /// · 상태가 있는 클래스마다 SaveState(SaveWriter)/LoadState(SaveReader) 를 이 폴더의 partial 파일에 나란히 둔다.
    ///   새 상태 필드를 더하면 두 함수에 같은 순서로 넣고 <see cref="Version"/> 을 올린다. 컴포넌트 필드는 저절로 저장된다.
    /// · 흐름장은 목표만 저장하고 다시 계산한다. 저장하는 판도 같은 때 다시 계산하므로, 저장한 뒤 이어 가는 판과 불러온 판의 흐름장이 같다.
    /// </summary>
    public static class SaveGame
    {
        /// <summary>저장 형식 번호. 다르면 불러오지 않는다.</summary>
        public const int Version = 18;   // 4: 결과 화면 통계 (2026-12-26), 5: 합류 중 표시 UnitOrder.Joining (2026-12-26), 6: 성에서 나가 싸우는 중 UnitOrder.Sally (2026-12-26), 7: 언덕 지킴 UnitStrategy.GuardedHill·HillGuard (2026-12-26), 8: AI 집결 부대·첫 공격 비교 (2026-12-26), 9: 제자리로 돌아오기 UnitOrder.HasPost·Post·Returning (2026-12-26), 10: 도전과제용 통계 TeamStats.ScoutKills·CartKills·HillKills·LostCommand (2026-12-26), 11: 부대 거들기 UnitStrategy.SquadFightAt (2026-12-27), 12: AI 본진 방어·단계 전진·파수의 기억 (2026-12-27), 13: 명령 예약·집결 지점 + 12 에 빠졌던 부대 거들기 필드 (2026-12-27), 14: 어려움 상성 생산이 기억하는 본 적 병종 (2026-12-28), 15: 주둔 풀기 상태 (2026-12-28), 16: 사령부 체력 2000→10000 (2026-12-29, 내용은 15 와 같고 15 를 불러오면 사령부 체력을 5배로), 17: 자리 지키기 UnitOrder.Hold·HoldOnArrival + 측정용 Edge (2026-12-29, 새 필드는 빈 바이트에 들어가 [SaveAdded] 로 16 도 그대로 읽음), 18: 어려움 AI 의 산성 값 모으기·자리 (2026-12-29, AI 저장 끝에 더함, 17 까지는 <see cref="SaveReader.Format"/> 으로 건너뜀)
        const int Magic = 0x53314A50;   // "PJ1S"

        public static byte[] Save(PlaySession session) => Pack(Capture(session));

        /// <summary>
        /// 판의 상태를 압축하지 않은 바이트로 옮긴다. 판을 읽으므로 틱과 틱 사이, 게임이 도는 스레드에서만 부른다.
        /// 걸린 시간은 <see cref="LastCaptureMs"/>·<see cref="LastFlowMs"/>.
        /// </summary>
        public static byte[] Capture(PlaySession session)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var raw = new MemoryStream(1 << 20);
            using (var w = new SaveWriter(raw))
                session.SaveState(w);
            LastCaptureMs = watch.Elapsed.TotalMilliseconds;
            return raw.ToArray();
        }

        /// <summary>
        /// <see cref="Capture"/> 한 바이트를 저장 파일 형식(머리 + GZip)으로 만든다. 판을 건드리지 않으므로 다른 스레드에서 불러도 된다.
        /// </summary>
        public static byte[] Pack(byte[] raw)
        {
            using var file = new MemoryStream(raw.Length / 4 + 64);
            using (var header = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                header.Write(Magic);
                header.Write(Version);
            }
            using (var zip = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
                zip.Write(raw, 0, raw.Length);
            return file.ToArray();
        }

        /// <summary>마지막 <see cref="Capture"/> 에 걸린 시간 (ms)과 그 가운데 흐름장을 다시 계산한 시간 (게임이 멈추는 시간, 확인용).</summary>
        public static double LastCaptureMs { get; private set; }
        public static double LastFlowMs { get; internal set; }
        /// <summary>그 흐름장 단계 가운데 돌던 잡을 기다린 시간과 지형 사본을 다시 만든 시간 (ms, 확인용).</summary>
        public static double LastJobWaitMs { get; internal set; }
        public static double LastTerrainMs { get; internal set; }
        /// <summary>마지막 지형 사본 비교(옛 사본과 새 사본이 같은지)에 걸린 시간 (ms). 지형 사본 시간 = 만들기 + 이 비교.</summary>
        public static double LastGridCompareMs { get; internal set; }

        /// <summary>아직 열 수 있는 가장 오래된 형식. 15 는 16 과 내용이 같고, 불러온 뒤 사령부 체력만 바꾼다 (<see cref="UpgradeFrom"/>).</summary>
        public const int OldestReadable = 15;

        /// <summary>이 형식의 저장을 열 수 있는지.</summary>
        public static bool CanRead(int format) => format >= OldestReadable && format <= Version;

        /// <summary>옛 형식에서 불러온 판을 지금 규칙에 맞춘다.</summary>
        static void UpgradeFrom(int format, PlaySession session)
        {
            // 16: 사령부 최대 체력이 2000 에서 10000 으로 (사용자 결정 2026-12-29). 옛 판의 사령부가 20% 로 보이지 않게 남은 체력도 같은 비율로
            if (format < 16) session.Battlefield.ScaleBuildingHealth(BuildingKind.CommandCenter, 5f);
        }

        /// <summary>저장한 판을 되살린다. 형식이 다르거나 깨진 파일이면 <see cref="InvalidDataException"/> (까닭은 화면에 그대로 나오므로 화면 언어로 쓴다).</summary>
        public static PlaySession Load(byte[] data)
        {
            try
            {
                using var file = new MemoryStream(data);
                using var header = new BinaryReader(file, System.Text.Encoding.UTF8, leaveOpen: true);
                if (header.ReadInt32() != Magic) throw new InvalidDataException(Lang.T("PJ1 저장 파일이 아님"));
                int version = header.ReadInt32();
                if (!CanRead(version)) throw new InvalidDataException(Lang.F($"저장 형식이 다름 (파일 {version}, 게임 {Version})"));
                using var zip = new GZipStream(file, CompressionMode.Decompress);
                using var buffer = new BufferedStream(zip, 1 << 16);
                using var r = new SaveReader(buffer) { Format = version };
                var session = PlaySession.LoadFrom(r);
                UpgradeFrom(version, session);
                return session;
            }
            catch (Exception e) when (!(e is InvalidDataException))
            {
                throw new InvalidDataException(Lang.T("저장 파일이 깨짐: ") + e.Message, e);
            }
        }
    }

    /// <summary>구조체의 필드 자리 (바이트 그대로 저장할 때 쓴다).</summary>
    static class SaveLayout<T> where T : unmanaged
    {
        public static readonly int Size = UnsafeUtility.SizeOf<T>();

        /// <summary>필드가 있는 바이트. 나머지(정렬용 빈 바이트)는 값이 정해져 있지 않아 0 으로 저장한다.</summary>
        public static readonly bool[] Used = new bool[Size];

        /// <summary>필드 이름·자리로 만든 값. 구조체가 바뀐 옛 저장 파일을 알아본다.</summary>
        public static readonly uint Hash;

        /// <summary>
        /// <see cref="SaveAddedAttribute"/> 필드를 뺀 값 (그 필드를 더하기 전 저장 파일의 <see cref="Hash"/>).
        /// 새 필드가 옛 빈 바이트에 들어가 크기가 같으면, 옛 파일은 그 자리를 0 으로 저장했으므로 그대로 읽어도 새 필드는 0 이다.
        /// </summary>
        public static readonly uint LegacyHash;

        static SaveLayout()
        {
            uint hash = 2166136261, legacy = 2166136261;
            Walk(typeof(T), 0, ref hash, false);
            Walk(typeof(T), 0, ref legacy, true);
            Hash = hash;
            LegacyHash = legacy;
        }

        static void Walk(Type type, int offset, ref uint hash, bool legacy)
        {
            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (type.IsPrimitive || type.IsEnum || fields.Length == 0)
            {
                if (legacy) return;   // 쓰는 바이트 표시는 한 번만
                int size = UnsafeUtility.SizeOf(type.IsEnum ? Enum.GetUnderlyingType(type) : type);
                for (int i = 0; i < size; i++) Used[offset + i] = true;
                return;
            }
            foreach (var f in fields)
            {
                int at = offset + UnsafeUtility.GetFieldOffset(f);
                if (legacy && f.GetCustomAttribute<SaveAddedAttribute>() != null) continue;   // 옛 파일에는 없던 필드
                foreach (char c in f.Name) hash = (hash ^ c) * 16777619;
                hash = (hash ^ (uint)at) * 16777619;
                Walk(f.FieldType, at, ref hash, legacy);
            }
        }
    }

    /// <summary>
    /// 저장하는 구조체에 나중에 더한 필드: 옛 빈 바이트 자리에 들어가 구조체 크기가 그대로일 때만 쓴다 (<see cref="SaveLayout{T}.LegacyHash"/>).
    /// 옛 저장 파일에서는 0 (false) 으로 읽힌다. 크기가 바뀌면 이 표시로는 옛 파일을 읽을 수 없다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SaveAddedAttribute : Attribute
    {
        public SaveAddedAttribute(int version) => Version = version;

        /// <summary>이 필드를 더한 저장 형식 번호.</summary>
        public int Version { get; }
    }

    /// <summary>저장 쓰기. 엔티티는 번호로 바꿔 쓴다 (살아 있는 것 먼저 <see cref="Register"/>, 이미 죽은 것은 처음 나올 때 새 번호).</summary>
    public sealed class SaveWriter : IDisposable
    {
        readonly BinaryWriter _w;
        readonly Dictionary<Entity, int> _ids = new Dictionary<Entity, int>();

        public SaveWriter(Stream stream) => _w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);

        public void Dispose() => _w.Dispose();

        public void Int(int v) => _w.Write(v);
        public void Long(long v) => _w.Write(v);
        public void Byte(byte v) => _w.Write(v);
        public void Bool(bool v) => _w.Write(v);
        public void Float(float v) => _w.Write(v);
        public void Float2(float2 v) { _w.Write(v.x); _w.Write(v.y); }
        public void Int2(int2 v) { _w.Write(v.x); _w.Write(v.y); }

        public void Text(string v)
        {
            _w.Write(v != null);
            if (v != null) _w.Write(v);
        }

        /// <summary>바이트 배열 (null 도 된다).</summary>
        public void Bytes(byte[] v)
        {
            _w.Write(v?.Length ?? -1);
            if (v != null) _w.Write(v);
        }

        internal void Register(Entity e) => _ids.Add(e, _ids.Count);

        int IdOf(Entity e)
        {
            if (e == Entity.Null) return -1;
            if (!_ids.TryGetValue(e, out int id)) _ids[e] = id = _ids.Count;
            return id;
        }

        public void Ref(Entity e) => _w.Write(IdOf(e));

        /// <summary>구조체 안의 엔티티 필드에 넣을 값 (번호를 담은 가짜 엔티티, <see cref="SaveReader.Decode"/> 로 되돌린다).</summary>
        internal Entity Encode(Entity e)
        {
            int id = IdOf(e);
            return id < 0 ? Entity.Null : new Entity { Index = id + 1, Version = 1 };
        }

        /// <summary>구조체 배열을 바이트 그대로 쓴다. 엔티티 필드는 먼저 <see cref="Encode"/> 로 바꿔 둔다.</summary>
        internal void Structs<T>(NativeArray<T> items) where T : unmanaged
        {
            int size = SaveLayout<T>.Size;
            var used = SaveLayout<T>.Used;
            var bytes = items.Reinterpret<byte>(size).ToArray();
            for (int k = 0; k < size; k++)
                if (!used[k])
                    for (int i = k; i < bytes.Length; i += size) bytes[i] = 0;
            _w.Write(SaveLayout<T>.Hash);
            _w.Write(size);
            _w.Write(items.Length);
            _w.Write(bytes);
        }

        public void List<T>(IReadOnlyCollection<T> items, Action<T> write)
        {
            _w.Write(items.Count);
            foreach (var x in items) write(x);
        }

        /// <summary>
        /// 사전을 도는 순서 그대로 쓰고, 같은 순서로 다시 채운다. 지운 적이 있는 사전은 빈자리부터 채워 도는 순서가 달라지므로,
        /// 저장한 뒤 이어 가는 판과 불러온 판의 순서를 맞추려면 양쪽 다 새로 채운 사전이어야 한다.
        /// </summary>
        public void Map<K, V>(Dictionary<K, V> map, Action<K> key, Action<V> value)
        {
            var items = new List<KeyValuePair<K, V>>(map);
            _w.Write(items.Count);
            map.Clear();
            foreach (var kv in items)
            {
                key(kv.Key);
                value(kv.Value);
                map.Add(kv.Key, kv.Value);
            }
        }
    }

    /// <summary>저장 읽기 (<see cref="SaveWriter"/> 와 같은 순서로 부른다).</summary>
    public sealed class SaveReader : IDisposable
    {
        readonly BinaryReader _r;
        readonly List<Entity> _entities = new List<Entity>();
        readonly Dictionary<int, Entity> _ghosts = new Dictionary<int, Entity>();
        EntityManager _em;

        public SaveReader(Stream stream) => _r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);

        /// <summary>읽는 파일의 저장 형식 번호 (옛 파일에 없는 값을 건너뛸 때).</summary>
        public int Format { get; set; } = SaveGame.Version;

        public void Dispose() => _r.Dispose();

        public int Int() => _r.ReadInt32();
        public long Long() => _r.ReadInt64();
        public byte Byte() => _r.ReadByte();
        public bool Bool() => _r.ReadBoolean();
        public float Float() => _r.ReadSingle();

        public float2 Float2()
        {
            float x = _r.ReadSingle();
            return new float2(x, _r.ReadSingle());
        }

        public int2 Int2()
        {
            int x = _r.ReadInt32();
            return new int2(x, _r.ReadInt32());
        }

        public string Text() => _r.ReadBoolean() ? _r.ReadString() : null;

        public byte[] Bytes()
        {
            int n = _r.ReadInt32();
            return n < 0 ? null : Exactly(n);
        }

        byte[] Exactly(int n)
        {
            var bytes = _r.ReadBytes(n);
            if (bytes.Length != n) throw new InvalidDataException(Lang.T("저장 파일이 중간에 끊김"));
            return bytes;
        }

        internal void Begin(EntityManager em) => _em = em;

        /// <summary>쓰기 쪽 <see cref="SaveWriter.Register"/> 와 같은 순서로 새 엔티티를 등록한다.</summary>
        internal void Register(Entity e) => _entities.Add(e);

        Entity EntityOf(int id)
        {
            if (id < 0) return Entity.Null;
            if (id < _entities.Count) return _entities[id];
            // 저장할 때 이미 죽어 있던 엔티티: 빈 엔티티를 만들어 쓰고 끝에 지운다 (옛 손잡이처럼 "없는 엔티티"가 된다)
            if (!_ghosts.TryGetValue(id, out var ghost)) _ghosts[id] = ghost = _em.CreateEntity();
            return ghost;
        }

        public Entity Ref() => EntityOf(_r.ReadInt32());

        internal Entity Decode(Entity e) => EntityOf(e.Index - 1);

        /// <summary>죽은 엔티티 자리를 지운다. 모든 상태를 읽은 뒤 한 번 부른다.</summary>
        internal void Finish()
        {
            foreach (var g in _ghosts.Values) _em.DestroyEntity(g);
            _ghosts.Clear();
        }

        internal NativeArray<T> Structs<T>(Allocator allocator) where T : unmanaged
        {
            uint hash = _r.ReadUInt32();
            if ((hash != SaveLayout<T>.Hash && hash != SaveLayout<T>.LegacyHash) || _r.ReadInt32() != SaveLayout<T>.Size)

                throw new InvalidDataException(Lang.F($"저장한 뒤 게임이 바뀌어 읽을 수 없음 ({typeof(T).Name})"));
            int n = _r.ReadInt32();
            var bytes = Exactly(checked(n * SaveLayout<T>.Size));
            var items = new NativeArray<T>(n, allocator);
            items.Reinterpret<byte>(SaveLayout<T>.Size).CopyFrom(bytes);
            return items;
        }

        public List<T> List<T>(Func<T> read)
        {
            int n = _r.ReadInt32();
            var list = new List<T>();
            for (int i = 0; i < n; i++) list.Add(read());
            return list;
        }

        /// <summary>비우고 저장한 순서대로 채운다.</summary>
        public void Map<K, V>(Dictionary<K, V> map, Func<K> key, Func<V> value)
        {
            map.Clear();
            int n = _r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var k = key();
                map.Add(k, value());
            }
        }
    }
}
