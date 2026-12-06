using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    internal TerrainPaintData? TerrainPaint { get; set; }
    internal void MarkTerrainPaintEdited() => _structureChanged = true;

    private static readonly HashSet<XName> TerrainPresetRecords = new HashSet<XName>
    {
        "TerrainSettings", "TerrainPrefabName", "PreviewButton", "RegionSet", "GeographicRegionData", "DeepMinablesRegionData",
        "PlayableArea", "PointOfInterest", "StartLocation", "RandomStartLocation", "Minables", "DeepMinables"
    };

    internal bool UsesBuiltInTerrain { get; private set; }
    internal LibraryAsset? SelectedLibraryTerrain { get; private set; }
    private int? _builtTerrainSize;
    internal int? CompiledTerrainSize => SelectedLibraryTerrain?.TerrainSize ?? _builtTerrainSize;
    internal string? CurrentTerrainFolder
    {
        get
        {
            if (CompiledTerrainFiles.Count > 0) return Path.GetDirectoryName(CompiledTerrainFiles[0]);
            var path = ResolveImportedAsset((string?)_world.Element("TerrainSettings")?.Attribute("Path"));
            if (string.IsNullOrWhiteSpace(path)) return null;
            var fullPath = Path.IsPathRooted(path) ? path : Path.Combine(_assets, path);
            return Directory.Exists(fullPath) ? fullPath : null;
        }
    }

    internal void UseLibraryTerrain(LibraryAsset? terrain)
    {
        if (terrain == null)
        {
            if (CompiledTerrainFiles.Count == 0) return;
            CompiledTerrainFiles.Clear();
        }
        else
        {
            if (_world.Element("TerrainSettings") == null)
                throw new InvalidOperationException("This world has no terrain settings.");
            var (files, size) = AssetLibrary.ReadCompiledTerrain(terrain.FullPath);
            if (size != terrain.TerrainSize)
                throw new InvalidDataException("This terrain differs from its library entry. Import it again.");
            CompiledTerrainFiles.Clear();
            CompiledTerrainFiles.AddRange(files);
        }
        _builtTerrainSize = null;
        SelectedLibraryTerrain = terrain;
        _structureChanged = true;
    }
    internal bool HasGuidedTerrain => UsesBuiltInTerrain || CompiledTerrainFiles.Count > 0;
    private bool NeedsBlankTerrainPath => _isBlankProject && !UsesBuiltInTerrain;

    internal void UseBuiltInTerrain(string sourceFile)
    {
        var world = XDocument.Load(Path.Combine(_assets, "Worlds", sourceFile)).Root?.Element("WorldSettings")?.Element("World");
        var terrainPath = (string?)world?.Element("TerrainSettings")?.Attribute("Path");
        if (world == null || string.IsNullOrWhiteSpace(terrainPath) ||
            !Directory.Exists(Path.Combine(_assets, terrainPath.Replace('/', Path.DirectorySeparatorChar))))
            throw new InvalidOperationException("The selected world's compiled terrain is unavailable.");
        ReplaceTerrainRecords(world);
        CompiledTerrainFiles.Clear();
        _builtTerrainSize = null;
        SelectedLibraryTerrain = null;
        TerrainSourceFiles.Remove("Heightmap");
        UsesBuiltInTerrain = true;
    }

    internal void UseGuidedCompiledTerrain(string folder, int? size = null)
    {
        SetCompiledTerrainFolder(folder, size);
        if (!UsesBuiltInTerrain) return;
        ReplaceTerrainRecords(CreateBlankWorld());
        UsesBuiltInTerrain = false;
    }

    private void ReplaceTerrainRecords(XElement template)
    {
        var records = template.Elements().Where(element => TerrainPresetRecords.Contains(element.Name)).Select(element => new XElement(element)).ToArray();
        _world.Elements().Where(element => TerrainPresetRecords.Contains(element.Name)).Remove();
        _world.Add(records);
        _mapLayerTextures.Clear();
        _mapRegionNames.Clear();
        _mapTextEdits.Clear();
        _installedMapText = null;
        MapLayers.Clear();
        PointsOfInterest.Clear();
        TerrainSummary.Clear();
        ResourceFields.Clear();
        InitializeMapSettings();
        InitializeResourceFields();
        RefreshOptionalSettings();
        _structureChanged = true;
    }

    /// <summary>Validates a terrain input file and records its intended import role.</summary>
    internal void SetTerrainSource(string kind, string path)
    {
        if (kind != "Heightmap" && kind != "Crust" && kind != "Cracks" && kind != "Lava")
            throw new InvalidOperationException("Unknown terrain source type.");
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Terrain source file not found.", fullPath);
        if (kind == "Heightmap")
        {
            var settings = _world.Element("TerrainSettings") ?? throw new InvalidOperationException("The template has no TerrainSettings.");
            var size = CompiledTerrainSize ?? (int? )settings.Attribute("WorldSize") ?? 4096;
            if (new FileInfo(fullPath).Length != (long)size * size * 4)
                throw new InvalidOperationException("Heightmap must be a headerless " + size + "x" + size + " little-endian float32 file (" + ((long)size * size * 4).ToString("N0", CultureInfo.InvariantCulture) + " bytes). The game terrain tool is the source of truth for its terrain size.");
            ValidateHeightmapSamples(fullPath);
        }
        else
            ReadTerrainPngSize(fullPath);
        TerrainSourceFiles[kind] = fullPath;
        _structureChanged = true;
    }

    /// <summary>Rejects heightmaps with unsupported sample sizes or non-finite height values.</summary>
    private static void ValidateHeightmapSamples(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[64 * 1024];
        var remainder = 0;
        long sample = 0;
        while (true)
        {
            var read = stream.Read(buffer, remainder, buffer.Length - remainder);
            if (read == 0)
                break;
            var bytes = remainder + read;
            var completeBytes = bytes - bytes % 4;
            for (var offset = 0; offset < completeBytes; offset += 4, sample++)
            {
                var value = BitConverter.ToSingle(buffer, offset);
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new InvalidOperationException("Heightmap contains a non-finite float at sample " + sample.ToString(CultureInfo.InvariantCulture) + ".");
            }

            remainder = bytes - completeBytes;
            if (remainder > 0)
                Array.Copy(buffer, completeBytes, buffer, 0, remainder);
        }
    }

    /// <summary>Validates and records the compiled terrain chunks to package with the world.</summary>
    internal void SetCompiledTerrainFolder(string folder, int? size = null)
    {
        var fullPath = Path.GetFullPath(folder);
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException("Compiled terrain folder not found.");
        var files = Directory.GetFiles(fullPath, "Terrain*.dat", SearchOption.TopDirectoryOnly).Where(f => Regex.IsMatch(Path.GetFileName(f), @"^Terrain\d+\.dat$", RegexOptions.IgnoreCase))
            .OrderBy(f => int.Parse(Regex.Match(Path.GetFileName(f), @"\d+").Value, CultureInfo.InvariantCulture))
            .ToList();
        if (files.Count == 0)
            throw new InvalidOperationException("Folder must contain at least one indexed Terrain<number>.dat file.");
        if (files.Any(f => new FileInfo(f).Length == 0))
            throw new InvalidOperationException("Compiled terrain files cannot be empty.");
        CompiledTerrainFiles.Clear();
        CompiledTerrainFiles.AddRange(files);
        _builtTerrainSize = size;
        SelectedLibraryTerrain = null;
        _structureChanged = true;
    }

    internal void LinkHeightmapTerrain(string folder, string source, int size, bool guided)
    {
        if (guided) UseGuidedCompiledTerrain(folder, size);
        else SetCompiledTerrainFolder(folder, size);
        TerrainSourceFiles["Heightmap"] = source;
    }
}
