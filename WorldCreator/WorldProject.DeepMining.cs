using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private const string IronProfileId = "DeepMinableProfileIron";
    private const string DefaultDeepMiningProfileId = "DefaultDeepMinables";
    private static readonly string[] DeepOreNames =
    {
        "Iron", "Copper", "Silicon", "Gold", "Silver", "Cobalt", "Nickel", "Lead", "Uranium", "Hydrocarbon"
    };
    private XElement? _installedDeepProfiles;

    internal bool IsDeepMiningLayer(MapLayer layer) => layer.Id ==
        (string?)_world.Element("DeepMinablesRegionData")?.Element("RegionSet")?.Attribute("Id");

    internal string AddDeepMiningRegion(MapLayer layer)
    {
        if (!IsDeepMiningLayer(layer)) throw new InvalidOperationException("Select the deep mining mask first.");
        var definition = _world.Elements("RegionSet").Single(element => (string?)element.Attribute("Id") == layer.Id);
        var index = 1;
        while (layer.Regions.Any(region => region.Id == layer.Id + "Ore" + index.ToString(CultureInfo.InvariantCulture))) index++;
        var suffix = "Ore" + index.ToString(CultureInfo.InvariantCulture);
        var colours = layer.Regions.Select(region => (region.R << 16) | (region.G << 8) | region.B).ToHashSet();
        int rgb = 0xF18A27;
        while (rgb == 0 || colours.Contains(rgb)) rgb = (rgb + 0x09ED21) & 0xFFFFFF;
        var id = layer.Id + suffix;
        var profile = NewDeepMiningProfile(id, null);
        var nameKey = "WCDeepOre" + Guid.NewGuid().ToString("N");
        AddPlayableRegion(definition, layer, suffix, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255, nameKey);
        _mapRegionNames.Add(nameKey, "Deep mining region " + index.ToString(CultureInfo.InvariantCulture));
        InsertDeepMiningProfile(profile);
        _structureChanged = true;
        RefreshMapFields();
        return id;
    }

    internal IReadOnlyList<(string Ore, decimal Percent)> GetDeepMiningMix(string regionId)
    {
        var original = FindDeepMiningBinding(regionId) ?? FindDeepMiningFallback();
        var mix = original?.Element("ReagentMix") ??
            FindDeepMiningProfile((string?)original?.Attribute("Id") ?? DefaultDeepMiningProfileId)?.Element("ReagentMix");
        return DeepOreNames.Concat(mix?.Attributes().Where(a => !a.IsNamespaceDeclaration && decimal.TryParse(a.Value,
                NumberStyles.Float, CultureInfo.InvariantCulture, out _)).Select(a => a.Name.LocalName) ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .Select(ore => (ore, decimal.TryParse((string?)mix?.Attribute(ore), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
                ? Math.Min(amount, decimal.MaxValue / 128m) * 100m : 0m)).ToArray();
    }

    internal void SetDeepMiningMix(MapLayer layer, string regionId, IReadOnlyDictionary<string, decimal> percentages)
    {
        if (!IsDeepMiningLayer(layer) || !layer.Regions.Any(region => region.Id == regionId) || regionId == layer.Id + "Background")
            throw new InvalidOperationException("Select a painted deep mining region.");
        var ores = GetDeepMiningMix(regionId).Select(item => item.Ore).ToHashSet(StringComparer.Ordinal);
        if (percentages.Any(pair => !ores.Contains(pair.Key) || pair.Value < 0 || pair.Value > 100))
            throw new InvalidOperationException("Each ore must be between 0% and 100%.");
        var total = percentages.Values.Sum();
        if (total <= 0 || total > 100)
            throw new InvalidOperationException("Enter an ore mix with a total above 0% and at most 100%.");

        var original = FindDeepMiningBinding(regionId);
        var profile = NewDeepMiningProfile(regionId, original);
        var mix = profile.Element("ReagentMix")!;
        foreach (var ore in ores)
            mix.SetAttributeValue(ore, percentages.TryGetValue(ore, out var value) && value > 0 ?
                (value / 100m).ToString(CultureInfo.InvariantCulture) : null);
        InsertDeepMiningProfile(profile, original);
        _structureChanged = true;
        RefreshMapFields();
    }

    internal void EnsureDeepMiningFallback()
    {
        if (FindDeepMiningFallback() != null) return;
        _world.Add(new XElement("DeepMinables", new XAttribute("Id", DefaultDeepMiningProfileId)));
    }

    internal MapLayer.Region AddDeepMiningBackground(MapLayer layer)
    {
        var definition = _world.Elements("RegionSet").Single(element => (string?)element.Attribute("Id") == layer.Id);
        AddPlayableRegion(definition, layer, "Background", 0, 0, 0);
        EnsureDeepMiningFallback();
        return layer.Regions.Last();
    }

    private XElement? FindDeepMiningBinding(string regionId) => _world.Elements("DeepMinables").FirstOrDefault(item =>
        item.Elements("Region").Any(reference => (string?)reference.Attribute("Id") == regionId));

    private XElement? FindDeepMiningFallback() => _world.Elements("DeepMinables").FirstOrDefault(item =>
        !item.Elements("Region").Any() && !item.Elements("Conditions").Any());

    private XElement? FindDeepMiningProfile(string id) =>
        _sourceXml.Elements("DeepMinables").Concat((_installedDeepProfiles ??=
            XDocument.Load(Path.Combine(_assets, "Data", "mineables.xml")).Root!).Elements("DeepMinables"))
        .FirstOrDefault(item => (string?)item.Attribute("Id") == id && item.Element("ReagentMix") != null);

    private XElement NewDeepMiningProfile(string regionId, XElement? original)
    {
        var source = FindDeepMiningProfile((string?)original?.Attribute("Id") ?? IronProfileId);
        var builtIn = FindDeepMiningProfile(IronProfileId);
        var profile = original != null ? new XElement(original) : new XElement("DeepMinables",
            new XElement("Region", new XAttribute("Id", regionId)));
        var id = (string?)original?.Attribute("Id");
        if (id == null || !id.EndsWith("_WCDeepMix", StringComparison.Ordinal))
            profile.SetAttributeValue("Id", regionId + "_WCDeepMix");
        foreach (var name in new[] { "Quantity", "Time", "ReagentMix" })
        {
            if (profile.Element(name) != null) continue;
            var inherited = source?.Element(name) ?? builtIn?.Element(name) ??
                throw new InvalidOperationException("The installed default deep mining profile is incomplete.");
            profile.Add(new XElement(inherited));
        }
        return profile;
    }

    private void InsertDeepMiningProfile(XElement profile, XElement? original = null)
    {
        var firstFallback = FindDeepMiningFallback();
        if (original != null)
        {
            original.AddBeforeSelf(profile);
            RemoveDeepMiningProfile(original);
        }
        else if (firstFallback != null) firstFallback.AddBeforeSelf(profile);
        else _world.Add(profile);
        AddEditableAttributes(ResourceFields, profile, "Deep resources [" + (string?)profile.Attribute("Id") + "]");
    }

    private void RemoveDeepMiningProfile(XElement profile)
    {
        var id = (string?)profile.Attribute("Id");
        profile.Remove();
        if (_world.Elements("DeepMinables").All(item => (string?)item.Attribute("Id") != id))
            ResourceFields.RemoveAll(field => field.Label.StartsWith("Deep resources [" + id + "]", StringComparison.Ordinal));
    }
}
