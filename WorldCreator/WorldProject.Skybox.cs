using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private const string SkyboxConfigName = "worldcreator-skybox.config";
    private const string SkyboxTextureName = "worldcreator-skybox.png";

    internal sealed class SkyboxAppearance
    {
        internal string Name { get; }
        internal string TexturePath { get; }
        internal string Tint { get; }
        internal byte[]? Texture { get; }

        internal SkyboxAppearance(string name, string path, string tint, byte[]? texture)
        {
            Name = name;
            TexturePath = path;
            Tint = tint;
            Texture = texture;
        }
    }

    internal SkyboxAppearance? CustomSkybox { get; private set; }

    internal void SetCustomSkybox(string name, string path, string tint)
    {
        var appearance = ReadSkyboxAppearance(name, path, tint, CustomSkybox);
        if (appearance == null && CustomSkybox == null) return;
        CustomSkybox = appearance;
        _structureChanged = true;
    }

    internal void SaveSkyboxPreset()
    {
        var skybox = CustomSkybox ?? throw new InvalidOperationException("Choose a panorama or a sky tint first.");
        CreatedAssetLibrary.Save(skybox.Name, CreatedAssetKind.Skybox, SkyboxSettingsXml(skybox), skybox.Texture);
    }

    internal void UseSkyboxPreset(CreatedAssetPreset preset)
    {
        if (preset.Kind != CreatedAssetKind.Skybox || preset.Settings.Name != "CustomSkybox")
            throw new InvalidOperationException("The preset does not contain a skybox.");
        SetCustomSkybox(preset.Name, preset.TexturePath, (string?)preset.Settings.Attribute("Tint") ?? "");
    }

    private static SkyboxAppearance? ReadSkyboxAppearance(string name, string path, string tint, SkyboxAppearance? current = null)
    {
        if (!TryParseCelestialColour(tint, out var colour))
            throw new InvalidOperationException("Sky tint needs three RGB values from 0 to 1.");
        if (string.IsNullOrWhiteSpace(path) && colour == (1f, 1f, 1f)) return null;
        name = name.Trim();
        if (name.Length == 0 || name.Length > 80)
            throw new InvalidOperationException("Enter a skybox name of up to 80 characters.");
        byte[]? image = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            image = current?.Texture != null && current.TexturePath == path ? current.Texture : ReadCelestialPreviewPng(path);
            var size = ReadPngSize(image);
            if (size.Width != size.Height * 2)
                throw new InvalidOperationException("Choose a 2:1 panoramic PNG, up to 4096 × 2048 and 32 MiB.");
        }
        return new SkyboxAppearance(name, image == null ? "" : path, tint, image);
    }

    private static XElement SkyboxSettingsXml(SkyboxAppearance appearance) => new XElement("CustomSkybox",
        new XAttribute("Version", "1"), new XAttribute("Name", appearance.Name),
        new XAttribute("Tint", appearance.Tint), new XAttribute("HasTexture", appearance.Texture != null));

    private void LoadCustomSkybox(string sourceFile)
    {
        var directory = Path.GetDirectoryName(sourceFile)!;
        var config = Path.Combine(directory, SkyboxConfigName);
        if (!File.Exists(config)) return;
        using var reader = XmlReader.Create(config, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096
        });
        var settings = XElement.Load(reader);
        if ((string?)settings.Attribute("WorldId") != (string?)_world.Attribute("Id")) return;
        if (settings.Name != "CustomSkybox" || (string?)settings.Attribute("Version") != "1")
            throw new InvalidDataException("Unsupported custom skybox descriptor.");
        var texture = (bool?)settings.Attribute("HasTexture") == true ? Path.Combine(directory, SkyboxTextureName) : "";
        CustomSkybox = ReadSkyboxAppearance((string?)settings.Attribute("Name") ?? "Custom skybox",
            texture, (string?)settings.Attribute("Tint") ?? "");
    }

    private bool WriteCustomSkybox(string gameData, XElement world)
    {
        if (CustomSkybox == null) return false;
        var config = SkyboxSettingsXml(CustomSkybox);
        config.SetAttributeValue("WorldId", (string?)world.Attribute("Id"));
        config.Save(Path.Combine(gameData, SkyboxConfigName));
        if (CustomSkybox.Texture != null)
            File.WriteAllBytes(Path.Combine(gameData, SkyboxTextureName), CustomSkybox.Texture);
        return true;
    }
}
