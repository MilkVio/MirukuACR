using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using PromeRotation.Data;

namespace MilkVio.Common;

internal static class PositionalDrawing
{
    public static Positional GetPosition(Vector3 offset, float facing)
    {
        float angle = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(offset.X, offset.Z) - facing, MathF.Tau));
        if (angle > 3 * MathF.PI / 4) return Positional.Rear;
        return angle >= MathF.PI / 4 ? Positional.Flank : Positional.Front;
    }

    public static float RemainingFraction(float total, float elapsed)
        => float.IsFinite(total) && total > 0 && float.IsFinite(elapsed) && elapsed >= 0
            ? Math.Clamp(1 - elapsed / total, 0, 1) : 0;

    public static void Draw(IBattleChara target, Vector3 player, Positional? position = null,
        float fraction = 0f, uint fill = 0, uint edge = 0)
    {
        if (PositionalGround.Read(target, player) is not { } ground) return;
        var draw = ImGui.GetForegroundDrawList();
        var center = target.Position;
        center.Y = ground.Height(center.X, center.Z);
        float radius = target.HitboxRadius + 3.5f;
        float facing = target.Rotation;
        DrawArc(draw, ground, center, radius, 0, MathF.Tau, 48, 0x5AC8C8C8, PositionalColors.Instance.RingThickness);
        if (position == Positional.Flank)
        {
            DrawSector(draw, ground, center, radius, facing + MathF.PI / 4, MathF.PI / 2, fraction, fill, edge);
            DrawSector(draw, ground, center, radius, facing + 5 * MathF.PI / 4, MathF.PI / 2, fraction, fill, edge);
        }
        else if (position == Positional.Rear)
            DrawSector(draw, ground, center, radius, facing + 3 * MathF.PI / 4, MathF.PI / 2, fraction, fill, edge);
        else if (position == Positional.None)
        {
            DrawSector(draw, ground, center, radius, facing + MathF.PI / 4, 3 * MathF.PI / 4, fraction, fill, edge, endLine: false);
            DrawSector(draw, ground, center, radius, facing + MathF.PI, 3 * MathF.PI / 4, fraction, fill, edge, startLine: false);
        }
    }

    private static void DrawSector(ImDrawListPtr draw, PositionalGround ground, Vector3 center, float radius,
        float start, float sweep, float fraction, uint fill, uint edge, bool startLine = true, bool endLine = true)
    {
        const int segments = 16;
        float thickness = PositionalColors.Instance.SectorThickness;
        DrawArc(draw, ground, center, radius, start, sweep, segments, edge, thickness);
        var origin = Project(center);
        if (startLine) DrawLine(draw, origin, Project(ArcPoint(ground, center, radius, start)), edge, thickness);
        if (endLine) DrawLine(draw, origin, Project(ArcPoint(ground, center, radius, start + sweep)), edge, thickness);

        float innerRadius = radius * fraction;
        if (innerRadius <= 0.05f) return;
        Span<Vector2> points = stackalloc Vector2[segments + 4];
        int count = 0;
        var previous = origin;
        for (int i = 0; i <= segments + 1; i++)
        {
            var current = i > segments ? origin : Project(ArcPoint(ground, center, innerRadius, start + sweep * i / segments));
            if (previous.InFront != current.InFront)
                points[count++] = previous.InFront ? Boundary(previous, current) : Boundary(current, previous);
            if (current.InFront) points[count++] = current.Screen;
            previous = current;
        }
        if (count < 3) return;
        var polygon = points[..count];
        float area = 0;
        for (int i = 1; i < count - 1; i++)
        {
            var a = polygon[i] - polygon[0];
            var b = polygon[i + 1] - polygon[0];
            area += a.X * b.Y - a.Y * b.X;
        }
        if (area < 0) polygon.Reverse();
        foreach (var p in polygon) draw.PathLineTo(p);
        draw.PathFillConvex(fill);
    }

    private static void DrawArc(ImDrawListPtr draw, PositionalGround ground, Vector3 center, float radius,
        float start, float sweep, int segments, uint color, float thickness)
    {
        var previous = Project(ArcPoint(ground, center, radius, start));
        for (int i = 1; i <= segments; i++)
        {
            var current = Project(ArcPoint(ground, center, radius, start + sweep * i / segments));
            DrawLine(draw, previous, current, color, thickness);
            previous = current;
        }
    }

    private static void DrawLine(ImDrawListPtr draw, Vertex a, Vertex b, uint color, float thickness)
    {
        if (a.InFront && b.InFront) draw.AddLine(a.Screen, b.Screen, color, thickness);
        else if (a.InFront) draw.AddLine(a.Screen, Boundary(a, b), color, thickness);
        else if (b.InFront) draw.AddLine(Boundary(b, a), b.Screen, color, thickness);
    }

    private static Vector3 ArcPoint(PositionalGround ground, Vector3 center, float radius, float angle)
    {
        float x = center.X + radius * MathF.Sin(angle);
        float z = center.Z + radius * MathF.Cos(angle);
        return new(x, ground.Height(x, z), z);
    }

    private readonly record struct Vertex(Vector3 World, Vector2 Screen, bool InFront);

    private static Vertex Project(Vector3 world)
    {
        // 保留屏外但仍在镜头前的顶点，由绘制列表裁剪窗口边缘。
        bool inFront = Svc.GameGui.WorldToScreen(world, out var screen, out _);
        return new(world, screen, inFront && float.IsFinite(screen.X) && float.IsFinite(screen.Y));
    }

    private static Vector2 Boundary(Vertex front, Vertex behind)
    {
        for (int i = 0; i < 8; i++)
        {
            var mid = Project((front.World + behind.World) * 0.5f);
            if (mid.InFront) front = mid;
            else behind = mid;
        }
        return front.Screen;
    }
}
