using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    internal const string StarRuntimeId = "worldcreator.stationeers.runtime";
    private const string StarConfigName = "worldcreator-star.config";
    private const string StarTextureName = "worldcreator-star.png";
    private const int MaxStarTextureBytes = 32 * 1024 * 1024;
    private const int MaxStarTextureDimension = 4096;
    internal const float MinStarDiameter = .1f;
    internal const float MaxStarDiameter = 180f;
    private readonly Dictionary<string, StarAppearance> _customStars = new Dictionary<string, StarAppearance>(StringComparer.Ordinal);
    private string StarPrimaryId => string.IsNullOrWhiteSpace(PrimaryBodyId) ? "Sun" : PrimaryBodyId;
    internal StarAppearance? CustomStar => _customStars.TryGetValue(StarPrimaryId, out var star) ? star : null;

    internal sealed class StarAppearance
    {
        internal readonly string TexturePath;
        internal readonly byte[]? Texture;
        internal readonly float Diameter;
        internal readonly float Glow;
        internal readonly string LightRgb;
        internal readonly string SurfaceRgb;

        /// <summary>Retains a private copy of the selected texture and the parameters used to display it.</summary>
        internal StarAppearance(string texturePath, byte[]? texture, float diameter, float glow, string rgb, string surfaceRgb)
        {
            TexturePath = texturePath;
            Texture = texture;
            Diameter = diameter;
            Glow = glow;
            LightRgb = rgb;
            SurfaceRgb = surfaceRgb;
        }
    }

    /// <summary>Applies a project-owned visual to the selected primary body.</summary>
    internal void SetCustomStar(string texturePath, float diameter, float glow, string rgb, string surfaceRgb = "1,1,1", string? bodyId = null)
    {
        var primary = bodyId ?? StarPrimaryId;
        var appearance = ReadStarAppearance(texturePath, diameter, glow, rgb, surfaceRgb, GetCustomStarAppearance(primary));
        if (appearance == null) _customStars.Remove(primary);
        else _customStars[primary] = appearance;
        _structureChanged = true;
    }

    /// <summary>Restores the selected primary body's stock visuals and drops its export dependency.</summary>
    internal void ClearCustomStar()
    {
        if (_customStars.Remove(StarPrimaryId)) _structureChanged = true;
    }

    /// <summary>Reads the settings for a central body without changing the active orbit.</summary>
    internal StarAppearance? GetCustomStarAppearance(string id) => _customStars.TryGetValue(id, out var star) ? star : null;

    /// <summary>Checks star parameters and snapshots a bounded PNG before changing the draft.</summary>
    private static StarAppearance? ReadStarAppearance(string path, float diameter, float glow, string rgb, string surfaceRgb, StarAppearance? previous = null)
    {
        if (!FiniteRotation(diameter) || diameter < MinStarDiameter || diameter > MaxStarDiameter)
            throw new InvalidOperationException("Star diameter must be 0.1–180.");
        if (!FiniteRotation(glow) || glow < 0 || glow > 8)
            throw new InvalidOperationException("Star glow must be 0–8.");
        if (!TryParseCelestialColour(rgb, out var light))
            throw new InvalidOperationException("Star light RGB must have three values from 0 to 1.");
        if (!TryParseCelestialColour(surfaceRgb, out var tint))
            throw new InvalidOperationException("Star surface RGB must have three values from 0 to 1.");

        if (string.IsNullOrWhiteSpace(path))
        {
            if (diameter == 4f && glow == 1f && light == (1f, 1f, 1f) && tint == (1f, 1f, 1f)) return null;
            return new StarAppearance("", null, diameter, glow, rgb, surfaceRgb);
        }
        if (previous?.TexturePath == path)
            return new StarAppearance(path, previous.Texture, diameter, glow, rgb, surfaceRgb);
        return new StarAppearance(path, ReadCelestialPreviewPng(path), diameter, glow, rgb, surfaceRgb);
    }

    /// <summary>Reads and validates the same bounded PNG bytes used for star exports and draft previews.</summary>
    internal static byte[] ReadCelestialPreviewPng(string path) => ReadBoundedPng(path, "Star textures");

    internal static byte[] ReadBoundedPng(string path, string label)
    {
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a PNG image.");
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length > MaxStarTextureBytes)
            throw new InvalidOperationException(label + " must be at most 32 MiB.");
        if (length < 33)
            throw new InvalidOperationException("PNG header is incomplete.");
        var bytes = new byte[(int)length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var count = file.Read(bytes, offset, bytes.Length - offset);
            if (count == 0) throw new EndOfStreamException("The PNG changed while it was being read.");
            offset += count;
        }
        if (file.ReadByte() != -1)
            throw new IOException("The PNG changed while it was being read.");
        var size = ReadPngSize(bytes);
        if (size.Width > MaxStarTextureDimension || size.Height > MaxStarTextureDimension)
            throw new InvalidOperationException(label + " must be at most 4096 × 4096 pixels.");
        return bytes;
    }

    /// <summary>Restores the project's custom star from an exported world belonging to this source XML.</summary>
    private void LoadCustomStar(string sourceFile)
    {
        var directory = Path.GetDirectoryName(sourceFile)!;
        var path = Path.Combine(directory, StarConfigName);
        if (!File.Exists(path)) return;
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096
            });
            var config = XElement.Load(reader);
            if (config.Name != "CustomStar" || (string?)config.Attribute("Version") != "1"
                || (string?)config.Attribute("WorldId") != (string?)_world.Attribute("Id")
                || (string?)config.Attribute("PrimaryId") != StarPrimaryId) return;
            if ((string?)config.Attribute("Template") == "Janus")
            {
                LoadBlackHoleAppearance(config, directory);
                return;
            }

            var diameter = float.Parse((string?)config.Attribute("Diameter") ?? "", CultureInfo.InvariantCulture);
            var glow = float.Parse((string?)config.Attribute("Glow") ?? "", CultureInfo.InvariantCulture);
            var rgb = (string?)config.Attribute("LightRgb") ?? "";
            var surfaceRgb = (string?)config.Attribute("SurfaceRgb") ?? "1,1,1";
            var texturePath = (bool?)config.Attribute("HasTexture") == false ? "" : Path.Combine(directory, StarTextureName);
            var appearance = ReadStarAppearance(texturePath, diameter, glow, rgb, surfaceRgb);
            if (appearance != null) _customStars[StarPrimaryId] = appearance;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is XmlException
                                      || error is InvalidOperationException || error is FormatException || error is OverflowException)
        {
            throw new InvalidDataException("Could not load the exported custom star: " + error.Message, error);
        }
    }

    /// <summary>Writes the custom star and reconciles its dependency after any existing Workshop metadata has been restored.</summary>
    private void WriteRuntimeVisuals(string package, XElement world, IReadOnlyDictionary<string, string> celestialIds)
    {
        var primaryId = (string?)world.Element("PrimaryBody")?.Attribute("Id");
        var primary = string.IsNullOrWhiteSpace(primaryId) ? "Sun" : primaryId;
        var metadataPath = Path.Combine(package, "About", "About.xml");
        var metadata = XDocument.Load(metadataPath);
        var root = metadata.Root!;
        root.Elements("DependsOn").Where(element => (string?)element.Attribute("ModID") == StarRuntimeId).Remove();
        var gameData = Path.Combine(package, "GameData");
        var requiresRuntime = WriteCustomSkybox(gameData, world);
        if (TerrainPaint is { } paint && Array.Exists(paint.Tiles, tile => tile != 0))
        {
            if (paint.Size.ToString(CultureInfo.InvariantCulture) != TerrainWorldSize)
                throw new InvalidOperationException("Terrain paint matches the previous world size. Restore that terrain or clear its paint before exporting.");
            requiresRuntime |= paint.Write(gameData, (string)world.Attribute("Id")!);
        }
        if (WriteCompanionStar(gameData, world, celestialIds)) requiresRuntime = true;
        var config = new XElement("CustomStar", new XAttribute("Version", "1"),
            new XAttribute("WorldId", (string)world.Attribute("Id")!), new XAttribute("PrimaryId", primary));
        if (WriteBlackHoleAppearance(config, world, gameData, primary))
            requiresRuntime = true;
        else if (_customStars.TryGetValue(primary, out var star))
        {
            if (string.IsNullOrWhiteSpace((string?)world.Element("SunPrefabName")))
                world.SetElementValue("SunPrefabName", "MarsSun");
            config.Add(new XAttribute("Diameter", star.Diameter.ToString("R", CultureInfo.InvariantCulture)),
                new XAttribute("Glow", star.Glow.ToString("R", CultureInfo.InvariantCulture)),
                new XAttribute("LightRgb", star.LightRgb), new XAttribute("SurfaceRgb", star.SurfaceRgb));
            if (star.Texture == null) config.Add(new XAttribute("HasTexture", false));
            else File.WriteAllBytes(Path.Combine(gameData, StarTextureName), star.Texture);
            config.Save(Path.Combine(gameData, StarConfigName));
            requiresRuntime = true;
        }
        if (requiresRuntime) root.Add(new XElement("DependsOn", new XAttribute("ModID", StarRuntimeId)));
        metadata.Save(metadataPath);
    }
}
