using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal enum GuidedMapMask { Playable, Named, Poi, DeepMining }

internal sealed partial class WorldProject
{
    internal IEnumerable<MapLayer> GuidedMaskLayers(GuidedMapMask kind) => kind switch
    {
        GuidedMapMask.Playable => MapLayers.Where(layer => _world.Elements("PlayableArea").Elements("Region")
            .Any(reference => layer.Regions.Any(region => region.Id == (string?)reference.Attribute("Id")))),
        GuidedMapMask.Named => MapLayers.Where(layer => IsGeographicLayer(layer.Id)),
        GuidedMapMask.Poi => MapLayers.Where(layer => layer.Id.StartsWith("WCGuidedPoi", StringComparison.Ordinal) ||
            layer.Id.IndexOf("_WCData_WCGuidedPoi", StringComparison.Ordinal) >= 0 ||
            layer.Regions.Any(region => PointsOfInterest.Any(poi => poi.RegionId == region.Id))),
        GuidedMapMask.DeepMining => MapLayers.Where(IsDeepMiningLayer),
        _ => Enumerable.Empty<MapLayer>()
    };

    internal Action? CaptureGuidedMaskRestore(GuidedMapMask kind)
    {
        // POI layers can coexist. Only the other mask types replace their previous link.
        if (kind == GuidedMapMask.Poi) return null;
        var layers = GuidedMaskLayers(kind).ToArray();
        if (layers.Length == 0) return null;

        var linkName = kind switch
        {
            GuidedMapMask.Playable => "PlayableArea",
            GuidedMapMask.Named => "GeographicRegionData",
            _ => "DeepMinablesRegionData"
        };
        var links = _world.Elements(linkName).ToArray();
        var playableAreaLayerId = _playableAreaLayerId;
        var ids = layers.Select(layer => layer.Id).ToHashSet(StringComparer.Ordinal);
        var profiles = kind == GuidedMapMask.DeepMining ? GuidedDeepMiningBindings(layers).ToArray() : Array.Empty<XElement>();
        var definitions = _world.Elements("RegionSet").Where(set => ids.Contains((string?)set.Attribute("Id") ?? "")).ToArray();
        var keys = definitions.SelectMany(set => set.Descendants()).Attributes("Key").Select(key => key.Value).ToHashSet(StringComparer.Ordinal);
        var names = _mapRegionNames.Where(pair => keys.Contains(pair.Key)).ToArray();
        var text = _mapTextEdits.Where(pair => keys.Contains(pair.Key)).ToArray();
        var textures = _mapLayerTextures.Where(pair => ids.Contains(pair.Key)).ToArray();
        var fieldEdits = MapFields.Where(field => field.Target != null && field.Value != field.Original &&
            field.Target.Parent?.AncestorsAndSelf().Any(element => links.Contains(element) || definitions.Contains(element)) == true)
            .ToArray();

        return () =>
        {
            var replaced = GuidedMaskLayers(kind).ToArray();
            if (replaced.SequenceEqual(layers) && _world.Elements(linkName).SequenceEqual(links)) return;
            if (kind == GuidedMapMask.DeepMining)
                foreach (var profile in GuidedDeepMiningBindings(replaced).ToArray()) RemoveDeepMiningProfile(profile);
            _world.Elements(linkName).Remove();
            foreach (var layer in replaced.Where(layer => !ids.Contains(layer.Id))) RemoveUnusedMapLayer(layer.Id);
            if (kind == GuidedMapMask.Playable) _playableAreaLayerId = playableAreaLayerId;
            _world.Add(links);
            _world.Add(definitions.Where(set => set.Parent == null));
            MapLayers.AddRange(layers.Where(layer => !MapLayers.Contains(layer)));
            foreach (var pair in textures) _mapLayerTextures.TryAdd(pair.Key, pair.Value);
            foreach (var pair in names) _mapRegionNames.TryAdd(pair.Key, pair.Value);
            foreach (var pair in text) _mapTextEdits.TryAdd(pair.Key, pair.Value);
            foreach (var profile in profiles) InsertDeepMiningProfile(profile);
            RefreshMapFields();
            foreach (var edit in fieldEdits)
            {
                var field = MapFields.FirstOrDefault(item => item.Target == edit.Target);
                if (field != null) field.Value = edit.Value;
            }
            _structureChanged = true;
        };
    }

    private IEnumerable<XElement> GuidedDeepMiningBindings(IEnumerable<MapLayer> layers)
    {
        var regionIds = layers.SelectMany(layer => layer.Regions).Select(region => region.Id).ToHashSet(StringComparer.Ordinal);
        return _world.Elements("DeepMinables").Where(item =>
            item.Descendants("Region").Any(region => regionIds.Contains((string?)region.Attribute("Id") ?? "")));
    }

    internal MapLayer AddGuidedRegionLayer(GuidedMapMask kind, byte[] png, bool replaceExisting = false)
    {
        ValidateMapPng(png);
        if (kind == GuidedMapMask.Named)
        {
            var geographicId = AddGeographicLayer(png, replaceExisting);
            return MapLayers.Single(layer => layer.Id == geographicId);
        }
        if (kind != GuidedMapMask.Poi && kind != GuidedMapMask.DeepMining)
            throw new ArgumentException("Choose a POI or deep mining mask.", nameof(kind));
        var previous = kind == GuidedMapMask.DeepMining ? GuidedMaskLayers(kind).FirstOrDefault() : null;
        if (previous != null && !replaceExisting)
            throw new InvalidOperationException("This world already has a deep mining mask.");

        var prefix = kind == GuidedMapMask.Poi ? "WCGuidedPoi" : "WCGuidedDeepMining";
        var suffix = 1;
        string id;
        do { id = prefix + (suffix++).ToString(CultureInfo.InvariantCulture); }
        while (MapLayers.Any(layer => layer.Id == id));
        var path = "Worlds/WC_Blank/Textures/" + id + ".png";
        var layer = new MapLayer(id, path);
        var definition = new XElement("RegionSet", new XAttribute("Id", id),
            new XElement("Texture", new XAttribute("Path", path), new XAttribute("Format", "RGB24"), new XAttribute("LoadType", "OnRequest")));
        AddPlayableRegion(definition, layer, "Background", 0, 0, 0);
        _world.Add(definition);
        MapLayers.Add(layer);
        if (kind == GuidedMapMask.DeepMining)
        {
            if (previous != null)
                foreach (var binding in GuidedDeepMiningBindings(new[] { previous }).ToArray())
                    RemoveDeepMiningProfile(binding);
            _world.Elements("DeepMinablesRegionData").Remove();
            _world.Add(new XElement("DeepMinablesRegionData", new XElement("RegionSet", new XAttribute("Id", id))));
            RemoveUnusedMapLayer(previous?.Id);
            EnsureDeepMiningFallback();
        }
        SetMapLayerTexture(id, png);
        RefreshMapFields();
        return layer;
    }

    internal string AddGuidedPoiRegion(MapLayer layer)
    {
        var definition = _world.Elements("RegionSet").Single(element => (string?)element.Attribute("Id") == layer.Id);
        int index = 1;
        string suffix;
        do { suffix = "_WCGuidedPOI" + (index++).ToString(CultureInfo.InvariantCulture); }
        while (layer.Regions.Any(region => region.Id == layer.Id + suffix));
        var usedColours = new HashSet<int>(layer.Regions.Select(region => (region.R << 16) | (region.G << 8) | region.B));
        int colour = 0x00BFFF;
        while (usedColours.Contains(colour)) colour = (colour + 0x09ED21) & 0xFFFFFF;
        AddPlayableRegion(definition, layer, suffix, (colour >> 16) & 255, (colour >> 8) & 255, colour & 255);
        var id = layer.Id + suffix;
        var name = "Point of interest " + (index - 1).ToString(CultureInfo.InvariantCulture);
        _world.Add(new XElement("PointOfInterest", new XAttribute("Id", id),
            new XElement("Region", new XAttribute("Id", id)), new XElement("Name", new XAttribute("Value", name)),
            new XElement("Description", new XAttribute("Value", ""))));
        PointsOfInterest.Add(new PointOfInterest(id, id, name));
        PointOfInterestCount = PointsOfInterest.Count;
        _structureChanged = true;
        RefreshMapFields();
        return id;
    }
}
