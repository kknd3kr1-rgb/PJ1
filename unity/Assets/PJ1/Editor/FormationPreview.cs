using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 진형 미리보기: 실제 진형 명령(Battlefield.ApplyFormation)이 정한 자리에 실제 유닛 모양을 세워 PNG 로 저장한다 (게임 창 없음, -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.FormationPreview.Run -logFile 로그 -- -out 폴더
    /// 결과: squad_{진형}.png (혼성대 200기), army_{진형}.png (부대 5개 전군 진형), squads.tsv (2,000기 시작 부대 구성, 카드 그림용).
    /// </summary>
    public static class FormationPreview
    {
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/FormationPreview";
            Directory.CreateDirectory(dir);
            UnitPortrait.ClearFog();
            var skins = SkinSettings.Defaults();
            var meshes = UnitCatalog.All.ToDictionary(t => t.Id, t => UnitMeshes.Build(t, skins[t.Id]));

            // 부대 하나 (혼성대 200기: 근접·궁병·기병이 모두 있다)
            using (var field = new Battlefield(new TerrainMap(200, 200, 2f)))
            {
                var units = Spawn(field, PlaySession.StartSquadUnits(3, 200), float2.zero, 0);
                foreach (var kind in Formation.All)
                {
                    field.ApplyFormation(0, units, kind);
                    Draw(field, units, meshes, 15f, Path.Combine(dir, $"squad_{(int)kind}.png"));
                }
            }

            // 부대 5개 (보병대·궁병대·기병대·유격대·혼성대) 전군 진형
            using (var field = new Battlefield(new TerrainMap(200, 200, 2f)))
            {
                var all = new List<Entity>();
                for (int s = 0; s < 5; s++)
                {
                    var units = Spawn(field, PlaySession.StartSquadUnits(StartIndex(s), 200), new float2((s - 2) * 22f, 0), s);
                    all.AddRange(units);
                    var sq = field.SquadsOf(0).Squads[s];
                    field.SquadsOf(0).SetPreset(s, new SquadPreset(new[] { "보병대", "궁병대", "기병대", "유격대", "혼성대" }[s], sq.CountsByType.Select(kv => new SquadSlot(kv.Key, kv.Value)).ToList()));
                }
                foreach (var kind in new[] { FormationKind.Line, FormationKind.Wedge, FormationKind.Crane, FormationKind.Circle })
                {
                    field.ApplyFormation(0, all, kind);
                    float ortho = Draw(field, all, meshes, 30f, Path.Combine(dir, $"army_{(int)kind}.png"));
                    // 부대 이름표 자리 (부대 중심 자리, 그림 중심 기준 m)
                    var c = all.Aggregate(float2.zero, (a, u) => a + Slot(field, u)) / all.Count;
                    var lab = new StringBuilder("name\tx\tz\tcenterx\tcenterz\tortho\n");
                    foreach (var sq in field.SquadsOf(0).Squads.Where(q => q.Count > 0))
                    {
                        var m = sq.Units.Aggregate(float2.zero, (a, u) => a + Slot(field, u)) / sq.Count;
                        lab.Append($"{sq.Preset?.Name ?? $"F{sq.Index + 1}"}\t{m.x:F2}\t{m.y:F2}\t{c.x:F2}\t{c.y:F2}\t{ortho:F2}\n");
                    }
                    File.WriteAllText(Path.Combine(dir, $"army_{(int)kind}.tsv"), lab.ToString(), new UTF8Encoding(false));
                }
            }

            // 2,000기 시작 부대 구성 (카드 그림용)
            using (var session = new PlaySession(new PlaySession.Options { Seed = 1, Teams = 2, UnitsPerTeam = 2000, Economy = false, RealGame = false }))
            {
                var roster = session.Battlefield.SquadsOf(0);
                var tsv = new StringBuilder("index\tname\tcount\tformation\tfood\tcounts\n");
                tsv.Append($"-1\t대기\t{roster.Unassigned.Count()}\t\t\t\n");
                foreach (var sq in roster.Squads)
                {
                    var counts = string.Join(",", UnitCatalog.All.Where(t => sq.CountsByType.ContainsKey(t.Key) && sq.CountsByType[t.Key] > 0)
                        .Select(t => $"{t.Key}:{sq.CountsByType[t.Key]}:{(t.Stats.Mounted ? "c" : t.Stats.IsRanged ? "r" : "m")}"));
                    float food = sq.FoodCapacity > 0 ? sq.Food / sq.FoodCapacity : 0f;
                    tsv.Append($"{sq.Index}\t{sq.Preset?.Name}\t{sq.Count}\t{Formation.Name(sq.Formation)}\t{food:F2}\t{counts}\n");
                }
                File.WriteAllText(Path.Combine(dir, "squads.tsv"), tsv.ToString(), new UTF8Encoding(false));
            }
            Debug.Log($"[FormationPreview] → {Path.GetFullPath(dir)}");
        }

        /// <summary>F1 부터 쓰는 구성 순서에서 s 번째 다른 구성 (보병대·궁병대·기병대·유격대·혼성대).</summary>
        static int StartIndex(int template) => template switch { 0 => 0, 1 => 2, 2 => 1, 3 => 4, _ => 3 };

        static float2 Slot(Battlefield f, Entity u) => f.EntityManager.GetComponentData<UnitOrder>(u).Slot;

        static List<Entity> Spawn(Battlefield field, List<UnitType> types, float2 at, int squad)
        {
            var north = new float2(0, 1);
            var offsets = Formation.Grid(types.Count, 1.1f, north);
            var list = new List<Entity>();
            for (int i = 0; i < types.Count; i++)
            {
                var e = field.Spawn(types[i], 0, at + offsets[i], north);
                field.SquadsOf(0).EnlistNew(e, _ => true, squad);
                list.Add(e);
            }
            return list;
        }

        /// <summary>자리에 유닛을 세워 그린다. 진형 전체가 들어오게 확대하고, 쓴 확대(직교 크기)를 돌려준다.</summary>
        static float Draw(Battlefield field, List<Entity> units, Dictionary<int, Mesh> meshes, float orthoSize, string path)
        {
            var groups = new Dictionary<Mesh, List<InstanceData>>();
            var center = float2.zero;
            foreach (var u in units)
            {
                var slot = field.EntityManager.GetComponentData<UnitOrder>(u).Slot;
                center += slot;
                var mesh = meshes[field.TypeOf(u).Id];
                if (!groups.TryGetValue(mesh, out var list)) groups[mesh] = list = new List<InstanceData>();
                list.Add(UnitPortrait.Instance(new Vector3(slot.x, 0, slot.y), 0f, 0));
            }
            center /= units.Count;
            const int W = 2400, H = 1500;
            float hx = 0f, hz = 0f;
            foreach (var u in units) { var d = math.abs(Slot(field, u) - center); hx = math.max(hx, d.x); hz = math.max(hz, d.y); }
            orthoSize = math.max(orthoSize, math.max(hx * H / W, hz * math.sin(math.radians(55f))) + 4f);
            var portrait = new UnitPortrait(W, H, 1);
            portrait.Render(groups.Select(g => (g.Key, g.Value.ToArray())).ToList(), new Vector3(center.x, 0, center.y), orthoSize, 0f, Ground, 55f);
            var prev = RenderTexture.active;
            RenderTexture.active = portrait.Texture;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            portrait.Dispose();
            return orthoSize;
        }
    }
}
