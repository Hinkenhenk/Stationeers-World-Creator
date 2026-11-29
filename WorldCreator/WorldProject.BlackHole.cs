using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    internal const string JanusTint = "1,0.7921811,0.49685526";
    internal static readonly (string Property, string Label, float Default, float Min, float Max)[] JanusControls =
    {
        ("_AccretionRadius", "Disk radius", 10.23f, .01f, 40f),
        ("_Twist", "Disk twist", 12.34f, -40f, 40f),
        ("_Speed", "Disk speed", .00048387097f, -.1f, .1f),
        ("_Temperature", "Disk temperature", .94f, .01f, 8f),
        ("_Redshift", "Redshift effect", 0f, 0f, 1f),
        ("_Emissive", "Disk glow", 1.23f, 0f, 8f)
    };

    internal sealed class BlackHoleAppearance
    {
        internal readonly string TexturePath;
        internal readonly byte[]? Texture;
        internal readonly string Tint;
        internal readonly float[] Values;

        /// <summary>Stores the supported overrides for the native Janus material.</summary>
        internal BlackHoleAppearance(string path, byte[]? texture, string tint, float[] values)
        {
            TexturePath = path;
            Texture = texture;
            Tint = tint;
            Values = values;
        }
    }

    private readonly Dictionary<string, BlackHoleAppearance> _blackHoles = new Dictionary<string, BlackHoleAppearance>(StringComparer.Ordinal);
    internal BlackHoleAppearance? CustomBlackHole => _blackHoles.TryGetValue(StarPrimaryId, out var result) ? result : null;
    internal bool HasJanusTemplate => CelestialCatalog.Entries.TryGetValue("Janus", out var entry) && entry.PrimaryPrefab != null;
    internal XElement? JanusSkyboxPrefab => FindJanusPrefab(_world);

    /// <summary>Finds the installed Janus instance to configure through native world XML.</summary>
    private static XElement? FindJanusPrefab(XElement world) => world.Element("Skybox")?.Elements("PlanetPrefab")
        .FirstOrDefault(element => (string?)element.Element("Name") == "Janus");

    /// <summary>Creates a central body backed by the native Janus prefab and its original sun light.</summary>
    internal string CreateBlackHole(string name, double irradiance, float scale, string path, string tint, float[] values)
    {
        if (!HasJanusTemplate || !CanEditRotation) throw new InvalidOperationException("The native Janus template or an editable orbit is unavailable.");
        var id = NewCelestialId(name);
        if (!FiniteRotation(irradiance) || irradiance < 0 || irradiance > float.MaxValue || irradiance > 0 && (float)irradiance == 0)
            throw new InvalidOperationException("Irradiance must be a finite nonnegative value supported by the game.");
        var template = CelestialCatalog.Entries["Janus"];
        var prefab = new XElement(template.PrimaryPrefab!);
        var appearance = ReadBlackHoleAppearance(path, tint, values, null);
        SetBlackHoleScale(prefab, scale);
        var primary = new XElement("PrimaryBody", new XAttribute("Id", id), new XAttribute("SolarConstant", irradiance.ToString("R", CultureInfo.InvariantCulture)));
        CelestialCatalog.Entries.Add(id, new CelestialBodyCatalog.Entry(id)
        {
            Primary = primary, PrimaryPrefab = prefab, SunPrefab = template.SunPrefab, BlackHole = true, Source = "This project"
        });
        SetOrbitParent(id);
        if (appearance != null) _blackHoles[id] = appearance;
        return id;
    }

    /// <summary>Applies preview material edits and saves uniform scale using the native skybox settings.</summary>
    internal void SetBlackHoleAppearance(float scale, string path, string tint, float[] values)
    {
        var prefab = JanusSkyboxPrefab ?? throw new InvalidOperationException("The current world has no Janus skybox object.");
        var appearance = ReadBlackHoleAppearance(path, tint, values, CustomBlackHole);
        SetBlackHoleScale(prefab, scale);
        if (CelestialCatalog.Entries.TryGetValue(StarPrimaryId, out var entry)) entry.PrimaryPrefab = new XElement(prefab);
        if (appearance == null) _blackHoles.Remove(StarPrimaryId);
        else _blackHoles[StarPrimaryId] = appearance;
        _structureChanged = true;
        RefreshMapFields();
    }

    /// <summary>Updates all three prefab Scale axes after validating the requested size.</summary>
    private static void SetBlackHoleScale(XElement prefab, float scale)
    {
        if (!(scale >= 1 && scale <= 350)) throw new InvalidOperationException("Janus skybox scale must be 1–350.");
        var number = scale.ToString("R", CultureInfo.InvariantCulture);
        prefab.SetElementValue("Scale", null);
        prefab.Add(new XElement("Scale", new XElement("x", number), new XElement("y", number), new XElement("z", number)));
    }

    /// <summary>Validates the approved properties and retains a snapshot only when a material override is needed.</summary>
    private static BlackHoleAppearance? ReadBlackHoleAppearance(string path, string tint, float[] values, BlackHoleAppearance? previous)
    {
        if (!TryParseCelestialColour(tint, out var colour) || values.Length != JanusControls.Length)
            throw new InvalidOperationException("Enter three accretion disk RGB values between 0 and 1.");
        TryParseCelestialColour(JanusTint, out var defaultColour);
        var changed = colour != defaultColour;
        for (var i = 0; i < values.Length; i++)
        {
            var control = JanusControls[i];
            if (!(values[i] >= control.Min && values[i] <= control.Max))
                throw new InvalidOperationException($"{control.Label} must be between {control.Min} and {control.Max}.");
            changed |= values[i] != control.Default;
        }

        if (string.IsNullOrEmpty(path) && !changed) return null;
        byte[]? texture = null;
        if (!string.IsNullOrEmpty(path))
            texture = previous?.TexturePath == path ? previous.Texture : ReadCelestialPreviewPng(path);
        return new BlackHoleAppearance(path, texture, tint, (float[])values.Clone());
    }

    /// <summary>Reopens the Janus material settings packaged with the current world.</summary>
    private void LoadBlackHoleAppearance(XElement config, string directory)
    {
        if (JanusSkyboxPrefab == null) return;
        var path = (bool?)config.Attribute("HasTexture") == true ? Path.Combine(directory, StarTextureName) : "";
        var tint = (string?)config.Attribute("SurfaceRgb") ?? JanusTint;
        var values = JanusControls.Select(control => (float?)config.Attribute(control.Property) ?? control.Default).ToArray();
        var appearance = ReadBlackHoleAppearance(path, tint, values, null);
        if (appearance != null) _blackHoles[StarPrimaryId] = appearance;
    }

    /// <summary>Packages only the selected texture and Janus-specific material settings.</summary>
    private bool WriteBlackHoleAppearance(XElement config, XElement world, string gameData, string primary)
    {
        if (FindJanusPrefab(world) == null || !_blackHoles.TryGetValue(primary, out var appearance)) return false;
        config.Add(new XAttribute("Template", "Janus"));
        TryParseCelestialColour(appearance.Tint, out var tint);
        TryParseCelestialColour(JanusTint, out var defaultTint);
        if (tint != defaultTint) config.Add(new XAttribute("SurfaceRgb", appearance.Tint));
        if (appearance.Texture != null) config.Add(new XAttribute("HasTexture", true));
        for (var i = 0; i < JanusControls.Length; i++)
        {
            var control = JanusControls[i];
            if (appearance.Values[i] != control.Default) config.Add(new XAttribute(control.Property, appearance.Values[i]));
        }
        config.Save(Path.Combine(gameData, StarConfigName));
        if (appearance.Texture != null) File.WriteAllBytes(Path.Combine(gameData, StarTextureName), appearance.Texture);
        return true;
    }
}
