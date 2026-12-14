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
            IntelMarks.DrawPoint(this, at, p.Kind, 10f, holder < 0 ? null : _teamColor(holder));
            DrawPlaque(at + new Vector2(0, -22), p.Label + (holder < 0 ? "" : $" · {Main.TeamName(holder)} 주둔"), Colors.White,
                p.BonusLabel, new Color(0.72f, 0.95f, 0.62f), 1f);
        }

        foreach (var s in _intel.StaleSightings)
        {
            if (!ground.Contains(s.Position.X, s.Position.Y)) continue;
            var at = _camera.Camera.UnprojectPosition(Conv.ToGodot(s.Position, _heightAt(s.Position)));
            if (!screen.HasPoint(at)) continue;
            float age = _intel.Sightings.AgeOf(s);
            var color = IntelMarks.SightingColor(_teamColor(s.Team), age);
            IntelMarks.DrawSighting(this, at, 20f, color, ground: true);
            DrawPlaque(at + new Vector2(0, -16), $"적 {s.Count} · {age:0}초 전", color, null, default, color.A);
        }
        UiProfile.Intel = System.Math.Max(UiProfile.Intel, UiProfile.Since(t0));
    }

    private static readonly StyleBoxFlat Plaque = new()
    {
        BgColor = new Color(0.08f, 0.07f, 0.05f, 0.72f),
        BorderColor = new Color(0.85f, 0.75f, 0.45f, 0.55f),
        BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
        CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
    };

    /// <summary>마커 위에 어두운 글자 판 (한두 줄). bottomCenter = 판 아래 가운데.</summary>
    private void DrawPlaque(Vector2 bottomCenter, string line1, Color color1, string? line2, Color color2, float alpha)
    {
        const int size1 = 13, size2 = 11, padX = 6, padY = 3;
        float w1 = _font.GetStringSize(line1, HorizontalAlignment.Left, -1, size1).X;
        float w2 = line2 is null ? 0 : _font.GetStringSize(line2, HorizontalAlignment.Left, -1, size2).X;
        float w = Mathf.Max(w1, w2) + padX * 2, h = size1 + (line2 is null ? 0 : size2 + 2) + padY * 2 + 2;
        var rect = new Rect2(bottomCenter.X - w / 2f, bottomCenter.Y - h, w, h);
        DrawSetTransform(Vector2.Zero);
        Plaque.BgColor = Plaque.BgColor with { A = 0.72f * alpha };
        Plaque.BorderColor = Plaque.BorderColor with { A = 0.55f * alpha };
        DrawStyleBox(Plaque, rect);
        float y = rect.Position.Y + padY + size1;
        DrawString(_font, new Vector2(bottomCenter.X - w1 / 2f, y), line1, HorizontalAlignment.Left, -1, size1, color1 with { A = alpha });
        if (line2 is not null)
            DrawString(_font, new Vector2(bottomCenter.X - w2 / 2f, y + size2 + 2), line2, HorizontalAlignment.Left, -1, size2, color2 with { A = alpha });
    }
}

/// <summary>정찰 표시 모양 (화면·미니맵 공용).</summary>
public static class IntelMarks
{
    private static readonly Color Unheld = new(1f, 0.92f, 0.55f);

    /// <summary>요충지 마커: 고지 ▲(안에 봉우리 줄), 협로·협곡 ◆(안에 양쪽 절벽 줄).
    /// 그림자를 깔고, 주둔 팀이 있으면 그 색으로 채우고 꼭대기에 작은 깃발을 꽂는다.</summary>
    public static void DrawPoint(CanvasItem canvas, Vector2 at, StrategicKind kind, float r, Color? holder)
    {
        Vector2[] shape = kind == StrategicKind.HighGround
            ? new[] { at + new Vector2(0, -r), at + new Vector2(r, r * 0.8f), at + new Vector2(-r, r * 0.8f) }
            : new[] { at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r), at + new Vector2(-r, 0) };
        var shadowOffset = new Vector2(r * 0.15f, r * 0.2f);
        canvas.DrawColoredPolygon(shape.Select(v => v + shadowOffset).ToArray(), new Color(0, 0, 0, 0.35f));
        canvas.DrawColoredPolygon(shape, holder ?? new Color(0.14f, 0.12f, 0.09f, 0.8f));
        var outline = shape.Append(shape[0]).ToArray();
        float line = Mathf.Max(1f, r * 0.14f);
        canvas.DrawPolyline(outline, new Color(0, 0, 0, 0.9f), line * 2.2f);
        canvas.DrawPolyline(outline, Unheld, line);

        var glyph = holder is { } h && h.Luminance > 0.55f ? new Color(0.1f, 0.08f, 0.05f, 0.9f) : Unheld;
        if (kind == StrategicKind.HighGround)
        {
            // 봉우리 줄
            canvas.DrawPolyline(new[]
            {
                at + new Vector2(-r * 0.5f, r * 0.5f), at + new Vector2(-r * 0.12f, -r * 0.05f),
                at + new Vector2(r * 0.08f, r * 0.2f), at + new Vector2(r * 0.5f, r * 0.5f),
            }, glyph, line);
        }
        else
        {
            // 좁은 길 양쪽 절벽
            canvas.DrawLine(at + new Vector2(-r * 0.25f, -r * 0.45f), at + new Vector2(-r * 0.25f, r * 0.45f), glyph, line);
            canvas.DrawLine(at + new Vector2(r * 0.25f, -r * 0.45f), at + new Vector2(r * 0.25f, r * 0.45f), glyph, line);
        }

        if (holder is { } team && r >= 6f)
        {
            var top = at + new Vector2(0, -r);
            var poleTop = top + new Vector2(0, -r * 1.1f);
            canvas.DrawLine(top, poleTop, new Color(0, 0, 0, 0.9f), line * 1.6f);
            canvas.DrawColoredPolygon(new[] { poleTop, poleTop + new Vector2(r * 0.9f, r * 0.25f), poleTop + new Vector2(0, r * 0.5f) }, team);
            canvas.DrawPolyline(new[] { poleTop, poleTop + new Vector2(r * 0.9f, r * 0.25f), poleTop + new Vector2(0, r * 0.5f) }, new Color(0, 0, 0, 0.8f), 1f);
        }
    }

    /// <summary>마지막 목격 색: 팀 색, 오래될수록 흐려진다 (최대 나이에서 25%).</summary>
    public static Color SightingColor(Color team, float age)
        => team.Lightened(0.2f) with { A = Mathf.Lerp(1f, 0.25f, Mathf.Clamp(age / EnemySightings.MaxAge, 0f, 1f)) };

    /// <summary>마지막 목격 마커: 점선 원 + 가운데 점. ground = 화면 표시면 땅에 누운 타원(쿼터뷰), 미니맵이면 원.</summary>
    public static void DrawSighting(CanvasItem canvas, Vector2 at, float r, Color color, bool ground = false)
    {
        const int dashes = 14;
        float squash = ground ? 0.55f : 1f;
        canvas.DrawSetTransform(at, 0f, new Vector2(1f, squash));
        var shadow = new Color(0, 0, 0, color.A * 0.5f);
        for (int i = 0; i < dashes; i++)
        {
            float a0 = Mathf.Tau * i / dashes, a1 = a0 + Mathf.Tau / dashes * 0.55f;
            if (ground) canvas.DrawArc(Vector2.Zero, r, a0, a1, 4, shadow, 4f);
            canvas.DrawArc(Vector2.Zero, r, a0, a1, 4, color, ground ? 2f : 1.5f);
        }
        canvas.DrawSetTransform(Vector2.Zero);
        if (ground) canvas.DrawCircle(at, 2.5f, color);
    }
}
