using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace MilkVio.Common;

internal readonly record struct PositionalGround(Vector3 Point, Vector2 Grade)
{
    private static ulong _targetId;
    private static Vector3 _targetPosition;
    private static Vector3 _playerPosition;
    private static long _lastSample;
    private static PositionalGround? _cached;

    public float Height(float x, float z) => Point.Y + Grade.X * (x - Point.X) + Grade.Y * (z - Point.Z);

    public static PositionalGround? Read(IBattleChara target, Vector3 player)
    {
        long now = Environment.TickCount64;
        var center = target.Position;
        if (target.GameObjectId == _targetId && now - _lastSample < 250
            && Vector3.DistanceSquared(center, _targetPosition) < 4
            && Vector3.DistanceSquared(player, _playerPosition) < 4)
            return _cached;

        _targetId = target.GameObjectId;
        _targetPosition = center;
        _playerPosition = player;
        _lastSample = now;
        return _cached = Sample(center, target.HitboxRadius, target.NameId == 541, player);
    }

    private static PositionalGround? Sample(Vector3 center, float hitbox, bool dummy, Vector3 player)
    {
        float reach = Math.Clamp(hitbox + 5f, 5f, 12f);
        float dy = center.Y - player.Y;
        bool nearby = new Vector2(center.X - player.X, center.Z - player.Z).LengthSquared() <= reach * reach;
        bool useFeet = nearby && dy >= -1f && dy <= (dummy ? 3f : 1f);
        var reference = new PositionalGround(useFeet ? player : center, Vector2.Zero);
        if (useFeet && Probe(player, 0.35f, 0.85f, out var foot)) reference = foot;

        // 围着目标取样，避开木人底座。用相邻地面的法线把高度换算到圆心，斜坡上也能比较。
        float offset = Math.Clamp(hitbox + 0.8f, 1.5f, 3f);
        ReadOnlySpan<Vector2> directions = [Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY];
        Span<PositionalGround> samples = stackalloc PositionalGround[4];
        int count = 0, higherFloor = 0;
        foreach (var direction in directions)
        {
            var p = center + new Vector3(direction.X * offset, 0, direction.Y * offset);
            if (useFeet && dummy && dy > 1.25f && Probe(p, 0.35f, 0.45f, out _)) higherFloor++;
            p.Y = reference.Height(p.X, p.Z);
            if (Probe(p, 0.75f, 1f, out var sample)) samples[count++] = sample;
        }
        // 头顶高度附近另有一整层可站立的面时，无法判断木人所处楼层。
        if (higherFloor >= 3) return null;
        if (count < 2) return useFeet ? reference : null;

        // 选同一平面的多数样本，单个台阶、装饰物和树叶不会抬高整圈。
        int best = -1, bestVotes = 1;
        for (int i = 0; i < count; i++)
        {
            int votes = 0;
            for (int j = 0; j < count; j++)
            {
                var p = samples[j].Point;
                if (MathF.Abs(samples[i].Height(p.X, p.Z) - p.Y) < 0.22f) votes++;
            }
            if (votes > bestVotes) { bestVotes = votes; best = i; }
        }
        if (best >= 0 && bestVotes > count / 2) return samples[best];
        return useFeet ? reference : null;
    }

    private static bool Probe(Vector3 p, float above, float below, out PositionalGround surface)
    {
        surface = default;
        if (!BGCollisionModule.RaycastMaterialFilter(p + Vector3.UnitY * above, -Vector3.UnitY,
                out var hit, above + below)) return false;
        var n = hit.Normal;
        if (!float.IsFinite(hit.Point.Y) || !float.IsFinite(n.X) || !float.IsFinite(n.Y)
            || !float.IsFinite(n.Z) || n.Y < 0.60f) return false;
        surface = new(hit.Point, new(-n.X / n.Y, -n.Z / n.Y));
        return true;
    }
}
