using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private readonly Dictionary<string, string> _sourceMapText = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _mapTextEdits = new Dictionary<string, string>(StringComparer.Ordinal);
    private Dictionary<string, string>? _installedMapText;

    /// <summary>Reads player-facing text while preserving imported keys and literal values.</summary>
    internal string GetPoiText(PointOfInterest poi, string elementName)
    {
        var element = FindPoi(poi).Element(elementName);
        var literal = (string?)element?.Attribute("Value");
        if (literal != null) return literal;
        var key = (string?)element?.Attribute("Key");
        return key != null && TryGetMapText(key, out var text) ? text : elementName == "Name" ? poi.Id : "";
    }

    /// <summary>Updates readable POI text and creates a missing key from the region without changing imported IDs or keys.</summary>
    internal void SetPoiText(PointOfInterest poi, string elementName, string text)
    {
        if (elementName != "Name" && elementName != "Description") throw new ArgumentException("Select a POI name or description.", nameof(elementName));
        if (GetPoiText(poi, elementName) == text) return;
        var definition = FindPoi(poi);
        var element = definition.Element(elementName);
        if (element == null) { element = new XElement(elementName); definition.Add(element); }
        if (element.Attribute("Value") != null)
            element.SetAttributeValue("Value", text);
        else
        {
            var key = (string?)element.Attribute("Key");
            if (string.IsNullOrWhiteSpace(key)) { key = poi.RegionId + elementName; element.SetAttributeValue("Key", key); }
            _mapTextEdits[key!] = text;
        }
        _structureChanged = true;
    }

    /// <summary>Finds the backing POI without duplicating the player's imported reference records.</summary>
    private XElement FindPoi(PointOfInterest poi) => _world.Descendants("PointOfInterest").First(element => (string?)element.Attribute("Id") == poi.Id);

    /// <summary>Resolves text from edits, custom geographic names or the imported language records.</summary>
    private bool TryGetMapText(string key, out string text) => _mapTextEdits.TryGetValue(key, out text!) ||
        _mapRegionNames.TryGetValue(key, out text!) || _sourceMapText.TryGetValue(key, out text!) ||
        (_installedMapText ??= LoadInstalledMapText()).TryGetValue(key, out text!);

    private Dictionary<string, string> LoadInstalledMapText()
    {
        var translations = new Dictionary<string, string>(StringComparer.Ordinal);
        var path = Path.Combine(_assets, "Language", "english.xml");
        if (!File.Exists(path)) return translations;
        try
        {
            var keys = _world.Elements("RegionSet").Concat(_world.Elements("PointOfInterest"))
                .SelectMany(element => element.Descendants().Attributes("Key")).Select(attribute => attribute.Value).ToHashSet(StringComparer.Ordinal);
            var records = XDocument.Load(path).Root?.Element("Interface")?.Elements("Record") ?? Enumerable.Empty<XElement>();
            foreach (var record in records)
                if ((string?)record.Element("Key") is { } key && keys.Contains(key) && (string?)record.Element("Value") is { } value)
                    translations.TryAdd(key, value);
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Xml.XmlException)
        {
            // A missing game translation can fall back to the region ID.
        }
        return translations;
    }

    /// <summary>Checks that automatically managed POI keys have their corresponding exported English text.</summary>
    private void ValidateMapTextExport(XElement? languageRecords)
    {
        if (_mapTextEdits.Count == 0) return;
        var records = languageRecords?.Elements("Record") ?? Enumerable.Empty<XElement>();
        foreach (var pair in _mapTextEdits)
            if (records.Count(record => (string?)record.Element("Key") == pair.Key && (string?)record.Element("Value") == pair.Value) != 1)
                throw new InvalidDataException("The exported region text is missing or duplicated: " + pair.Key);
    }
}
