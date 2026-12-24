using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 병종 + 스킨으로 로우폴리 3D 유닛 메시를 만든다 (모델 키 ≈ 1.8, +Z 가 앞, +X 가 오른쪽).
    /// 몸·머리·팔다리·투구는 <see cref="UnitModelData"/> 의 부품(KayKit, CC0)을 스킨 부위대로 골라 붙이고,
    /// 부품에 없는 무기·모자(창·언월도·망치·밀짚모자 등)는 여기서 코드로 만들어 손·머리 뼈에 붙인다.
    /// 동작은 셰이더(PJ1/UnitModel)가 뼈 텍스처로 움직인다 (유닛별 Animator 없음).
    /// 정점 데이터: color.a = 팀 색 면(255), uv1 = (뼈0, 뼈1, 뼈0 무게), uv2 = (공격 시작 행, 장면 수, 서기 시작 행, 장면 수), uv3 = (이동 시작 행, 장면 수).
    /// </summary>
    public static class UnitMeshes
    {
        /// <summary>LOD 단계 수 (0 = 가까이, 2 = 멀리).</summary>
        public const int LodCount = 3;

        // R10 ① 팀 색 넓은 면 (KayKit Knight_Body 는 높이 0.29~1.01: 0.3 허리 판, 0.4~0.5 허리띠, 0.6~0.8 배·가슴, 0.9~1.0 어깨)
        public const float TabardMinY = 0.55f, TabardMaxY = 0.88f;
        /// <summary>방패 바깥면에서 이 밝기(0~255) 이상은 금속 장식으로 남긴다.</summary>
        public const int ShieldTrimMin = 150;

        private static readonly Color Metal = new(0.78f, 0.8f, 0.84f);
        private static readonly Color DarkMetal = new(0.45f, 0.47f, 0.5f);
        private static readonly Color Bronze = new(0.75f, 0.56f, 0.3f);
        private static readonly Color Wood = new(0.55f, 0.36f, 0.2f);
        private static readonly Color DarkWood = new(0.36f, 0.23f, 0.14f);
        private static readonly Color Straw = new(0.9f, 0.78f, 0.42f);
        private static readonly Color StringC = new(0.92f, 0.9f, 0.82f);

        /// <summary>유닛 재질 (게임·미리보기 공용).</summary>
        public static Material CreateMaterial(string name = "PJ1 Units")
        {
            var m = new Material(Resources.Load<Shader>("PJ1/UnitModel")) { name = name };
            ApplyMaterial(m);
            return m;
        }

        /// <summary>뼈 텍스처와 서기 동작 재생 속도를 재질에 넣는다.</summary>
        public static void ApplyMaterial(Material m)
        {
            var d = UnitModelData.Shared;
            m.SetTexture("_BoneTex", d.BoneTexture);
            m.SetFloat("_VatFps", d.Fps);
            var death = d.Clips["death"];
            m.SetVector("_DeathClip", new Vector4(death.Start, death.Frames, 0, 0));
            if (d.Clips.TryGetValue("hit", out var hit)) m.SetVector("_HitClip", new Vector4(hit.Start, hit.Frames, 0, 0));
        }

        public static Mesh Build(UnitType type, UnitSkin skin, int lod = 0)
        {
            var b = new Builder(UnitModelData.Shared, type.Stats.Mounted, Mathf.Clamp(lod, 0, LodCount - 1));
            b.Make(skin);
            return b.ToMesh($"Unit_{type.Key}_{skin.Head}_{skin.Top}_{skin.Bottom}_{skin.Weapon}_{skin.Shield}_{skin.Mount}_L{lod}",
                AttackClip(skin.Weapon), IdleClip(skin.Weapon), type.Stats.Mounted ? "ride" : "walk");
        }

        /// <summary>보급 수레 (짐말 + 두 바퀴 수레). loaded 면 짐 자루까지, 빈 수레는 짐을 뺀다.</summary>
        public static Mesh BuildCart(bool loaded, int lod = 0)
        {
            var b = new Builder(UnitModelData.Shared, true, Mathf.Clamp(lod, 0, LodCount - 1));
            b.MakeCart(loaded);
            return b.ToMesh($"Unit_cart_{(loaded ? "loaded" : "empty")}_L{lod}", "atk_1h_stab", "idle", "ride");
        }

        /// <summary>
        /// 공성 병기 (tools/unit-bake/siege.py, 설계 13-11). 이동은 둘 다 siege_roll.
        /// 충차: 공격 = ram_hit. 투석기: 접힌 것은 "공격" 자리에 catapult_deploy 를 넣어 세우는 진행(Setup/3초)으로 튼다(UnitRenderer),
        /// 세운 것은 catapult_fire. 서기(clip.zw)는 쓰지 않는다 (UnitRenderer 가 멈춘 공성 병기의 공격 진행을 늘 1 아래로 둔다).
        /// </summary>
        public static Mesh BuildSiege(SiegeKind kind, bool deployed, int lod = 0)
        {
            var b = new Builder(UnitModelData.Shared, false, Mathf.Clamp(lod, 0, LodCount - 1));
            b.MakeSiege(kind);
            string attack = kind == SiegeKind.Ram ? "ram_hit" : deployed ? "catapult_fire" : "catapult_deploy";
            return b.ToMesh($"Unit_siege_{kind}{(deployed ? "_deployed" : "")}_L{lod}", attack, "siege_roll", "siege_roll");
        }

        /// <summary>siege_roll 한 바퀴에 굴러가는 거리 (m, 바퀴 반지름 0.45 × 2π, siege.py).</summary>
        public const float SiegeRollMeters = 2.83f;

        /// <summary>
        /// 병종 몸집 배율 (R10 ③): 중장갑은 크고 가벼운 병종·일꾼은 작게 → 기본 줌(유닛 약 11px)에서도 무리의 무게가 읽힌다.
        /// 보이는 크기만 바꾸고 규칙(충돌 반경·사거리)은 그대로다.
        /// </summary>
        public static float BodyScale(UnitType type)
        {
            if (type.Id == UnitCatalog.Worker.Id) return 0.92f;
            return type.Stats.Armor switch { ArmorType.Light => 0.96f, ArmorType.Medium => 1.02f, _ => 1.12f };
        }

        /// <summary>무기 굵기 배율 (R10 ③): 멀리 볼수록 굵게 그려 창·칼·활이 한두 픽셀로 사라지지 않게.</summary>
        public static float WeaponScale(int lod) => lod switch { 0 => 1.12f, 1 => 1.3f, _ => 1.5f };

        /// <summary>무기별 공격 동작 이름 (units.bytes 의 동작 묶음).</summary>
        public static string AttackClip(SkinWeapon w) => w switch
        {
            SkinWeapon.Spear or SkinWeapon.Glaive or SkinWeapon.Trident => "atk_2h_stab",
            SkinWeapon.Lance or SkinWeapon.Dagger => "atk_1h_stab",
            SkinWeapon.Sword or SkinWeapon.Saber or SkinWeapon.ShortSword => "atk_1h_slice",
            SkinWeapon.Mace or SkinWeapon.Axe => "atk_1h_chop",
            SkinWeapon.BattleAxe or SkinWeapon.WarHammer or SkinWeapon.Maul or SkinWeapon.Pickaxe => "atk_2h_chop",
            SkinWeapon.TwinDaggers => "atk_dual",
            SkinWeapon.Bow or SkinWeapon.Recurve or SkinWeapon.Longbow => "atk_bow",
            SkinWeapon.Crossbow => "atk_xbow1",
            _ => "atk_xbow",
        };

        public static string IdleClip(SkinWeapon w) => w switch
        {
            SkinWeapon.Spear or SkinWeapon.Glaive or SkinWeapon.Trident or SkinWeapon.BattleAxe or SkinWeapon.WarHammer or SkinWeapon.Maul => "idle_2h",
            SkinWeapon.Bow or SkinWeapon.Recurve or SkinWeapon.Longbow => "idle_bow",
            _ => "idle",
        };

        private sealed class Builder
        {
            private readonly UnitModelData _d;
            private readonly bool _mounted;
            private readonly int _lod;
            private readonly List<Vector3> _pos = new(), _nrm = new();
            private readonly List<Color32> _col = new();
            private readonly List<Vector4> _bones = new();
            private readonly List<int> _idx = new();

            public Builder(UnitModelData d, bool mounted, int lod)
            {
                _d = d;
                _mounted = mounted;
                _lod = lod;
            }

            public void Make(UnitSkin s)
            {
                Head(s.Head);
                Top(s.Top);
                Bottom(s.Bottom);
                Weapon(s.Weapon);
                Shield(s.Shield);
                if (_mounted)
                {
                    Add("Horse_" + s.Mount switch { SkinMount.Black => "black", SkinMount.White => "white", SkinMount.Dun => "dun", _ => "bay" });
                    Caparison();
                }
            }

            public void MakeCart(bool loaded)
            {
                Add("Horse_dun");
                Add("Cart");
                if (loaded) Add("Cart_Load");
            }

            public void MakeSiege(SiegeKind kind) => Add(kind == SiegeKind.Ram ? "Ram" : "Catapult");

            // ── 부위 고르기 ───────────────────────────

            private void Head(SkinHead h)
            {
                switch (h)
                {
                    case SkinHead.Bare: Add("Rogue_Head"); break;
                    case SkinHead.Headband: Add("Barbarian_Head"); Headband(); break;
                    case SkinHead.Hood: Add("RogueHooded_Head"); break;
                    case SkinHead.StrawHat: Add("Rogue_Head"); StrawHat(); break;
                    case SkinHead.Cap: if (_lod < 2) Add("Knight_Head"); Add("Knight_Helmet"); HelmetBand(); break;   // 멀리서는 줄인 투구 밖으로 얼굴이 비치지 않게 뺀다
                    case SkinHead.Kettle: Add("Knight_Head"); KettleHat(); break;
                    default:
                        if (_lod == 0) Add("Knight_Head");   // 멀리서는 투구 안의 얼굴을 뺀다 (줄인 투구 사이로 비치지 않게)
                        Add("Knight_Helmet");
                        Add("Knight_HelmetVisor");
                        HelmetBand();
                        if (h == SkinHead.PlumedHelm) Plume();
                        break;
                }
            }

            private void Top(SkinTop t)
            {
                switch (t)
                {
                    case SkinTop.Tunic: Body("Rogue"); break;
                    case SkinTop.Leather: Body("Ranger"); break;
                    case SkinTop.Cloak: Body("RogueHooded"); break;
                    case SkinTop.Chain: Body("Knight", metal: DarkMetal, tabard: true); break;
                    case SkinTop.Scale: Body("Knight", metal: Bronze, tabard: true); break;
                    case SkinTop.Plate: Body("Knight", tabard: true); break;
                    default: Body("Knight", teamMetal: true); break;   // 판금 위 겉옷: 몸통 판금을 팀 색으로
                }
            }

            /// <summary>tabard: 몸통 가슴~배(높이 <see cref="TabardMinY"/>~<see cref="TabardMaxY"/>)의 금속을 팀 색 겉옷 천으로 (R10 ①, 어깨·허리 아래는 갑옷 그대로).</summary>
            private void Body(string who, Color? metal = null, bool teamMetal = false, bool tabard = false)
            {
                Add(who + "_Body", metal, teamMetal, tabard);
                Add(who + "_ArmLeft", metal);
                Add(who + "_ArmRight", metal);
                Add(who + "_Cape");   // 망토는 모든 병종이 팀 색 (멀리서도 편이 보이게)
            }

            private void Bottom(SkinBottom b) => Legs(b switch
            {
                SkinBottom.Bare => "Barbarian",
                SkinBottom.Trousers => "Rogue",
                SkinBottom.Tasset => "Ranger",
                _ => "Knight",
            });

            private void Legs(string who)
            {
                Add(who + "_LegLeft");
                Add(who + "_LegRight");
            }

            private void Weapon(SkinWeapon w)
            {
                switch (w)
                {
                    case SkinWeapon.Sword: Held("sword_1handed", true); break;
                    case SkinWeapon.ShortSword: Held("dagger", true, 1.35f); break;
                    case SkinWeapon.Dagger: Held("dagger", true); break;
                    case SkinWeapon.TwinDaggers: Held("dagger", true); Held("dagger", false); break;
                    case SkinWeapon.BattleAxe: Held("axe_2handed", true); break;
                    case SkinWeapon.Axe: Held("axe_1handed", true); break;
                    case SkinWeapon.Bow:
                    case SkinWeapon.Recurve:
                        Held("bow_withString", false, w == SkinWeapon.Recurve ? 0.85f : 1f);
                        Add("Ranger_Quiver");
                        break;
                    case SkinWeapon.Longbow: Held("bow_withString", false, 1.4f); Add("Ranger_Quiver"); break;
                    case SkinWeapon.Crossbow: Held("crossbow_1handed", true); Add("Ranger_Quiver"); break;
                    case SkinWeapon.Arbalest: Held("crossbow_2handed", true); Add("Ranger_Quiver"); break;
                    default: ProcWeapon(w); break;
                }
            }

            private void Shield(SkinShield s)
            {
                if (s == SkinShield.None) return;
                Held(s switch { SkinShield.Round => "shield_round_color", SkinShield.Kite => "shield_badge_color", _ => "shield_square_color" }, false, teamFace: true);
            }

            // ── 부품 붙이기 ───────────────────────────

            private int HumanBone(int b) => _mounted ? b + _d.MountedOffset : b;

            /// <summary>사람·말 부품을 그대로. metal 이 있으면 채도 낮은 회색(금속) 칸을 그 색으로 바꾸고, teamMetal 이면 팀 색으로.</summary>
            private void Add(string name, Color? metal = null, bool teamMetal = false, bool tabard = false)
            {
                if (!_d.Parts.TryGetValue(name, out var part)) return;   // 없는 부품(예: 망토 없는 캐릭터)은 건너뛴다
                var l = part.Lods[Mathf.Min(_lod, part.Lods.Length - 1)];
                int baseV = _pos.Count;
                for (int v = 0; v < l.Positions.Length; v++)
                {
                    var c = l.Colors[v];
                    var p = l.Positions[v];
                    if ((metal.HasValue || teamMetal || tabard) && c.a < 128 && IsMetal(c))
                    {
                        float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f;
                        if (teamMetal || (tabard && p.y >= TabardMinY && p.y <= TabardMaxY)) c = TeamShade(lum);
                        else if (metal.HasValue)
                        {
                            var m = metal.Value * (lum / 0.6f);
                            c = new Color32((byte)Mathf.Clamp(m.r * 255, 0, 255), (byte)Mathf.Clamp(m.g * 255, 0, 255), (byte)Mathf.Clamp(m.b * 255, 0, 255), 0);
                        }
                    }
                    _pos.Add(p);
                    _nrm.Add(l.Normals[v]);
                    _col.Add(c);
                    int b0 = l.Bones[v * 4], b1 = l.Bones[v * 4 + 1];
                    if (part.Kind == 0) { b0 = HumanBone(b0); b1 = HumanBone(b1); }
                    _bones.Add(new Vector4(b0, b1, l.Bones[v * 4 + 2] / 255f, 0));
                }
                foreach (int i in l.Indices) _idx.Add(baseV + i);
            }

            private static Color32 TeamShade(float lum)
            {
                byte b = (byte)Mathf.Clamp(lum * 255f, 0f, 255f);
                return new Color32(b, b, b, 255);
            }

            /// <summary>
            /// 말 덮개 (R10 ①): 등에서 옆구리로 굽어 내려와 아래로 갈수록 퍼지는 팀 색 천 + 밝은 밑단.
            /// 말 몸통 반폭은 뒤 0.34·가운데 0.27·앞 0.29, 등 높이 1.09~1.15 (그보다 조금 크게). 안장과 같은 뼈에 붙는다.
            /// </summary>
            private void Caparison()
            {
                if (!_d.Parts.TryGetValue("Saddle", out var saddle)) return;
                int bone = saddle.Lods[0].Bones[0];
                _local = Matrix4x4.identity;
                _localBone = saddle.Kind == 0 ? HumanBone(bone) : bone;
                float[] z = { -0.6f, -0.32f, -0.02f, 0.28f };
                float[] wide = { 0.35f, 0.38f, 0.33f, 0.31f };
                float[] back = { 1.14f, 1.19f, 1.17f, 1.2f };
                float[] hem = { 0.8f, 0.68f, 0.76f, 0.7f };   // 물결 밑단
                var cloth = new Color(0.86f, 0.86f, 0.86f);
                for (int side = -1; side <= 1; side += 2)
                    for (int r = 0; r + 1 < z.Length; r++)
                    {
                        Vector3 P(int row, int k)
                        {
                            float w = wide[row] * side;
                            return k switch
                            {
                                0 => new Vector3(0, back[row], z[row]),
                                1 => new Vector3(w * 0.6f, back[row] - 0.05f, z[row]),
                                2 => new Vector3(w, 0.98f, z[row]),
                                3 => new Vector3(w * 1.08f, hem[row] + 0.06f, z[row]),
                                _ => new Vector3(w * 1.11f, hem[row], z[row]),
                            };
                        }
                        for (int k = 0; k < 4; k++)
                        {
                            bool trim = k == 3;
                            var col = trim ? new Color(0.9f, 0.82f, 0.62f) : cloth;
                            if (side > 0) Quad(P(r, k), P(r + 1, k), P(r + 1, k + 1), P(r, k + 1), col, !trim);
                            else Quad(P(r + 1, k), P(r, k), P(r, k + 1), P(r + 1, k + 1), col, !trim);
                        }
                    }
            }

            private static bool IsMetal(Color32 c)
            {
                int mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                return mx > 60 && mx - mn < 40;   // 채도 낮은 회색 (판금)
            }

            /// <summary>손에 쥐는 물건 (오른손 = handslot.r). 부품 좌표는 손잡이 뼈 기준.
            /// teamFace: 방패 바깥면(+Z 를 보는 면)의 어두운 칸을 팀 색으로, 밝은 금속 장식(징·테)만 남긴다 (R10 ①).</summary>
            private void Held(string name, bool right, float scale = 1f, bool teamFace = false)
            {
                if (!_d.Parts.TryGetValue(name, out var part)) return;
                var l = part.Lods[Mathf.Min(_lod, part.Lods.Length - 1)];
                int bone = _d.Bone(right ? "handslot.r" : "handslot.l");
                // 방패(teamFace)는 반만 키운다: 몸을 다 가리지 않게
                float k = WeaponScale(_lod);
                var m = _d.HumanBind[bone] * Matrix4x4.Scale(Vector3.one * (scale * (teamFace ? 1f + (k - 1f) * 0.5f : k)));
                int hb = HumanBone(bone);
                int baseV = _pos.Count;
                for (int v = 0; v < l.Positions.Length; v++)
                {
                    _pos.Add(m.MultiplyPoint3x4(l.Positions[v]));
                    _nrm.Add(m.MultiplyVector(l.Normals[v]).normalized);
                    var c = l.Colors[v];
                    if (teamFace && c.a < 128 && l.Normals[v].z > 0.5f && Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < ShieldTrimMin) c = TeamShade(Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f * 1.2f);
                    _col.Add(c);
                    _bones.Add(new Vector4(hb, hb, 1f, 0));
                }
                foreach (int i in l.Indices) _idx.Add(baseV + i);
            }

            // ── 코드로 만드는 부품 (뼈 로컬 좌표: 손잡이 뼈는 +Y 가 칼끝, -X 가 날 쪽) ──

            private Matrix4x4 _local;
            private int _localBone;

            private void Begin(string bone)
            {
                int b = _d.Bone(bone);
                _local = _d.HumanBind[b];
                _localBone = HumanBone(b);
            }

            private bool Simple => _lod >= 2;

            private void Tri(Vector3 a, Vector3 b, Vector3 c, Color col, bool team)
            {
                a = _local.MultiplyPoint3x4(a); b = _local.MultiplyPoint3x4(b); c = _local.MultiplyPoint3x4(c);
                var n = Vector3.Cross(b - a, c - a).normalized;
                Color32 c32 = col;
                c32.a = team ? (byte)255 : (byte)0;
                int i = _pos.Count;
                _pos.Add(a); _pos.Add(b); _pos.Add(c);
                for (int k = 0; k < 3; k++) { _nrm.Add(n); _col.Add(c32); _bones.Add(new Vector4(_localBone, _localBone, 1f, 0)); }
                _idx.Add(i); _idx.Add(i + 1); _idx.Add(i + 2);
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, bool team = false)
            {
                Tri(a, b, c, col, team);
                Tri(a, c, d, col, team);
            }

            /// <summary>a 에서 b 까지 굵기 t 인 각진 막대 (네모 단면).</summary>
            private void Bar(Vector3 a, Vector3 b, float t, Color col, bool team = false)
            {
                var dir = (b - a).normalized;
                var side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized * (t * 0.5f);
                var up = Vector3.Cross(side, dir).normalized * (t * 0.5f);
                Vector3[] o = { side + up, -side + up, -side - up, side - up };
                for (int i = 0; i < 4; i++)
                {
                    var p = o[i]; var q = o[(i + 1) % 4];
                    Quad(a + p, b + p, b + q, a + q, col, team);
                }
                if (!Simple)
                {
                    Quad(b + o[0], b + o[3], b + o[2], b + o[1], col, team);
                    Quad(a + o[0], a + o[1], a + o[2], a + o[3], col, team);
                }
            }

            /// <summary>축 +Y 둘레 원뿔대 (cap = 윗면 닫기).</summary>
            private void Frustum(Vector3 c, int sides, float r0, float y0, float r1, float y1, Color col, bool cap, bool team = false)
            {
                if (Simple) sides = Mathf.Max(4, sides / 2);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = Mathf.PI * 2f * i / sides, a1 = Mathf.PI * 2f * (i + 1) / sides;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    Quad(c + d0 * r0 + Vector3.up * y0, c + d0 * r1 + Vector3.up * y1, c + d1 * r1 + Vector3.up * y1, c + d1 * r0 + Vector3.up * y0, col, team);
                    if (cap) Tri(c + Vector3.up * y1, c + d1 * r1 + Vector3.up * y1, c + d0 * r1 + Vector3.up * y1, col, team);
                }
            }

            private void Cone(Vector3 c, int sides, float r, float h, Color col, bool team = false) => Frustum(c, sides, r, 0, 0.001f, h, col, false, team);

            private void ProcWeapon(SkinWeapon w)
            {
                Begin("handslot.r");
                // 굵기는 배율대로, 길이는 조금만 (창이 옆 부대원까지 닿지 않게)
                float thick = WeaponScale(_lod);
                _local *= Matrix4x4.Scale(new Vector3(thick, 1f + (thick - 1f) * 0.2f, thick));
                switch (w)
                {
                    case SkinWeapon.Spear:
                        Bar(new Vector3(0, -1.0f, 0), new Vector3(0, 1.7f, 0), 0.09f, Wood);
                        Diamond(new Vector3(0, 1.7f, 0), 0.38f, 0.13f, Metal);
                        break;
                    case SkinWeapon.Glaive:
                        Bar(new Vector3(0, -1.0f, 0), new Vector3(0, 1.5f, 0), 0.09f, Wood);
                        Blade(new Vector3(0, 1.45f, 0), 0.65f, 0.2f, Metal, curved: true);
                        break;
                    case SkinWeapon.Trident:
                        Bar(new Vector3(0, -1.0f, 0), new Vector3(0, 1.6f, 0), 0.09f, Wood);
                        Bar(new Vector3(-0.2f, 1.6f, 0), new Vector3(0.2f, 1.6f, 0), 0.07f, Metal);
                        for (int i = -1; i <= 1; i++) Bar(new Vector3(0.2f * i, 1.58f, 0), new Vector3(0.2f * i, 1.95f, 0), 0.06f, Metal);
                        break;
                    case SkinWeapon.Lance:
                        Bar(new Vector3(0, -0.9f, 0), new Vector3(0, 2.4f, 0), 0.11f, Wood);
                        Cone(new Vector3(0, 2.4f, 0), 6, 0.08f, 0.35f, Metal);
                        Frustum(new Vector3(0, 0.15f, 0), 6, 0.08f, 0f, 0.2f, 0.25f, DarkMetal, false);   // 손 가리개
                        Quad(new Vector3(0, 2.15f, 0), new Vector3(0, 1.75f, 0), new Vector3(0, 1.82f, 0.28f), new Vector3(0, 2.1f, 0.22f), Color.white, true);   // 팀 깃발 (-Z 는 말 머리에 겹쳐 +Z 로, R10b)
                        break;
                    case SkinWeapon.Saber:
                        Grip(0.22f);
                        Blade(new Vector3(0, 0.08f, 0), 1.0f, 0.13f, Metal, curved: true);
                        break;
                    case SkinWeapon.WarHammer:
                        Bar(new Vector3(0, -0.25f, 0), new Vector3(0, 1.1f, 0), 0.08f, Wood);
                        Bar(new Vector3(-0.18f, 1.0f, 0), new Vector3(0.12f, 1.0f, 0), 0.2f, DarkMetal);
                        Bar(new Vector3(0.12f, 1.0f, 0), new Vector3(0.3f, 0.95f, 0), 0.07f, DarkMetal);
                        break;
                    case SkinWeapon.Mace:
                        Bar(new Vector3(0, -0.2f, 0), new Vector3(0, 0.8f, 0), 0.08f, DarkWood);
                        Frustum(new Vector3(0, 0.75f, 0), 8, 0.1f, 0f, 0.17f, 0.12f, DarkMetal, false);
                        Frustum(new Vector3(0, 0.87f, 0), 8, 0.17f, 0f, 0.08f, 0.14f, DarkMetal, true);
                        break;
                    case SkinWeapon.Maul:
                        Bar(new Vector3(0, -0.4f, 0), new Vector3(0, 1.3f, 0), 0.09f, Wood);
                        Bar(new Vector3(-0.3f, 1.25f, 0), new Vector3(0.3f, 1.25f, 0), 0.32f, DarkWood);
                        break;
                    case SkinWeapon.Pickaxe:
                        Bar(new Vector3(0, -0.2f, 0), new Vector3(0, 0.95f, 0), 0.08f, Wood);
                        Bar(new Vector3(-0.42f, 0.82f, 0), new Vector3(0, 0.95f, 0), 0.08f, DarkMetal);
                        Bar(new Vector3(0, 0.95f, 0), new Vector3(0.42f, 0.82f, 0), 0.08f, DarkMetal);
                        break;
                    default:
                        Bar(new Vector3(0, -0.2f, 0), new Vector3(0, 1.0f, 0), 0.08f, Wood);
                        break;
                }
            }

            private void Grip(float guard)
            {
                Bar(new Vector3(0, -0.2f, 0), new Vector3(0, 0.05f, 0), 0.07f, DarkWood);
                Bar(new Vector3(-guard * 0.5f, 0.06f, 0), new Vector3(guard * 0.5f, 0.06f, 0), 0.06f, Bronze);
            }

            /// <summary>납작한 마름모 창날 (밑 at, 길이 len, 폭 w).</summary>
            private void Diamond(Vector3 at, float len, float w, Color col)
            {
                Vector3 tip = at + Vector3.up * len, mid = at + Vector3.up * (len * 0.3f);
                var x = Vector3.right * w; var z = Vector3.forward * 0.03f;
                Tri(at, mid + x, tip, col, false); Tri(at, tip, mid - x, col, false);
                Tri(at + z, tip + z, mid + x, col, false); Tri(at, mid - x + z, tip, col, false);
                Tri(at, mid + z, mid + x, col, false); Tri(at, mid - x, mid + z, col, false);
                Tri(mid + x, mid + z, tip, col, false); Tri(mid - x, tip, mid + z, col, false);
            }

            /// <summary>날 (밑 at, 길이 len, 폭 w): -X 쪽이 날, curved 면 끝이 뒤로 휜다.</summary>
            private void Blade(Vector3 at, float len, float w, Color col, bool curved)
            {
                int seg = Simple ? 2 : 4;
                Vector3 prevB = at, prevE = at - Vector3.right * w;
                for (int i = 1; i <= seg; i++)
                {
                    float t = i / (float)seg;
                    float bend = curved ? 0.22f * t * t : 0f;
                    var back = at + Vector3.up * (len * t) + Vector3.right * bend;
                    var edge = back - Vector3.right * (w * (1f - 0.85f * t * t));
                    Quad(prevB, back, edge, prevE, col);
                    Quad(prevB + Vector3.forward * 0.03f, prevE + Vector3.forward * 0.03f, edge + Vector3.forward * 0.03f, back + Vector3.forward * 0.03f, col);
                    prevB = back; prevE = edge;
                }
            }

            // 머리 뼈 로컬: 머리 뼈는 목, 머리 꼭대기는 약 +0.8, 반지름 약 0.42
            private void Headband()
            {
                Begin("head");
                float r = Simple ? 0.41f : 0.368f;   // 머리 반지름 0.35 에 붙게 (0.44 는 떠서 틈으로 배경이 보였다, R10b). 멀리서는 6각이라 조금 넓게
                Frustum(Vector3.zero, 12, r, 0.42f, r, 0.57f, Color.white, false, true);
            }

            private void StrawHat()
            {
                Begin("head");
                Frustum(new Vector3(0, 0, 0), 12, 0.72f, 0.55f, 0.4f, 0.6f, Straw, false);
                Cone(new Vector3(0, 0.6f, 0), 10, 0.4f, 0.38f, Straw);
                Frustum(new Vector3(0, 0, 0), 10, 0.41f, 0.6f, 0.38f, 0.66f, Color.white, false, true);   // 팀 색 띠
            }

            /// <summary>투구에 두른 팀 색 천 (R10a: 위에서 보면 회색 투구가 가장 큰 면이라 중장갑의 편이 안 읽혔다).</summary>
            private void HelmetBand()
            {
                Begin("head");
                float k = Simple ? 1.12f : 1f;   // 멀리서는 6각이라 안으로 파고들지 않게 넓힌다
                Frustum(new Vector3(0, 0, 0.02f), 12, 0.45f * k, 0.56f, 0.4f * k, 0.8f, Color.white, false, true);
            }

            private void KettleHat()
            {
                Begin("head");
                Frustum(new Vector3(0, 0, 0), 12, 0.7f, 0.6f, 0.46f, 0.66f, DarkMetal, false);
                Frustum(new Vector3(0, 0, 0), 10, 0.46f, 0.62f, 0.3f, 0.95f, Metal, true);
                Frustum(new Vector3(0, 0, 0), 10, 0.47f, 0.66f, 0.4f, 0.8f, Color.white, false, true);   // 팀 색 띠
            }

            private void Plume()
            {
                Begin("head");
                Bar(new Vector3(0, 1.0f, 0.05f), new Vector3(0, 1.32f, -0.12f), 0.16f, Color.white, true);
                Bar(new Vector3(0, 1.32f, -0.12f), new Vector3(0, 1.15f, -0.48f), 0.13f, Color.white, true);
            }

            public Mesh ToMesh(string name, string attack, string idle, string move)
            {
                var a = _d.Clips[attack]; var i = _d.Clips[idle]; var m = _d.Clips[move];
                var clip = new Vector4(a.Start, a.Frames, i.Start, i.Frames);
                var mv = new Vector4(m.Start, m.Frames, 0, 0);
                var clips = new List<Vector4>(_pos.Count);
                var moves = new List<Vector4>(_pos.Count);
                for (int k = 0; k < _pos.Count; k++) { clips.Add(clip); moves.Add(mv); }
                var mesh = new Mesh { name = name };
                if (_pos.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(_pos);
                mesh.SetNormals(_nrm);
                mesh.SetColors(_col);
                mesh.SetUVs(1, _bones);
                mesh.SetUVs(2, clips);
                mesh.SetUVs(3, moves);
                mesh.SetTriangles(_idx, 0, false);
                // 동작으로 커지는 범위까지 (말 위·칼 끝)
                mesh.bounds = new Bounds(new Vector3(0, 1.5f, 0), new Vector3(5f, 4.5f, 5f));
                mesh.UploadMeshData(false);
                return mesh;
            }
        }
    }
}
