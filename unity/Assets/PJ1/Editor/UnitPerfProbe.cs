using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Linq;
using System.Text;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 유닛 3D 모델 성능 측정 (게임 창 없음, 그래픽 장치는 필요 → -nographics 빼고 실행).
    /// LOD 단계마다 메시 만들기 시간·병종별 삼각형 수를 재고, 유닛 수·줌마다 실제 유닛 셰이더로 1920×1080 렌더 텍스처에 그려
    /// GPU 가 끝날 때까지 기다린 한 장당 시간을 잰다 (같은 그래픽 장치라 게임 창의 유닛 그리기 비용과 같은 규모).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.UnitPerfProbe.Run -logFile 로그 -- -out 폴더
    /// 결과: unit_perf.tsv (lod·줌·유닛 수·삼각형·ms), 로그에 요약.
    /// </summary>
    public static class UnitPerfProbe
    {
        const int W = 1920, H = 1080;
        const int Warmup = 4, Frames = 24;

        public static void Run()
        {
            int code = 0;
            try { Measure(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Measure()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/UnitPerfProbe";
            Directory.CreateDirectory(dir);
            UnitPortrait.ClearFog();
            Debug.Log($"[UnitPerf] 그래픽 장치: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), 화면 {W}×{H}");

            var types = UnitCatalog.All;
            var skins = SkinSettings.ForTeams(4, 0, 1u);
            var meshes = new Mesh[UnitMeshes.LodCount][];   // [lod][팀 × 병종]
            var tris = new double[UnitMeshes.LodCount];
            var summary = new StringBuilder();
            for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
            {
                var sw = Stopwatch.StartNew();
                var cache = new Dictionary<(int, UnitSkin), Mesh>();
                meshes[lod] = new Mesh[4 * types.Count];
                for (int t = 0; t < 4; t++)
                    for (int i = 0; i < types.Count; i++)
                    {
                        var skin = UnitSkinCatalog.ByType[i].Sanitize(skins[t][i]);
                        if (!cache.TryGetValue((i, skin), out var m)) cache[(i, skin)] = m = UnitMeshes.Build(types[i], skin, lod);
                        meshes[lod][t * types.Count + i] = m;
                    }
                long build = sw.ElapsedMilliseconds;
                tris[lod] = meshes[lod].Average(m => (double)m.GetIndexCount(0) / 3);
                var perType = string.Join(" ", types.Select((ty, i) => $"{ty.Key}:{meshes[lod][i].GetIndexCount(0) / 3}"));
                string line = $"[UnitPerf] LOD{lod}: 메시 {cache.Count}개 만들기 {build}ms, 유닛당 평균 삼각형 {tris[lod]:F0} ({perType})";
                Debug.Log(line);
                summary.AppendLine(line);
            }

            // -compare : 줌마다 LOD0·LOD1·LOD2 를 같은 자리에 그려 PNG 로 (LOD 기준 픽셀을 눈으로 정할 때)
            if (System.Array.IndexOf(args, "-compare") >= 0)
            {
                var shot = new UnitPortrait(W, H, 4);
                foreach (float z in new[] { 12f, 18f, 27f, 36f })
                    for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
                    {
                        var batches = new List<(Mesh, InstanceData[])>();
                        for (int i = 0; i < types.Count; i++)
                            batches.Add((meshes[lod][i], new[] { UnitPortrait.Instance(new Vector3((i % 7 - 3) * 2.2f, 0f, (i / 7) * 3f - 1.5f), 2.6f, 0, 0f, 0f) }));
                        shot.Render(batches, Vector3.zero, z, 45f, new Color(0.38f, 0.46f, 0.27f));
                        var prev = RenderTexture.active;
                        RenderTexture.active = shot.Texture;
                        // 가운데 유닛 부분만 잘라 저장 (실제 화면에서 보이는 크기 그대로)
                        int cw = Mathf.Min(W, Mathf.CeilToInt(20f * H / (2f * z))), ch = Mathf.Min(H, Mathf.CeilToInt(10f * H / (2f * z)));
                        var tex = new Texture2D(cw, ch, TextureFormat.RGBA32, false, false);
                        tex.ReadPixels(new Rect((W - cw) / 2, (H - ch) / 2, cw, ch), 0, 0);
                        tex.Apply();
                        RenderTexture.active = prev;
                        File.WriteAllBytes(Path.Combine(dir, $"lod_z{z}_l{lod}.png"), tex.EncodeToPNG());
                        Object.DestroyImmediate(tex);
                    }
                shot.Dispose();
                return;
            }

            var tsv = new StringBuilder("lod\tortho\tpx_per_m\tunits\ttris_per_unit\ttotal_mtris\tms\tms_minus_empty\n");
            var portrait = new UnitPortrait(W, H, 1);
            // 줌: 60 = 가장 넓은 기본 화면, 36 = 중간, 12 = 가장 가까이 (RtsCameraController)
            var cases = new (float Ortho, int[] Counts)[]
            {
                (60f, new[] { 0, 1000, 2000, 4000, 8000 }),
                (36f, new[] { 0, 1000, 2500, 4000 }),
                (12f, new[] { 0, 200, 400, 800 }),
            };
            // -zoom 크기 : 그 줌만 (batchmode 는 프레임이 넘어가지 않아 한 번에 너무 많이 그리면 D3D12 장치가 멈추므로 줌마다 따로 실행)
            int zi = System.Array.IndexOf(args, "-zoom");
            if (zi >= 0) { float z = float.Parse(args[zi + 1]); cases = cases.Where(c => c.Ortho == z).ToArray(); }
            // -only 줌,lod,수 : 한 경우만 (문제 찾기용)
            int oi = System.Array.IndexOf(args, "-only");
            int onlyLod = -1;
            if (oi >= 0)
            {
                var p = args[oi + 1].Split(',');
                cases = new[] { (float.Parse(p[0]), new[] { 0, int.Parse(p[2]) }) };
                onlyLod = int.Parse(p[1]);
            }
            foreach (var (ortho, counts) in cases)
            {
                for (int lod = 0; lod < UnitMeshes.LodCount; lod++)
                {
                    if (onlyLod >= 0 && lod != onlyLod) continue;
                    double empty = 0;
                    foreach (int n in counts)
                    {
                        var batches = Army(meshes[lod], types.Count, n, ortho);
                        double ms = Time(portrait, batches, ortho);
                        if (n == 0) empty = ms;
                        float ppm = H / (2f * ortho);
                        double mtris = n * tris[lod] / 1e6;
                        tsv.Append($"{lod}\t{ortho}\t{ppm:F1}\t{n}\t{tris[lod]:F0}\t{mtris:F2}\t{ms:F2}\t{ms - empty:F2}\n");
                        if (n > 0)
                        {
                            string line = $"[UnitPerf] 줌 {ortho} (1m={ppm:F0}px) LOD{lod} {n}기: {ms - empty:F2}ms (삼각형 {mtris:F2}M)";
                            Debug.Log(line);
                            summary.AppendLine(line);
                        }
                    }
                }
            }
            portrait.Dispose();
            File.WriteAllText(Path.Combine(dir, $"unit_perf{(zi >= 0 ? "_" + args[zi + 1] : "")}.tsv"), tsv.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, $"unit_perf{(zi >= 0 ? "_" + args[zi + 1] : "")}.txt"), summary.ToString(), new UTF8Encoding(false));
            Debug.Log($"[UnitPerf] → {Path.GetFullPath(dir)}");
        }

        /// <summary>n 기를 화면 안에 고르게 (4팀 × 14병종을 섞어, 걷는 유닛과 서 있는 유닛 반반). 메시별로 묶어 돌려준다.</summary>
        static List<(Mesh, InstanceData[])> Army(Mesh[] meshes, int typeCount, int n, float ortho)
        {
            var groups = new Dictionary<Mesh, List<InstanceData>>();
            if (n > 0)
            {
                // 화면 높이 2×ortho m 를 기울기 35° 로 보므로 땅 위 세로 폭은 2×ortho/sin35°, 가로는 화면비만큼
                float wid = 2f * ortho * W / H * 0.9f, dep = 2f * ortho / Mathf.Sin(35f * Mathf.Deg2Rad) * 0.9f;
                int cols = Mathf.CeilToInt(Mathf.Sqrt(n * wid / dep));
                int rows = Mathf.CeilToInt(n / (float)cols);
                var rng = new Unity.Mathematics.Random(11);
                for (int k = 0; k < n; k++)
                {
                    int c = k % cols, r = k / cols;
                    var pos = new Vector3((c + 0.5f) / cols * wid - wid / 2f, 0f, (r + 0.5f) / rows * dep - dep / 2f);
                    int team = (k / 7) % 4, type = k % typeCount;
                    var mesh = meshes[team * typeCount + type];
                    if (!groups.TryGetValue(mesh, out var list)) groups[mesh] = list = new List<InstanceData>();
                    list.Add(UnitPortrait.Instance(pos, rng.NextFloat(0f, 6.28f), team, k % 2 == 0 ? 1f : 0f, rng.NextFloat(0f, 6.28f), k % 5 == 0 ? 0.4f : 1f));
                }
            }
            return groups.Select(g => (g.Key, g.Value.ToArray())).ToList();
        }

        /// <summary>
        /// 한 장 그리기 시간(ms): 개체 버퍼는 경우마다 한 번만 올리고 그리기만 되풀이한다 (batchmode 는 프레임이 넘어가지 않아
        /// 매번 올리면 GPU 업로드 메모리가 쌓여 장치가 멈춘다). 8장씩 3번 재서 가장 빠른 묶음의 평균, GPU 가 끝날 때까지 기다린다.
        /// 그리기는 UnitPortrait 와 같은 행렬·셰이더 (게임의 MultiMeshBatch 처럼 메시마다 그리기 호출 하나).
        /// </summary>
        static double Time(UnitPortrait portrait, List<(Mesh, InstanceData[])> batches, float ortho)
        {
            var material = UnitMeshes.CreateMaterial("PJ1 Perf");
            var buffers = new List<GraphicsBuffer>();
            var cmd = new CommandBuffer { name = "PJ1 UnitPerf" };
            var rot = Quaternion.Euler(35f, 45f, 0f);
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(-(rot * Vector3.forward) * 60f, rot, Vector3.one).inverse;
            var proj = Matrix4x4.Ortho(-ortho * W / H, ortho * W / H, -ortho, ortho, 1f, 200f);
            cmd.SetRenderTarget(portrait.Texture);
            cmd.ClearRenderTarget(true, true, Color.gray);
            cmd.SetViewProjectionMatrices(view, proj);
            foreach (var (mesh, inst) in batches)
            {
                var buf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, inst.Length, InstanceData.Stride);
                buf.SetData(inst);
                buffers.Add(buf);
                var props = new MaterialPropertyBlock();
                props.SetBuffer("_Instances", buf);
                cmd.DrawMeshInstancedProcedural(mesh, 0, material, 0, inst.Length, props);
            }
            for (int i = 0; i < Warmup; i++) { Graphics.ExecuteCommandBuffer(cmd); Sync(portrait); }
            double best = double.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < Frames / 3; i++) { Graphics.ExecuteCommandBuffer(cmd); Sync(portrait); }
                best = System.Math.Min(best, sw.Elapsed.TotalMilliseconds / (Frames / 3));
            }
            cmd.Release();
            foreach (var b in buffers) b.Release();
            Object.DestroyImmediate(material);
            return best;
        }

        static void Sync(UnitPortrait portrait) => AsyncGPUReadback.Request(portrait.Texture, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
    }
}
