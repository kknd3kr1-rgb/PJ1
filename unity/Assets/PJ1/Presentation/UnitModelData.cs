using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 구운 유닛 모델 데이터 (Resources/PJ1/units.bytes, tools/unit-bake 로 만든다).
    /// 원본: KayKit Adventurers·Character Animations (Kay Lousberg, CC0), Quaternius Horse (CC0).
    /// <list type="bullet">
    /// <item>뼈 텍스처: 행 = 동작 한 장면(24fps), 열 = 뼈마다 3x4 행렬 세 칸. 뼈 순서는 [서 있는 사람 23][말 탄 사람 23][말].</item>
    /// <item>동작 묶음(Clip): 시작 행·장면 수·길이(초)·맞는 순간(0~1, 판 2부터. 공격 동작에서 무기가 몸 앞으로 가장 멀리 나간 장면).</item>
    /// <item>부품: 사람 몸·머리·팔다리·모자, 손에 쥐는 물건(손잡이 뼈 기준 좌표), 말. 각각 LOD 3단계.</item>
    /// </list>
    /// </summary>
    public sealed class UnitModelData
    {
        public struct Clip { public int Start, Frames; public float Seconds, Impact; }

        public sealed class PartLod
        {
            public Vector3[] Positions, Normals;
            public Color32[] Colors;     // a = 255 이면 팀 색 면 (rgb 는 밝기만)
            public byte[] Bones;         // 정점마다 [뼈0, 뼈1, 무게0(0~255), 0]
            public int[] Indices;
        }

        /// <summary>0 = 사람 뼈에 붙은 부품, 1 = 손에 쥐는 물건(손잡이 뼈 로컬 좌표), 2 = 말(말 뼈 번호 그대로).</summary>
        public sealed class Part { public string Name; public int Kind; public PartLod[] Lods; }

        public string[] HumanBones, HorseBones;
        public Matrix4x4[] HumanBind;   // 사람 뼈의 바인드 자세 (모델 공간)
        public int Rows, Width;
        public float Fps;
        public Texture2D BoneTexture;
        /// <summary>뼈 텍스처 원본 (half, 행 × Width × 4). <see cref="Read"/> 에 keepBones 를 준 때만 있다 (시험용).</summary>
        public ushort[] BoneHalves;
        public readonly Dictionary<string, Clip> Clips = new();
        public readonly Dictionary<string, Part> Parts = new();

        public int HumanBoneCount => HumanBones.Length;
        /// <summary>말 탄 사람 뼈가 시작하는 번호.</summary>
        public int MountedOffset => HumanBones.Length;

        private static UnitModelData _shared;

        /// <summary>한 번 읽어 두고 함께 쓴다.</summary>
        public static UnitModelData Shared => _shared ??= Load();

        public static UnitModelData Load()
        {
            var asset = Resources.Load<TextAsset>("PJ1/units");
            if (asset == null) throw new FileNotFoundException("Resources/PJ1/units.bytes 가 없습니다 (tools/unit-bake 로 만든다)");
            return Read(asset.bytes);
        }

        public int Bone(string name)
        {
            int i = Array.IndexOf(HumanBones, name);
            if (i < 0) throw new KeyNotFoundException($"뼈 {name} 없음");
            return i;
        }

        public Part GetPart(string name) => Parts.TryGetValue(name, out var p) ? p : throw new KeyNotFoundException($"부품 {name} 없음");


        public static UnitModelData Read(byte[] bytes, bool keepBones = false)
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "PJU1") throw new InvalidDataException("units.bytes 형식이 아님");
            var d = new UnitModelData();
            int version = r.ReadInt32();
            int nb = r.ReadInt32(), nh = r.ReadInt32();
            d.HumanBones = new string[nb];
            for (int i = 0; i < nb; i++) d.HumanBones[i] = Str(r);
            d.HorseBones = new string[nh];
            for (int i = 0; i < nh; i++) d.HorseBones[i] = Str(r);
            d.HumanBind = new Matrix4x4[nb];
            for (int i = 0; i < nb; i++)
            {
                var m = Matrix4x4.identity;
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 4; col++)
                        m[row, col] = r.ReadSingle();
                d.HumanBind[i] = m;
            }
            d.Rows = r.ReadInt32();
            d.Width = r.ReadInt32();
            d.Fps = r.ReadSingle();
            var half = r.ReadBytes(d.Rows * d.Width * 4 * 2);
            if (keepBones) { d.BoneHalves = new ushort[half.Length / 2]; Buffer.BlockCopy(half, 0, d.BoneHalves, 0, half.Length); }
            d.BoneTexture = new Texture2D(d.Width, d.Rows, GraphicsFormat.R16G16B16A16_SFloat, TextureCreationFlags.DontInitializePixels)
            {
                name = "PJ1 UnitBones", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            d.BoneTexture.SetPixelData(half, 0);
            d.BoneTexture.Apply(false, true);

            int clips = r.ReadInt32();
            for (int i = 0; i < clips; i++)
            {
                string name = Str(r);
                d.Clips[name] = new Clip { Start = r.ReadInt32(), Frames = r.ReadInt32(), Seconds = r.ReadSingle(), Impact = version >= 2 ? r.ReadSingle() : 0f };
            }

            int parts = r.ReadInt32();
            for (int i = 0; i < parts; i++)
            {
                var p = new Part { Name = Str(r), Kind = r.ReadInt32() };
                p.Lods = new PartLod[r.ReadInt32()];
                for (int l = 0; l < p.Lods.Length; l++)
                {
                    int nv = r.ReadInt32(), ni = r.ReadInt32();
                    var lod = new PartLod
                    {
                        Positions = new Vector3[nv], Normals = new Vector3[nv], Colors = new Color32[nv], Indices = new int[ni],
                    };
                    for (int v = 0; v < nv; v++) lod.Positions[v] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    for (int v = 0; v < nv; v++) lod.Normals[v] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    for (int v = 0; v < nv; v++) lod.Colors[v] = new Color32(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
                    lod.Bones = r.ReadBytes(nv * 4);
                    for (int k = 0; k < ni; k++) lod.Indices[k] = r.ReadInt32();
                    p.Lods[l] = lod;
                }
                d.Parts[p.Name] = p;
            }
            return d;
        }

        private static string Str(BinaryReader r)
        {
            int n = r.ReadUInt16();
            return Encoding.UTF8.GetString(r.ReadBytes(n));
        }
    }
}
