using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal enum CreatedAssetKind { Star, Planet, BlackHole, SpaceMap, Skybox }

internal sealed class CreatedAssetPreset
{
    internal readonly string Name;
    internal readonly CreatedAssetKind Kind;
    internal readonly XElement Settings;
    internal readonly string TexturePath;

    internal CreatedAssetPreset(string name, CreatedAssetKind kind, XElement settings, string texturePath)
    {
        Name = name;
        Kind = kind;
        Settings = settings;
        TexturePath = texturePath;
    }
}

internal static class CreatedAssetLibrary
{
    internal static string DirectoryPath => Path.Combine(AssetLibrary.DirectoryPath, "Created");

    internal static IReadOnlyList<CreatedAssetPreset> Load()
    {
        if (!Directory.Exists(DirectoryPath)) return Array.Empty<CreatedAssetPreset>();
        var presets = new List<CreatedAssetPreset>();
        foreach (var folder in Directory.EnumerateDirectories(DirectoryPath))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            try
            {
                using var reader = XmlReader.Create(Path.Combine(folder, "preset.xml"), new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 1024 * 1024
                });
                var preset = XElement.Load(reader);
                var name = (string?)preset.Attribute("Name");
                if (preset.Name != "AssetPreset" || (string?)preset.Attribute("Version") != "1" ||
                    string.IsNullOrWhiteSpace(name) || name!.Length > 80 ||
                    !Enum.TryParse((string?)preset.Attribute("Kind"), out CreatedAssetKind kind) || !Enum.IsDefined(typeof(CreatedAssetKind), kind) ||
                    preset.Elements().Count() != 1) continue;
                var texture = (bool?)preset.Attribute("HasTexture") == true ? Path.Combine(folder, "surface.png") : "";
                if (texture.Length > 0 && !File.Exists(texture)) continue;
                presets.Add(new CreatedAssetPreset(name, kind, preset.Elements().Single(), texture));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is XmlException || error is FormatException)
            { /* An unreadable preset should not hide the rest of the library. */ }
        }
        return presets.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static void Save(string name, CreatedAssetKind kind, XElement settings, byte[]? texture = null)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > 80) throw new InvalidOperationException("Enter a preset name of up to 80 characters.");
        var folder = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N"));
        var temporary = folder + ".tmp";
        Directory.CreateDirectory(temporary);
        try
        {
            new XElement("AssetPreset", new XAttribute("Version", "1"), new XAttribute("Kind", kind),
                new XAttribute("Name", name), new XAttribute("HasTexture", texture != null), new XElement(settings))
                .Save(Path.Combine(temporary, "preset.xml"));
            if (texture != null) File.WriteAllBytes(Path.Combine(temporary, "surface.png"), texture);
            Directory.Move(temporary, folder);
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                File.Delete(Path.Combine(temporary, "preset.xml"));
                File.Delete(Path.Combine(temporary, "surface.png"));
                Directory.Delete(temporary);
            }
        }
    }
}
