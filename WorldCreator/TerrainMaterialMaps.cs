using System;
using System.IO;
using UnityEngine;

namespace WorldCreator;

internal static class TerrainMaterialMaps
{
    private const int Size = TerrainPaintData.TextureSize;

    internal static byte[] Prepare(string path, int map)
    {
        var source = Decode(WorldProject.ReadBoundedPng(path, "Terrain material maps"), map);
        try
        {
            var pixels = new Color32[Size * Size];
            for (var z = 0; z < Size; z++)
            for (var x = 0; x < Size; x++)
            {
                var sample = source.GetPixelBilinear((x + 0.5f) / Size, (z + 0.5f) / Size);
                pixels[z * Size + x] = map == 1 ? Normalize(sample.r, sample.g, sample.b)
                    : map == 2 ? new Color(sample.r, sample.r, sample.r, 1f) : sample;
            }
            return Encode(pixels, map);
        }
        finally { UnityEngine.Object.Destroy(source); }
    }

    internal static byte[][] Blend(byte[][][] sources, float[] weights)
    {
        if (sources.Length == 1) return sources[0];
        var maps = new byte[TerrainPaintData.MapNames.Length][];
        for (var map = 0; map < maps.Length; map++)
        {
            var pixels = new Color32[sources.Length][];
            for (var source = 0; source < sources.Length; source++)
            {
                var texture = Decode(sources[source][map], map);
                try { pixels[source] = texture.GetPixels32(); }
                finally { UnityEngine.Object.Destroy(texture); }
            }
            var output = new Color32[Size * Size];
            for (var i = 0; i < output.Length; i++)
            {
                var r = 0f;
                var g = 0f;
                var b = 0f;
                for (var source = 0; source < sources.Length; source++)
                {
                    var pixel = pixels[source][i];
                    var color = (Color)pixel;
                    if (map == 0) color = color.linear;
                    r += color.r * weights[source];
                    g += color.g * weights[source];
                    b += color.b * weights[source];
                }
                output[i] = map == 1 ? Normalize(r, g, b)
                    : map == 0 ? new Color(r, g, b, 1f).gamma : new Color(r, g, b, 1f);
            }
            maps[map] = Encode(output, map);
        }
        return maps;
    }

    private static Color32 Normalize(float r, float g, float b)
    {
        var normal = new Vector3(r * 2 - 1, g * 2 - 1, b * 2 - 1);
        normal = normal.sqrMagnitude < 0.0001f ? Vector3.forward : normal.normalized;
        return new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
    }

    private static Texture2D Decode(byte[] png, int map)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, map != 0);
        if (texture.LoadImage(png)) return texture;
        UnityEngine.Object.Destroy(texture);
        throw new InvalidDataException("A terrain material map could not be decoded.");
    }

    private static byte[] Encode(Color32[] pixels, int map)
    {
        var texture = new Texture2D(Size, Size, TextureFormat.RGB24, false, map != 0);
        try
        {
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture.EncodeToPNG();
        }
        finally { UnityEngine.Object.Destroy(texture); }
    }
}
