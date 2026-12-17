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
