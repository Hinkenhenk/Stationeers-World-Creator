using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private const string CompanionConfig = "worldcreator-companion-star.config";
    private const string CompanionTexture = "worldcreator-companion-star.png";
    internal XElement? CompanionSettings { get; private set; }
    private byte[]? _companionTexture;

    internal void SetCompanionFeature(string key, bool enabled)
    {
        CompanionSettings?.SetAttributeValue(key, enabled);
        _structureChanged = true;
    }

    private void LoadCompanionStar(string sourceFile)
    {
        var directory = Path.GetDirectoryName(sourceFile)!;
        var path = Path.Combine(directory, CompanionConfig);
        if (!File.Exists(path)) return;
        using var reader = XmlReader.Create(path, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096
        });
        var settings = XElement.Load(reader);
        if ((string?)settings.Attribute("WorldId") != (string?)_world.Attribute("Id")) return;
        if (settings.Name != "CompanionStar" || (string?)settings.Attribute("Version") != "1")
            throw new InvalidDataException("Unsupported companion star descriptor.");
        var bodyId = (string?)settings.Attribute("BodyId");
        if (string.IsNullOrWhiteSpace(bodyId) ||
            _world.Element("CelestialBodies")?.Elements("RockyBody").Any(body => (string?)body.Attribute("Id") == bodyId) != true)
            throw new InvalidDataException("The companion star must reference a visible orbiting body in this world.");
        _companionTexture = ReadCelestialPreviewPng(Path.Combine(directory, CompanionTexture));
        CompanionSettings = settings;
    }

    private bool WriteCompanionStar(string gameData, XElement world, IReadOnlyDictionary<string, string> celestialIds)
    {
        if (CompanionSettings == null || _companionTexture == null) return false;
        var sourceId = (string)CompanionSettings.Attribute("BodyId")!;
        var bodyId = celestialIds.TryGetValue(sourceId, out var exportedId) ? exportedId : sourceId;
        if (world.Element("CelestialBodies")?.Elements("RockyBody").Any(body => (string?)body.Attribute("Id") == bodyId) != true)
            throw new InvalidOperationException("The exported world is missing the configured companion star.");
        var copy = new XElement(CompanionSettings);
        copy.SetAttributeValue("WorldId", (string?)world.Attribute("Id"));
        copy.SetAttributeValue("BodyId", bodyId);
        var legacyDefault = (float?)copy.Attribute("Irradiance") > 0;
        foreach (var flag in new[] { "TerrainLight", "LensFlare", "SolarPower" })
            copy.SetAttributeValue(flag, (bool?)copy.Attribute(flag) ?? legacyDefault);
        copy.SetAttributeValue("SolarHeating", (bool?)copy.Attribute("SolarHeating") ?? false);
        File.WriteAllBytes(Path.Combine(gameData, CompanionTexture), _companionTexture);
        copy.Save(Path.Combine(gameData, CompanionConfig));
        return true;
    }
}
