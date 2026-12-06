using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WorldCreator;

internal sealed class TerrainHeightmap
{
    internal const int PreviewSize = 128;
    internal readonly int Size;
    internal readonly float Lowest;
    internal readonly float Highest;
    internal readonly float[] Preview;
    internal bool NeedsNormalizing => Lowest < 0 || Highest > 1;

    private TerrainHeightmap(int size, float lowest, float highest, float[] preview)
    {
        Size = size;
        Lowest = lowest;
        Highest = highest;
        Preview = preview;
    }

    internal static TerrainHeightmap Read(string path, out byte[] bytes)
    {
        using var stream = File.OpenRead(path);
        var size = SizeFromLength(stream.Length);
        using var reader = new BinaryReader(stream);
        bytes = reader.ReadBytes(size * size * 4);
        if (bytes.Length != size * size * 4 || stream.ReadByte() != -1)
            throw new InvalidDataException("The heightmap changed while it was being read.");

        var samples = MemoryMarshal.Cast<byte, float>(bytes);
        var low = float.MaxValue;
        var high = float.MinValue;
        foreach (var sample in samples)
        {
            if (float.IsNaN(sample) || float.IsInfinity(sample))
                throw new InvalidDataException("Use a little-endian World Machine RAW-FP32 export with finite elevations.");
            low = Math.Min(low, sample);
            high = Math.Max(high, sample);
        }

        var preview = new float[PreviewSize * PreviewSize];
        var step = size / PreviewSize;
        for (var z = 0; z < PreviewSize; z++)
        for (var x = 0; x < PreviewSize; x++)
            preview[z * PreviewSize + x] = samples[(z * step + step / 2) * size + x * step + step / 2];
        return new TerrainHeightmap(size, low, high, preview);
    }

    private static int SizeFromLength(long bytes)
    {
        for (var size = 1024; size <= 8192; size *= 2)
            if (bytes == (long)size * size * 4) return size;
        throw new InvalidDataException("Choose a square RAW-FP32 heightmap with 1024, 2048, 4096 or 8192 samples per side.");
    }

    internal float Normalized(float sample)
    {
        if (!NeedsNormalizing) return sample;
        return Lowest == Highest ? 0f : (float)(((double)sample - Lowest) / ((double)Highest - Lowest));
    }

    internal void PrepareCompilerBytes(byte[] bytes, bool flip)
    {
        if (NeedsNormalizing)
        {
            var samples = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            for (var i = 0; i < samples.Length; i++) samples[i] = Normalized(samples[i]);
        }
        if (!flip) return;
        var stride = Size * 4;
        var row = new byte[stride];
        for (var z = 0; z < Size / 2; z++)
        {
            var a = z * stride;
            var b = (Size - 1 - z) * stride;
            Buffer.BlockCopy(bytes, a, row, 0, stride);
            Buffer.BlockCopy(bytes, b, bytes, a, stride);
            Buffer.BlockCopy(row, 0, bytes, b, stride);
        }
    }

    internal static int CompilerMaximum(int low, int high)
    {
        if (low < 2 || low >= high || high > 1023 || high - low > 895)
            throw new InvalidOperationException("Set heights between 2 and 1023 m, with a rise of at most 895 m.");
        // The native importer subtracts 128 from its maximum before applying the height range.
        return high - low + 128;
    }

    internal static string OutputFolder(string directory, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.EndsWith(".", StringComparison.Ordinal) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException("Enter a valid terrain folder name.");
        var path = Path.Combine(Path.GetFullPath(directory), name);
        if (Directory.Exists(path) || File.Exists(path))
            throw new IOException("That terrain folder name is already in use. Choose another name.");
        return path;
    }
}
