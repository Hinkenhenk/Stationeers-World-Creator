using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    internal void SaveCelestialPreset(CreatedAssetKind kind, string id, string name)
    {
        if (kind == CreatedAssetKind.Planet)
        {
            var entry = CelestialCatalog.Entries[id];
            var definition = new XElement(entry.Definition!);
            var reference = new XElement(entry.Reference!);
            var texture = reference.Element("Texture")?.Attribute("Path");
            byte[]? bytes = null;
            if (texture != null && Path.IsPathRooted(texture.Value))
            {
                var path = Path.GetFullPath(texture.Value);
                if (!_celestialSurfaceData.TryGetValue(path, out bytes))
                    bytes = ReadOrbitingBodyTexture(path);
                texture.Value = DefaultCelestialSurface;
            }
            ValidateCreatedAssetPaths(definition, reference);
            CreatedAssetLibrary.Save(name, kind, new XElement("OrbitalBody", definition, reference), bytes);
            return;
        }

        var sunlight = id == StarPrimaryId ? PrimaryIrradianceDraft :
            (string?)CelestialCatalog.Entries[id].Primary?.Attribute("SolarConstant");
        var settings = new XElement("CentralBody", new XAttribute("Irradiance",
            string.IsNullOrWhiteSpace(sunlight) ? DefaultPrimaryIrradiance.ToString(CultureInfo.InvariantCulture) : sunlight));
        if (kind == CreatedAssetKind.BlackHole)
        {
            var prefab = JanusSkyboxPrefab ?? throw new InvalidOperationException("Select a black hole first.");
            var disk = CustomBlackHole;
            settings.Add(new XAttribute("Scale", (string?)prefab.Element("Scale")?.Element("x") ?? "70"),
                new XAttribute("Tint", disk?.Tint ?? JanusTint));
            for (var i = 0; i < JanusControls.Length; i++)
                settings.Add(new XAttribute(JanusControls[i].Property, disk?.Values[i] ?? JanusControls[i].Default));
            CreatedAssetLibrary.Save(name, kind, settings, disk?.Texture);
        }
        else
        {
            var star = GetCustomStarAppearance(id);
            settings.Add(new XAttribute("SunPrefab", SunPrefabForBody(id)), new XAttribute("Diameter", star?.Diameter ?? 4f),
                new XAttribute("Glow", star?.Glow ?? 1f), new XAttribute("LightRgb", star?.LightRgb ?? "1,1,1"),
                new XAttribute("SurfaceRgb", star?.SurfaceRgb ?? "1,1,1"));
            CreatedAssetLibrary.Save(name, kind, settings, star?.Texture);
        }
    }

    internal string AddCelestialPreset(CreatedAssetPreset preset)
    {
        var name = preset.Name;
        var existing = AvailableCelestialIds().ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var suffix = 2; existing.Contains(name.Replace(' ', '_')); suffix++)
            name = preset.Name.Substring(0, Math.Min(preset.Name.Length, 34)).TrimEnd() + " " + suffix;
        var settings = preset.Settings;
        double Number(XElement element, string attribute) => (double?)element.Attribute(attribute)
            ?? throw new InvalidOperationException("The preset is missing " + attribute + ".");
        string Text(XElement element, string attribute) => (string?)element.Attribute(attribute)
            ?? throw new InvalidOperationException("The preset is missing " + attribute + ".");

        switch (preset.Kind)
        {
            case CreatedAssetKind.Star when settings.Name == "CentralBody":
                return CreateCentralCelestial(name, Number(settings, "Irradiance"), preset.TexturePath, (float)Number(settings, "Diameter"),
                    (float)Number(settings, "Glow"), Text(settings, "LightRgb"), Text(settings, "SurfaceRgb"), Text(settings, "SunPrefab"));
            case CreatedAssetKind.BlackHole when settings.Name == "CentralBody":
                return CreateBlackHole(name, Number(settings, "Irradiance"), (float)Number(settings, "Scale"), preset.TexturePath,
                    Text(settings, "Tint"), JanusControls.Select(control => (float)Number(settings, control.Property)).ToArray());
            case CreatedAssetKind.Planet when settings.Name == "OrbitalBody":
                var definition = settings.Element("CelestialBody");
                var reference = settings.Elements().SingleOrDefault(element => element != definition);
                var orbit = definition?.Element("Orbit");
                var colour = definition?.Element("Color");
                if (definition == null || reference == null || orbit == null || colour == null)
                    throw new InvalidOperationException("The preset is missing orbital settings.");
                ValidateCreatedAssetPaths(definition, reference);
                var parent = Text(reference, "Parent");
                if (!existing.Contains(parent)) parent = PrimaryBodyId;
                var kilometres = orbit.Attribute("SemiMajorAxisKm") != null;
                var rgb = string.Join(",", new[] { Text(colour, "r"), Text(colour, "g"), Text(colour, "b") });
                return CreateCelestialBody(name, "", parent, Number(orbit, kilometres ? "SemiMajorAxisKm" : "SemiMajorAxisAu"),
                    kilometres, Number(orbit, "Period"), Number(orbit, "Eccentricity"), Number(orbit, "Inclination"),
                    Number(reference, "RadiusKm"), rgb, preset.TexturePath,
                    new CelestialBodyCatalog.Entry("") { Definition = definition, Reference = reference });
            default:
                throw new InvalidOperationException("This preset does not contain a supported celestial body.");
        }
    }

    private void ValidateCreatedAssetPaths(XElement definition, XElement reference)
    {
        var assets = Path.GetFullPath(_assets).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var path in definition.DescendantsAndSelf().Concat(reference.DescendantsAndSelf()).Attributes("Path"))
            if (Path.IsPathRooted(path.Value) ||
                !Path.GetFullPath(Path.Combine(assets, path.Value)).StartsWith(assets, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A preset resource path must refer to an installed game asset.");
    }
}
