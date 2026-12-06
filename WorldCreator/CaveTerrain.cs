using System;
using System.Collections.Generic;
using System.IO;
using TerrainSystem;
using UnityEngine;

namespace WorldCreator;

internal sealed class CaveTerrain
{
    private const int MinimumHeight = 2;
    private const int CandidateLimit = 3_000_000;
    private readonly VoxelOctree _tree;
    internal int Size => 1 << _tree.MaxDepth;

    internal CaveTerrain(VoxelOctree tree) => _tree = tree;

    internal float Surface(float x, float z)
    {
        int ix = Mathf.Clamp(Mathf.RoundToInt(x), 0, Size - 1);
        int iz = Mathf.Clamp(Mathf.RoundToInt(z), 0, Size - 1);
        for (int y = Math.Min(1023, Size - 1); y >= MinimumHeight;)
        {
            var sample = _tree.Get(ix, y, iz, out _, out _);
            if (sample.Density >= 128) return y + .5f;
            int step = 1 << (_tree.MaxDepth - Math.Max(0, (int)sample.Depth));
            y = y / step * step - 1;
        }
        return MinimumHeight;
    }

    internal Vector3 Centre(CaveRoute.Point point)
    {
        float x = point.X * (Size - 1), z = point.Z * (Size - 1);
        return new Vector3(x, Surface(x, z) - point.Depth, z);
    }

    internal string Bake(IReadOnlyList<CaveRoute> routes, string parent)
    {
        VoxelTerrain.SetMaxDepth(_tree);
        var cuts = new List<(Vector3 Start, Vector3 End, Vector3Int Min, Vector3Int Max, float Radius)>();
        long cost = 0;
        int top = Math.Min(1023, Size - 1);
        foreach (var route in routes)
        {
            if (route.Points.Count < 2)
                throw new InvalidOperationException("Give each cave at least two points before baking.");
            var start = Centre(route.Points[0]);
            for (int i = 1; i < route.Points.Count; i++)
            {
                var end = Centre(route.Points[i]);
                if (Math.Min(start.y, end.y) - route.Radius < MinimumHeight)
                    throw new InvalidOperationException("A cave crosses bedrock. Reduce the depth or radius.");
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / 8));
                var margin = Vector3.one * (route.Radius + .5f);
                for (int step = 0; step < steps; step++)
                {
                    var a = Vector3.Lerp(start, end, (float)step / steps);
                    var b = Vector3.Lerp(start, end, (float)(step + 1) / steps);
                    var min = Vector3Int.CeilToInt(Vector3.Max(new Vector3(0, MinimumHeight, 0), Vector3.Min(a, b) - margin));
                    var max = Vector3Int.FloorToInt(Vector3.Min(new Vector3(Size - 1, top, Size - 1), Vector3.Max(a, b) + margin));
                    cost += (long)(max.x - min.x + 1) * (max.y - min.y + 1) * (max.z - min.z + 1);
                    if (cost > CandidateLimit)
                        throw new InvalidOperationException("This cave layout is too large for one bake. Shorten the routes or reduce their radius.");
                    cuts.Add((a, b, min, max, route.Radius));
                }
                start = end;
            }
        }

        var original = new Dictionary<Vector3Int, NodeInfo>();
        try
        {
            foreach (var cut in cuts)
            for (int z = cut.Min.z; z <= cut.Max.z; z++)
            for (int y = cut.Min.y; y <= cut.Max.y; y++)
            for (int x = cut.Min.x; x <= cut.Max.x; x++)
            {
                var distance = CaveRoute.DistanceSquared(x, y, z, cut.Start.x, cut.Start.y, cut.Start.z,
                    cut.End.x, cut.End.y, cut.End.z);
                if (distance >= (cut.Radius + .5f) * (cut.Radius + .5f)) continue;
                var sample = _tree.Get(x, y, z, out _, out _);
                var density = CaveRoute.CutDensity(sample.Density, distance, cut.Radius);
                if (density >= sample.Density) continue;
                var point = new Vector3Int(x, y, z);
                original.TryAdd(point, sample);
                _tree.SetDensity(point, density);
            }
            if (routes.Count > 0 && original.Count == 0)
                throw new InvalidOperationException("No rock was cut. Move the cave into the terrain before baking.");

            var folder = Path.Combine(parent, "CaveTerrain-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { _tree.Serialize(folder); }
            catch
            {
                foreach (var file in Directory.EnumerateFiles(folder, "Terrain*.dat")) File.Delete(file);
                Directory.Delete(folder);
                throw;
            }
            return folder;
        }
        finally
        {
            // Re-baking must start from the imported terrain, including where a waypoint was moved or a cave deleted.
            foreach (var voxel in original)
                _tree.SetDensity(voxel.Key, voxel.Value.Density, true, voxel.Value.NodeType);
        }
    }
}
