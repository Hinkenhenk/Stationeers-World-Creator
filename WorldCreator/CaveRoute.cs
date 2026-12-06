using System;
using System.Collections.Generic;

namespace WorldCreator;

internal sealed class CaveRoute
{
    internal readonly struct Point
    {
        internal Point(float x, float z, float depth) { X = x; Z = z; Depth = depth; }
        internal float X { get; }
        internal float Z { get; }
        internal float Depth { get; }
    }

    internal const int MaximumPoints = 32;
    internal readonly List<Point> Points = new List<Point>();
    internal float Radius = 4;

    // Sample at the tunnel's centreline height in world space, even when the surface above it slopes.
    internal static float DistanceSquared(float x, float y, float z,
        float ax, float ay, float az, float bx, float by, float bz)
    {
        float dx = bx - ax, dy = by - ay, dz = bz - az;
        var length = dx * dx + dy * dy + dz * dz;
        var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy + (z - az) * dz) / length));
        float sx = x - ax - t * dx, sy = y - ay - t * dy, sz = z - az - t * dz;
        return sx * sx + sy * sy + sz * sz;
    }

    internal static byte CutDensity(byte density, float distanceSquared, float radius)
    {
        if (distanceSquared >= (radius + .5f) * (radius + .5f)) return density;
        var outside = Math.Max(0, Math.Sqrt(distanceSquared) - radius + .5);
        return Math.Min(density, (byte)(outside * 255));
    }
}
