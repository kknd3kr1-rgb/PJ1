using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>nature.bytes(PJN1, tools/nature-bake) 모델 하나: 유니티 좌표로 바꾼 정점·인덱스. 정점 색 RGB(sRGB 0~255) + A = AO(0~255).</summary>
    public sealed class NatureModel
    {
        public string Name;
        public Vector3 Min, Max;          // 원래 바운드 (미터)
        public Vector3[] Positions;       // x 를 뒤집은 유니티 좌표
        public Vector3[] Normals;
        public Color32[] Colors;          // rgb 색, a AO
        public int[] Indices;             // 삼각형 감기 순서를 바꾼 전체 인덱스
        public int[] SubMask, SubStart, SubCount;   // 서브메시 (마스크 1 = 알파 컷 재질, 시작·개수는 Indices 기준)
        public float Height => Max.y - Min.y;
    }

    /// <summary>
    /// nature.bytes 읽기 (Resources/PJ1/nature). 모델 이름은 "원래이름@0"(LOD0)·"원래이름@1"(LOD1).
    /// glTF 좌표(Y 위, 오른손)를 유니티(왼손)로: x 뒤집기 + 삼각형 순서 바꾸기.
    /// </summary>
    public static class NatureModels
    {
        private static Dictionary<string, NatureModel> _shared;

        /// <summary>한 번 읽어 두고 함께 쓴다. 파일이 없으면 빈 사전 (숲이 그려지지 않을 뿐 게임은 돈다).</summary>
        public static Dictionary<string, NatureModel> Shared => _shared ??= Load();

        public static Dictionary<string, NatureModel> Load()
        {
            var asset = Resources.Load<TextAsset>("PJ1/nature");
            if (asset == null)
            {
                Debug.LogError("Resources/PJ1/nature.bytes 가 없습니다 (tools/nature-bake 로 만든다)");
                return new Dictionary<string, NatureModel>();
            }
            return Read(asset.bytes);
        }

        public static Dictionary<string, NatureModel> Read(byte[] bytes)
        {
            var result = new Dictionary<string, NatureModel>();
            using var r = new BinaryReader(new MemoryStream(bytes));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "PJN1") throw new InvalidDataException("nature.bytes 형식이 PJN1 이 아닙니다");
            r.ReadInt32();   // 버전
            int count = r.ReadInt32();
            for (int m = 0; m < count; m++)
            {
                var model = new NatureModel();
                int len = r.ReadUInt16();
                model.Name = Encoding.UTF8.GetString(r.ReadBytes(len));
                var lo = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var hi = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                model.Min = new Vector3(-hi.x, lo.y, lo.z);   // x 를 뒤집으면 최소·최대도 바뀐다
                model.Max = new Vector3(-lo.x, hi.y, hi.z);
                int subs = r.ReadInt32();
                model.SubMask = new int[subs]; model.SubStart = new int[subs]; model.SubCount = new int[subs];
                for (int s = 0; s < subs; s++)
                {
                    model.SubMask[s] = r.ReadInt32();
                    model.SubStart[s] = r.ReadInt32();
                    model.SubCount[s] = r.ReadInt32();
                }
                int nv = r.ReadInt32(), ni = r.ReadInt32();
                model.Positions = new Vector3[nv];
                for (int i = 0; i < nv; i++) model.Positions[i] = new Vector3(-r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                model.Normals = new Vector3[nv];
                for (int i = 0; i < nv; i++) model.Normals[i] = new Vector3(-r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                model.Colors = new Color32[nv];
                for (int i = 0; i < nv; i++)
                {
                    byte cr = r.ReadByte(), cg = r.ReadByte(), cb = r.ReadByte(), ca = r.ReadByte();
                    model.Colors[i] = new Color32(cr, cg, cb, ca);
                }
                model.Indices = new int[ni];
                for (int i = 0; i < ni; i += 3)
                {
                    int a = r.ReadInt32(), b = r.ReadInt32(), c = r.ReadInt32();
                    model.Indices[i] = a; model.Indices[i + 1] = c; model.Indices[i + 2] = b;   // 감기 순서 뒤집기
                }
                result[model.Name] = model;
            }
            return result;
        }
    }
}
