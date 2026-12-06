using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed class TerrainPaintData
{
    internal const int TileSize = 8;
    internal const int TextureSize = 512;
    internal const int PaletteSize = 16;
    internal const string ConfigFile = "worldcreator-terrain-materials.config";
    private const string DataFolder = "worldcreator-terrain-materials";
    internal static readonly string[] MapNames = { "Color.png", "Normal.png", "Roughness.png" };

    internal sealed class Recipe
    {
        internal readonly string Key;
        internal readonly string Name;
        internal readonly byte[][] Maps;

        internal Recipe(string key, string name, byte[][] maps)
        {
            Key = key;
            Name = name;
            Maps = maps;
        }
    }

    internal readonly int Size;
    internal readonly int Width;
    internal readonly byte[] Tiles;
    internal readonly Recipe?[] Recipes = new Recipe?[PaletteSize];
    internal bool FeatherEdges = true;

    internal TerrainPaintData(int size)
    {
        if (size < 16 || size > 16384 || (size & (size - 1)) != 0)
            throw new InvalidDataException("Terrain painting requires a power-of-two world size between 16 and 16,384 m.");
        Size = size;
        Width = size / TileSize;
        Tiles = new byte[Width * Width];
    }

    internal byte AtWorld(int worldX, int worldZ)
    {
        var x = worldX + Size / 2;
        var z = worldZ + Size / 2;
        if ((uint)x >= Size || (uint)z >= Size) return 0;
        return Tiles[z / TileSize * Width + x / TileSize];
    }

    internal int FindRecipe(string key) => Array.FindIndex(Recipes, recipe => recipe?.Key == key);

    internal int ReserveRecipeSlot()
    {
        var used = new bool[PaletteSize + 1];
        foreach (var tile in Tiles) used[tile] = true;
        for (var i = 0; i < PaletteSize; i++)
            if (!used[i + 1]) return i;
        throw new InvalidOperationException($"This world uses all {PaletteSize} paint materials and blends. Erase every tile of one to free a slot.");
    }

    internal bool Write(string gameData, string worldId)
    {
        var used = Tiles.Where(tile => tile != 0).Distinct().OrderBy(tile => tile).ToArray();
        if (used.Length == 0) return false;
        var folder = Path.Combine(gameData, DataFolder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "tiles.bin"), Tiles);
        var config = new XElement("TerrainPaint", new XAttribute("Version", 1),
            new XAttribute("WorldId", worldId), new XAttribute("Size", Size), new XAttribute("FeatherEdges", FeatherEdges));
        foreach (var tile in used)
        {
            var recipe = Recipes[tile - 1] ?? throw new InvalidDataException("A painted tile has no material.");
            config.Add(new XElement("Recipe", new XAttribute("Slot", tile), new XAttribute("Key", recipe.Key),
                new XAttribute("Name", recipe.Name)));
            var material = Path.Combine(folder, tile.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(material);
            for (var i = 0; i < MapNames.Length; i++)
                File.WriteAllBytes(Path.Combine(material, MapNames[i]), recipe.Maps[i]);
        }
        config.Save(Path.Combine(gameData, ConfigFile));
        return true;
    }

    internal static TerrainPaintData? Read(string sourceXml, string worldId)
    {
        var gameData = Path.GetDirectoryName(sourceXml)!;
        var configPath = Path.Combine(gameData, ConfigFile);
        if (!File.Exists(configPath)) return null;
        using var settings = XmlReader.Create(configPath, new XmlReaderSettings { MaxCharactersInDocument = 16384, DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(settings);
        if (root.Name != "TerrainPaint" || (int?)root.Attribute("Version") != 1)
            throw new InvalidDataException("Unsupported terrain paint format.");
        if ((string?)root.Attribute("WorldId") != worldId) return null;
        var data = new TerrainPaintData((int?)root.Attribute("Size") ?? 0)
            { FeatherEdges = (bool?)root.Attribute("FeatherEdges") ?? true };
        var folder = Path.Combine(gameData, DataFolder);
        using (var input = File.OpenRead(Path.Combine(folder, "tiles.bin")))
        {
            if (input.Length != data.Tiles.Length)
                throw new InvalidDataException("Terrain paint grid does not match the map size.");
            using var reader = new BinaryReader(input);
            var offset = 0;
            while (offset < data.Tiles.Length)
            {
                var count = reader.Read(data.Tiles, offset, data.Tiles.Length - offset);
                if (count == 0) throw new EndOfStreamException("Terrain paint grid changed while reading it.");
                offset += count;
            }
        }
        foreach (var element in root.Elements("Recipe"))
        {
            var slot = (int?)element.Attribute("Slot") ?? 0;
            if (slot < 1 || slot > PaletteSize || data.Recipes[slot - 1] != null)
                throw new InvalidDataException("Invalid or repeated terrain paint slot.");
            var material = Path.Combine(folder, slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            data.Recipes[slot - 1] = new Recipe((string?)element.Attribute("Key") ?? "",
                (string?)element.Attribute("Name") ?? "Material",
                MapNames.Select(name => ReadBakedMap(Path.Combine(material, name))).ToArray());
        }
        foreach (var tile in data.Tiles)
            if (tile > PaletteSize || (tile > 0 && data.Recipes[tile - 1] == null))
                throw new InvalidDataException("Terrain paint grid refers to a missing material.");
        return data;
    }

    internal static byte[] ReadBakedMap(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length < 33 || input.Length > TextureSize * TextureSize * 5)
            throw new InvalidDataException("Invalid baked terrain texture size.");
        using var reader = new BinaryReader(input);
        var bytes = reader.ReadBytes((int)input.Length);
        var signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
        if (bytes.Length < 33 || !bytes.Take(signature.Length).SequenceEqual(signature) ||
            Dimension(16) != TextureSize || Dimension(20) != TextureSize)
            throw new InvalidDataException($"Baked terrain textures must be {TextureSize} × {TextureSize} PNGs.");
        return bytes;

        uint Dimension(int offset) =>
            ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) | ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
    }
}
