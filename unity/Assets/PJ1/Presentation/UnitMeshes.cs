using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 병종 + 스킨으로 로우폴리 3D 유닛 메시를 만든다 (모델 키 ≈ 1.8, +Z 가 앞, +X 가 오른쪽).
    /// 몸·머리·팔다리·투구는 <see cref="UnitModelData"/> 의 부품(KayKit, CC0)을 스킨 부위대로 골라 붙이고,
    /// 부품에 없는 무기와 모자(동아시아 모양: 상투·두건·삿갓·전립·술 투구·찰갑 투구, 2026-12-25)는 여기서 코드로 만들어 손·머리 뼈에 붙인다.
    /// 망토는 쓰지 않는다: 뒤에서 모든 병종이 같은 덩어리로 보였다. 팀 색은 겉옷·옷자락·방패·투구 술·말 덮개에 둔다.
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
        private static readonly Color Hair = new(0.13f, 0.11f, 0.1f);
        private static readonly Color Skin = new(0.93f, 0.72f, 0.57f);
        private static readonly Color Felt = new(0.2f, 0.17f, 0.16f);      // 전립의 검은 털천
        private static readonly Color DarkCloth = new(0.27f, 0.25f, 0.27f);
        private static readonly Color Bamboo = new(0.66f, 0.52f, 0.3f);
        private static readonly Color Leather = new(0.42f, 0.27f, 0.18f);  // 찰갑 드림의 가죽
        private static readonly Color FarSteel = new(0.8f, 0.82f, 0.85f);
        private static readonly Color BowWood = new(0.86f, 0.66f, 0.36f);
        private static readonly Color ShieldRim = new(0.86f, 0.79f, 0.62f);
        private static readonly Color Linen = new(0.8f, 0.71f, 0.53f);
        private static readonly Color Feather = new(0.93f, 0.9f, 0.82f);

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
            var b = new Builder(UnitModelData.Shared, type.Stats.Mounted, Mathf.Clamp(lod, 0, LodCount - 1), MarkOf(type));
            b.Make(skin);
            return b.ToMesh($"Unit_{type.Key}_{skin.Head}_{skin.Top}_{skin.Bottom}_{skin.Weapon}_{skin.Shield}_{skin.Mount}_L{lod}",
                AttackClip(skin.Weapon), IdleClip(skin.Weapon), MoveClip);
        }

        /// <summary>보급 수레 (짐말 + 두 바퀴 수레). loaded 면 짐 자루까지, 빈 수레는 짐을 뺀다.</summary>
        public static Mesh BuildCart(bool loaded, int lod = 0)
        {
            var b = new Builder(UnitModelData.Shared, true, Mathf.Clamp(lod, 0, LodCount - 1));
            b.MakeCart(loaded);
            return b.ToMesh($"Unit_cart_{(loaded ? "loaded" : "empty")}_L{lod}", "atk_1h_stab", "idle", MoveClip);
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

        /// <summary>siege_roll 한 바퀴에 굴러가는 거리 (m, 바퀴 반지름 0.45 × 2π, siege.py, 화면 크기 배율까지).</summary>
        public const float SiegeRollMeters = 2.83f * UnitRenderer.VisualScale;

        /// <summary>
        /// 이동 동작 묶음. 말 탄 사람 칸은 말 달리기, 서 있는 사람 칸은 사람 달리기다 (bake.py).
        /// 보병도 달리기를 쓴다 (2026-12-26): 키 1.2m 로 보이는 병사가 초속 3.3~5.5m 로 가므로, 걷기로 발을 맞추면 1초에 발을 8~13번 굴러야 한다.
        /// </summary>
        public const string MoveClip = "ride";

        /// <summary>발이 땅에서 미끄러지지 않는 한 주기 거리 (모델 단위). 땅에 닿은 발바닥·발굽이 뒤로 밀리는 빠르기를 잰 값 (UnitSkinTests 가 확인).</summary>
        public const float RunStride = 4.84f, GallopStride = 1.91f;

        /// <summary>말이 1초에 다리를 되풀이하는 최대 횟수. 구운 말 동작은 보폭이 좁아 기병 속도에 다 맞추면 다리가 떨려 보인다 → 조금 미끄러지는 쪽을 고른다.</summary>
        public const float MaxGallopCadence = 3.5f;

        /// <summary>병종의 이동 동작 한 주기에 가는 거리 (m). 누적 이동 거리를 이 길이마다 동작 한 번으로 바꾼다.</summary>
        public static float StrideMeters(UnitType type)
        {
            float exact = (type.Stats.Mounted ? GallopStride : RunStride) * UnitRenderer.VisualScale * BodyScale(type);
            return type.Stats.Mounted ? Mathf.Max(exact, type.Stats.MoveSpeed / MaxGallopCadence) : exact;
        }

        /// <summary>보급 수레를 끄는 말의 한 주기 거리 (m).</summary>
        public const float CartStrideMeters = GallopStride * UnitRenderer.VisualScale;

        /// <summary>
        /// 병종 몸집 배율 (R10 ③): 중장갑은 크고 가벼운 병종·일꾼은 작게 → 기본 줌(유닛 약 11px)에서도 무리의 무게가 읽힌다.
        /// 보이는 크기만 바꾸고 규칙(충돌 반경·사거리)은 그대로다.
        /// </summary>
        public static float BodyScale(UnitType type)
        {
            if (type.Id == UnitCatalog.Worker.Id) return 0.92f * ViewScale;
            return ViewScale * type.Stats.Armor switch { ArmorType.Light => 0.96f, ArmorType.Medium => 1.02f, _ => 1.12f };
        }

        /// <summary>모든 병종을 화면에서 이만큼 크게 그린다 (2026-12-26: 사실적인 비율로 가늘어져 기본 줌에서 작아 보임).</summary>
        public const float ViewScale = 1.2f;

        /// <summary>팀 색 면의 가장 어두운 밝기 (sRGB 배율): 멀리서는 몇 픽셀뿐이라 음영보다 팀 구분이 먼저다.</summary>
        public static float TeamFloor(int lod) => lod switch { 0 => 0.6f, 1 => 0.78f, _ => 0.88f };

        /// <summary>무기 굵기 배율: 사람 비율이 사실에 가까워져(2026-12-25) 가까이서는 가늘게, 멀리 볼수록 굵게 그려 한두 픽셀로 사라지지 않게 (R10 ③).</summary>
        public static float WeaponScale(int lod) => lod switch { 0 => 0.65f, 1 => 0.85f, _ => 1f };

        /// <summary>무기 길이·방패 크기 배율. 굵기보다 덜 줄인다.</summary>
        public static float WeaponLength(int lod) => lod switch { 0 => 0.9f, 1 => 0.93f, _ => 1f };
        public static float ShieldScale(int lod) => lod switch { 0 => 0.85f, 1 => 0.88f, _ => 0.95f };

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

        /// <summary>
        /// 기본 줌(유닛 약 13px)에서 병종을 가려내는 표시 (2026-12-27). 무기·모자만으로는 검·단검·정찰·활·석궁 보병과 창기병이 아닌 기병이 서로 같아 보였다.
        /// 스킨을 어떻게 골라도 붙는다: 정찰 = 등에 진 작은 팀 색 깃발, 단검 = 검은 옷자락, 일꾼 = 삼베 옷자락과 등에 진 빈 지게,
        /// 중갑기병 = 말 얼굴 쇠 가리개와 쇠 두른 긴 덮개, 기마궁수·기병 정찰대 = 짧은 안장 천 (말 몸통이 드러남).
        /// </summary>
        private enum Mark { None, Scout, Dagger, Worker, HeavyHorse, HorseArcher }

        private static Mark MarkOf(UnitType type) => type.Key switch
        {
            "scout" or "scout_cav" => Mark.Scout,
            "dagger" => Mark.Dagger,
            "worker" => Mark.Worker,
            "heavy_cav" => Mark.HeavyHorse,
            "horse_archer" => Mark.HorseArcher,
            _ => Mark.None,
        };

        private sealed class Builder
        {
            private readonly UnitModelData _d;
            private readonly bool _mounted;
            private readonly int _lod;
            private readonly Mark _mark;
            private readonly List<Vector3> _pos = new(), _nrm = new();
            private readonly List<Color32> _col = new();
            private readonly List<Vector4> _bones = new();
            private readonly List<int> _idx = new();

            public Builder(UnitModelData d, bool mounted, int lod, Mark mark = Mark.None)
            {
                _d = d;
                _mounted = mounted;
                _lod = lod;
                _mark = mark;
            }

            public void Make(UnitSkin s)
            {
                Head(s.Head, s.Weapon);
                Top(s.Top);
                Bottom(s.Bottom);
                if (!_mounted) Skirt(s.Top);
                Shoulders(s.Top, s.Weapon);
                Weapon(s.Weapon);
                Shield(s.Shield);
                if (_mark == Mark.Scout) Pennant();
                if (_mark == Mark.Worker) CarryFrame();
                if (_mounted)
                {
                    Add("Horse_" + s.Mount switch { SkinMount.Black => "black", SkinMount.White => "white", SkinMount.Dun => "dun", _ => "bay" });
                    Caparison();
                    if (_mark == Mark.HeavyHorse) HorseArmor();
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

            /// <summary>
            /// 머리와 모자. 위에서 본 윤곽이 모자마다 다르다: 상투(작은 매듭)·두건(뒤로 늘어진 끈)·삿갓(넓은 원뿔)·전립(넓은 둥근 챙)·
            /// 술 투구(뾰족)·찰갑 투구(뒤로 퍼진 드림). 같은 모자도 무기 갈래마다 꾸밈이 다르다 (<see cref="Crest"/>).
            /// </summary>
            private void Head(SkinHead h, SkinWeapon w)
            {
                bool helm = h is SkinHead.Cap or SkinHead.Helm or SkinHead.PlumedHelm;
                Face(beard: h is SkinHead.Helm or SkinHead.PlumedHelm, size: helm ? HelmSize : 1f);
                Begin("head");
                if (helm) _local *= Matrix4x4.Scale(Vector3.one * HelmSize);
                _local *= Matrix4x4.Translate(new Vector3(0, -0.06f, 0));   // 눌러써서 눈가가 챙 그늘에 들게 (만화 같은 큰 눈을 가림)
                if (helm || h == SkinHead.Kettle) _local *= Matrix4x4.Translate(new Vector3(0, 0.05f, 0)) * Matrix4x4.Scale(Vector3.one * 0.87f);   // 투구·전립은 머리에 붙게 작게
                switch (h)
                {
                    case SkinHead.Bare: Topknot(); break;
                    case SkinHead.Headband: ClothWrap(w); break;
                    case SkinHead.Hood: ReedHat(Bamboo, 0.7f); break;
                    case SkinHead.StrawHat: ReedHat(Straw, 0.78f); break;
                    case SkinHead.Kettle: FeltHat(w); break;
                    case SkinHead.Cap: LamellarHelm(w, false); break;
                    default:
                        LamellarHelm(w, true);
                        if (h == SkinHead.PlumedHelm) Feathers(1.02f, 0.62f);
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
                bool sleeve = Simple && (teamMetal || tabard);   // 멀리서는 갑옷 소매도 팀 색 (은빛 팔이 팀 구분을 가림)
                Add(who + "_ArmLeft", metal, sleeve);
                Add(who + "_ArmRight", metal, sleeve);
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
                if (Simple && FarWeapon(w)) return;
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
                    case SkinWeapon.Longbow: Held("bow_withString", false, 1.75f); Add("Ranger_Quiver"); break;
                    case SkinWeapon.Crossbow: Held("crossbow_1handed", true); Add("Ranger_Quiver"); break;
                    case SkinWeapon.Arbalest: Held("crossbow_2handed", true); Add("Ranger_Quiver"); break;
                    default: ProcWeapon(w); break;
                }
            }

            /// <summary>
            /// 먼 모델의 칼·활·쇠뇌·둔기 (2026-12-27): 부품 모델은 날 두께가 한 픽셀도 안 돼 기본 줌에서 사라진다 → 넓은 면 몇 개로 굵게, 바탕 풀밭보다 밝게.
            /// 창·도끼처럼 이미 잘 읽히는 무기는 false (원래 모양).
            /// </summary>
            private bool FarWeapon(SkinWeapon w)
            {
                switch (w)
                {
                    case SkinWeapon.Sword: FarBlade(1.15f, 0.2f, true); return true;
                    case SkinWeapon.ShortSword: FarBlade(0.95f, 0.17f, true); return true;
                    case SkinWeapon.Dagger: FarBlade(0.7f, 0.17f, true); return true;
                    case SkinWeapon.TwinDaggers: FarBlade(0.7f, 0.17f, true); FarBlade(0.7f, 0.17f, false); return true;
                    case SkinWeapon.Bow: FarBow(0.7f); return true;
                    case SkinWeapon.Recurve: FarBow(0.64f); return true;
                    case SkinWeapon.Longbow: FarBow(1.5f); return true;
                    case SkinWeapon.Crossbow: FarCrossbow(0.5f); return true;
                    case SkinWeapon.Arbalest: FarCrossbow(0.58f); return true;
                    case SkinWeapon.WarHammer: FarHammer(1.15f, 0.34f, 0.34f); return true;
                    case SkinWeapon.Mace: FarHammer(0.85f, 0.17f, 0.32f); return true;
                    case SkinWeapon.Maul: FarHammer(1.3f, 0.34f, 0.4f); return true;
                    default: return false;
                }
            }

            /// <summary>엇갈린 두 면의 날: 어느 쪽에서 봐도 폭이 있다.</summary>
            private void FarBlade(float len, float w, bool right)
            {
                Begin(right ? "handslot.r" : "handslot.l");
                Bar(new Vector3(-w, 0.05f, 0), new Vector3(w, 0.05f, 0), 0.1f, Bronze);
                Vector3 tip = new(0, len, 0);
                Vector3 x = new(w * 0.5f, 0, 0), z = new(0, 0, w * 0.5f), b = new(0, 0.05f, 0), m = new(0, len * 0.8f, 0);
                Quad(b - x, m - x, m + x, b + x, FarSteel); Tri(m - x, tip, m + x, FarSteel, false);
                Quad(b - z, m - z, m + z, b + z, FarSteel); Tri(m - z, tip, m + z, FarSteel, false);
            }

            /// <summary>활: 앞(+X 의 반대)으로 휜 활채를 네 토막으로. 시위는 그리지 않는다 (한 픽셀보다 가늘다).</summary>
            private void FarBow(float half)
            {
                Begin("handslot.l");
                Vector3 P(float k) => new(-0.06f + 0.42f * k * k * Mathf.Min(half, 1.1f), 0, k * half);
                float[] at = { -1f, -0.55f, 0f, 0.55f, 1f };
                for (int i = 0; i + 1 < at.Length; i++) Bar(P(at[i]), P(at[i + 1]), 0.12f, BowWood);
                Add("Ranger_Quiver");
            }

            /// <summary>쇠뇌: 손에 든 틀과 앞쪽의 넓은 활채 (T 자).</summary>
            private void FarCrossbow(float half)
            {
                Begin("handslot.r");
                Bar(new Vector3(0, 0, -0.2f), new Vector3(0, 0, 0.75f), 0.13f, DarkWood);
                Bar(new Vector3(-half, 0, 0.42f), new Vector3(0, 0, 0.66f), 0.13f, FarSteel);
                Bar(new Vector3(0, 0, 0.66f), new Vector3(half, 0, 0.42f), 0.13f, FarSteel);
                Add("Ranger_Quiver");
            }

            /// <summary>둔기: 굵은 자루와 큰 쇠뭉치 (half = 뭉치 반폭, t = 굵기).</summary>
            private void FarHammer(float len, float half, float t)
            {
                Begin("handslot.r");
                Bar(new Vector3(0, -0.25f, 0), new Vector3(0, len, 0), 0.1f, Wood);
                Bar(new Vector3(-half, len, 0), new Vector3(half, len, 0), t, Metal);   // 밝은 쇠 (어두우면 멀리서 손에 묻힌다, 가독성 안 B)
                float s = t * 0.5f;
                for (int side = -1; side <= 1; side += 2)   // 때리는 면은 더 밝게
                    Quad(new Vector3(half * side, len - s, -s), new Vector3(half * side, len + s, -s), new Vector3(half * side, len + s, s), new Vector3(half * side, len - s, s), FarSteel);
            }

            /// <summary>먼 모델의 방패: 밝은 넓은 테 + 팀 색 가운데. 윤곽(둥근·연·네모)은 스킨대로. 방패 든 병종을 옷 색과 떼어 보이게 한다.</summary>
            private void FarShield(SkinShield s)
            {
                Begin("handslot.l");
                Vector2[] o = s switch
                {
                    SkinShield.Round => new[] { new Vector2(0.43f, 0), new Vector2(0.3f, 0.3f), new Vector2(0, 0.43f), new Vector2(-0.3f, 0.3f), new Vector2(-0.43f, 0), new Vector2(-0.3f, -0.3f), new Vector2(0, -0.43f), new Vector2(0.3f, -0.3f) },
                    SkinShield.Kite => new[] { new Vector2(0.38f, 0.32f), new Vector2(0, 0.44f), new Vector2(-0.38f, 0.32f), new Vector2(-0.3f, -0.1f), new Vector2(0, -0.58f), new Vector2(0.3f, -0.1f) },
                    _ => new[] { new Vector2(0.36f, 0.5f), new Vector2(-0.36f, 0.5f), new Vector2(-0.36f, -0.5f), new Vector2(0.36f, -0.5f) },
                };
                for (int i = 0; i < o.Length; i++)
                {
                    Vector3 a = new(o[i].x, o[i].y, 0.03f), b = new(o[(i + 1) % o.Length].x, o[(i + 1) % o.Length].y, 0.03f);
                    Vector3 c = new(b.x * 0.62f, b.y * 0.62f, 0.09f), d = new(a.x * 0.62f, a.y * 0.62f, 0.09f);
                    Quad(a, b, c, d, ShieldRim);
                    Tri(d, c, new Vector3(0, 0, 0.13f), Color.white, true);
                }
            }

            /// <summary>정찰병 등에 진 작은 깃발: 장대 + 팀 색 제비꼬리 깃. 깃이 앞뒤로 놓여 옆에서 넓게 보이고, 가로 천 하나를 더해 앞뒤에서도 보인다.
            /// 깃 길이는 사용자 결정(2026-12-28 "더 작게")으로 처음의 약 2/3 (넓이는 절반 아래).</summary>
            private void Pennant()
            {
                _local = Matrix4x4.identity;
                _localBone = HumanBone(_d.Bone("chest"));
                float t = _lod == 0 ? 0.03f : _lod == 1 ? 0.04f : 0.06f;
                Vector3 foot = new(0.1f, 0.75f, -0.3f), top = new(0.1f, 2.16f, -0.39f);
                Bar(foot, top, t, Wood);
                const float Size = 0.66f;
                Vector3 P(float down, float back) => new(0.1f, 2.14f - down * Size, -0.39f - back * Size);
                Vector3 S(float down, float side) => new(0.1f + side * Size, 2.14f - down * Size, -0.39f);
                Quad(P(0, 0), P(0.5f, 0), P(0.4f, 0.4f), P(0.1f, 0.4f), Color.white, true);
                Tri(P(0.1f, 0.4f), P(0.25f, 0.4f), P(0.04f, 0.72f), Color.white, true);
                Tri(P(0.25f, 0.4f), P(0.4f, 0.4f), P(0.46f, 0.72f), Color.white, true);
                Quad(S(0, -0.02f), S(0.46f, -0.02f), S(0.46f, 0.38f), S(0, 0.38f), new Color(0.9f, 0.9f, 0.9f), true);
            }

            /// <summary>일꾼 등의 빈 지게: 위로 모이는 다리 둘과 짐 받치는 가지 둘.</summary>
            private void CarryFrame()
            {
                _local = Matrix4x4.identity;
                _localBone = HumanBone(_d.Bone("chest"));
                float t = _lod == 0 ? 0.05f : _lod == 1 ? 0.065f : 0.09f;
                var wood = Simple ? BowWood : Wood;
                for (int side = -1; side <= 1; side += 2)
                {
                    Bar(new Vector3(0.24f * side, 0.42f, -0.36f), new Vector3(0.13f * side, 1.4f, -0.32f), t, wood);
                    Bar(new Vector3(0.2f * side, 0.7f, -0.34f), new Vector3(0.2f * side, 0.86f, -0.66f), t, wood);
                }
                Bar(new Vector3(-0.17f, 1.12f, -0.33f), new Vector3(0.17f, 1.12f, -0.33f), t, wood);
            }

            /// <summary>중갑기병의 말 얼굴 쇠 가리개와 가슴 갑옷.</summary>
            private void HorseArmor()
            {
                int horse = 2 * _d.HumanBoneCount;
                _local = Matrix4x4.identity;
                _localBone = horse + System.Array.IndexOf(_d.HorseBones, "Head");
                var steel = Simple ? FarSteel : Metal * 0.9f;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 a = new(0, 1.5f, 0.82f), b = new(0, 1.16f, 1.17f), c = new(0.13f * side, 1.1f, 1.06f), d = new(0.17f * side, 1.38f, 0.8f);
                    if (side > 0) Quad(a, b, c, d, steel); else Quad(d, c, b, a, steel);
                }
                Tri(new Vector3(-0.05f, 1.46f, 0.88f), new Vector3(0, 1.72f, 0.86f), new Vector3(0.05f, 1.46f, 0.88f), Color.white, true);   // 이마 술
                _localBone = horse + System.Array.IndexOf(_d.HorseBones, "Torso3");
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 a = new(0, 1.06f, 0.66f), b = new(0, 0.66f, 0.62f), c = new(0.34f * side, 0.64f, 0.34f), d = new(0.31f * side, 1.08f, 0.3f);
                    if (side > 0) Quad(a, b, c, d, steel * 0.9f); else Quad(d, c, b, a, steel * 0.9f);
                }
            }

            private void Shield(SkinShield s)
            {
                if (s == SkinShield.None) return;
                if (Simple) { FarShield(s); return; }
                Held(s switch { SkinShield.Round => "shield_round_color", SkinShield.Kite => "shield_badge_color", _ => "shield_square_color" }, false, teamFace: true);
            }

            // ── 부품 붙이기 ───────────────────────────

            private int HumanBone(int b) => _mounted ? b + _d.MountedOffset : b;

            /// <summary>사람·말 부품을 그대로. metal 이 있으면 채도 낮은 회색(금속) 칸을 그 색으로 바꾸고, teamMetal 이면 팀 색으로.</summary>
            private void Add(string name, Color? metal = null, bool teamMetal = false, bool tabard = false, int lod = -1, System.Func<Color32, Color32> tint = null)
            {
                if (!_d.Parts.TryGetValue(name, out var part)) return;   // 없는 부품은 건너뛴다
                var l = part.Lods[Mathf.Min(lod >= 0 ? lod : _lod, part.Lods.Length - 1)];
                int baseV = _pos.Count;
                for (int v = 0; v < l.Positions.Length; v++)
                {
                    var c = tint != null ? tint(l.Colors[v]) : l.Colors[v];
                    var p = l.Positions[v];
                    if ((metal.HasValue || teamMetal || tabard) && c.a < 128 && IsMetal(c))
                    {
                        float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f;
                        if (teamMetal) c = TeamShade(lum);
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
                if (tabard)   // 갑옷의 두꺼운 목깃은 낮고 좁게: 머리가 커 보이지 않게
                    for (int k = baseV; k < _pos.Count; k++)
                    {
                        var p = _pos[k];
                        if (p.y <= CollarY) continue;
                        float s = Mathf.Lerp(1f, 0.72f, (p.y - CollarY) / 0.1f);
                        _pos[k] = new Vector3(p.x * s, CollarY + (p.y - CollarY) * 0.45f, p.z * s);
                    }
                if (!tabard) { foreach (int i in l.Indices) _idx.Add(baseV + i); return; }
                // 겉옷: 면 단위로 팀 색을 정하고 그 면의 정점을 따로 둔다 (정점을 나눠 쓰면 팀 색과 쇠 색이 번져 보인다)
                var own = new Dictionary<int, int>();
                for (int k = 0; k < l.Indices.Length; k += 3)
                {
                    int metals = 0;
                    float mid = 0f;
                    for (int j = 0; j < 3; j++)
                    {
                        int v = l.Indices[k + j];
                        if (l.Colors[v].a < 128 && IsMetal(l.Colors[v])) metals++;
                        mid += l.Positions[v].y / 3f;
                    }
                    bool team = metals >= 2 && mid >= TabardMinY && mid <= TabardMaxY;
                    for (int j = 0; j < 3; j++)
                    {
                        int v = l.Indices[k + j], at = baseV + v;
                        if (team && !own.TryGetValue(v, out at))
                        {
                            own[v] = at = _pos.Count;
                            var c = l.Colors[v];
                            _pos.Add(_pos[baseV + v]); _nrm.Add(_nrm[baseV + v]); _bones.Add(_bones[baseV + v]);
                            _col.Add(TeamShade(Mathf.Max(0.5f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f)));
                        }
                        _idx.Add(at);
                    }
                }
            }

            private const float CollarY = 0.89f;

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
                bool light = _mark is Mark.Scout or Mark.HorseArcher, heavy = _mark == Mark.HeavyHorse;
                if (light) { z = new[] { -0.4f, -0.2f, 0f, 0.16f }; hem = new[] { 0.86f, 0.84f, 0.84f, 0.88f }; }   // 말의 엉덩이·가슴이 드러난다
                if (heavy) { z = new[] { -0.68f, -0.32f, -0.02f, 0.32f }; hem = new[] { 0.6f, 0.52f, 0.54f, 0.52f }; }
                float band = heavy ? 0.2f : light ? 0.04f : 0.06f;
                var edge = heavy ? (Simple ? FarSteel * 0.88f : Metal * 0.8f) : new Color(0.9f, 0.82f, 0.62f);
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
                                3 => new Vector3(w * 1.08f, hem[row] + band, z[row]),
                                _ => new Vector3(w * 1.11f, hem[row], z[row]),
                            };
                        }
                        for (int k = 0; k < 4; k++)
                        {
                            bool trim = k == 3;
                            var col = trim ? edge : cloth;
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
                float k = WeaponScale(_lod), len = WeaponLength(_lod), sh = ShieldScale(_lod);
                // 칼·도끼는 길이가 Y. 활(길이 Z, 휨 X)과 쇠뇌(길이 Z, 활채 X)는 두께(Y)만 가늘게 한다
                var size = teamFace ? new Vector3(sh, sh, sh) : name.Contains("bow") ? new Vector3(len, k, len) : new Vector3(k, len, k);
                var m = _d.HumanBind[bone] * Matrix4x4.Scale(size * scale);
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
                float thick = WeaponScale(_lod);
                _local *= Matrix4x4.Scale(new Vector3(thick, WeaponLength(_lod), thick));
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
                        // 멀리서는 날을 좁고 어둡게: 넓고 밝으면 병사 옆에 흰 "m" 조각이 떠 있는 것처럼 보인다
                        float gap = _lod == 0 ? 0.2f : 0.13f, prong = _lod == 0 ? 0.06f : 0.045f;
                        var steel = _lod == 0 ? Metal : Metal * 0.72f;
                        Bar(new Vector3(-gap, 1.6f, 0), new Vector3(gap, 1.6f, 0), prong + 0.01f, steel);
                        for (int i = -1; i <= 1; i++) Bar(new Vector3(gap * i, 1.58f, 0), new Vector3(gap * i, 1.95f, 0), prong, steel);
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
                        Bar(new Vector3(-0.18f, 1.0f, 0), new Vector3(0.12f, 1.0f, 0), 0.2f, Metal);   // 밝은 쇠 머리 (가독성 안 B)
                        Bar(new Vector3(0.12f, 1.0f, 0), new Vector3(0.3f, 0.95f, 0), 0.07f, DarkMetal);
                        break;
                    case SkinWeapon.Mace:
                        Bar(new Vector3(0, -0.2f, 0), new Vector3(0, 0.8f, 0), 0.08f, DarkWood);
                        Frustum(new Vector3(0, 0.75f, 0), 8, 0.1f, 0f, 0.17f, 0.12f, DarkMetal, false);
                        Frustum(new Vector3(0, 0.87f, 0), 8, 0.17f, 0f, 0.08f, 0.14f, DarkMetal, true);
                        break;
                    case SkinWeapon.Maul:
                        Bar(new Vector3(0, -0.4f, 0), new Vector3(0, 1.3f, 0), 0.09f, Wood);
                        Bar(new Vector3(-0.3f, 1.25f, 0), new Vector3(0.3f, 1.25f, 0), 0.32f, Wood);   // 나무 머리를 밝게 (가독성 안 B)
                        for (int side = -1; side <= 1; side += 2)   // 양끝 쇠 테: 멀리서도 쇠 빛이 보이게
                            Bar(new Vector3(0.22f * side, 1.25f, 0), new Vector3(0.31f * side, 1.25f, 0), 0.35f, Metal);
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

            // ── 머리·모자·옷자락 (머리 뼈 로컬: 원점은 목, 정수리 약 +0.75, 반지름 약 0.36, 눈 높이 0.26, 이마 0.45, 앞은 +Z) ──

            /// <summary>둘레 칸 수 (가까이·중간·멀리).</summary>
            private int Round(int near, int mid, int far) => _lod == 0 ? near : _lod == 1 ? mid : far;

            /// <summary>축 +Y 둘레의 띠: from~to 도 (90 = 앞), 아래 (r0, y0) 에서 위 (r1, y1) 로. r1 이 0 이면 뾰족하게 닫는다.</summary>
            private void Band(int seg, float r0, float y0, float r1, float y1, Color col, bool team = false, float from = 0f, float to = 360f)
            {
                for (int i = 0; i < seg; i++)
                {
                    float a0 = Mathf.Lerp(from, to, i / (float)seg) * Mathf.Deg2Rad, a1 = Mathf.Lerp(from, to, (i + 1f) / seg) * Mathf.Deg2Rad;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    var up0 = Vector3.up * y0; var up1 = Vector3.up * y1;
                    if (r1 <= 0f) Tri(d0 * r0 + up0, up1, d1 * r0 + up0, col, team);
                    else if (r0 <= 0f) Tri(up0, d0 * r1 + up1, d1 * r1 + up1, col, team);
                    else Quad(d0 * r0 + up0, d0 * r1 + up1, d1 * r1 + up1, d1 * r0 + up0, col, team);
                }
            }

            /// <summary>투구 쓴 머리의 크기 (머리와 투구를 함께, 사용자 지시 2026-12-26 "투구 조금 더 줄여줘").</summary>
            private const float HelmSize = 0.9f;

            /// <summary>얼굴: 모자가 정수리를 가리는 KayKit 맨얼굴. 수염은 검게 하거나 살빛으로 지운다. 멀리서는 살빛 기둥만.</summary>
            private void Face(bool beard, float size)
            {
                if (Simple)
                {
                    Begin("head");
                    Band(4, 0.3f * size, -0.02f, 0.34f * size, 0.46f * size, Skin);
                    return;
                }
                Color32 hair = Hair, skin = Skin;
                hair.a = skin.a = 0;
                int first = _pos.Count;
                Add("Barbarian_Head", lod: _lod == 0 ? 0 : 2, tint: c =>
                {
                    int mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                    return mx > 90 && mx - mn < 35 ? beard ? hair : skin : c;   // 회색 = 수염
                });
                // 모자에 가려지는 정수리와 귀를 안으로 눌러 작은 투구 밖으로 삐져나오지 않게
                float neck = _d.HumanBind[_d.Bone("head")].m13;
                for (int k = first; k < _pos.Count; k++)
                {
                    var p = _pos[k];
                    float y = p.y - neck, over = Mathf.Clamp01((y - 0.3f) / 0.12f), pinch = Mathf.Lerp(1f, 0.84f, over);
                    p.x = Mathf.Clamp(p.x, -0.36f, 0.36f) * pinch;
                    p.z *= pinch;
                    if (y > 0.36f) p.y = neck + 0.36f + (y - 0.36f) * 0.75f;
                    _pos[k] = new Vector3(p.x * size, neck + (p.y - neck) * size, p.z * size);
                }
            }

            /// <summary>상투: 검은 머리 + 이마의 팀 색 망건 + 정수리 매듭.</summary>
            private void Topknot()
            {
                int n = Round(10, 8, 5);
                Band(n, 0.41f, 0.4f, 0.43f, 0.52f, Color.white, true);
                Band(n, 0.43f, 0.52f, 0.31f, 0.76f, Hair);
                Band(n, 0.31f, 0.76f, 0f, 0.86f, Hair);
                Band(Round(6, 5, 4), 0.07f, 0.74f, 0.13f, 0.9f, Hair);
                Band(Round(6, 5, 4), 0.13f, 0.9f, 0f, 1.0f, Hair);
            }

            /// <summary>두건: 머리를 감싼 천과 뒤로 묶어 늘어뜨린 끈. 활 쏘는 병종은 팀 색 천에 깃, 나머지는 검은 천에 팀 색 띠.</summary>
            private void ClothWrap(SkinWeapon w)
            {
                bool archer = Ranged(w);
                int n = Round(10, 8, 5);
                Band(n, 0.4f, 0.38f, 0.41f, 0.54f, archer ? DarkCloth : Color.white, !archer);
                Band(n, 0.41f, 0.54f, 0.31f, 0.8f, archer ? new Color(0.88f, 0.88f, 0.88f) : DarkCloth, archer);
                Band(n, 0.31f, 0.8f, 0f, 0.9f, archer ? new Color(0.88f, 0.88f, 0.88f) : DarkCloth, archer);
                if (w == SkinWeapon.Longbow) Band(n, 0.62f, 0.43f, 0.4f, 0.5f, DarkCloth);   // 장궁: 챙을 둘러 궁병과 가려낸다
                if (archer) Feathers(0.66f, w == SkinWeapon.Longbow ? 0.6f : 0.42f);
                else Tails();
            }

            /// <summary>뒤통수에서 늘어진 끈 두 가닥 (팀 색).</summary>
            private void Tails()
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 a = new(0.02f * side, 0.5f, -0.4f), b = new(0.17f * side, 0.52f, -0.4f), c = new(0.3f * side, 0.12f, -0.68f), d = new(0.12f * side, 0.08f, -0.7f);
                    if (side > 0) Quad(a, b, c, d, Color.white, true); else Quad(b, a, d, c, Color.white, true);
                }
            }

            /// <summary>삿갓: 넓은 원뿔 + 팀 색 띠.</summary>
            private void ReedHat(Color reed, float r)
            {
                int n = Round(12, 9, 6);
                Band(n, r, 0.4f, r * 0.55f, 0.65f, reed);
                Band(n, r * 0.55f, 0.65f, r * 0.4f, 0.74f, Color.white, true);
                Band(n, r * 0.4f, 0.74f, 0f, 0.95f, reed * 0.86f);
            }

            /// <summary>전립: 검은 털천의 둥근 모자와 넓은 챙 + 팀 색 띠.</summary>
            private void FeltHat(SkinWeapon w)
            {
                int n = Round(12, 9, 6);
                Band(n, 0.68f, 0.46f, 0.4f, 0.52f, Felt);
                Band(n, 0.41f, 0.51f, 0.39f, 0.64f, Color.white, true);
                Band(n, 0.39f, 0.64f, 0.26f, 0.86f, Felt);
                Band(n, 0.26f, 0.86f, 0f, 0.92f, Felt);
                Crest(w, 0.9f);
            }

            /// <summary>
            /// 투구: 위로 뾰족한 쇠 투구 + 이마 테 + 옆과 뒤를 덮는 찰갑 드림 (얼굴 쪽은 트임).
            /// heavy = 중장갑: 드림이 어깨까지 넓게 퍼지고 이마에 챙이 있다.
            /// </summary>
            private void LamellarHelm(SkinWeapon w, bool heavy)
            {
                int n = Round(10, 8, 5);
                var bowl = heavy ? DarkMetal : Metal * 0.86f;
                Band(n, 0.43f, 0.42f, 0.42f, 0.52f, heavy ? Bronze : Color.white, !heavy);
                Band(n, 0.42f, 0.52f, 0.27f, 0.82f, bowl);
                Band(n, 0.27f, 0.82f, 0f, 1.04f, bowl);
                float flare = heavy ? 0.66f : 0.5f;
                Band(Round(8, 6, 3), flare, heavy ? 0.02f : 0.08f, 0.42f, 0.46f, Simple ? Color.white : Leather, Simple, 140f, 400f);   // 멀리서는 드림도 팀 색
                if (!Simple) Band(Round(8, 6, 3), flare + 0.02f, heavy ? -0.04f : 0.02f, flare, heavy ? 0.05f : 0.11f, heavy ? Color.white : Bronze, heavy, 140f, 400f);   // 드림 밑단
                if (heavy && !Simple) Band(4, 0.6f, 0.44f, 0.42f, 0.5f, Bronze, false, 45f, 135f);   // 챙
                Crest(w, 1.0f);
            }

            private static bool Ranged(SkinWeapon w) => w is SkinWeapon.Bow or SkinWeapon.Recurve or SkinWeapon.Longbow or SkinWeapon.Crossbow or SkinWeapon.Arbalest;
            private static bool Blunt(SkinWeapon w) => w is SkinWeapon.WarHammer or SkinWeapon.Mace or SkinWeapon.Maul;
            private static bool Pole(SkinWeapon w) => w is SkinWeapon.Spear or SkinWeapon.Glaive or SkinWeapon.Trident or SkinWeapon.Lance;

            /// <summary>정수리 꾸밈 (무기 갈래): 창 = 높이 솟아 뒤로 넘어가는 긴 술, 둔기 = 양옆으로 벌어진 쇠 장식, 활·쇠뇌 = 깃 두 개, 칼 = 둥근 술.</summary>
            private void Crest(SkinWeapon w, float y)
            {
                if (Simple && !Ranged(w) && !Blunt(w))   // 멀리서는 뾰족한 술 하나로: 창은 높게, 칼은 낮고 굵게
                    Band(4, Pole(w) ? 0.11f : 0.17f, y - 0.06f, 0f, y + (Pole(w) ? 0.44f : 0.2f), Color.white, true);
                else if (Pole(w))
                {
                    Bar(new Vector3(0, y - 0.05f, 0), new Vector3(0, y + 0.34f, -0.04f), 0.12f, Color.white, true);
                    Bar(new Vector3(0, y + 0.3f, -0.02f), new Vector3(0, y + 0.08f, -0.42f), 0.14f, Color.white, true);
                }
                else if (Blunt(w))
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 a = new(0.12f * side, y - 0.18f, 0.06f), b = new(0.16f * side, y - 0.2f, -0.08f), tip = new(0.52f * side, y + 0.24f, 0f);
                        Tri(a, b, tip, Bronze, false); Tri(b, a, tip, Bronze, false);
                    }
                    if (!Simple) Band(5, 0.1f, y - 0.06f, 0f, y + 0.16f, Color.white, true);
                }
                else if (Ranged(w)) Feathers(y - 0.18f, 0.5f);
                else
                {
                    int n = Round(6, 5, 5);
                    Band(n, 0.05f, y - 0.06f, 0.17f, y + 0.06f, Color.white, true);
                    Band(n, 0.17f, y + 0.06f, 0f, y + 0.22f, Color.white, true);
                }
            }

            /// <summary>뒤로 비스듬히 벌어진 깃 두 개 (양면).</summary>
            private void Feathers(float y, float len)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 a = new(0.1f * side, y, -0.06f), tip = new((0.12f + len * 0.45f) * side, y + len * 0.8f, -0.1f - len * 0.6f);
                    var wide = new Vector3(0.07f, 0.02f, 0.08f);
                    Tri(a - wide, a + wide, tip, Feather, false);
                    Tri(a + wide, a - wide, tip, Feather, false);
                }
            }

            /// <summary>허리 아래 옷자락 (걷는 병종만): 가벼운 옷은 팀 색 포 자락, 갑옷은 찰갑 치마에 팀 색 밑단. 엉덩이 뼈에 붙는다.</summary>
            private void Skirt(SkinTop t)
            {
                _local = Matrix4x4.identity;
                _localBone = HumanBone(_d.Bone("hips"));
                int n = Round(9, 8, 4);
                if (_mark is Mark.Dagger or Mark.Worker)
                {
                    Band(n, 0.35f, _mark == Mark.Dagger ? 0.24f : 0.16f, 0.295f, 0.45f, _mark == Mark.Dagger ? DarkCloth : Linen);
                    // 단검병: 어두운 옷자락 아래에 팀 색 밑단 띠 (멀리서도 팀이 보이게, 가독성 안 A)
                    if (_mark == Mark.Dagger) Band(n, 0.365f, 0.2f, 0.352f, 0.265f, Color.white, true);
                    return;
                }
                if (t is SkinTop.Tunic or SkinTop.Leather or SkinTop.Cloak)
                {
                    Band(n, 0.345f, 0.2f, 0.29f, 0.45f, new Color(0.62f, 0.62f, 0.62f), true);
                    return;
                }
                var plate = t == SkinTop.Scale ? Bronze * 0.8f : t == SkinTop.Chain ? DarkMetal : Leather;
                if (Simple) { Band(n, 0.365f, 0.18f, 0.31f, 0.45f, Color.white, true); return; }   // 멀리서는 치마 전체를 팀 색으로
                Band(n, 0.35f, 0.245f, 0.31f, 0.45f, plate);
                Band(n, 0.365f, 0.18f, 0.35f, 0.245f, Color.white, true);
            }

            /// <summary>어깨 덮개 (갑옷 입은 칼·둔기 병종과 중장갑): 위에서 볼 때 어깨가 넓어 보인다. 자세는 팔을 벌린 바인드 자세 기준.</summary>
            private void Shoulders(SkinTop t, SkinWeapon w)
            {
                bool heavy = t is SkinTop.Plate or SkinTop.Surcoat;
                if (Simple) { FarShoulders(heavy); return; }
                if (!heavy && (t is not (SkinTop.Chain or SkinTop.Scale) || Pole(w) || Ranged(w))) return;
                float x1 = heavy ? 0.37f : Blunt(w) ? 0.36f : 0.34f, z = heavy ? 0.14f : 0.12f, x0 = 0.19f;
                var col = heavy ? Bronze : Blunt(w) ? Leather : DarkMetal;
                _local = Matrix4x4.identity;
                for (int side = -1; side <= 1; side += 2)
                {
                    int bone = _d.Bone("upperarm.r");
                    if (_d.HumanBind[bone].m03 * side < 0f) bone = _d.Bone("upperarm.l");   // 이 쪽(±X)에 있는 팔
                    _localBone = HumanBone(bone);
                    Vector3 P(float x, float y, float zz) => new(x * side, y, zz);
                    void Face4(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color k, bool team) { if (side > 0) Quad(a, b, c, d, k, team); else Quad(d, c, b, a, k, team); }
                    Face4(P(x0, 1.01f, -z), P(x0, 1.01f, z), P(x1, 0.98f, z), P(x1, 0.98f, -z), col, false);
                    Face4(P(x0, 1.01f, z), P(x0, 0.86f, z + 0.02f), P(x1, 0.83f, z + 0.02f), P(x1, 0.98f, z), col, false);
                    Face4(P(x1, 0.98f, -z), P(x1, 0.83f, -z - 0.02f), P(x0, 0.86f, -z - 0.02f), P(x0, 1.01f, -z), col, false);
                    Face4(P(x1, 0.98f, z), P(x1 + 0.03f, 0.92f, z), P(x1 + 0.03f, 0.92f, -z), P(x1, 0.98f, -z), Color.white, true);   // 팀 색 끝단
                }
            }

            /// <summary>먼 모델의 어깨: 내려다볼 때 가장 잘 보이는 어깨 윗면을 병종과 상관없이 팀 색으로 (한쪽에 네모 하나). 말 탄 병종은 말 덮개가 넓어 중장갑만.</summary>
            private void FarShoulders(bool heavy)
            {
                if (_mounted && !heavy) return;
                float x0 = 0.12f, x1 = heavy ? 0.37f : 0.32f, z = heavy ? 0.15f : 0.13f;
                _local = Matrix4x4.identity;
                for (int side = -1; side <= 1; side += 2)
                {
                    int bone = _d.Bone("upperarm.r");
                    if (_d.HumanBind[bone].m03 * side < 0f) bone = _d.Bone("upperarm.l");
                    _localBone = HumanBone(bone);
                    Vector3 a = new(x0 * side, 1.02f, -z), b = new(x0 * side, 1.02f, z), c = new(x1 * side, 0.99f, z), d = new(x1 * side, 0.99f, -z);
                    if (side > 0) Quad(a, b, c, d, Color.white, true); else Quad(d, c, b, a, Color.white, true);
                }
            }

            public Mesh ToMesh(string name, string attack, string idle, string move)
            {
                var a = _d.Clips[attack]; var i = _d.Clips[idle]; var m = _d.Clips[move];
                var clip = new Vector4(a.Start, a.Frames, i.Start, i.Frames);
                var mv = new Vector4(m.Start, m.Frames, 0, 0);
                var clips = new List<Vector4>(_pos.Count);
                var moves = new List<Vector4>(_pos.Count);
                for (int k = 0; k < _pos.Count; k++) { clips.Add(clip); moves.Add(mv); }
                byte floor = (byte)(TeamFloor(_lod) * 255f);
                for (int k = 0; k < _col.Count; k++)
                {
                    var c = _col[k];
                    if (c.a < 128) continue;
                    byte most = System.Math.Max(c.r, System.Math.Max(c.g, c.b));
                    if (most < floor) _col[k] = new Color32(floor, floor, floor, 255);
                }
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
