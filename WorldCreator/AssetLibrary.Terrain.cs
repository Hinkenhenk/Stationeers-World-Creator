using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WorldCreator;

internal static partial class AssetLibrary
{
    internal const string CompiledTerrainKind = "Compiled terrain";

    internal static LibraryAsset ImportCompiledTerrain(string folder, string? name = null)
    {
        var (files, size) = ReadCompiledTerrain(folder);
        var existing = Load();
        var id = Guid.NewGuid().ToString("N");
        var path = Path.Combine(DirectoryPath, "Assets", id);
        var source = new DirectoryInfo(Path.GetFullPath(folder));
        var label = string.IsNullOrWhiteSpace(name)
            ? (source.Name.Equals("Terrain", StringComparison.OrdinalIgnoreCase) ? source.Parent?.Name ?? source.Name : source.Name)
            : name!;
        var asset = new LibraryAsset(id, label, "Surface", CompiledTerrainKind, id, path, size);
        Directory.CreateDirectory(path);
        try
        {
            foreach (var file in files)
                File.Copy(file, Path.Combine(path, Path.GetFileName(file)));
            Save(existing.Append(asset).Select(AssetElement));
        }
        catch
        {
            foreach (var copy in Directory.EnumerateFiles(path))
                File.Delete(copy);
            Directory.Delete(path);
            throw;
        }
        return asset;
    }

    internal static (string[] Files, int Size) ReadCompiledTerrain(string folder)
    {
        var files = new Dictionary<int, string>();
        var depth = 0;
        foreach (var path in Directory.EnumerateFiles(Path.GetFullPath(folder), "Terrain*.dat"))
        {
            var name = Path.GetFileName(path);
            var number = Regex.Match(name, @"\ATerrain([0-9]+)\.dat\z", RegexOptions.IgnoreCase).Groups[1].Value;
            if (number.Length == 0) continue;
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                number != index.ToString(CultureInfo.InvariantCulture) || !files.TryAdd(index, path))
                throw new InvalidDataException("Terrain chunk names must have unique, unpadded indices.");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Choose terrain chunk files stored in the selected folder.");
            using var input = File.OpenRead(path);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            var chunkDepth = reader.ReadInt32();
            if (chunkDepth < 1 || chunkDepth > 10 || (depth != 0 && chunkDepth != depth))
                throw new InvalidDataException("Terrain chunks have incompatible voxel depths.");
            depth = chunkDepth;
            reader.ReadByte();
        }
        if (!files.ContainsKey(0))
            throw new InvalidDataException("Choose a compiled terrain folder containing Terrain0.dat.");

        var tiles = (int)Math.Sqrt(files.Count);
        if (tiles * tiles != files.Count || (tiles & (tiles - 1)) != 0 || (tiles > 1 && depth != 10))
            throw new InvalidDataException("Choose a complete set saved by Stationeers Terrain Tools.");
        // The game saves only the ground layer of chunks, so every Y bit in the Morton index is zero.
        var mask = 0L;
        for (var level = 1; level < tiles; level <<= 1)
            mask = (mask << 3) | 5;
        if (files.Keys.Any(index => (index & mask) != index))
            throw new InvalidDataException("Terrain chunks do not cover the expected ground tiles.");
        return (files.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray(), tiles * (1 << depth));
    }
}
