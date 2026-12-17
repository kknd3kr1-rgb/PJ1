using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 병종 + 스킨으로 선 캐릭터 메시 만들기 (모델 키 1.8m, +Z 가 앞, +X 가 오른쪽).
    /// 몸은 가는 막대(선)뿐이고, 갑옷·투구·무기·방패·말만 따로 모양을 낸다.
    /// 부품 번호(uv0.x): 0 고정, 1·2 다리, 3 왼팔, 4 오른팔+무기, 5·6 말 다리(대각 짝), 13·14 = 말 탄 사람의 왼팔·오른팔 (어깨가 <see cref="MountLift"/> 만큼 위).
    /// uv0.y = 1 인 면은 셰이더가 팀 색으로 물들인다.
    /// </summary>
    public static class UnitMeshes
    {
        public const float HipY = 0.9f, ShoulderY = 1.42f;
        /// <summary>말 탄 사람이 서 있는 사람보다 올라간 높이 (m, 줄이기 전).</summary>
        public const float MountLift = 0.5f;
        /// <summary>말 다리가 흔들리는 축 높이.</summary>
        public const float HorseHipY = 1.08f;
        private const float T = 0.16f;   // 선 두께 (기본 줌에서도 보이게)

        private static readonly Color SkinC = new(0.86f, 0.8f, 0.72f);
        private static readonly Color Metal = new(0.8f, 0.81f, 0.85f);
        private static readonly Color DarkMetal = new(0.5f, 0.51f, 0.55f);
        private static readonly Color Bronze = new(0.72f, 0.55f, 0.3f);
        private static readonly Color Wood = new(0.45f, 0.3f, 0.17f);
        private static readonly Color DarkWood = new(0.3f, 0.2f, 0.12f);
        private static readonly Color LeatherC = new(0.52f, 0.34f, 0.2f);
        private static readonly Color Cloth = new(0.36f, 0.33f, 0.27f);
        private static readonly Color Straw = new(0.88f, 0.78f, 0.45f);
        private static readonly Color HoodC = new(0.34f, 0.38f, 0.26f);
        private static readonly Color StringC = new(0.92f, 0.9f, 0.82f);
        private static readonly Color TeamWhite = Color.white;

        /// <summary>셰이더가 쓰는 관절 높이를 재질에 넣는다 (게임·미리보기 공용).</summary>
        public static void ApplyMaterial(Material m)
        {
            m.SetFloat("_HipY", HipY);
            m.SetFloat("_ShoulderY", ShoulderY);
            m.SetFloat("_MountLift", MountLift);
            m.SetFloat("_HorseHipY", HorseHipY);
            m.SetFloat("_WalkFreq", 0f);   // 걸음 위상은 이동 거리로 준다
        }

        public static Mesh Build(UnitType type, UnitSkin skin)
        {
            var b = new Builder(type.Stats.Mounted);
            b.Make(skin);
            return b.K.ToMesh($"Unit_{type.Key}_{skin.Head}_{skin.Top}_{skin.Bottom}_{skin.Weapon}_{skin.Shield}_{skin.Mount}");
        }

        private sealed class Builder
        {
            public readonly MeshKit K = new();
            private readonly bool _mounted;
            private readonly Vector3 _lift;
            private readonly float _armL, _armR;

            public Builder(bool mounted)
            {
                _mounted = mounted;
                _lift = new Vector3(0, mounted ? MountLift : 0f, 0);
                _armL = mounted ? 13 : 3;
                _armR = mounted ? 14 : 4;
            }

            private Vector3 P(float x, float y, float z) => new Vector3(x, y, z) + _lift;
            private float HeadY => ShoulderY + 0.27f;

            public void Make(UnitSkin s)
            {
                if (_mounted) Horse(s);
                Legs(s.Bottom);
                Torso(s.Top);
                Head(s.Head);
                ArmsAndWeapon(s);
            }

            // ── 다리·몸통·머리 ─────────────────────────────

            private void Legs(SkinBottom bottom)
            {
                Color upper = bottom switch { SkinBottom.Bare => SkinC, SkinBottom.Greaves => Cloth, _ => Cloth };
                Color lower = bottom switch { SkinBottom.Bare => SkinC, SkinBottom.Greaves => Metal, _ => Cloth };
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 hip, knee, foot;
                    if (_mounted)
                    {
                        // 말 등에 걸터앉은 다리 (고정)
                        K.Part = 0;
                        hip = P(0.12f * side, HipY, 0); knee = P(0.3f * side, HipY - 0.25f, 0.18f); foot = P(0.27f * side, HipY - 0.55f, 0.02f);
                    }
                    else
                    {
                        K.Part = side < 0 ? 1 : 2;
                        hip = new Vector3(0.12f * side, HipY, 0); knee = new Vector3(0.14f * side, HipY * 0.5f, 0); foot = new Vector3(0.16f * side, 0f, 0);
                    }
                    K.Bar(hip, knee, T, upper);
                    K.Bar(knee, foot, bottom == SkinBottom.Greaves ? T * 1.35f : T, lower);
                }
                K.Part = 0;
                if (bottom == SkinBottom.Tasset)
                    Frustum(P(0, 0, 0), 7, 0.15f, HipY + 0.06f, 0.24f, HipY - 0.28f, LeatherC, false);
            }

            private void Torso(SkinTop top)
            {
                K.Part = 0;
                Vector3 hip = P(0, HipY - 0.05f, 0), sh = P(0, ShoulderY + 0.05f, 0);
                switch (top)
                {
                    case SkinTop.Tunic:
                        TeamBar(hip, sh, T * 1.6f);
                        break;
                    case SkinTop.Cloak:
                        TeamBar(hip, sh, T * 1.6f);
                        K.TeamTint = true;
                        var c = new Color(0.8f, 0.8f, 0.8f);
                        float bottomY = _mounted ? HipY - 0.15f : 0.5f;
                        K.Quad(P(-0.22f, ShoulderY + 0.04f, -0.1f), P(0.22f, ShoulderY + 0.04f, -0.1f),
                               P(0.32f, bottomY, -0.3f), P(-0.32f, bottomY, -0.3f), MeshKit.Lit(c, new Vector3(0, 0.3f, -1f).normalized));
                        K.TeamTint = false;
                        Frustum(P(0, 0, 0), 6, 0.2f, ShoulderY + 0.02f, 0.16f, ShoulderY + 0.1f, LeatherC, false);   // 목 깃
                        break;
                    case SkinTop.Leather:
                        K.Bar(hip, sh, T * 1.9f, LeatherC);
                        TeamBand(HipY - 0.02f, HipY + 0.1f);                   // 팀 색 허리띠
                        TeamBand(ShoulderY - 0.12f, ShoulderY + 0.02f);        // 팀 색 어깨띠
                        break;
                    case SkinTop.Chain:
                        K.Bar(hip, sh, T * 1.9f, DarkMetal);
                        Tabard();
                        break;
                    case SkinTop.Scale:
                        K.Bar(hip, sh, T * 1.95f, Bronze);
                        TeamBand(HipY - 0.02f, HipY + 0.12f);
                        Pauldrons(Bronze, 0.09f);
                        TeamBand(ShoulderY - 0.1f, ShoulderY + 0.03f);
                        break;
                    case SkinTop.Plate:
                        K.Bar(hip, sh, T * 2.1f, Metal);
                        Tabard();
                        Pauldrons(Metal, 0.12f);
                        break;
                    case SkinTop.Surcoat:
                        TeamBar(hip + new Vector3(0, -0.12f, 0), sh, T * 2.2f);
                        K.Bar(P(0, ShoulderY - 0.05f, 0), sh, T * 2.3f, Metal);   // 목 둘레 판금
                        Pauldrons(Metal, 0.12f);
                        break;
                }
                // 어깨선
                K.Bar(P(-0.2f, ShoulderY, 0), P(0.2f, ShoulderY, 0), T, top >= SkinTop.Chain ? DarkMetal : SkinC);
            }

            private void TeamBar(Vector3 a, Vector3 b, float thick)
            {
                K.TeamTint = true;
                K.Bar(a, b, thick, TeamWhite);
                K.TeamTint = false;
            }

            /// <summary>몸통 둘레 팀 색 띠.</summary>
            private void TeamBand(float y0, float y1) => TeamBar(P(0, y0, 0), P(0, y1, 0), T * 2.15f);

            /// <summary>앞뒤로 늘어진 팀 색 휘장 (갑옷 위).</summary>
            private void Tabard()
            {
                float half = T * 1.05f;
                TeamBar(P(0, HipY - 0.2f, half), P(0, ShoulderY - 0.03f, half), 0.15f);
                TeamBar(P(0, HipY - 0.2f, -half), P(0, ShoulderY - 0.03f, -half), 0.15f);
            }

            private void Pauldrons(Color c, float r)
            {
                K.Blob(P(-0.24f, ShoulderY + 0.01f, 0), r, c, 5, 3);
                K.Blob(P(0.24f, ShoulderY + 0.01f, 0), r, c, 5, 3);
            }

            private void Head(SkinHead head)
            {
                K.Part = 0;
                var hc = P(0, HeadY, 0);
                bool closedHelm = head is SkinHead.Helm or SkinHead.PlumedHelm;
                if (!closedHelm) K.Blob(hc, 0.17f, SkinC, 5, 3);
                switch (head)
                {
                    case SkinHead.Headband:
                        K.TeamTint = true;
                        Frustum(hc, 7, 0.175f, 0.0f, 0.172f, 0.07f, TeamWhite, false);
                        K.TeamTint = false;
                        break;
                    case SkinHead.Hood:
                        Frustum(hc, 7, 0.2f, -0.16f, 0.19f, 0.08f, HoodC, false);
                        Cone(hc + new Vector3(0, 0.08f, -0.03f), 7, 0.19f, 0.2f, HoodC);
                        break;
                    case SkinHead.StrawHat:
                        Cone(hc + new Vector3(0, 0.07f, 0), 9, 0.36f, 0.2f, Straw);
                        break;
                    case SkinHead.Cap:
                        Frustum(hc, 7, 0.185f, 0.0f, 0.185f, 0.06f, DarkMetal, false);
                        Cone(hc + new Vector3(0, 0.06f, 0), 7, 0.185f, 0.24f, Metal);
                        break;
                    case SkinHead.Kettle:
                        Cone(hc + new Vector3(0, 0.04f, 0), 9, 0.32f, 0.08f, DarkMetal);
                        Frustum(hc, 7, 0.18f, 0.04f, 0.12f, 0.2f, Metal, true);
                        break;
                    case SkinHead.Helm:
                    case SkinHead.PlumedHelm:
                        Frustum(hc, 7, 0.19f, -0.18f, 0.19f, 0.14f, Metal, true);
                        K.Bar(hc + new Vector3(-0.12f, 0.02f, 0.18f), hc + new Vector3(0.12f, 0.02f, 0.18f), 0.04f, new Color(0.1f, 0.1f, 0.12f));   // 눈 틈
                        if (head == SkinHead.PlumedHelm)
                        {
                            K.TeamTint = true;
                            K.Bar(hc + new Vector3(0, 0.14f, 0.05f), hc + new Vector3(0, 0.38f, -0.12f), 0.1f, TeamWhite);
                            K.Bar(hc + new Vector3(0, 0.38f, -0.12f), hc + new Vector3(0, 0.3f, -0.34f), 0.08f, TeamWhite);
                            K.TeamTint = false;
                        }
                        break;
                }
            }

            // ── 팔·무기 ──────────────────────────────────

            private void ArmsAndWeapon(UnitSkin s)
            {
                var w = s.Weapon;
                Vector3 shL = P(-0.2f, ShoulderY, 0), shR = P(0.2f, ShoulderY, 0);
                Color armC = s.Top is SkinTop.Plate or SkinTop.Surcoat ? Metal : s.Top is SkinTop.Chain or SkinTop.Scale ? DarkMetal : SkinC;
                bool bow = w is SkinWeapon.Bow or SkinWeapon.Recurve or SkinWeapon.Longbow;
                bool xbow = w is SkinWeapon.Crossbow or SkinWeapon.Arbalest;

                Vector3 lh, rh;
                if (bow) { lh = P(-0.2f, 1.3f, 0.55f); rh = P(0.03f, 1.38f, 0.12f); }
                else if (xbow) { lh = P(-0.06f, 1.17f, 0.58f); rh = P(0.1f, 1.13f, 0.22f); }
                else if (s.Shield != SkinShield.None) { lh = P(-0.3f, 1.08f, 0.28f); rh = P(0.28f, 0.95f, 0.22f); }
                else if (w == SkinWeapon.Lance) { lh = P(-0.24f, 1.0f, 0.3f); rh = P(0.28f, 1.0f, 0.15f); }
                else { lh = P(-0.26f, 0.88f, 0.08f); rh = P(0.28f, 0.95f, 0.22f); }

                K.Part = _armL; K.Bar(shL, lh, T, armC);
                K.Part = _armR; K.Bar(shR, rh, T, armC);

                // 왼손에 드는 것 (방패·활·쌍단검의 왼쪽)
                K.Part = _armL;
                if (bow) Bow(lh, w);
                if (s.Shield != SkinShield.None) Shield(lh + new Vector3(-0.04f, 0.04f, 0.08f), s.Shield);
                if (w == SkinWeapon.TwinDaggers) Blade(lh, new Vector3(0.1f, 0.75f, 0.65f).normalized, 0.3f, 0.06f, Metal, 0.12f);

                // 오른손 무기 (공격 때 오른팔과 함께 내려친다)
                K.Part = _armR;
                var up = new Vector3(0, 0.85f, 0.5f).normalized;   // 칼끝 방향: 앞 위
                switch (w)
                {
                    case SkinWeapon.Spear:
                    case SkinWeapon.Glaive:
                    case SkinWeapon.Trident:
                        Polearm(rh, w);
                        break;
                    case SkinWeapon.Lance:
                        K.Bar(P(0.3f, 0.95f, -0.7f), P(0.3f, 1.22f, 2.3f), 0.09f, Wood);
                        K.Bar(P(0.3f, 1.22f, 2.3f), P(0.3f, 1.25f, 2.55f), 0.11f, Metal);
                        K.TeamTint = true;   // 깃발
                        K.Tri(P(0.3f, 1.2f, 2.05f), P(0.3f, 1.2f, 1.7f), P(0.3f, 1.42f, 1.88f), TeamWhite);
                        K.TeamTint = false;
                        break;
                    case SkinWeapon.Sword: Blade(rh, up, 0.78f, 0.07f, Metal, 0.24f); break;
                    case SkinWeapon.ShortSword: Blade(rh, up, 0.5f, 0.07f, Metal, 0.18f); break;
                    case SkinWeapon.Saber: Saber(rh, up); break;
                    case SkinWeapon.Dagger:
                    case SkinWeapon.TwinDaggers:
                        Blade(rh, up, 0.32f, 0.06f, Metal, 0.12f); break;
                    case SkinWeapon.BattleAxe: AxeHead(rh, up, 0.8f, 0.3f, Metal); break;
                    case SkinWeapon.Axe: AxeHead(rh, up, 0.6f, 0.2f, DarkMetal); break;
                    case SkinWeapon.Pickaxe:
                        {
                            var top = rh + up * 0.62f;
                            K.Bar(rh - up * 0.12f, top, 0.06f, Wood);
                            var f = Forward(up);
                            K.Bar(top - f * 0.26f, top + f * 0.3f, 0.07f, DarkMetal);
                            break;
                        }
                    case SkinWeapon.WarHammer:
                        {
                            var top = rh + up * 0.82f;
                            K.Bar(rh - up * 0.15f, top, 0.065f, Wood);
                            var f = Forward(up);
                            K.Bar(top - f * 0.12f, top + f * 0.14f, 0.17f, DarkMetal);
                            K.Bar(top - f * 0.12f, top - f * 0.3f, 0.06f, DarkMetal);   // 뒤쪽 뿔
                            break;
                        }
                    case SkinWeapon.Mace:
                        {
                            var top = rh + up * 0.6f;
                            K.Bar(rh - up * 0.1f, top, 0.06f, DarkWood);
                            K.Blob(top + up * 0.06f, 0.12f, DarkMetal, 6, 3);
                            break;
                        }
                    case SkinWeapon.Maul:
                        {
                            var top = rh + up * 1.0f;
                            K.Bar(rh - up * 0.2f, top, 0.07f, Wood);
                            var f = Forward(up);
                            K.Bar(top - f * 0.2f, top + f * 0.2f, 0.24f, DarkWood);
                            break;
                        }
                    case SkinWeapon.Crossbow:
                    case SkinWeapon.Arbalest:
                        Crossbow(rh, w == SkinWeapon.Arbalest);
                        break;
                    default:
                        break;   // 활은 왼손에서 그렸다
                }
                if (bow) Quiver();
            }

            /// <summary>무기 방향(up)에 수직이고 앞쪽을 향하는 방향.</summary>
            private static Vector3 Forward(Vector3 up) => new Vector3(0, -up.z, up.y).normalized;

            private void Polearm(Vector3 rh, SkinWeapon w)
            {
                var a = P(0.28f, 0.6f, -0.35f);
                var tip = P(0.28f, 1.95f, 0.95f);
                var d = (tip - a).normalized;
                K.Bar(a, tip, 0.07f, Wood);
                if (w == SkinWeapon.Spear)
                    K.Bar(tip, tip + d * 0.28f, 0.1f, Metal);
                else if (w == SkinWeapon.Glaive)
                {
                    var f = Forward(d);
                    K.Tri(tip - d * 0.05f, tip + d * 0.5f, tip + f * 0.14f + d * 0.12f, Metal);
                    K.Tri(tip - d * 0.05f, tip + f * 0.14f + d * 0.12f, tip + f * 0.12f - d * 0.02f, Metal);
                    K.Tri(tip - d * 0.05f, tip - f * 0.04f + d * 0.4f, tip + d * 0.5f, DarkMetal);
                }
                else
                {
                    var side = new Vector3(0.16f, 0, 0);
                    K.Bar(tip - side, tip + side, 0.06f, Metal);
                    K.Bar(tip, tip + d * 0.3f, 0.06f, Metal);
                    K.Bar(tip - side, tip - side + d * 0.24f, 0.05f, Metal);
                    K.Bar(tip + side, tip + side + d * 0.24f, 0.05f, Metal);
                }
            }

            /// <summary>손잡이·가로막이·칼날.</summary>
            private void Blade(Vector3 hand, Vector3 up, float length, float width, Color c, float guard)
            {
                K.Bar(hand - up * 0.12f, hand + up * 0.04f, 0.05f, DarkWood);
                K.Bar(hand + up * 0.05f + new Vector3(-guard * 0.5f, 0, 0), hand + up * 0.05f + new Vector3(guard * 0.5f, 0, 0), 0.05f, DarkMetal);
                K.Bar(hand + up * 0.06f, hand + up * (0.06f + length), width, c);
            }

            private void Saber(Vector3 hand, Vector3 up)
            {
                K.Bar(hand - up * 0.12f, hand + up * 0.04f, 0.05f, DarkWood);
                K.Bar(hand + up * 0.05f + new Vector3(-0.1f, 0, 0), hand + up * 0.05f + new Vector3(0.1f, 0, 0), 0.05f, Bronze);
                var back = -Forward(up);
                Vector3 p = hand + up * 0.06f;
                for (int i = 1; i <= 4; i++)
                {
                    float t = i / 4f;
                    var q = hand + up * (0.06f + 0.72f * t) + back * (0.16f * t * t);
                    K.Bar(p, q, 0.07f, Metal);
                    p = q;
                }
            }

            private void AxeHead(Vector3 hand, Vector3 up, float length, float size, Color c)
            {
                var top = hand + up * length;
                K.Bar(hand - up * 0.15f, top + up * 0.04f, 0.06f, Wood);
                var f = Forward(up);
                K.Quad(top - up * 0.02f, top - up * (size * 0.9f), top - up * (size * 1.1f) + f * size, top + up * (size * 0.15f) + f * size, c);
            }

            private void Bow(Vector3 hand, SkinWeapon w)
            {
                float h = w == SkinWeapon.Longbow ? 1.85f : w == SkinWeapon.Recurve ? 0.9f : 1.05f;
                float bulge = w == SkinWeapon.Longbow ? 0.16f : 0.13f;
                Color c = w == SkinWeapon.Recurve ? DarkWood : Wood;
                const int seg = 6;
                Vector3 prev = default, first = default;
                for (int i = 0; i <= seg; i++)
                {
                    float t = i / (float)seg, u = t * 2f - 1f;
                    float z = bulge * (1f - u * u);
                    if (w == SkinWeapon.Recurve && Mathf.Abs(u) > 0.7f) z += (Mathf.Abs(u) - 0.7f) * 0.5f;   // 끝이 앞으로 휨
                    var q = hand + new Vector3(0, u * h * 0.5f, z - bulge * 0.6f);
                    if (i == 0) first = q; else K.Bar(prev, q, 0.06f, c);
                    prev = q;
                }
                K.Bar(first, prev, 0.025f, StringC);   // 시위
            }

            private void Quiver()
            {
                K.Part = 0;
                K.Bar(P(0.1f, HipY + 0.05f, -0.22f), P(0.2f, ShoulderY + 0.12f, -0.26f), 0.12f, LeatherC);
                K.Bar(P(0.2f, ShoulderY + 0.12f, -0.26f), P(0.22f, ShoulderY + 0.24f, -0.27f), 0.08f, new Color(0.9f, 0.88f, 0.8f));   // 화살 깃
            }

            private void Crossbow(Vector3 rh, bool big)
            {
                float span = big ? 0.5f : 0.36f;
                Vector3 back = P(0.04f, 1.17f, 0.05f), front = P(0.04f, 1.2f, big ? 0.9f : 0.82f);
                K.Bar(back, front, 0.08f, Wood);
                var c = big ? DarkMetal : Wood;
                Vector3 l = front + new Vector3(-span, 0, -0.1f), r = front + new Vector3(span, 0, -0.1f);
                K.Bar(l, front, 0.06f, c);
                K.Bar(front, r, 0.06f, c);
                K.Bar(l, back + new Vector3(0, 0.03f, 0.35f), 0.02f, StringC);
                K.Bar(r, back + new Vector3(0, 0.03f, 0.35f), 0.02f, StringC);
                if (big) K.Bar(back - new Vector3(0, 0, 0.05f), back + new Vector3(0, 0, 0.12f), 0.16f, DarkMetal);   // 감개
            }

            private void Shield(Vector3 c, SkinShield shape)
            {
                var n = new Vector3(-0.55f, 0f, 0.83f).normalized;
                var right = Vector3.Cross(Vector3.up, n).normalized;
                Vector2[] pts = shape switch
                {
                    SkinShield.Round => Circle(0.3f, 8),
                    SkinShield.Kite => new[] { new Vector2(-0.24f, 0.3f), new Vector2(0.24f, 0.3f), new Vector2(0.26f, 0.06f), new Vector2(0f, -0.48f), new Vector2(-0.26f, 0.06f) },
                    _ => new[] { new Vector2(-0.23f, 0.34f), new Vector2(0.23f, 0.34f), new Vector2(0.23f, -0.34f), new Vector2(-0.23f, -0.34f) },
                };
                // 뒷면(나무) → 앞면(팀 색)
                Fan(c - n * 0.035f, right, Vector3.up, pts, MeshKit.Lit(Wood, -n), false);
                Fan(c, right, Vector3.up, pts, MeshKit.Lit(TeamWhite, n, 0.72f, 0.4f, 1.1f), true);
                if (shape == SkinShield.Round) K.Blob(c + n * 0.03f, 0.08f, Metal, 5, 2);
                else K.Bar(c + n * 0.01f + Vector3.up * 0.1f - right * 0.24f, c + n * 0.01f + Vector3.up * 0.1f + right * 0.24f, 0.05f, DarkMetal);
            }

            private static Vector2[] Circle(float r, int sides)
            {
                var p = new Vector2[sides];
                for (int i = 0; i < sides; i++)
                {
                    float a = Mathf.PI * 2f * (i + 0.5f) / sides;
                    p[i] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
                }
                return p;
            }

            private void Fan(Vector3 c, Vector3 right, Vector3 up, Vector2[] pts, Color col, bool team)
            {
                K.TeamTint = team;
                for (int i = 0; i < pts.Length; i++)
                {
                    var a = pts[i]; var b = pts[(i + 1) % pts.Length];
                    K.Tri(c, c + right * a.x + up * a.y, c + right * b.x + up * b.y, col);
                }
                K.TeamTint = false;
            }

            // ── 말 ───────────────────────────────────────

            private void Horse(UnitSkin s)
            {
                Color coat = s.Mount switch
                {
                    SkinMount.Black => new Color(0.18f, 0.16f, 0.15f),
                    SkinMount.White => new Color(0.84f, 0.82f, 0.78f),
                    SkinMount.Dun => new Color(0.72f, 0.6f, 0.4f),
                    _ => new Color(0.47f, 0.29f, 0.16f),
                };
                Color mane = s.Mount == SkinMount.White ? new Color(0.6f, 0.58f, 0.55f) : new Color(0.12f, 0.1f, 0.09f);
                bool barding = s.Top is SkinTop.Plate or SkinTop.Surcoat;

                K.Part = 0;
                K.Bar(new Vector3(0, 1.15f, -0.62f), new Vector3(0, 1.2f, 0.58f), 0.3f, coat);          // 몸통
                K.Bar(new Vector3(0, 1.2f, 0.52f), new Vector3(0, 1.72f, 0.88f), 0.17f, coat);           // 목
                K.Bar(new Vector3(0, 1.74f, 0.86f), new Vector3(0, 1.48f, 1.2f), 0.15f, coat);           // 머리
                K.Bar(new Vector3(0, 1.32f, 0.5f), new Vector3(0, 1.84f, 0.84f), 0.06f, mane);          // 갈기
                K.Bar(new Vector3(0, 1.22f, -0.66f), new Vector3(0, 0.72f, -0.86f), 0.07f, mane);       // 꼬리
                if (barding) K.Bar(new Vector3(0, 1.76f, 0.87f), new Vector3(0, 1.5f, 1.21f), 0.17f, Metal);   // 머리 갑옷

                // 다리: 대각 짝으로 흔든다
                for (int i = 0; i < 4; i++)
                {
                    float x = (i % 2 == 0 ? -1 : 1) * 0.12f, z = i < 2 ? 0.48f : -0.5f;
                    bool pairA = (i == 0 || i == 3);
                    K.Part = pairA ? 5 : 6;
                    K.Bar(new Vector3(x, 1.12f, z), new Vector3(x * 1.08f, 0f, z + 0.04f), 0.09f, coat);
                }
                K.Part = 0;

                // 안장 천 (팀 색) 또는 마갑
                K.TeamTint = true;
                float z0 = barding ? -0.66f : -0.28f, z1 = barding ? 0.62f : 0.26f, y1 = barding ? 0.78f : 0.92f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float x0 = 0.16f * side, x1 = (barding ? 0.2f : 0.18f) * side;
                    K.Quad(new Vector3(x0, 1.36f, z0), new Vector3(x0, 1.36f, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0),
                        MeshKit.Lit(new Color(0.85f, 0.85f, 0.85f), new Vector3(side, 0.2f, 0).normalized));
                }
                K.Quad(new Vector3(-0.16f, 1.36f, z0), new Vector3(0.16f, 1.36f, z0), new Vector3(0.16f, 1.36f, z1), new Vector3(-0.16f, 1.36f, z1),
                    MeshKit.Lit(new Color(0.85f, 0.85f, 0.85f), Vector3.up));
                K.TeamTint = false;
            }

            // ── 도형 도우미 ──────────────────────────────

            /// <summary>center 기준 높이 y0 반지름 r0 에서 y1 반지름 r1 까지의 각진 원뿔대 (cap = 윗면 닫기).</summary>
            private void Frustum(Vector3 center, int sides, float r0, float y0, float r1, float y1, Color c, bool cap)
            {
                for (int i = 0; i < sides; i++)
                {
                    float a0 = Mathf.PI * 2f * i / sides, a1 = Mathf.PI * 2f * (i + 1) / sides;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    Vector3 p00 = center + d0 * r0 + Vector3.up * y0, p01 = center + d1 * r0 + Vector3.up * y0;
                    Vector3 p10 = center + d0 * r1 + Vector3.up * y1, p11 = center + d1 * r1 + Vector3.up * y1;
                    var n = ((d0 + d1) * 0.5f + Vector3.up * ((r0 - r1) / Mathf.Max(0.01f, Mathf.Abs(y1 - y0)))).normalized;
                    K.Quad(p00, p01, p11, p10, MeshKit.Lit(c, n));
                    if (cap) K.Tri(center + Vector3.up * y1, p11, p10, MeshKit.Lit(c, Vector3.up));
                }
            }

            private void Cone(Vector3 baseCenter, int sides, float r, float height, Color c)
            {
                var tip = baseCenter + Vector3.up * height;
                for (int i = 0; i < sides; i++)
                {
                    float a0 = Mathf.PI * 2f * i / sides, a1 = Mathf.PI * 2f * (i + 1) / sides;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    var n = ((d0 + d1) * 0.5f + Vector3.up * (r / Mathf.Max(0.01f, height))).normalized;
                    K.Tri(tip, baseCenter + d1 * r, baseCenter + d0 * r, MeshKit.Lit(c, n));
                }
            }
        }
    }
}
