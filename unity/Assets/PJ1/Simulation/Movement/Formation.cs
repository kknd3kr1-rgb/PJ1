using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 진형 (사용자 요청 2026-12-17, docs/game-design.md 12장). 조선 진법서의 기본 다섯 진(방진·원진·직진·예진·곡진)에
    /// 횡진·학익진·어린진을 더했다. 부대 하나에 쓰면 부대원 배치, 여러 부대에 쓰면 부대 덩어리 배치.
    /// </summary>
    public enum FormationKind : byte
    {
        Box,        // 방진: 네모 (기본)
        Line,       // 횡진: 앞이 넓고 얕다 — 궁병 화력·정면 방어
        Column,     // 직진(종진): 좁고 길다 — 길·협곡 행군
        Wedge,      // 추행진(예진): 쐐기 — 끝으로 적 대열을 뚫는다, 기병이 앞
        Crane,      // 학익진(곡진): 앞으로 벌린 반달 — 날개로 감싼다
        FishScale,  // 어린진: 작은 방진 덩어리를 쐐기꼴로 — 가운데를 두껍게 밀고 나간다
        Circle,     // 원진: 둥글게 — 사방 방어, 궁병은 안쪽
    }

    /// <summary>진형 배치에서의 병종 역할.</summary>
    public enum FormationRole : byte { Melee, Cavalry, Ranged, Support }

    /// <summary>여러 유닛에 이동 명령을 내릴 때 쓰는 대열 계산 (core Formation 과 같은 규칙 + 진형).</summary>
    public static class Formation
    {
        public static readonly FormationKind[] All = (FormationKind[])Enum.GetValues(typeof(FormationKind));

        public static string Name(FormationKind k) => k switch
        {
            FormationKind.Box => Lang.T("방진"),
            FormationKind.Line => Lang.T("횡진"),
            FormationKind.Column => Lang.T("직진"),
            FormationKind.Wedge => Lang.T("추행진"),
            FormationKind.Crane => Lang.T("학익진"),
            FormationKind.FishScale => Lang.T("어린진"),
            _ => Lang.T("원진"),
        };

        /// <summary>진형 단추의 이름: 영어에서 긴 이름은 짧은 말로 (학익진 → Crane).</summary>
        public static string ButtonName(FormationKind k) => k switch
        {
            FormationKind.Crane => Lang.T("학익진", "button"),
            FormationKind.FishScale => Lang.T("어린진", "button"),
            _ => Name(k),
        };

        public static string Description(FormationKind k) => k switch
        {
            FormationKind.Box => Lang.T("네모 대열. 근접 보병 앞, 궁병 뒤, 기병 양옆. 옆에서 받는 피해 -15%"),
            FormationKind.Line => Lang.T("넓고 얕은 횡대. 정면을 넓게 막고 궁병이 모두 쏜다"),
            FormationKind.Column => Lang.T("좁고 긴 종대. 길·협곡을 지날 때"),
            FormationKind.Wedge => Lang.T("쐐기. 기병·근접이 끝에서 적 대열을 뚫는다. 돌격 첫 타 +15%"),
            FormationKind.Crane => Lang.T("앞으로 벌린 반달. 날개(기병)로 적을 감싼다"),
            FormationKind.FishScale => Lang.T("작은 방진을 비늘처럼 쐐기꼴로. 가운데를 두껍게 민다. 앞에서 받는 피해 -10%"),
            _ => Lang.T("둥근 진. 사방을 막고 궁병은 안쪽에서 쏜다. 뒤가 없어 후방 공격을 안 받지만 이동 -10%"),
        };

        public static FormationRole RoleOf(in UnitStats s, int typeId)
        {
            if (typeId == UnitCatalog.Worker.Id) return FormationRole.Support;
            if (s.Mounted) return FormationRole.Cavalry;
            if (s.IsRanged) return FormationRole.Ranged;
            return FormationRole.Melee;
        }

        /// <summary>
        /// 정사각형에 가까운 격자 대열의 슬롯 오프셋을 만든다 (= 방진).
        /// 첫 줄이 진행 방향(forward) 앞쪽이고, 마지막 줄은 가운데 정렬된다.
        /// </summary>
        public static List<float2> Grid(int count, float spacing, float2 forward)
        {
            int cols = (int)math.ceil(math.sqrt(math.max(1, count)));
            return Rows(count, cols, spacing, forward);
        }

        /// <summary>진형의 슬롯 오프셋 (무리 중심 기준, 개수 = count). forward 는 진행 방향.</summary>
        public static List<float2> Slots(FormationKind kind, int count, float spacing, float2 forward)
        {
            if (count <= 0) return new List<float2>();
            forward = Normalize(forward);
            List<float2> local = kind switch   // 지역 좌표: x = 오른쪽, y = 앞
            {
                FormationKind.Line => Rows(count, (int)math.ceil(count / (float)math.clamp((int)math.ceil(math.sqrt(count) / 4f), 1, 5)), spacing, new float2(0, 1)),
                FormationKind.Column => Rows(count, math.clamp((int)math.ceil(math.sqrt(count) / 3f), 1, 8), spacing, new float2(0, 1)),
                FormationKind.Wedge => WedgeLocal(count, spacing),
                FormationKind.Crane => CraneLocal(count, spacing),
                FormationKind.FishScale => FishScaleLocal(count, spacing),
                FormationKind.Circle => CircleLocal(count, spacing),
                _ => Rows(count, (int)math.ceil(math.sqrt(count)), spacing, new float2(0, 1)),
            };
            Recenter(local);
            var right = new float2(forward.y, -forward.x);
            var result = new List<float2>(count);
            foreach (var p in local) result.Add(right * p.x + forward * p.y);
            return result;
        }

        /// <summary>
        /// 역할에 맞춰 슬롯을 나눠 준다. 돌려준 배열 [i] = 유닛 i 의 슬롯 번호.
        /// 진형마다 역할이 앉을 자리: 앞(근접) · 뒤(궁병) · 양옆(기병). 추행진은 기병이 맨 앞, 원진은 근접이 바깥·궁병이 가운데.
        /// 같은 역할 안에서는 지금 위치(무리 중심 기준 rel)와 슬롯을 같은 순서로 정렬해 짝지어 서로 엇갈리지 않게 한다.
        /// </summary>
        public static int[] Assign(FormationKind kind, IReadOnlyList<float2> slots, IReadOnlyList<FormationRole> roles, IReadOnlyList<float2> rel, float2 forward, float spacing)
        {
            int n = roles.Count;
            var result = new int[n];
            forward = Normalize(forward);
            var right = new float2(forward.y, -forward.x);
            var free = Enumerable.Range(0, slots.Count).ToList();

            // 역할을 채우는 순서와, 그 역할이 고르는 슬롯 점수 (높은 것부터)
            Func<float2, float> Front = p => math.dot(p, forward) - math.abs(math.dot(p, right)) * 1e-3f;   // 같은 줄이면 가운데부터
            Func<float2, float> Flank = p => math.abs(math.dot(p, right)) - math.dot(p, forward) * 0.25f;
            Func<float2, float> Outer = p => math.lengthsq(p);
            var plan = kind switch
            {
                FormationKind.Wedge => new (FormationRole, Func<float2, float>)[] { (FormationRole.Cavalry, Front), (FormationRole.Melee, Front), (FormationRole.Ranged, Front), (FormationRole.Support, Front) },
                FormationKind.Circle => new (FormationRole, Func<float2, float>)[] { (FormationRole.Melee, Outer), (FormationRole.Cavalry, Outer), (FormationRole.Ranged, Outer), (FormationRole.Support, Outer) },
                FormationKind.Column => new (FormationRole, Func<float2, float>)[] { (FormationRole.Melee, Front), (FormationRole.Cavalry, Front), (FormationRole.Ranged, Front), (FormationRole.Support, Front) },
                _ => new (FormationRole, Func<float2, float>)[] { (FormationRole.Melee, Front), (FormationRole.Cavalry, Flank), (FormationRole.Ranged, Front), (FormationRole.Support, Front) },
            };

            float Rank(float2 p) => (float)Math.Round(math.dot(p, forward) / math.max(0.01f, spacing), MidpointRounding.ToEven) * 100000f + math.dot(p, right);
            foreach (var (role, score) in plan)
            {
                var members = Enumerable.Range(0, n).Where(i => roles[i] == role).ToList();
                if (members.Count == 0) continue;
                var chosen = free.OrderByDescending(s => score(slots[s])).ThenBy(s => s).Take(members.Count).ToList();
                foreach (var s in chosen) free.Remove(s);
                var orderedUnits = members.OrderByDescending(i => Rank(rel[i])).ThenBy(i => i).ToList();
                var orderedSlots = chosen.OrderByDescending(s => Rank(slots[s])).ThenBy(s => s).ToList();
                for (int k = 0; k < orderedUnits.Count; k++) result[orderedUnits[k]] = orderedSlots[k];
            }
            return result;
        }

        /// <summary>진형이 차지하는 반폭(오른쪽 방향)과 반깊이(앞 방향) — 부대 덩어리 사이 간격을 잡을 때.</summary>
        public static float2 HalfExtent(IReadOnlyList<float2> slots, float2 forward)
        {
            forward = Normalize(forward);
            var right = new float2(forward.y, -forward.x);
            float w = 0f, d = 0f;
            foreach (var p in slots) { w = math.max(w, math.abs(math.dot(p, right))); d = math.max(d, math.abs(math.dot(p, forward))); }
            return new float2(w, d);
        }

        // ── 모양 (지역 좌표: x 오른쪽, y 앞) ─────────────────

        static float2 Normalize(float2 f) => math.lengthsq(f) > 1e-6f ? f / math.length(f) : new float2(0, 1);

        static List<float2> Rows(int count, int cols, float spacing, float2 forward)
        {
            var result = new List<float2>(math.max(0, count));
            if (count <= 0) return result;
            forward = Normalize(forward);
            var right = new float2(-forward.y, forward.x);
            cols = math.max(1, cols);
            int rows = (int)math.ceil(count / (float)cols);
            for (int i = 0; i < count; i++)
            {
                int row = i / cols, col = i % cols;
                int inRow = row == rows - 1 ? count - row * cols : cols;
                float x = (col - (inRow - 1) / 2f) * spacing;
                float y = -(row - (rows - 1) / 2f) * spacing;
                result.Add(right * x + forward * y);
            }
            return result;
        }

        /// <summary>추행진: 끝(1명) 뒤로 줄마다 2명씩 넓어지는 삼각형.</summary>
        static List<float2> WedgeLocal(int count, float spacing)
        {
            var p = new List<float2>(count);
            for (int row = 0; p.Count < count; row++)
            {
                int inRow = math.min(2 * row + 1, count - p.Count);
                for (int i = 0; i < inRow; i++) p.Add(new float2((i - (inRow - 1) / 2f) * spacing, -row * spacing * 0.9f));
            }
            return p;
        }

        /// <summary>학익진: 앞으로 벌린 반달 (호 ±70°), 줄 2~3개.</summary>
        static List<float2> CraneLocal(int count, float spacing)
        {
            const float half = 70f * math.PI / 180f;
            int ranks = count < 30 ? 1 : count < 120 ? 2 : 3;
            float radius = math.max(spacing, count * spacing / (ranks * 2f * half));   // 호 길이 ≈ 한 줄 인원 × 간격
            var p = new List<float2>(count);
            for (int k = 0; p.Count < count; k++)
            {
                float r = radius + k * spacing;
                int inRank = k < ranks - 1 ? (int)(r * 2f * half / spacing) + 1 : count - p.Count;
                inRank = math.min(inRank, count - p.Count);
                for (int i = 0; i < inRank; i++)
                {
                    float a = inRank == 1 ? 0f : -half + 2f * half * i / (inRank - 1);
                    p.Add(new float2(math.sin(a) * r, radius - math.cos(a) * r));   // 호의 중심은 앞쪽 → 날개가 앞으로
                }
            }
            return p;
        }

        /// <summary>어린진: 작은 방진(비늘) 여러 개를 쐐기꼴로.</summary>
        static List<float2> FishScaleLocal(int count, float spacing)
        {
            int scales = math.clamp((int)math.round(count / 25f), 1, 10);
            if (scales == 1) return Rows(count, (int)math.ceil(math.sqrt(count)), spacing, new float2(0, 1));
            int per = (int)math.ceil(count / (float)scales);
            float block = math.ceil(math.sqrt(per)) * spacing + spacing * 1.5f;
            var centers = WedgeLocal(scales, block);
            var p = new List<float2>(count);
            for (int s = 0; s < scales && p.Count < count; s++)
                foreach (var o in Rows(math.min(per, count - p.Count), (int)math.ceil(math.sqrt(per)), spacing, new float2(0, 1)))
                    p.Add(centers[s] + o);
            return p;
        }

        /// <summary>원진: 동심원. 안쪽 고리(가운데 1명 포함)를 다 채우고 남는 인원을 가장 바깥 고리에 고르게 둔다.</summary>
        static List<float2> CircleLocal(int count, float spacing)
        {
            // 반지름 R 의 고리들이 count 를 담을 만큼 R 을 키운다
            float radius = spacing;
            while (Capacity(radius, spacing) < count) radius += spacing * 0.5f;
            var rings = new List<(float R, int Cap)>();
            for (float r = radius; r >= spacing * 0.5f; r -= spacing) rings.Add((r, (int)(2f * math.PI * r / spacing)));
            rings.Add((0f, 1));   // 가운데
            var p = new List<float2>(count);
            int remaining = count;
            for (int k = 0; k < rings.Count && remaining > 0; k++)
            {
                int inner = 0;
                for (int j = k + 1; j < rings.Count; j++) inner += rings[j].Cap;
                int take = math.min(rings[k].Cap, remaining - math.min(inner, remaining - 1));
                if (take <= 0) continue;
                for (int i = 0; i < take; i++)
                {
                    float a = 2f * math.PI * i / take;
                    p.Add(rings[k].R <= 0f ? float2.zero : new float2(math.sin(a), math.cos(a)) * rings[k].R);
                }
                remaining -= take;
            }
            return p;
        }

        static int Capacity(float radius, float spacing)
        {
            int n = 0;
            for (float r = radius; r >= spacing * 0.5f; r -= spacing) n += (int)(2f * math.PI * r / spacing);
            return n + 1;
        }

        static void Recenter(List<float2> p)
        {
            if (p.Count == 0) return;
            float2 min = p[0], max = p[0];
            foreach (var q in p) { min = math.min(min, q); max = math.max(max, q); }
            var c = (min + max) * 0.5f;
            for (int i = 0; i < p.Count; i++) p[i] -= c;
        }
    }
}
