using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PJ1.Presentation
{
    /// <summary>
    /// 성능 측정 모드 (스팀 시스템 요구사항을 정하려고, 2026-12-26). 출시 빌드를 "-pj1bench" 로 실행하면 메뉴 없이
    /// 4팀 × 2,000기가 맵 가운데에서 싸우는 정해진 장면을 돌리고, 결과를 실행 파일 옆 글 파일로 남긴 뒤 스스로 끝난다.
    /// 준비 10초 뒤 네 구간 × 15초: 기본 줌 멈춤·이동, 줌인 멈춤·이동. 쓰러진 만큼 뒤에서 다시 채워 끝까지 약 8,000기를 유지한다.
    /// 선택: -pj1bench-quality=0,1,2 (낮음·보통·높음, 저장하지 않음). 쉼표로 이으면 한 판 안에서 차례로 재고, 단계마다 결과 파일 하나와
    /// 견준 표 하나(PJ1_result_…)를 남긴다. 2m = 높음에 MSAA 4배 (비용만 재 보려고, 게임에서는 꺼져 있다).
    /// -pj1bench-seconds=구간 길이 (다 더해 자동 저장 5분에 걸리지 않는 데까지).
    /// -pj1bench-offscreen (-batchmode 와 함께, 사용자 결정 2026-12-29): 게임 창 없이 1920×1080 그림(렌더 텍스처)에 그리며 잰다.
    /// HUD 와 화면에 내보내는 시간은 들어가지 않는다. 그래픽 카드가 앞 프레임을 다 그릴 때까지 기다리므로 그리기 시간은 빠짐없이 들어간다.
    /// 단계마다 기본 줌·줌인 그림을 한 장씩 남겨 제대로 그렸는지 확인한다.
    /// 수직 동기화를 끄고 잰다. 컴퓨터 이름·사용자 이름은 적지 않는다.
    /// </summary>
    [DefaultExecutionOrder(-100)]   // 카메라를 먼저 옮기고 그리기(LateUpdate)가 따라오게
    public sealed class BenchMode : MonoBehaviour
    {
        public const int Teams = 4, PerTeam = 2000, Seed = 12345;
        private const float WarmupSeconds = 10f, BetweenSeconds = 5f, TotalLimit = 285f, OrderSeconds = 2f, RefillSeconds = 0.25f, Gap = 1.1f;
        private const int RefillAtOnce = 40, RefillRows = 8;   // 팀당 초당 160기까지: 가장 많이 죽을 때(네 팀 합쳐 초당 약 240기)보다 넉넉하게

        private static readonly (string Name, bool Close, bool Moving)[] Plan =
        {
            ("기본 줌, 멈춤", false, false), ("기본 줌, 이동", false, true), ("줌인, 멈춤", true, false), ("줌인, 이동", true, true),
        };

        /// <summary>명령줄에 -pj1bench 가 있는지.</summary>
        public static bool Requested => Environment.GetCommandLineArgs().Contains("-pj1bench");

        /// <summary>창 없이 그림에 그리며 잴지. -batchmode 에는 내보낼 화면이 없으므로 이때는 늘 그림에 그린다.</summary>
        public static bool Offscreen => Environment.GetCommandLineArgs().Contains("-pj1bench-offscreen") || Application.isBatchMode;

        private const int OffscreenWidth = 1920, OffscreenHeight = 1080;
        private RenderTexture _target;
        private AsyncGPUReadbackRequest _lastFrame;
        private bool _waiting;
        private int _rendered, _shots;

        private readonly List<BenchReport.Section> _sections = new List<BenchReport.Section>();
        private readonly List<string> _notes = new List<string>(), _allNotes = new List<string>();
        private readonly List<(string Quality, IReadOnlyList<BenchReport.Section> Sections)> _results = new List<(string, IReadOnlyList<BenchReport.Section>)>();
        private List<BenchReport.Stage> _stages = new List<BenchReport.Stage>();
        private int _stage, _plainMsaa = 1;
        private float _warmup = WarmupSeconds;
        private float _sectionSeconds = 15f, _time, _sinceOrder, _sinceRefill;
        private int _orderTeam, _spawned, _refills;
        private bool _running, _done;
        private float2 _center;
        private PlayGame _game;
        private RtsCameraController _camera;
        private UnitRenderer _units;

        /// <summary>측정을 시작한다 (장면이 열린 뒤 한 번).</summary>
        public static void Begin(Camera cam) => new GameObject("PJ1 Bench").AddComponent<BenchMode>().Launch(cam);

        private void Launch(Camera cam) => StartCoroutine(Prepare(cam));

        private static string Arg(string prefix)
            => Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal))?.Substring(prefix.Length);

        private IEnumerator Prepare(Camera cam)
        {
            yield return null;   // 창이 먼저 뜨게 한 프레임 쉰다
            try
            {
                if (Offscreen)
                {
                    if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) throw new InvalidOperationException("그래픽 장치가 없어 잴 수 없습니다 (-nographics 를 빼고 실행)");
                    _target = new RenderTexture(OffscreenWidth, OffscreenHeight, 24) { name = "PJ1 Bench" };
                    cam.targetTexture = _target;
                    RenderPipelineManager.endCameraRendering += FrameDrawn;
                    if (Application.isBatchMode) gameObject.AddComponent<BenchCamera>().Camera = cam;   // 창이 있으면 유니티가 스스로 그린다
                }
                if (float.TryParse(Arg("-pj1bench-seconds="), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s)) _sectionSeconds = s;
                _stages = BenchReport.Stages(Arg("-pj1bench-quality="), GraphicsOptions.Quality);
                _sectionSeconds = math.clamp(_sectionSeconds, 1f, BenchReport.MaxSectionSeconds(_stages.Count, Plan.Length, WarmupSeconds, BetweenSeconds, TotalLimit));
                GraphicsOptions.UseForNow(_stages[0].Quality);
                _game = PresentationBootstrap.StartGame(cam, new PlaySession.Options { Seed = Seed, Teams = Teams, UnitsPerTeam = 0 });
                _camera = cam.GetComponent<RtsCameraController>();
                _units = FindAnyObjectByType<UnitRenderer>();
                _units.ViewerTeam = -1;   // 안개 없이 네 팀을 모두 그린다 (가장 무거운 경우)
                UnitPortrait.ClearFog();
                UseStage();   // 화면을 차린 뒤에
                Application.targetFrameRate = -1;
                Application.runInBackground = true;
                _center = OpenGround(_game.Map);
                for (int t = 0; t < Teams; t++) Fill((byte)t, PerTeam);
                for (int t = 0; t < Teams; t++) Order((byte)t);
                _camera.EdgePixels = 0f;   // 마우스가 가장자리에 있어도 움직이지 않게
                _camera.CenterOn(_center);
                _running = true;
                Debug.Log($"[측정] 시작: 자리 {_center}, {Teams}팀 × {PerTeam}기, 구간 {_sectionSeconds}초 × {Plan.Length}, 품질 {string.Join(", ", _stages.Select(x => x.Code))}");
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>이번 단계의 품질을 화면에 넣는다. 유니티 품질 단계가 바뀌면 수직 동기화가 되돌아오므로 그때마다 다시 끈다.</summary>
        private void UseStage()
        {
            var stage = _stages[_stage];
            var before = UniversalRenderPipeline.asset;
            RestoreMsaa(before);
            _msaaOn = stage.Msaa;
            GraphicsOptions.UseForNow(stage.Quality);
            var asset = UniversalRenderPipeline.asset;
            if (stage.Msaa && asset != null) { _plainMsaa = asset.msaaSampleCount; asset.msaaSampleCount = 4; }
            QualitySettings.vSyncCount = 0;
            if (_target != null)   // 그림에 그릴 때 MSAA 는 URP 설정이 아니라 그림의 것을 쓴다
            {
                if (_waiting) _lastFrame.WaitForCompletion();
                _target.Release();
                _target.antiAliasing = stage.Msaa ? 4 : 1;
                _target.Create();
            }
        }

        /// <summary>한 장을 그리라고 보낸 뒤: 앞 장이 그래픽 카드에서 끝나기를 기다린다. 창이 있을 때처럼 한 장까지만 앞서가게 하고, 밀린 그리기가 시간에서 빠지지 않게.</summary>
        private void FrameDrawn(ScriptableRenderContext context, Camera cam)
        {
            if (cam.targetTexture != _target || _done) return;
            _rendered++;
            context.Submit();
            if (_waiting) _lastFrame.WaitForCompletion();
            _lastFrame = AsyncGPUReadback.Request(_target, 0, 0, 1, 0, 1, 0, 1);
            _waiting = true;
        }

        /// <summary>지금 그림을 PNG 로 남긴다 (재지 않는 때에만).</summary>
        private void Shot(string name)
        {
            if (_target == null) return;
            var before = RenderTexture.active;
            var flat = RenderTexture.GetTemporary(OffscreenWidth, OffscreenHeight, 0);
            Graphics.Blit(_target, flat);
            RenderTexture.active = flat;
            var picture = new Texture2D(OffscreenWidth, OffscreenHeight, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, OffscreenWidth, OffscreenHeight), 0, 0);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(flat);
            WriteBytes(picture.EncodeToPNG(), $"PJ1_shot_{DateTime.Now:yyyyMMdd_HHmmss}_q{_stages[_stage].Code}_{name}.png");
            Destroy(picture);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= FrameDrawn;
            if (_target != null) _target.Release();
        }

        private bool _msaaOn;

        /// <summary>MSAA 단계가 바꾼 URP 설정을 되돌린다 (에디터에서는 프로젝트 에셋이라 끝낼 때도 꼭 되돌린다).</summary>
        private void RestoreMsaa(UniversalRenderPipelineAsset asset)
        {
            if (asset != null && _msaaOn) asset.msaaSampleCount = _plainMsaa;
            _msaaOn = false;
        }

        private string StageName => GraphicsOptions.QualityNames[GraphicsOptions.Quality] + (_msaaOn ? "+MSAA 4배" : "");

        /// <summary>맵 가운데 근처에서 네 덩어리(약 110m 네모)를 세우기 가장 좋은 트인 자리. 시드가 같으면 늘 같은 곳.</summary>
        private static float2 OpenGround(TerrainMap map)
        {
            float2 best = float2.zero;
            int most = -1;
            for (int x = -80; x <= 80; x += 10)
                for (int y = -80; y <= 80; y += 10)
                {
                    int open = 0;
                    for (int dx = -55; dx <= 55; dx += 5)
                        for (int dy = -55; dy <= 55; dy += 5)
                        {
                            var p = new float2(x + dx, y + dy);
                            if (!map.IsPassable(p, true)) continue;
                            var c = map.CellOf(p);
                            open += map[c.x, c.y] == TerrainType.Field ? 2 : 1;
                        }
                    if (open <= most) continue;
                    most = open;
                    best = new float2(x, y);
                }
            return best;
        }

        private static float2 Corner(int team) => new float2(team % 2 == 0 ? -1f : 1f, team / 2 == 0 ? -1f : 1f);

        /// <summary>팀 하나에 n 기를 더한다: 자기 모서리 쪽 네모 대열, 게임의 시작 부대와 같은 병종 구성, 부대에도 넣는다.</summary>
        private void Fill(byte team, int n)
        {
            var field = _game.Battlefield;
            var roster = field.SquadsOf(team);
            var corner = Corner(team);
            int side = (int)math.ceil(math.sqrt(PerTeam));
            bool refill = _running;
            int first = refill ? _refills++ / Teams % RefillRows * side : 0;   // 방금 채운 줄 위에 겹쳐 서지 않게 줄을 바꿔 가며
            for (int slot = first, made = 0; made < n && slot < PerTeam * 4; slot++)
            {
                // 처음에는 가운데에 붙여 앞줄부터, 다시 채울 때는 대열 뒤쪽 바깥에
                int col = slot % side, row = slot / side;
                var p = _center + corner * (3f + new float2(col, row + (refill ? side : 0)) * Gap);
                if (!_game.Map.IsPassable(p, true)) continue;
                var mix = Mix(_spawned / SquadRoster.MaxSquadSize);
                var unit = field.Spawn(mix[_spawned % mix.Count], team, p, -corner);
                int squad = made / SquadRoster.MaxSquadSize;
                if (!refill && squad < roster.Squads.Count) roster.EnlistNew(unit, _ => true, squad);
                else roster.EnlistNew(unit, _ => true);
                _spawned++;
                made++;
            }
        }

        private readonly Dictionary<int, List<UnitType>> _mixes = new Dictionary<int, List<UnitType>>();
        private List<UnitType> Mix(int squad)
        {
            squad %= 10;
            if (!_mixes.TryGetValue(squad, out var list)) _mixes[squad] = list = PlaySession.StartSquadUnits(squad, SquadRoster.MaxSquadSize);
            return list;
        }

        /// <summary>싸움이 가운데에서 이어지게 팀 전체를 가운데로 공격 이동시킨다.</summary>
        private void Order(byte team) => _game.Battlefield.IssueAttackMove(_game.Battlefield.UnitsOf(team), _center);

        private int Alive() => Enumerable.Range(0, Teams).Sum(t => _game.Battlefield.CountAlive((byte)t));

        /// <summary>PlayGame.Update 가 이번 프레임의 틱을 돌린 뒤에 읽는다.</summary>
        private void LateUpdate()
        {
            if (!_running || _done) return;
            try { Step(Time.unscaledDeltaTime); }
            catch (Exception e) { Fail(e); }
        }

        private void Step(float dt)
        {
            _time += dt;
            if (Time.timeScale == 0f) Note("측정 중에 게임이 일시정지됨");
            if (_game.Battlefield.GameOver) Note("측정 중에 판이 끝남");
            if (!Application.isBatchMode && !Application.isFocused) Note("측정 중에 다른 창을 봄");

            float measured = _time - _warmup;
            int index = measured < 0f ? -1 : (int)(measured / _sectionSeconds);
            if (_shots == _stage && measured > -2f && measured < -0.5f) { _shots++; Shot("far"); }   // 준비 시간 끝 무렵 한 장
            // 구간이 바뀌거나 끝난 프레임까지는 앞 구간 것이다
            if (_sections.Count > 0)
            {
                var s = _sections[_sections.Count - 1];
                var play = _game.Session;
                s.AddFrame(dt * 1000.0, play.LastTicks, play.LastTickMsSum, play.LastTickMsMax, play.DroppedTime, _units.DrawnCount);
            }
            if (index >= _sections.Count)
            {
                if (_sections.Count > 0) _sections[_sections.Count - 1].Units = Alive();
                if (_sections.Count == Plan.Length) { EndStage(); return; }
                _sections.Add(new BenchReport.Section { Name = Plan[_sections.Count].Name });
            }
            if (_target != null && measured >= 0f && _rendered == 0) throw new InvalidOperationException("창 없이 한 장도 그려지지 않아 잴 수 없습니다");

            var plan = Plan[math.max(0, _sections.Count - 1)];
            _camera.SetZoom(plan.Close ? _camera.MinSize : _camera.DefaultSize);
            float turn = plan.Moving ? math.max(0f, measured - (_sections.Count - 1) * _sectionSeconds) / _sectionSeconds * 2f * math.PI : 0f;
            _camera.CenterOn(_center + (plan.Moving ? new float2(math.sin(turn), 1f - math.cos(turn)) * 25f : float2.zero));   // 가운데에서 떠나 한 바퀴

            if ((_sinceOrder += dt) >= OrderSeconds) { _sinceOrder = 0f; Order((byte)_orderTeam); _orderTeam = (_orderTeam + 1) % Teams; }
            if ((_sinceRefill += dt) >= RefillSeconds)
            {
                _sinceRefill = 0f;
                for (int t = 0; t < Teams; t++)
                {
                    int missing = PerTeam - _game.Battlefield.CountAlive((byte)t);
                    if (missing > 0) Fill((byte)t, math.min(missing, RefillAtOnce));
                }
            }
        }

        private void Note(string text) { if (!_notes.Contains(text)) _notes.Add(text); }

        private List<(string, string)> Machine() => new List<(string, string)>
        {
            ("잰 때", DateTime.Now.ToString("yyyy-MM-dd HH:mm")),
            ("게임 판", $"{Application.version} ({(Application.isEditor ? "에디터" : "빌드")})"),
            ("운영체제", SystemInfo.operatingSystem),
            ("CPU", $"{SystemInfo.processorType}, 스레드 {SystemInfo.processorCount}개, {SystemInfo.processorFrequency}MHz"),
            ("메모리", $"{SystemInfo.systemMemorySize}MB"),
            ("그래픽 카드", $"{SystemInfo.graphicsDeviceName}, 그래픽 메모리 {SystemInfo.graphicsMemorySize}MB"),
            ("그래픽 방식", $"{SystemInfo.graphicsDeviceVersion}, 그리기 스레드 {SystemInfo.renderingThreadingMode}"),
            ("해상도", _target != null ? $"{OffscreenWidth}x{OffscreenHeight}, 창 없이 그림에 그림 (HUD·화면 내보내기 빠짐)" : $"{Screen.width}x{Screen.height}, {(Screen.fullScreen ? "전체 화면" : "창")}"),
            ("품질", $"{StageName}, 그림자 {(GraphicsOptions.Shadows ? "켬" : "끔")}, 가려진 유닛 {(GraphicsOptions.Silhouettes ? "켬" : "끔")}"),
            ("수직 동기화", QualitySettings.vSyncCount == 0 ? "끔" : "켬"),
            ("장면", $"{Teams}팀 × {PerTeam}기, 시드 {Seed}"),
        };

        private static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
        }

        /// <summary>한 단계가 끝나면 바로 파일로 남기고 (뒤에서 멈춰도 앞의 결과는 남게) 다음 단계로 넘어간다.</summary>
        private void EndStage()
        {
            foreach (var s in _sections) Debug.Log($"[측정] {StageName} / {BenchReport.Line(s)}");
            if (_target != null)
            {
                Debug.Log($"[측정] 창 없이 그린 장 {_rendered}장 (처음부터), 잰 프레임 {_sections.Sum(x => x.FrameMs.Count)}장");
                // 그리기가 비워지지 않고 쌓이면 뒤로 갈수록 느려진다: 구간마다 앞 1/3 과 뒤 1/3 을 견준다
                foreach (var s in _sections) Debug.Log($"[측정] {s.Name}: 앞 1/3 중앙 {Median(s.FrameMs.Take(s.FrameMs.Count / 3)):F1}ms, 뒤 1/3 중앙 {Median(s.FrameMs.Skip(s.FrameMs.Count * 2 / 3)):F1}ms");
            }
            Shot("near");
            Write(BenchReport.Text(Machine(), _sections, _notes), $"PJ1_bench_{DateTime.Now:yyyyMMdd_HHmmss}_q{_stages[_stage].Code}.txt");
            _results.Add((StageName, _sections.ToList()));
            foreach (string n in _notes) _allNotes.Add($"{StageName}: {n}");
            if (++_stage < _stages.Count)
            {
                _sections.Clear();
                _notes.Clear();
                _time = 0f;
                _warmup = BetweenSeconds;
                UseStage();
                return;
            }
            _done = true;
            RestoreMsaa(UniversalRenderPipeline.asset);
            if (_results.Count > 1)
            {
                var machine = Machine().Where(m => m.Item1 != "품질").ToList();
                Write(BenchReport.Compare(machine, _results, Plan.Count(p => !p.Close), _allNotes), $"PJ1_result_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            }
            Application.Quit(0);
        }

        private void Fail(Exception e)
        {
            _done = true;
            RestoreMsaa(UniversalRenderPipeline.asset);
            Debug.LogException(e);
            Write("PJ1 성능 측정 실패\r\n\r\n" + e, $"PJ1_bench_{DateTime.Now:yyyyMMdd_HHmmss}_failed.txt");
            Application.Quit(1);
        }

        /// <summary>실행 파일 옆에 쓴다. 쓸 수 없는 폴더면 저장 폴더에.</summary>
        private static void Write(string text, string name) => WriteBytes(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(), name);   // 메모장이 한글을 바로 읽게 BOM 을 붙인다

        private static void WriteBytes(byte[] bytes, string name)
        {
            foreach (string folder in new[] { Path.GetDirectoryName(Application.dataPath), Application.persistentDataPath })
                try
                {
                    string path = Path.Combine(folder, name);
                    File.WriteAllBytes(path, bytes);
                    Debug.Log($"[측정] 결과 파일: {path}");
                    return;
                }
                catch (Exception e) { Debug.LogWarning($"[측정] {folder} 에 쓰지 못함: {e.Message}"); }
        }
    }
}
