using System;
using System.IO;
using System.Linq;

namespace WorldCreator;

internal static partial class AssetLibrary
{
    internal const string TerrainMaterialKind = "Terrain material";

    internal static LibraryAsset SaveTerrainMaterial(string name, byte[][] maps)
    {
        name = name.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Enter a name for the material folder.");
        var existing = Load();
        if (existing.Any(asset => asset.Kind == TerrainMaterialKind && asset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A material folder with that name already exists.");
        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(DirectoryPath, "Assets", id);
        var asset = new LibraryAsset(id, name, "Surface", TerrainMaterialKind, id, folder);
        Directory.CreateDirectory(folder);
        try
        {
            for (var i = 0; i < TerrainPaintData.MapNames.Length; i++)
                File.WriteAllBytes(Path.Combine(folder, TerrainPaintData.MapNames[i]), maps[i]);
            Save(existing.Append(asset).Select(AssetElement));
        }
        catch
        {
            foreach (var nameToRemove in TerrainPaintData.MapNames)
                File.Delete(Path.Combine(folder, nameToRemove));
            Directory.Delete(folder);
            throw;
        }
        return asset;
    }
}
