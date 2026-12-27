using System;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>병종 스킨: 선택지·메시 만들기·저장 형식·팀별 스킨.</summary>
    public class UnitSkinTests
    {
        [Test]
        public void 모든_병종에_선택지가_있고_기본값은_고를_수_있는_값()
        {
            Assert.AreEqual(UnitCatalog.All.Count, UnitSkinCatalog.ByType.Length);
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                var o = UnitSkinCatalog.ByType[i];
                Assert.IsTrue(o.Heads.Length > 0 && o.Tops.Length > 0 && o.Bottoms.Length > 0 && o.Weapons.Length > 0 && o.Shields.Length > 0 && o.Mounts.Length > 0);
                Assert.AreEqual(o.Default, o.Sanitize(o.Default), UnitCatalog.All[i].Name);
                // 방패가 있는 병종만 방패를 고르고, 갑옷 무게는 병종을 따른다
                var stats = UnitCatalog.All[i].Stats;
                Assert.AreEqual(stats.HasShield, Array.IndexOf(o.Shields, SkinShield.None) < 0, UnitCatalog.All[i].Name);
                if (stats.Armor == ArmorType.Light) Assert.IsFalse(Array.Exists(o.Tops, t => t is SkinTop.Plate or SkinTop.Surcoat or SkinTop.Chain));
                if (stats.Armor == ArmorType.Heavy) Assert.IsTrue(Array.TrueForAll(o.Tops, t => t is SkinTop.Plate or SkinTop.Surcoat));
            }
        }

        [Test]
        public void 부위마다_모든_선택지로_메시를_만든다()
        {
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                var type = UnitCatalog.All[i];
                var o = UnitSkinCatalog.ByType[i];
                int count = Math.Max(o.Heads.Length, Math.Max(o.Tops.Length, Math.Max(o.Bottoms.Length, Math.Max(o.Weapons.Length, Math.Max(o.Shields.Length, o.Mounts.Length)))));
                for (int n = 0; n < count; n++)
                {
                    var skin = new UnitSkin
                    {
                        Head = o.Heads[n % o.Heads.Length], Top = o.Tops[n % o.Tops.Length], Bottom = o.Bottoms[n % o.Bottoms.Length],
                        Weapon = o.Weapons[n % o.Weapons.Length], Shield = o.Shields[n % o.Shields.Length], Mount = o.Mounts[n % o.Mounts.Length],
                    };
                    var data = UnitModelData.Shared;
                    for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
                    {
                        var mesh = UnitMeshes.Build(type, skin, lod);
                        try
                        {
                            Assert.Greater(mesh.vertexCount, 100, $"{type.Name} {n} L{lod}");
                            if (lod == UnitMeshes.LodCount - 1)
                                Assert.Less(mesh.vertexCount, 2000, $"{type.Name} {n}: 먼 LOD 가 8,000기를 그리기엔 너무 무거움");
                            var colors = new System.Collections.Generic.List<Color32>();
                            mesh.GetColors(colors);
                            Assert.IsTrue(colors.Exists(c => c.a > 127), $"{type.Name} {n} L{lod}: 팀 색 면이 있어야 함");
                            var bones = new System.Collections.Generic.List<Vector4>();
                            mesh.GetUVs(1, bones);
                            var clips = new System.Collections.Generic.List<Vector4>();
                            mesh.GetUVs(2, clips);
                            var attack = data.Clips[UnitMeshes.AttackClip(skin.Weapon)];
                            Assert.AreEqual(attack.Start, Mathf.RoundToInt(clips[0].x), $"{type.Name} {n}: 무기에 맞는 공격 동작");
                            int horseBone = 2 * data.HumanBoneCount;
                            Assert.AreEqual(type.Stats.Mounted, bones.Exists(b => b.x >= horseBone - 0.5f), $"{type.Name} {n}: 기병만 말 뼈");
                            if (type.Stats.Mounted) Assert.IsFalse(bones.Exists(b => b.x < data.MountedOffset - 0.5f), $"{type.Name} {n}: 탄 사람은 말 탄 뼈를 쓴다");
                        }
                        finally { UnityEngine.Object.DestroyImmediate(mesh); }
                    }
                }
            }
        }

        /// <summary>R10 ①: 모든 병종·스킨 조합에서 팀 색 면이 겉넓이의 일정 몫 이상 (겉옷 띠·방패 바깥면·말 덮개). 몫은 로그로 남긴다.</summary>
        [Test]
        public void 모든_병종이_팀_색_면을_넉넉히_가진다()
        {
            var log = new System.Text.StringBuilder("[R10 팀 색 몫]");
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                var type = UnitCatalog.All[i];
                var o = UnitSkinCatalog.ByType[i];
                for (int n = 0; n < 6; n++)
                {
                    var skin = o.Variant(n);
                    var mesh = UnitMeshes.Build(type, skin, 0);
                    float share = TeamAreaShare(mesh);
                    if (n == 0) log.Append($" {type.Key} {share:0.00}");
                    Assert.GreaterOrEqual(share, 0.08f, $"{type.Name} {skin.Top}/{skin.Shield}/{skin.Mount}: 팀 색 몫 {share:0.000}");
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
            Debug.Log(log.ToString());
        }

        /// <summary>2026-12-26: 걷는 병종은 먼 모델에서 팀 색 몫이 가까운 모델보다 크다 (기본 줌에서 팀 구분).</summary>
        [Test]
        public void 먼_모델은_팀_색_면이_더_넓다()
        {
            var log = new System.Text.StringBuilder("[먼 모델 팀 색 몫]");
            foreach (var type in UnitCatalog.All)
            {
                var skin = UnitSkinCatalog.ByType[type.Id].Default;
                Mesh near = UnitMeshes.Build(type, skin, 0), far = UnitMeshes.Build(type, skin, UnitMeshes.LodCount - 1);
                float a = TeamAreaShare(near), b = TeamAreaShare(far);
                log.Append($" {type.Key} {a:0.00}→{b:0.00}");
                UnityEngine.Object.DestroyImmediate(near);
                UnityEngine.Object.DestroyImmediate(far);
                if (!type.Stats.Mounted) Assert.Greater(b, a, type.Name);
            }
            Debug.Log(log.ToString());
        }

        /// <summary>G2 (2026-12-25): 새 머리·모자·옷자락을 넣은 뒤에도 고치기 전 가장 무거운 조합보다 무거워지지 않는다 (LOD 마다).</summary>
        [Test]
        public void 삼각형_수가_LOD마다_한도_안이다()
        {
            int[] limit = { 11400, 2450, 800 };
            var most = new int[UnitMeshes.LodCount];
            for (int i = 0; i < UnitCatalog.All.Count; i++)
                for (int n = 0; n < 6; n++)
                    for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
                    {
                        var mesh = UnitMeshes.Build(UnitCatalog.All[i], UnitSkinCatalog.ByType[i].Variant(n), lod);
                        most[lod] = Math.Max(most[lod], (int)mesh.GetIndexCount(0) / 3);
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
            Debug.Log($"[G2 삼각형] 가장 무거운 조합 {string.Join("/", most)}");
            for (int lod = 0; lod < limit.Length; lod++) Assert.LessOrEqual(most[lod], limit[lod], $"L{lod}");
        }

        /// <summary>G2: 병종마다 기본 모자가 위에서 본 윤곽으로 갈린다. 머리 뼈에 붙은 정점이 퍼진 너비를 잰다 (삿갓 > 장궁병의 챙 두건 > 궁병의 두건).</summary>
        [Test]
        public void 모자_너비가_병종마다_다르다()
        {
            float scout = HatWidth(UnitCatalog.Scout), longbow = HatWidth(UnitCatalog.Longbowman), archer = HatWidth(UnitCatalog.Archer);
            Assert.Greater(scout, longbow + 0.05f, "정찰병 삿갓이 가장 넓음");
            Assert.Greater(longbow, archer + 0.1f, "장궁병은 챙이 있어 궁병보다 넓음");
        }

        /// <summary>2026-12-27: 스킨을 어떻게 골라도 병종 표시가 붙는다 (정찰 깃발, 중갑기병 긴 덮개와 말 얼굴 가리개, 기마궁수 짧은 안장 천).</summary>
        [Test]
        public void 스킨과_상관없이_병종_표시가_있다()
        {
            for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
                for (int n = 0; n < 4; n++)
                {
                    Assert.Greater(TeamTop(UnitCatalog.Scout, n, lod), TeamTop(UnitCatalog.Dagger, n, lod) + 0.2f, $"정찰 깃발 {n} L{lod}");
                    Assert.Greater(TeamTop(UnitCatalog.ScoutCavalry, n, lod), TeamTop(UnitCatalog.HorseArcher, n, lod) + 0.2f, $"기병 정찰대 깃발 {n} L{lod}");
                    float heavy = CoverArea(UnitCatalog.HeavyCavalry, n, lod), sword = CoverArea(UnitCatalog.SwordCavalry, n, lod), bow = CoverArea(UnitCatalog.HorseArcher, n, lod);
                    Assert.Greater(heavy, sword * 1.1f, $"중갑기병 덮개가 더 넓음 {n} L{lod}");
                    Assert.Greater(sword, bow * 1.5f, $"기마궁수 안장 천은 짧음 {n} L{lod}");
                }
        }

        /// <summary>팀 색 정점의 가장 높은 곳 (모델 단위, 바인드 자세).</summary>
        private static float TeamTop(UnitType type, int variant, int lod)
        {
            var mesh = UnitMeshes.Build(type, UnitSkinCatalog.ByType[type.Id].Variant(variant), lod);
            var v = mesh.vertices; var c = mesh.colors32;
            float top = 0f;
            for (int k = 0; k < v.Length; k++) if (c[k].a > 127) top = Mathf.Max(top, v[k].y);
            UnityEngine.Object.DestroyImmediate(mesh);
            return top;
        }

        /// <summary>말 뼈에 붙은 팀 색 넓이 (말 덮개).</summary>
        private static float CoverArea(UnitType type, int variant, int lod)
        {
            var mesh = UnitMeshes.Build(type, UnitSkinCatalog.ByType[type.Id].Variant(variant), lod);
            var bones = new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(1, bones);
            var v = mesh.vertices; var c = mesh.colors32; var t = mesh.triangles;
            int horse = 2 * UnitModelData.Shared.HumanBoneCount;
            float area = 0f;
            for (int k = 0; k < t.Length; k += 3)
                if (c[t[k]].a > 127 && bones[t[k]].x >= horse - 0.5f) area += Vector3.Cross(v[t[k + 1]] - v[t[k]], v[t[k + 2]] - v[t[k]]).magnitude * 0.5f;
            UnityEngine.Object.DestroyImmediate(mesh);
            return area;
        }

        private static float HatWidth(UnitType type)
        {
            var mesh = UnitMeshes.Build(type, UnitSkinCatalog.ByType[type.Id].Default, 0);
            var bones = new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(1, bones);
            var v = mesh.vertices;
            int head = UnitModelData.Shared.Bone("head");
            float most = 0f;
            for (int k = 0; k < v.Length; k++)
                if (Mathf.RoundToInt(bones[k].x) == head && bones[k].z > 0.99f) most = Mathf.Max(most, Mathf.Abs(v[k].x));
            UnityEngine.Object.DestroyImmediate(mesh);
            return most;
        }

        /// <summary>R10 ②: 카메라 쪽에 높은 칸이 있는 유닛만 실루엣 후보가 된다.</summary>
        [Test]
        public void 앞에_높은_것이_있을_때만_실루엣_후보()
        {
            const int w = 20;
            var top = new Unity.Collections.NativeArray<float>(w * w, Unity.Collections.Allocator.Temp);
            top[10 * w + 12] = 7f;   // 칸 (12, 10) 에 나무, 칸 크기 2m → 중심 (5, 1)
            var right = new Unity.Mathematics.float2(1, 0);
            bool Hidden(float x, Unity.Mathematics.float2 toCam) => UnitRenderer.MaybeHidden(top, 7f, w, w, 2f, new Unity.Mathematics.float2(x, 1f), 0f, toCam, 0.7f);
            Assert.IsTrue(Hidden(1f, right), "나무 뒤");
            Assert.IsTrue(Hidden(5f, right), "나무 칸 안");
            Assert.IsFalse(Hidden(1f, -right), "카메라가 반대쪽");
            Assert.IsFalse(Hidden(-15f, right), "멀어서 시선이 나무 위로 지나감");
            Assert.IsFalse(Hidden(9f, right), "나무보다 카메라 쪽");
            top.Dispose();
        }

        /// <summary>R10 ③: 갑옷이 무거울수록 몸집이 크고, 멀리 볼수록 무기가 굵다.</summary>
        [Test]
        public void 갑옷이_무거울수록_크고_멀수록_무기가_굵다()
        {
            foreach (var a in UnitCatalog.All)
                foreach (var b in UnitCatalog.All)
                    if (a.Id != UnitCatalog.Worker.Id && b.Id != UnitCatalog.Worker.Id && a.Stats.Armor < b.Stats.Armor)
                        Assert.Less(UnitMeshes.BodyScale(a), UnitMeshes.BodyScale(b), $"{a.Name} < {b.Name}");
            for (int l = 1; l < UnitMeshes.LodCount; l++) Assert.Greater(UnitMeshes.WeaponScale(l), UnitMeshes.WeaponScale(l - 1));
        }

        /// <summary>땅에 닿은 발바닥·발굽이 뒤로 밀리는 빠르기가 코드의 보폭과 맞아야 걸을 때 발이 미끄러지지 않는다 (2026-12-26).</summary>
        [Test]
        public void 이동_동작의_보폭이_구운_발_움직임과_맞는다()
        {
            var d = UnitModelData.Read(Resources.Load<TextAsset>("PJ1/units").bytes, keepBones: true);
            Assert.That(ContactStride(d, "Knight_LegLeft", "foot.l", "toes.l"), Is.EqualTo(UnitMeshes.RunStride).Within(0.25f), "왼발");
            Assert.That(ContactStride(d, "Knight_LegRight", "foot.r", "toes.r"), Is.EqualTo(UnitMeshes.RunStride).Within(0.25f), "오른발");
            Assert.That(ContactStride(d, "Horse_bay"), Is.EqualTo(UnitMeshes.GallopStride).Within(0.1f), "말");

            foreach (var type in UnitCatalog.All)
            {
                float cadence = type.Stats.MoveSpeed / UnitMeshes.StrideMeters(type);
                Assert.That(cadence, Is.InRange(0.8f, UnitMeshes.MaxGallopCadence + 0.01f), $"{type.Name}: 1초에 {cadence:0.0}번");
            }
        }

        /// <summary>이동 동작에서 땅에 닿은 정점이 한 주기 빠르기로 뒤로 가는 거리의 가운데 값 (모델 단위). bones 를 주면 그 뼈에 붙은 정점만.</summary>
        private static float ContactStride(UnitModelData d, string part, params string[] bones)
        {
            var lod = d.GetPart(part).Lods[0];
            var clip = d.Clips[UnitMeshes.MoveClip];
            var only = Array.ConvertAll(bones, d.Bone);
            var at = new System.Collections.Generic.List<Vector2[]>();   // 정점마다 장면별 (높이, 앞뒤)
            float ground = float.MaxValue;
            for (int v = 0; v < lod.Positions.Length; v++)
            {
                int b0 = lod.Bones[v * 4], b1 = lod.Bones[v * 4 + 1];
                if (only.Length > 0 && Array.IndexOf(only, b0) < 0) continue;
                float w = lod.Bones[v * 4 + 2] / 255f;
                var path = new Vector2[clip.Frames];
                for (int f = 0; f < clip.Frames; f++)
                {
                    path[f] = w * Moved(d, clip.Start + f, b0, lod.Positions[v]) + (1f - w) * Moved(d, clip.Start + f, b1, lod.Positions[v]);
                    ground = Mathf.Min(ground, path[f].x);
                }
                at.Add(path);
            }
            var back = new System.Collections.Generic.List<float>();
            foreach (var path in at)
                for (int f = 0; f < path.Length; f++)
                {
                    var next = path[(f + 1) % path.Length];
                    if (path[f].x < ground + 0.08f && next.x < ground + 0.08f) back.Add((path[f].y - next.y) * path.Length);
                }
            back.Sort();
            return back[back.Count / 2];
        }

        private static Vector2 Moved(UnitModelData d, int row, int bone, Vector3 p)
        {
            float Row(int r)
            {
                int i = (row * d.Width + bone * 3 + r) * 4;
                float H(int k) => Mathf.HalfToFloat(d.BoneHalves[i + k]);
                return H(0) * p.x + H(1) * p.y + H(2) * p.z + H(3);
            }
            return new Vector2(Row(1), Row(2));
        }

        private static float TeamAreaShare(Mesh mesh)
        {
            var v = mesh.vertices; var c = mesh.colors32; var t = mesh.triangles;
            float all = 0f, team = 0f;
            for (int k = 0; k < t.Length; k += 3)
            {
                float a = Vector3.Cross(v[t[k + 1]] - v[t[k]], v[t[k + 2]] - v[t[k]]).magnitude * 0.5f;
                all += a;
                if (c[t[k]].a > 127) team += a;
            }
            return all > 0f ? team / all : 0f;
        }

        [Test]
        public void 저장_형식을_다시_읽으면_같다()
        {
            var skins = SkinSettings.Defaults();
            for (int i = 0; i < skins.Length; i++) skins[i] = UnitSkinCatalog.ByType[i].Variant(i + 1);
            var back = SkinSettings.FromJson(SkinSettings.ToJson(skins));
            CollectionAssert.AreEqual(skins, back);
        }

        [Test]
        public void 모르는_값이나_고를_수_없는_값은_기본값()
        {
            int dagger = UnitCatalog.Dagger.Id;
            string json = "{\"Units\":[{\"Type\":\"dagger\",\"Head\":\"NoSuchHat\",\"Top\":\"Plate\",\"Bottom\":\"Trousers\",\"Weapon\":\"Dagger\",\"Shield\":\"Round\",\"Mount\":\"Bay\"},{\"Type\":\"ghost\"}]}";
            var skins = SkinSettings.FromJson(json);
            var o = UnitSkinCatalog.ByType[dagger];
            Assert.AreEqual(o.Heads[0], skins[dagger].Head);
            Assert.AreEqual(o.Tops[0], skins[dagger].Top, "경갑 단검병은 판금을 입지 못함");
            Assert.AreEqual(SkinBottom.Trousers, skins[dagger].Bottom);
            Assert.AreEqual(SkinWeapon.Dagger, skins[dagger].Weapon);
            Assert.AreEqual(SkinShield.None, skins[dagger].Shield);
            Assert.AreEqual(UnitSkinCatalog.ByType[0].Default, skins[0], "파일에 없는 병종은 기본값");
        }

        [Test]
        public void AI_팀은_시드로_정한_고를_수_있는_조합()
        {
            var a = SkinSettings.ForTeams(4, 0, 42);
            var b = SkinSettings.ForTeams(4, 0, 42);
            CollectionAssert.AreEqual(SkinSettings.Player, a[0]);
            bool differs = false;
            for (int t = 1; t < 4; t++)
                for (int i = 0; i < a[t].Length; i++)
                {
                    Assert.AreEqual(a[t][i], b[t][i]);
                    Assert.AreEqual(a[t][i], UnitSkinCatalog.ByType[i].Sanitize(a[t][i]));
                    differs |= !a[t][i].Equals(a[1][i]);
                }
            Assert.IsTrue(differs, "AI 팀끼리 모양이 모두 같지 않다");
        }
    }
}
