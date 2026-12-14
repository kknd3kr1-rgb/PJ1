using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 화면 위 정찰 정보: 아는 요충지(고지 ▲·협로/협곡 ◆, 주둔 팀 색)와 적 마지막 목격(점선 원 + "적 N · M초 전").
/// 화면 안에 든 것만 그린다. 마커 모양은 <see cref="IntelMarks"/> 를 미니맵과 함께 쓴다.
/// </summary>
public partial class IntelOverlay : Control
{
    private IntelState _intel = null!;
    private RtsCamera _camera = null!;
    private Func<NVec2, float> _heightAt = null!;
    private Func<int, Color> _teamColor = null!;
    private Font _font = null!;

    public void Init(IntelState intel, RtsCamera camera, Func<NVec2, float> heightAt, Func<int, Color> teamColor)
    {
        _intel = intel;
        _camera = camera;
        _heightAt = heightAt;
        _teamColor = teamColor;
    }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _font = ThemeDB.FallbackFont;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        long t0 = UiProfile.Start();
        var screen = GetViewportRect().Grow(40f);
        var ground = _camera.VisibleRegion(20f);

        foreach (var p in _intel.Strategic.Points)
        {
            if (!ground.Contains(p.Position.X, p.Position.Y) || !_intel.Knows(p)) continue;
            var at = _camera.Camera.UnprojectPosition(Conv.ToGodot(p.Position, _heightAt(p.Position) + 1.5f));
            if (!screen.HasPoint(at)) continue;
            int holder = _intel.HolderOf(p);
            IntelMarks.DrawPoint(this, at, p.Kind, 9f, holder < 0 ? null : _teamColor(holder));
            DrawLabel(at + new Vector2(0, -16), p.Label + (holder < 0 ? "" : $" · {Main.TeamName(holder)} 주둔"), Colors.White);
        }

        foreach (var s in _intel.StaleSightings)
        {
            if (!ground.Contains(s.Position.X, s.Position.Y)) continue;
            var at = _camera.Camera.UnprojectPosition(Conv.ToGodot(s.Position, _heightAt(s.Position)));
            if (!screen.HasPoint(at)) continue;
            float age = _intel.Sightings.AgeOf(s);
            var color = IntelMarks.SightingColor(_teamColor(s.Team), age);
            IntelMarks.DrawSighting(this, at, 18f, color);
            DrawLabel(at + new Vector2(0, -24), $"적 {s.Count} · {age:0}초 전", color);
        }
        UiProfile.Intel = System.Math.Max(UiProfile.Intel, UiProfile.Since(t0));
    }

    private void DrawLabel(Vector2 center, string text, Color color)
    {
        const int size = 12;
        var width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        var pos = center - new Vector2(width / 2f, 0);
        DrawString(_font, pos + Vector2.One, text, HorizontalAlignment.Left, -1, size, new Color(0, 0, 0, color.A * 0.8f));
        DrawString(_font, pos, text, HorizontalAlignment.Left, -1, size, color);
    }
}

/// <summary>정찰 표시 모양 (화면·미니맵 공용).</summary>
public static class IntelMarks
{
    private static readonly Color Unheld = new(1f, 0.92f, 0.55f);

    /// <summary>요충지 마커: 고지 ▲, 협로·협곡 ◆. 주둔 팀이 있으면 그 색으로 채운다.</summary>
    public static void DrawPoint(CanvasItem canvas, Vector2 at, StrategicKind kind, float r, Color? holder)
    {
        Vector2[] shape = kind == StrategicKind.HighGround
            ? new[] { at + new Vector2(0, -r), at + new Vector2(r, r * 0.8f), at + new Vector2(-r, r * 0.8f) }
            : new[] { at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r), at + new Vector2(-r, 0) };
        canvas.DrawColoredPolygon(shape, holder ?? new Color(0, 0, 0, 0.45f));
        var outline = shape.Append(shape[0]).ToArray();
        canvas.DrawPolyline(outline, new Color(0, 0, 0, 0.9f), 3f);
        canvas.DrawPolyline(outline, Unheld, 1.5f);
    }

    /// <summary>마지막 목격 색: 팀 색, 오래될수록 흐려진다 (최대 나이에서 25%).</summary>
    public static Color SightingColor(Color team, float age)
        => team.Lightened(0.2f) with { A = Mathf.Lerp(1f, 0.25f, Mathf.Clamp(age / EnemySightings.MaxAge, 0f, 1f)) };

    /// <summary>마지막 목격 마커: 점선 원.</summary>
    public static void DrawSighting(CanvasItem canvas, Vector2 at, float r, Color color)
    {
        const int dashes = 12;
        for (int i = 0; i < dashes; i++)
        {
            float a0 = Mathf.Tau * i / dashes, a1 = a0 + Mathf.Tau / dashes * 0.55f;
            canvas.DrawArc(at, r, a0, a1, 4, color, 2f);
        }
    }
}
