using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    internal bool HasTerrainMaterials => _world.Element("TerrainSettings")?.Element("MaterialSettings") != null;

    internal void UseStarterTerrainTextures()
    {
        var terrain = _world.Element("TerrainSettings") ?? throw new InvalidOperationException("This world has no terrain settings.");
        if (HasTerrainMaterials) return;
        var stock = XDocument.Load(Path.Combine(_assets, "Worlds", "Mars2", "Mars2.xml"));
        var material = stock.Root?.Element("WorldSettings")?.Element("World")?.Element("TerrainSettings")?.Element("MaterialSettings")
            ?? throw new InvalidDataException("Mars terrain textures are unavailable.");
        terrain.Add(new XElement(material));
        RefreshMapFields();
        RefreshOptionalSettings();
        _structureChanged = true;
    }

    internal Field? TerrainColourTexture(int slot)
    {
        var material = _world.Element("TerrainSettings")?.Element("MaterialSettings");
        var group = slot == 0 ? material?.Element("Macro") : material?.Element("Detail")?.Element(slot == 1 ? "GroupOne" : "GroupTwo");
        var path = group?.Element("Albedo")?.Attribute("Path");
        return path == null ? null : AdvancedFields.FirstOrDefault(field => field.Target == path);
    }

    internal void UseTerrainColourTexture(int slot, LibraryAsset asset)
    {
        var field = TerrainColourTexture(slot) ?? throw new InvalidOperationException("This material has no colour map in the selected slot.");
        if (!Path.GetExtension(asset.FullPath).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a PNG colour map.");
        var copy = ProjectAssets.FirstOrDefault(item => item.Id == asset.Id);
        if (copy == null)
        {
            var png = ReadBoundedPng(asset.FullPath, "Terrain colour textures");
            copy = new ProjectAsset(asset.Id, asset.Name, asset.Category, asset.Kind, ".png", png);
            ProjectAssets.Add(copy);
        }
        else
        {
            var size = ReadPngSize(copy.Data);
            if (size.Width > 4096 || size.Height > 4096 || copy.Data.Length > 32 * 1024 * 1024)
                throw new InvalidOperationException("Terrain colour maps must be at most 4096 × 4096 pixels and 32 MiB.");
        }
        AssignProjectTexture(field, copy);
    }
}
