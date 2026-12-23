using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>다리 모양 (설계 docs/game-design.md 13-12: 일꾼이 물줄기 칸에 길처럼 짓는 건물, 부서질 수 있음).</summary>
    public enum BridgeShape { Building, Built, Broken }

    /// <summary>
    /// 다리 한 칸 메시 (칸 크기 1 기준, 개체 크기 배율 = map.CellSize, 길 공사 메시와 같은 방식).
    /// 건너는 방향 = +z (칸 앞뒤로 이어 붙음), 물 흐름 = x. y 0 = 놓는 칸의 땅 높이, 다리 바닥은 y 0.3, 말뚝은 y -0.6 까지 내려가 물속에 박힌다.
    /// 나무 다리: 말뚝 두 줄(칸 가운데) + 말뚝 머리 들보 + 길이 방향 들보 2개 + 가로 널판 + 난간. 팀 색은 난간 기둥의 매듭만 (지붕처럼 화면을 덮지 않게).
    /// 그리기(BuildingRenderer 연결)는 다리 건물 구현 때 코딩 세션. Instanced.shader 의 목재 무늬(재질 3)를 쓴다.
    /// </summary>
    public static class BridgeMeshes
    {
        public const float DeckY = 0.3f;        // 다리 바닥 윗면 높이
        public const float HalfWidth = 0.4f;    // 바닥 반폭 (길 공사 말뚝 ±0.42 와 맞춤)
        public const float PileBottom = -0.6f;

        // BuildingRenderer 의 목재·돌 색과 같은 값 (같은 재질 번호를 받게)
        private static readonly Color Timber = new(0.55f, 0.4f, 0.25f);
        private static readonly Color TimberDark = new(0.36f, 0.25f, 0.15f);
        private static readonly Color Stone = new(0.66f, 0.63f, 0.57f);
        private static readonly Color Plank = new(0.62f, 0.47f, 0.3f);      // 새 널판 (조금 밝게)
        private static readonly Color Charred = new(0.2f, 0.16f, 0.13f);    // 부서진 끝 (그을림·젖음)
        private static readonly Color Rope = new(0.9f, 0.88f, 0.8f);

        private static readonly Mesh[] _cache = new Mesh[3];

        public static Mesh Get(BridgeShape shape) => _cache[(int)shape] ??= Build(shape).ToMesh("Bridge_" + shape);

        private static int MaterialOf(Color c)
        {
            bool Is(Color a) => Mathf.Abs(a.r - c.r) + Mathf.Abs(a.g - c.g) + Mathf.Abs(a.b - c.b) < 0.003f;
            if (Is(Timber) || Is(TimberDark) || Is(Plank) || Is(Charred)) return 3;
            if (Is(Stone)) return 4;
            return 0;
        }

        /// <summary>모양별 메시 재료 (테스트가 삼각형 수를 본다).</summary>
        public static MeshKit Build(BridgeShape shape)
        {
            var k = new MeshKit { MaterialOf = MaterialOf };
            switch (shape)
            {
                case BridgeShape.Building: BuildingShape(k); break;
                case BridgeShape.Built: BuiltShape(k); break;
                default: BrokenShape(k); break;
            }
            return k;
        }

        private const float PileX = 0.3f, CapY = DeckY - 0.13f, StringerY = DeckY - 0.08f;

        /// <summary>말뚝 두 줄(칸 가운데 z 0) + 말뚝 머리 들보. 모든 모양에 쓴다.</summary>
        private static void Piles(MeshKit k, float lean = 0f)
        {
            foreach (float x in new[] { -PileX, PileX })
                k.Bar(new Vector3(x, PileBottom, 0f), new Vector3(x + lean * x, CapY + 0.04f, 0f), 0.09f, TimberDark);
            k.Bar(new Vector3(-HalfWidth - 0.04f, CapY, 0f), new Vector3(HalfWidth + 0.04f, CapY, 0f), 0.08f, TimberDark);
            k.Bar(new Vector3(-PileX, PileBottom + 0.2f, 0f), new Vector3(PileX, CapY - 0.05f, 0f), 0.04f, TimberDark);   // 엇 버팀
        }

        /// <summary>길이 방향 들보 2개 (z0~z1).</summary>
        private static void Stringers(MeshKit k, float z0, float z1)
        {
            foreach (float x in new[] { -0.26f, 0.26f })
                Box(k, new Vector3(x, StringerY, (z0 + z1) * 0.5f), new Vector3(0.08f, 0.08f, z1 - z0), Timber);
        }

        /// <summary>가로 널판 (z0~z1 사이, 한 칸에 7장 간격).</summary>
        private static void Planks(MeshKit k, float z0, float z1, Color col)
        {
            const int n = 7;
            const float step = 1f / n;
            for (int i = 0; i < n; i++)
            {
                float z = -0.5f + step * (i + 0.5f);
                if (z < z0 || z > z1) continue;
                float w = HalfWidth + (i % 3 == 1 ? 0.02f : 0f);   // 끝이 들쭉날쭉한 널판
                Box(k, new Vector3(0f, DeckY - 0.02f, z), new Vector3(w * 2f, 0.04f, step * 0.9f), i % 2 == 0 ? col : Timber);
            }
        }

        /// <summary>난간 (양쪽): 기둥 2개 + 손잡이 + 팀 색 매듭.</summary>
        private static void Rails(MeshKit k, bool team)
        {
            foreach (float x in new[] { -HalfWidth, HalfWidth })
            {
                foreach (float z in new[] { -0.36f, 0.36f })
                {
                    k.Bar(new Vector3(x, DeckY - 0.04f, z), new Vector3(x, DeckY + 0.3f, z), 0.05f, TimberDark);
                    if (!team) continue;
                    k.TeamTint = true;
                    k.Bar(new Vector3(x, DeckY + 0.2f, z - 0.035f), new Vector3(x, DeckY + 0.24f, z + 0.035f), 0.06f, Color.white);
                    k.TeamTint = false;
                }
                k.Bar(new Vector3(x, DeckY + 0.27f, -0.5f), new Vector3(x, DeckY + 0.27f, 0.5f), 0.04f, Timber);   // 손잡이 (앞뒤 칸과 이어짐)
            }
        }

        private static void BuiltShape(MeshKit k)
        {
            Piles(k);
            Stringers(k, -0.5f, 0.5f);
            Planks(k, -0.5f, 0.5f, Plank);
            Rails(k, true);
        }

        /// <summary>짓는 중: 말뚝·들보는 섰고 널판은 앞쪽 절반만, 끝에 쌓인 널판 더미와 팀 색 매듭 말뚝 (길 공사 말뚝과 같은 표시).</summary>
        private static void BuildingShape(MeshKit k)
        {
            Piles(k);
            Stringers(k, -0.5f, 0.5f);
            Planks(k, -0.5f, 0.05f, Plank);
            for (int i = 0; i < 4; i++)   // 쌓아 둔 널판 (다 깐 바닥 위)
                Box(k, new Vector3(0.05f + (i % 2) * 0.03f, DeckY + 0.02f + i * 0.04f, -0.3f), new Vector3(HalfWidth * 1.6f, 0.035f, 0.12f), i % 2 == 0 ? Plank : Timber);
            foreach (float x in new[] { -HalfWidth, HalfWidth })   // 공사 표시 말뚝 + 줄
            {
                k.Bar(new Vector3(x, DeckY - 0.04f, -0.42f), new Vector3(x, DeckY + 0.26f, -0.42f), 0.045f, Timber);
                k.TeamTint = true;
                k.Bar(new Vector3(x, DeckY + 0.18f, -0.47f), new Vector3(x, DeckY + 0.22f, -0.37f), 0.05f, Color.white);
                k.TeamTint = false;
            }
            k.Bar(new Vector3(-HalfWidth, DeckY + 0.2f, -0.42f), new Vector3(HalfWidth, DeckY + 0.2f, -0.42f), 0.015f, Rope);
            // 아직 안 깐 쪽 들보 끝을 잇는 임시 발판 한 장
            Box(k, new Vector3(0.12f, DeckY - 0.02f, 0.24f), new Vector3(0.2f, 0.035f, 0.5f), Timber);
        }

        /// <summary>부서짐: 한쪽 말뚝이 부러져 기울고, 들보 하나는 끊겨 물로 처짐, 널판은 몇 장만 남고 끝이 그을림. 난간은 한쪽 기둥 하나만.</summary>
        private static void BrokenShape(MeshKit k)
        {
            // 말뚝: 왼쪽은 멀쩡(그을린 머리), 오른쪽은 물 위에서 부러져 기욺
            k.Bar(new Vector3(-PileX, PileBottom, 0f), new Vector3(-PileX, CapY + 0.04f, 0f), 0.09f, TimberDark);
            k.Bar(new Vector3(PileX, PileBottom, 0f), new Vector3(PileX + 0.06f, -0.05f, 0.04f), 0.09f, TimberDark);
            k.Bar(new Vector3(PileX + 0.06f, -0.05f, 0.04f), new Vector3(PileX + 0.1f, 0.0f, 0.06f), 0.1f, Charred);   // 부러진 끝
            k.Bar(new Vector3(-HalfWidth - 0.04f, CapY, 0f), new Vector3(0.05f, CapY - 0.05f, 0f), 0.08f, TimberDark);   // 머리 들보 반만
            k.Bar(new Vector3(0.05f, CapY - 0.05f, 0f), new Vector3(0.12f, CapY - 0.07f, 0f), 0.085f, Charred);
            // 들보: 왼쪽은 이어짐, 오른쪽은 가운데서 끊겨 앞뒤 반쪽이 물로 처짐
            Box(k, new Vector3(-0.26f, StringerY, 0f), new Vector3(0.08f, 0.08f, 1f), Timber);
            k.Bar(new Vector3(0.26f, StringerY, -0.5f), new Vector3(0.3f, -0.12f, -0.06f), 0.08f, Timber);
            k.Bar(new Vector3(0.26f, StringerY, 0.5f), new Vector3(0.22f, -0.2f, 0.1f), 0.08f, Timber);
            k.Bar(new Vector3(0.3f, -0.12f, -0.06f), new Vector3(0.31f, -0.14f, -0.02f), 0.085f, Charred);
            // 남은 널판: 왼쪽 들보에만 걸려 기울어진 몇 장, 끝은 그을림
            float[] zs = { -0.43f, -0.29f, 0.14f, 0.43f };
            for (int i = 0; i < zs.Length; i++)
            {
                float tilt = 0.08f + 0.06f * (i % 2);
                float len = 0.36f + 0.1f * ((i + 1) % 2);
                var a = new Vector3(-HalfWidth, DeckY - 0.02f, zs[i]);
                var b = new Vector3(-HalfWidth + len, DeckY - 0.02f - tilt, zs[i] + 0.02f);
                k.Bar(a, b, 0.11f, i % 2 == 0 ? Plank : Timber);
                k.Bar(b, b + (b - a).normalized * 0.06f, 0.11f, Charred);
            }
            // 물에 떠 있는 널판 하나 (아래쪽 흐름 방향 +x)
            k.Bar(new Vector3(0.35f, -0.02f, 0.25f), new Vector3(0.62f, -0.04f, 0.38f), 0.1f, Timber);
            // 난간: 왼쪽 앞 기둥 하나만 남음
            k.Bar(new Vector3(-HalfWidth, DeckY - 0.04f, -0.36f), new Vector3(-HalfWidth - 0.03f, DeckY + 0.24f, -0.36f), 0.05f, TimberDark);
            k.Bar(new Vector3(-HalfWidth - 0.03f, DeckY + 0.24f, -0.36f), new Vector3(-HalfWidth - 0.04f, DeckY + 0.29f, -0.36f), 0.055f, Charred);
        }

        private static void Box(MeshKit k, Vector3 c, Vector3 size, Color col)
        {
            var e = size * 0.5f;
            Vector3 P(float x, float y, float z) => c + new Vector3(x * e.x, y * e.y, z * e.z);
            k.Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col);
            k.Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), col);
            k.Quad(P(1, -1, 1), P(-1, -1, 1), P(-1, 1, 1), P(1, 1, 1), col);
            k.Quad(P(-1, -1, 1), P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), col);
            k.Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), col);
        }
    }
}
