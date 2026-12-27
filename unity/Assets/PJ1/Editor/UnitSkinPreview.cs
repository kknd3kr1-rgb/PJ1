using System.Collections.Generic;
using System.IO;
using System.Text;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 병종 스킨 미리보기: 실제 유닛 셰이더로 병종·스킨 조합을 그려 PNG 로 저장한다 (게임 창 없음, 그래픽 장치는 필요 → -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.UnitSkinPreview.Run -logFile 로그 -- -out 폴더 [-colors 7,4,5,6]
    /// 결과: cell_{병종}_{조합}.png (한 유닛 확대), crowd_{크기}.png (4팀 무리, 게임 카메라 각도), cells.tsv (조합 이름표).
    /// </summary>
    public static class UnitSkinPreview
    {
        const int Variants = 4;
        const int CellPx = 440;   // 2배로 그려 나중에 줄인다
        static readonly Color Ground = new(0.38f, 0.46f, 0.27f);

        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Render()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/UnitSkinPreview";
            Directory.CreateDirectory(dir);
            int ci = System.Array.IndexOf(args, "-colors");   // 팀 색 번호 넷 (UnitRenderer.Palette, 예: 7,4,5,6 = 흰색·하늘·주황·분홍)
            if (ci >= 0 && ci + 1 < args.Length) UnitRenderer.SetTeamColors(System.Array.ConvertAll(args[ci + 1].Split(','), int.Parse));

            UnitPortrait.ClearFog();   // 안개 없음 (모두 보임)

            var tsv = new StringBuilder("type\tvariant\tname\thead\ttop\tbottom\tweapon\tshield\tmount\n");
            var meshes = new Dictionary<(int, int), Mesh>();
            foreach (var type in UnitCatalog.All)
            {
                var opts = UnitSkinCatalog.ByType[type.Id];
                for (int v = 0; v < Variants; v++)
                {
                    var skin = opts.Variant(v);
                    var mesh = UnitMeshes.Build(type, skin);
                    meshes[(type.Id, v)] = mesh;
                    var inst = new[] { Inst(float3.zero, math.radians(35f), 0, 1f) };
                    float size = type.Stats.Mounted ? 1.05f : 0.75f;
                    Draw(new[] { (mesh, inst) }, new Vector3(0, type.Stats.Mounted ? 0.75f : 0.52f, 0.15f), size, 160f, CellPx, CellPx,
                        Path.Combine(dir, $"cell_{type.Id:00}_{v}.png"));
                    tsv.Append($"{type.Id}\t{v}\t{type.Name}\t{UnitSkinCatalog.Name(skin.Head)}\t{UnitSkinCatalog.Name(skin.Top)}\t{UnitSkinCatalog.Name(skin.Bottom)}\t" +
                               $"{UnitSkinCatalog.Name(skin.Weapon)}\t{(type.Stats.HasShield ? UnitSkinCatalog.Name(skin.Shield) : "-")}\t{(type.Stats.Mounted ? UnitSkinCatalog.Name(skin.Mount) : "-")}\n");
                }
            }
            File.WriteAllText(Path.Combine(dir, "cells.tsv"), tsv.ToString(), new UTF8Encoding(false));

            // 4팀 무리: 팀마다 병종별 줄 (게임 카메라 각도·줌 두 단계)
            var groups = new Dictionary<Mesh, List<InstanceData>>();
            var rng = new Unity.Mathematics.Random(7);
            for (int team = 0; team < 4; team++)
            {
                float2 corner = new float2(team % 2 == 0 ? -13f : 1.5f, team < 2 ? 1.5f : -13f);
                foreach (var type in UnitCatalog.All)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var mesh = meshes[(type.Id, (team + k) % Variants)];
                        var p = corner + new float2(type.Id % 7 * 1.8f + rng.NextFloat(-0.2f, 0.2f), type.Id / 7 * 5.5f + k * 1.6f + rng.NextFloat(-0.2f, 0.2f));
                        float yaw = team switch { 0 => 0.6f, 1 => -0.8f, 2 => 2.4f, _ => -2.5f } + rng.NextFloat(-0.3f, 0.3f);
                        bool walking = k == 1;
                        if (!groups.TryGetValue(mesh, out var list)) groups[mesh] = list = new List<InstanceData>();
                        list.Add(Inst(new float3(p.x, 0, p.y), yaw, team, walking ? 1f : 0f, k == 2 ? 0.12f : 1f, rng.NextFloat(0, 6.28f)));
                    }
                }
            }
            var batches = new List<(Mesh, InstanceData[])>();
            foreach (var g in groups) batches.Add((g.Key, g.Value.ToArray()));
            Draw(batches.ToArray(), Vector3.zero, 12f, 45f, 3200, 1800, Path.Combine(dir, "crowd_12.png"));   // 최대 줌인
            Draw(batches.ToArray(), Vector3.zero, 24f, 45f, 3200, 1800, Path.Combine(dir, "crowd_24.png"));   // 중간 줌
            Lineup(2, 40f, Path.Combine(dir, "lineup_40.png"));   // 기본 줌 (먼 모델)
            Lineup(1, 24f, Path.Combine(dir, "lineup_24.png"));   // 중간 줌 (중간 모델)
            MenuTitle(Path.Combine(dir, "menu_title.png"));
            Debug.Log($"[UnitSkinPreview] {UnitCatalog.All.Count}병종 × {Variants}조합 + 무리 그림 → {Path.GetFullPath(dir)}");
        }

        /// <summary>병종 구분 확인 (2026-12-27): 병종마다 한 줄, 네 팀을 옆으로. 팀마다 서기·이동·공격 여섯 (1920×1080, 게임과 같은 크기 배율). 줄 순서 = 병종 번호, 화면 위부터.</summary>
        static void Lineup(int lod, float zoom, string path)
        {
            var batches = new List<(Mesh, InstanceData[])>();
            float ang = math.radians(45f);
            float3 right = new(math.cos(ang), 0, -math.sin(ang)), up = new(math.sin(ang), 0, math.cos(ang));   // 화면 오른쪽·위쪽의 땅 방향
            int n = UnitCatalog.All.Count;
            float row = zoom * 1.8f / n / math.sin(math.radians(35f)), col = zoom * 3.3f / 28f;
            for (int i = 0; i < n; i++)
                for (int team = 0; team < 4; team++)
                {
                    var type = UnitCatalog.All[i];
                    var inst = new InstanceData[6];
                    for (int k = 0; k < 6; k++)
                    {
                        float3 p = right * ((team * 7 + k - 13f) * col) + up * (((n - 1) * 0.5f - i) * row);
                        float yaw = ang + math.radians(new[] { 135f, -60f, 20f, 100f, -110f, 120f }[k]);
                        inst[k] = Inst(p, yaw, team, k is 3 or 4 ? 1f : 0f, k == 5 ? 0.3f : 1f, k * 1.3f);
                        inst[k].Color.w *= UnitMeshes.BodyScale(type);
                    }
                    batches.Add((UnitMeshes.Build(type, UnitSkinCatalog.ByType[i].Variant(team), lod), inst));
                }
            Draw(batches.ToArray(), Vector3.zero, zoom, 45f, 1920, 1080, path);
        }

        static InstanceData Inst(float3 pos, float yaw, int team, float walk, float attack = 1f, float phase = 0f)
        {
            var c = UnitRenderer.TeamColors[team].linear;
            return new InstanceData
            {
                PosYaw = new float4(pos, yaw),
                Color = new float4(c.r, c.g, c.b, UnitRenderer.VisualScale),
                Anim = new float4(walk, attack, phase, 0f),
            };
        }

        /// <summary>직교 카메라(기울기 35°, 방향 yawDeg)로 target 을 보고 그려 PNG 로 저장 (그리기는 게임 메뉴와 같은 UnitPortrait).</summary>
        static void Draw((Mesh mesh, InstanceData[] inst)[] batches, Vector3 target, float orthoSize, float yawDeg, int w, int h, string path)
        {
            var portrait = new UnitPortrait(w, h, 1);
            var list = new List<(Mesh, InstanceData[])>(batches);
            portrait.Render(list, target, orthoSize, yawDeg, Ground);
            var prev = RenderTexture.active;
            RenderTexture.active = portrait.Texture;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            portrait.Dispose();
        }

        /// <summary>첫 화면 배경 + 행군 행렬을 합친 그림 (글자·버튼은 IMGUI 라 창에서만 보인다).</summary>
        static void MenuTitle(string path)
        {
            const int W = 1920, H = 1080, LH = 600;
            var backdrop = MenuBackdrop.Make(960, 540, 20241217);
            var portrait = new UnitPortrait(W, LH, 1);
            var batches = new List<(Mesh, InstanceData[])>();
            var skins = SkinSettings.Defaults();
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                float x = i * 1.6f - UnitCatalog.All.Count * 1.6f * 0.5f + 3f;
                batches.Add((UnitMeshes.Build(UnitCatalog.All[i], skins[i]), new[] { UnitPortrait.Instance(new Vector3(x, 0, (i % 2) * 0.9f), Mathf.PI * 0.5f, 0, 1f, i * 1.7f) }));
            }
            portrait.Render(batches, new Vector3(0, 0.75f, 0.4f), 1.9f, -15f, new Color(0, 0, 0, 0), 18f);
            var prev = RenderTexture.active;
            RenderTexture.active = portrait.Texture;
            var lineup = new Texture2D(W, LH, TextureFormat.RGBA32, false, false);
            lineup.ReadPixels(new Rect(0, 0, W, LH), 0, 0);
            lineup.Apply();
            RenderTexture.active = prev;

            var outTex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
            var px = new Color[W * H];
            int top = (int)(H - LH * 0.98f);   // 화면 아래쪽에 겹치는 위치 (MainMenu.DrawTitle 과 같음)
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var c = backdrop.GetPixelBilinear((x + 0.5f) / W, (y + 0.5f) / H);
                    int ly = y - (H - top - LH);   // 텍스처 y 는 아래에서 위로
                    if (ly >= 0 && ly < LH)
                    {
                        var l = lineup.GetPixel(x, ly);
                        c = Color.Lerp(c, l, l.a);
                    }
                    c.a = 1f;
                    px[y * W + x] = c;
                }
            outTex.SetPixels(px);
            outTex.Apply();
            File.WriteAllBytes(path, outTex.EncodeToPNG());
            Object.DestroyImmediate(outTex);
            Object.DestroyImmediate(lineup);
            Object.DestroyImmediate(backdrop);
            portrait.Dispose();
        }
    }
}
