using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>성 둘레: 산성은 여장(총안 있는 낮은 담)을 올린 석축 성벽, 평야 성채는 빈틈없는 통나무 울타리. 성문은 석축 위 문루.</summary>
    public sealed partial class BuildingRenderer
    {
        private const float WallPiece = 1.62f;     // 성벽 조각 길이 (m). 놓는 간격(약 1.5m)보다 길어 원을 따라 꺾여도 틈이 없다
        private const float GateHalf = 3.1f;       // 문루 석축 바깥 끝 (m): 여기서부터 성벽이 붙는다
        private const float GateOpening = 2.1f;    // 문 안쪽 반폭 (m). 시뮬레이션 성문 2~3칸(반폭 2~3m)이 막혀 보이지 않게 비운다

        /// <summary>
        /// 둘레 조각마다 그 자리 땅 높이에 세운다 (산비탈에서 한 메시로 세우면 높은 쪽이 땅에 묻힌다). 동서남북 성문 자리는 비우고 문루를 세운다.
        /// </summary>
        private void Palisade(float2 center, float r, bool plain, float4 team, int[] counts, ref float2 min, ref float2 max)
        {
            float gap = math.asin(math.min(0.9f, (GateHalf - 0.15f) / r)), span = math.PI * 0.5f - gap * 2f;
            int n = math.max(1, (int)math.ceil(span * r / 1.52f));
            for (int side = 0; side < 4; side++)
            {
                for (int i = 0; i < n; i++)
                {
                    float yaw = side * math.PI * 0.5f + gap + (i + 0.5f) * span / n;
                    var w = center + Rotate(new float2(0f, -r), yaw);
                    float lift = i % 2 * 0.015f;   // 겹친 윗면이 같은 높이로 깜빡이지 않게
                    Add(plain ? _log : _wall, counts, new float4(w.x, _game.HeightAt(w) + lift, w.y, yaw), team);
                }
                float g = side * math.PI * 0.5f;
                var at = center + Rotate(new float2(0f, -r), g);
                Add(_gate, counts, new float4(at.x, _game.HeightAt(at), at.y, g), team);
            }
            min = math.min(min, center - r); max = math.max(max, center + r);
        }

        /// <summary>성벽 한 조각 (-z 가 바깥): 땅속부터 올라온 석축, 안쪽 성벽 길, 바깥 가장자리의 여장과 기와 덮개.</summary>
        private static Mesh WallMesh()
        {
            var k = NewKit();
            const float w = WallPiece, top = 2.1f;
            Box(k, new Vector3(0, (top - 2.4f) * 0.5f, 0), new Vector3(w, top + 2.4f, 1.5f), GraniteCol);   // 몸체 (땅속 2.4m 까지)
            Box(k, new Vector3(0, top + 0.05f, 0), new Vector3(w, 0.1f, 1.62f), StoneDark);                 // 성벽 길 바닥돌
            Box(k, new Vector3(0, top + 0.5f, -0.55f), new Vector3(1.18f, 0.85f, 0.42f), GraniteCol);       // 여장 (조각 사이 틈이 총안)
            Box(k, new Vector3(0, top + 0.98f, -0.55f), new Vector3(1.3f, 0.13f, 0.62f), RidgeCol);         // 여장 기와 덮개
            return k.ToMesh("FortWall");
        }

        /// <summary>통나무 울타리 한 조각: 낮은 돌 밑단 위에 맞붙은 뾰족 통나무 넷과 안팎 띠목.</summary>
        private static Mesh LogWallMesh()
        {
            var k = NewKit();
            const float w = WallPiece; const int logs = 4;
            Box(k, new Vector3(0, -0.95f, 0), new Vector3(w, 2.5f, 0.9f), StoneCol);
            for (int i = 0; i < logs; i++)
            {
                float x = (i - (logs - 1) * 0.5f) * w / logs, h = 2.45f + (i * 7 % 4) * 0.09f;
                var col = i % 2 == 0 ? TimberCol : TimberCol * 0.86f;
                Box(k, new Vector3(x, (h + 0.2f) * 0.5f, 0), new Vector3(w / logs, h - 0.2f, 0.4f), col);
                var tip = new Vector3(x, h + 0.42f, 0); float e = w / logs * 0.5f;
                Vector3 a = new(x - e, h, -0.2f), b = new(x + e, h, -0.2f), c = new(x + e, h, 0.2f), d = new(x - e, h, 0.2f);
                k.Tri(a, b, tip, col * 1.1f); k.Tri(b, c, tip, col * 0.9f); k.Tri(c, d, tip, col); k.Tri(d, a, tip, col * 1.05f);
            }
            foreach (float z in new[] { -0.25f, 0.25f }) k.Bar(new Vector3(-w * 0.5f, 1.75f, z), new Vector3(w * 0.5f, 1.75f, z), 0.16f, TimberDark);
            return k.ToMesh("LogWall");
        }

        /// <summary>
        /// 성문 (-z 가 바깥): 좌우 석축 사이로 길이 트이고, 그 위 마루에 붉은 기둥 문루와 팔작지붕. 석축 앞뒤에 팀 색 천, 지붕 옆에 깃발.
        /// </summary>
        private static Mesh GateMesh()
        {
            var k = NewKit();
            const float top = 3.3f, depth = 2.4f, pier = GateHalf - GateOpening;
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * (GateOpening + pier * 0.5f);
                Box(k, new Vector3(x, (top - 2.4f) * 0.5f, 0), new Vector3(pier, top + 2.4f, depth), GraniteCol);   // 석축
                k.Bar(new Vector3(s * GateOpening, 0, -depth * 0.5f), new Vector3(s * GateOpening, top, -depth * 0.5f), 0.22f, TimberDark);   // 문설주
                k.Bar(new Vector3(s * GateOpening, 0, depth * 0.5f), new Vector3(s * GateOpening, top, depth * 0.5f), 0.22f, TimberDark);
                foreach (float z in new[] { -depth * 0.5f - 0.08f, depth * 0.5f + 0.08f })
                    Cloth(k, new Vector3(x, top - 0.25f, z), Vector3.right, 0.72f, 2.2f);
            }
            Box(k, new Vector3(0, top + 0.2f, 0), new Vector3(GateHalf * 2f + 0.3f, 0.4f, depth + 0.3f), TimberDark);   // 문 위 들보·마루
            foreach (float z in new[] { -depth * 0.5f, depth * 0.5f })   // 마루 난간
                k.Bar(new Vector3(-GateHalf, top + 0.85f, z), new Vector3(GateHalf, top + 0.85f, z), 0.1f, LacquerCol);
            for (int i = 0; i < 4; i++)
                foreach (float z in new[] { -0.9f, 0.9f })
                {
                    float x = -2.55f + i * 1.7f;
                    k.Bar(new Vector3(x, top + 0.4f, z), new Vector3(x, top + 2.0f, z), 0.2f, LacquerCol);
                }
            Box(k, new Vector3(0, top + 1.05f, 0), new Vector3(3.3f, 1.3f, 1.3f), PlasterCol);                  // 문루 안쪽 방
            Box(k, new Vector3(0, top + 1.95f, 0), new Vector3(5.4f, 0.2f, 2.1f), GreenTrim);                   // 단청 띠
            HipRoof(k, new Vector3(0, top + 2.15f, 0), 3.5f, 1.75f, 1.35f, 0.55f, 0.32f);
            var pole = new Vector3(GateHalf - 0.2f, top + 0.4f, depth * 0.5f);
            k.Bar(pole, pole + Vector3.up * 4.3f, 0.12f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 4.25f, 1.9f, 1.1f); k.TeamTint = false;
            return k.ToMesh("FortGate");
        }
    }
}
