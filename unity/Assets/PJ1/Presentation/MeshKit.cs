using System.Collections.Generic;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 면마다 명암을 정점 색에 미리 넣는 각진 메시 만들기 (나무·선 유닛 공용).
    /// uv0.x 에 부품 번호를 넣어 셰이더가 팔다리를 따로 움직일 수 있게 한다.
    /// </summary>
    public sealed class MeshKit
    {
        /// <summary>햇빛 방향 (북서쪽 위). 지형 셰이더와 같다.</summary>
        public static readonly Vector3 LightDir = new Vector3(-0.45f, 0.8f, -0.4f).normalized;

        private readonly List<Vector3> _verts = new();
        private readonly List<Color> _colors = new();
        private readonly List<Vector2> _parts = new();
        public float Part;       // 다음에 넣을 면의 부품 번호
        public bool TeamTint;    // 다음에 넣을 면을 팀 색으로 물들일지
        /// <summary>면 색 → 재질 번호 (R9 건물: 1 기와·2 회벽·3 목재·4 돌·5 초가, 0 = 무늬 없음). uv0.y = 팀 색(0/1) + 2 × 재질. 유닛은 null.</summary>
        public System.Func<Color, int> MaterialOf;

        public int TriangleCount => _verts.Count / 3;

        public static Color Lit(Color c, Vector3 normal, float min = 0.62f, float gain = 0.5f, float max = 1.12f)
        {
            // 그래픽 2단계부터 빛은 셰이더(Instanced.shader SunShade + 면 법선)가 준다: 정점 색에 음영을 굽으면 두 번 들어가므로 색만 돌려준다
            return new Color(c.r, c.g, c.b, 1f);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            _verts.Add(a); _verts.Add(b); _verts.Add(c);
            _colors.Add(color); _colors.Add(color); _colors.Add(color);
            int mat = MaterialOf?.Invoke(color) ?? 0;
            var p = new Vector2(Part, (TeamTint ? 1f : 0f) + 2f * mat);
            _parts.Add(p); _parts.Add(p); _parts.Add(p);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            Tri(a, b, c, color);
            Tri(a, c, d, color);
        }

        private static Vector3 Ring(int i, int sides, float radius, float y)
        {
            float a = Mathf.PI * 2f * i / sides;
            return new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius);
        }

        /// <summary>세로 기둥 (sides 각).</summary>
        public void Prism(int sides, float radius, float y0, float y1, Color color)
        {
            for (int i = 0; i < sides; i++)
            {
                Vector3 a0 = Ring(i, sides, radius, y0), b0 = Ring(i + 1, sides, radius, y0);
                Vector3 a1 = Ring(i, sides, radius, y1), b1 = Ring(i + 1, sides, radius, y1);
                var mid = (a0 + b0) * 0.5f;
                Quad(a0, b0, b1, a1, Lit(color, new Vector3(mid.x, 0, mid.z).normalized));
            }
        }

        /// <summary>원뿔 (밑면 없음).</summary>
        public void Cone(int sides, float radius, float baseY, float tipY, Color color)
        {
            var tip = new Vector3(0, tipY, 0);
            for (int i = 0; i < sides; i++)
            {
                Vector3 a = Ring(i, sides, radius, baseY), b = Ring(i + 1, sides, radius, baseY);
                var n = (a + b) * 0.5f;
                n = new Vector3(n.x, radius * radius / Mathf.Max(0.01f, tipY - baseY), n.z).normalized;
                Tri(tip, b, a, Lit(color, n));
            }
        }

        /// <summary>각진 구 (위아래 조금 눌림, 5각 × 3층 = 20면).</summary>
        public void Blob(Vector3 center, float radius, Color color, int sides = 5, int rings = 3)
        {
            Vector3 P(int i, int j)
            {
                float lat = Mathf.PI * j / rings - Mathf.PI / 2, lon = Mathf.PI * 2f * i / sides;
                return center + new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon) * radius, Mathf.Sin(lat) * radius * 0.85f, Mathf.Cos(lat) * Mathf.Sin(lon) * radius);
            }
            for (int j = 0; j < rings; j++)
                for (int i = 0; i < sides; i++)
                {
                    Vector3 a = P(i, j), b = P(i + 1, j), c = P(i + 1, j + 1), d = P(i, j + 1);
                    var col = Lit(color, ((a + b + c + d) * 0.25f - center).normalized, 0.58f, 0.55f, 1.15f);
                    if (j > 0) Tri(a, b, c, col);
                    if (j < rings - 1) Tri(a, c, d, col);
                }
        }

        /// <summary>a 에서 b 까지 가는 네모 막대 (선 캐릭터의 뼈, 무기 자루). 두께 = 한 변.</summary>
        public void Bar(Vector3 a, Vector3 b, float thickness, Color color)
        {
            var dir = (b - a).normalized;
            var side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up).normalized * (thickness * 0.5f);
            var up = Vector3.Cross(side, dir).normalized * (thickness * 0.5f);
            Vector3[] o = { side + up, -side + up, -side - up, side - up };
            for (int i = 0; i < 4; i++)
            {
                Vector3 p0 = o[i], p1 = o[(i + 1) % 4];
                Quad(a + p0, b + p0, b + p1, a + p1, Lit(color, (p0 + p1).normalized, 0.7f, 0.4f, 1.1f));
            }
            Quad(b + o[0], b + o[3], b + o[2], b + o[1], Lit(color, dir, 0.7f, 0.4f, 1.1f));
        }

        /// <summary>정점 색을 선형으로 바꿔 메시로 (셰이더가 색을 그대로 쓴다).</summary>
        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            var lin = new List<Color>(_colors.Count);
            foreach (var c in _colors) lin.Add(c.linear);
            var idx = new int[_verts.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            mesh.SetVertices(_verts);
            mesh.SetColors(lin);
            mesh.SetUVs(0, _parts);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
