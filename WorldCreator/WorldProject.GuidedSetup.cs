using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private const string GuidedSpawnId = "WC_GuidedLanding";
    private (string Name, byte[] Png)? _modPreview;
    private (string Name, byte[] Png)? _modThumbnail;
    private bool _modPreviewEdited;
    private bool _modThumbnailEdited;
    internal string? ModAuthor { get; set; }
    internal string? ModVersion { get; set; }

    internal Field BaselineTemperature => AtmosphereFields.First(item =>
        item.Label.StartsWith("Atmosphere/GlobalAtmosphere/Temperature/Key", StringComparison.Ordinal)
        && item.Label.EndsWith(" / Value", StringComparison.Ordinal));

    internal bool HasTerrainSpawnSites => _world.Elements("StartLocation").Any(location =>
        (string?)location.Attribute("Id") != GuidedSpawnId && location.Element("Position") != null);

    internal void ApplyGuidedSpawn(string? name, string x, string z, string radius)
    {
        var current = _world.Elements("StartLocation").FirstOrDefault(location => (string?)location.Attribute("Id") == GuidedSpawnId);
        if (name == null)
        {
            if (current == null) return;
            current.Remove();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Enter a landing site name.");
            if (!TryFinite(x, out var east) || !TryFinite(z, out var north) || !TryFinite(radius, out var spread) || spread < 0)
                throw new InvalidOperationException("Enter finite landing coordinates and a spawn radius of zero or more.");
            if (int.TryParse(TerrainWorldSize, NumberStyles.None, CultureInfo.InvariantCulture, out var size) &&
                (Math.Abs(east) + spread > size * .5f || Math.Abs(north) + spread > size * .5f))
                throw new InvalidOperationException("Keep the landing coordinates and their spawn radius within the terrain.");

            var location = new XElement("StartLocation", new XAttribute("Id", GuidedSpawnId),
                new XElement("Name", new XAttribute("Value", name.Trim())),
                new XElement("Description", new XAttribute("Value", "Land at the configured site for this world.")),
                new XElement("Position", new XAttribute("x", east), new XAttribute("y", north)),
                new XElement("SpawnRadius", new XAttribute("Value", spread)));
            if (XNode.DeepEquals(current, location)) return;
            if (current == null) _world.Add(location);
            else current.ReplaceWith(location);
        }
        _structureChanged = true;
        RefreshOptionalSettings();

        static bool TryFinite(string input, out float value) =>
            float.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsNaN(value) && !float.IsInfinity(value);
    }

    internal string ModArtworkName(bool thumbnail) => (thumbnail ? _modThumbnail : _modPreview)?.Name ?? "";

    internal void SetModArtwork(string? path, bool thumbnail)
    {
        (string, byte[])? image = null;
        if (path != null)
        {
            if (thumbnail && new FileInfo(path).Length >= 1_000_000)
                throw new InvalidOperationException("The Workshop thumbnail PNG must be smaller than 1 MB.");
            var png = ReadBoundedPng(path, "Mod artwork");
            if (thumbnail && png.Length >= 1_000_000)
                throw new InvalidOperationException("The Workshop thumbnail PNG must be smaller than 1 MB.");
            image = (Path.GetFileName(path), png);
        }
        if (thumbnail)
        {
            _modThumbnail = image;
            _modThumbnailEdited = true;
        }
        else
        {
            _modPreview = image;
            _modPreviewEdited = true;
        }
        _structureChanged = true;
    }

    private void WriteModArtwork(string folder)
    {
        if (_modPreviewEdited) WriteArtwork("Preview.png", _modPreview?.Png);
        if (_modThumbnailEdited) WriteArtwork("thumb.png", _modThumbnail?.Png);

        void WriteArtwork(string name, byte[]? png)
        {
            var path = Path.Combine(folder, "About", name);
            if (png != null) File.WriteAllBytes(path, png);
            else File.Delete(path);
        }
    }
}
