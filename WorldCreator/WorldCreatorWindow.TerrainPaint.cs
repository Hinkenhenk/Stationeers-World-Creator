using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private readonly string[] _materialSourcePaths = { "", "", "" };
    private readonly string?[] _paintMaterialIds = new string?[3];
    private readonly int[] _paintWeights = { 50, 50, 50 };
    private string _materialName = "";
    private bool _terrainPainterOpen;
    private bool _allowTerrainBlending;
    private Texture2D? _terrainPaintOverlay;
    private TerrainPaintData? _overlaySource;
    private (byte[] Tiles, TerrainPaintData.Recipe?[] Recipes)? _paintUndo;
    private (int X, int Z)? _paintPrevious;
    private int _paintControl;
    private byte _paintSlot;
    private int _paintBrush = 1;

    private void DrawMaterialFolderCreator()
    {
        GUILayout.Space(16);
        GUILayout.Label("Terrain material folders", _sectionStyle!);
        GUILayout.Label("Import three PNGs above. Group them here to paint with the folder in Terrain.", _mutedStyle!);
        GUILayout.Label("Material name", _mutedStyle!);
        _materialName = GUILayout.TextField(_materialName, 80, _inputStyle!, GUILayout.Height(32));
        var labels = new[] { "Select colour map", "Select OpenGL normal map", "Select roughness map" };
        for (var i = 0; i < labels.Length; i++)
            _materialSourcePaths[i] = DrawLibraryAssetDropdown("terrain-material-source-" + i, _materialSourcePaths[i], false, labels[i]);
        var enabled = GUI.enabled;
        GUI.enabled = enabled && _materialSourcePaths.All(path => path.Length > 0) && !string.IsNullOrWhiteSpace(_materialName);
        var create = NativeButton("Create material folder", _primaryButtonStyle!, GUILayout.Height(32));
        GUI.enabled = enabled;
        if (!create) return;
        try
        {
            var maps = _materialSourcePaths.Select(TerrainMaterialMaps.Prepare).ToArray();
            var material = AssetLibrary.SaveTerrainMaterial(_materialName, maps);
            _assetLibraryLoaded = false;
            _materialName = "";
            Array.Fill(_materialSourcePaths, "");
            _status = "Saved the " + material.Name + " material folder. Select it in Terrain to paint.";
        }
        catch (Exception error) { _status = error.Message; }
    }

    private void DrawTerrainPainter()
    {
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("TERRAIN MATERIAL PAINT", _sectionStyle!);
        if (NativeButton(_terrainPainterOpen ? "Hide painter" : "Open painter", _buttonStyle!, GUILayout.Width(155), GUILayout.Height(32)))
            _terrainPainterOpen = !_terrainPainterOpen;
        if (_terrainPainterOpen)
        {
            GUILayout.Space(8);
            DrawTerrainPainterControls(_project!);
        }
        GUILayout.EndVertical();
    }

    private void DrawTerrainPainterControls(WorldProject project)
    {
        var paint = project.TerrainPaint;
        if (paint != null && NativeButton("Clear all paint", _buttonStyle!, GUILayout.Width(155), GUILayout.Height(32)))
            ConfirmEditorAction("Clear terrain paint?", "All painted tiles in this draft will return to the original terrain material.", "Clear",
                () => { project.TerrainPaint = null; project.MarkTerrainPaintEdited(); ResetTerrainPaintEditor(); });

        if (!int.TryParse(project.TerrainWorldSize, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ||
            size < 16 || size > 16384 || (size & (size - 1)) != 0)
        {
            GUILayout.Label("Terrain painting requires a power-of-two world size between 16 and 16,384 m.", _mutedStyle!);
            return;
        }
        if (paint != null && paint.Size != size)
        {
            GUILayout.Label("The paint grid matches the previous terrain size. Restore that terrain or clear its paint to continue.", _mutedStyle!);
            return;
        }

        EnsureAssetLibraryLoaded();
        var materials = _assetLibraryItems.Where(asset => asset.Kind == AssetLibrary.TerrainMaterialKind).ToArray();
        if (_assetLibraryError != null) GUILayout.Label(_assetLibraryError, _mutedStyle!);
        if (materials.Length == 0) GUILayout.Label("Create a material folder in Asset Libraries to start painting.", _mutedStyle!);

        GUILayout.BeginHorizontal();
        _allowTerrainBlending = GUILayout.Toggle(_allowTerrainBlending, "Allow blending");
        GUILayout.Label($"Brush width · {_paintBrush * TerrainPaintData.TileSize} m", _mutedStyle!, GUILayout.Width(145));
        _paintBrush = 1 + 2 * Mathf.RoundToInt(GUILayout.HorizontalSlider((_paintBrush - 1) / 2f, 0, 4, GUILayout.Width(105)));
        var enabled = GUI.enabled;
        GUI.enabled = enabled && _paintUndo.HasValue;
        var undo = NativeButton("Undo stroke", _buttonStyle!, GUILayout.Width(120), GUILayout.Height(32));
        GUI.enabled = enabled;
        if (undo && paint != null && _paintUndo is { } previous)
        {
            Array.Copy(previous.Tiles, paint.Tiles, paint.Tiles.Length);
            Array.Copy(previous.Recipes, paint.Recipes, paint.Recipes.Length);
            _paintUndo = null;
            RefreshTerrainPaintOverlay(paint);
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (paint != null)
        {
            var feather = GUILayout.Toggle(paint.FeatherEdges, "Soften edges between materials");
            if (feather != paint.FeatherEdges)
            {
                paint.FeatherEdges = feather;
                project.MarkTerrainPaintEdited();
            }
        }
        GUILayout.Label("Terrain paint requires the World Creator Runtime Library. Soft edges require version 0.1.020 or newer.", _mutedStyle!);
        var slots = _allowTerrainBlending ? 3 : 1;
        var inputs = new LibraryAsset?[slots];
        for (var i = 0; i < slots; i++)
        {
            var choices = new[] { i == 0 ? "Select a material folder" : "None" }.Concat(materials.Select(asset => asset.Name)).ToArray();
            var selected = Array.FindIndex(materials, asset => asset.Id == _paintMaterialIds[i]) + 1;
            GUILayout.BeginHorizontal();
            var next = NativeDropdown("terrain-paint-folder-" + i, selected, choices, _buttonStyle!, GUILayout.Width(260), GUILayout.Height(32));
            inputs[i] = next == 0 ? null : materials[next - 1];
            _paintMaterialIds[i] = inputs[i]?.Id;
            if (_allowTerrainBlending && next != 0)
            {
                GUILayout.Label("Blend weight", _mutedStyle!, GUILayout.Width(93));
                _paintWeights[i] = Mathf.RoundToInt(GUILayout.HorizontalSlider(_paintWeights[i], 1, 100, GUILayout.Width(110)));
                GUILayout.Label(_paintWeights[i].ToString(CultureInfo.InvariantCulture), _mutedStyle!, GUILayout.Width(42));
            }
            GUILayout.EndHorizontal();
        }
        if (_allowTerrainBlending)
            GUILayout.Label("Weights are relative. Each stroke uses one baked mix of the selected folders.", _mutedStyle!);
        GUILayout.Label("Left drag paints. Right drag restores the original material. Changes are saved with the world export.", _mutedStyle!);

        DrawTerrainPaintMap(project, paint, size, inputs);
        if (paint == null) return;
        GUILayout.BeginHorizontal();
        for (var i = 0; i < paint.Recipes.Length; i++)
        {
            if (paint.Recipes[i] is not { } recipe) continue;
            if (i > 0 && i % 4 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            DrawMapColourCube(TerrainPaintOverlayColor(i));
            GUILayout.Label(recipe.Name, _mutedStyle!);
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private void DrawTerrainPaintMap(WorldProject project, TerrainPaintData? paint, int worldSize, LibraryAsset?[] inputs)
    {
        var size = Math.Max(220, Math.Min(650, Math.Min(PageContentWidth - 80, (_window.height - 310) * .85f)));
        var rect = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
        GUI.Box(rect, "");
        var control = GUIUtility.GetControlID("WorldCreatorTerrainPaint".GetHashCode(), FocusType.Passive);
        var map = BeginMapViewport(new Rect(rect.x + 5, rect.y + 5, rect.width - 10, rect.height - 10));
        try
        {
            var reference = _mapReferencePreview ?? _mapPreview;
            if (reference != null) GUI.DrawTexture(map, reference, ScaleMode.StretchToFill);
            if (!ReferenceEquals(paint, _overlaySource) && paint != null) RefreshTerrainPaintOverlay(paint);
            if (paint != null && _terrainPaintOverlay != null) GUI.DrawTexture(map, _terrainPaintOverlay, ScaleMode.StretchToFill);
            var current = Event.current;
            var inside = _mapInputViewport.Contains(current.mousePosition) && map.Contains(current.mousePosition);
            if (_paintControl != 0 && (GUIUtility.hotControl != _paintControl || current.rawType == EventType.MouseUp))
            {
                if (GUIUtility.hotControl == _paintControl) GUIUtility.hotControl = 0;
                _paintControl = 0;
                _paintPrevious = null;
            }
            if (_nativePopupOpen != null || _helpOpen || _confirmationPending) return;
            if (inside && current.type == EventType.MouseDown && current.button <= 1)
            {
                if (current.button == 0 && inputs[0] == null) return;
                if (current.button == 1 && paint == null) return;
                try
                {
                    paint ??= new TerrainPaintData(worldSize);
                    var undo = ((byte[])paint.Tiles.Clone(), (TerrainPaintData.Recipe?[])paint.Recipes.Clone());
                    _paintSlot = current.button == 1 ? (byte)0 : PaintRecipeSlot(paint, inputs);
                    _paintUndo = undo;
                    project.TerrainPaint = paint;
                    _paintControl = control;
                    GUIUtility.hotControl = control;
                    if (!ReferenceEquals(paint, _overlaySource)) RefreshTerrainPaintOverlay(paint);
                }
                catch (Exception error) { _status = error.Message; current.Use(); return; }
            }
            if (_paintControl == 0 || paint == null || (current.type != EventType.MouseDown && current.type != EventType.MouseDrag)) return;
            if (inside)
            {
                var index = MapMaskEditing.PixelIndex((current.mousePosition.x - map.x) / map.width,
                    (current.mousePosition.y - map.y) / map.height, paint.Width, paint.Width);
                var end = (X: index % paint.Width, Z: index / paint.Width);
                var start = _paintPrevious ?? end;
                var radius = _paintBrush / 2;
                var color = _paintSlot == 0 ? Color.clear : TerrainPaintOverlayColor(_paintSlot - 1);
                foreach (var point in MapMaskEditing.Line(start.X, start.Z, end.X, end.Z))
                for (var z = Math.Max(0, point.Y - radius); z <= Math.Min(paint.Width - 1, point.Y + radius); z++)
                for (var x = Math.Max(0, point.X - radius); x <= Math.Min(paint.Width - 1, point.X + radius); x++)
                {
                    paint.Tiles[z * paint.Width + x] = _paintSlot;
                    _terrainPaintOverlay!.SetPixel(x, z, color);
                }
                _terrainPaintOverlay!.Apply(false);
                _paintPrevious = end;
                project.MarkTerrainPaintEdited();
            }
            else _paintPrevious = null;
            current.Use();
        }
        finally
        {
            GUI.EndGroup();
            DrawMapZoomControls();
        }
    }

    private byte PaintRecipeSlot(TerrainPaintData paint, LibraryAsset?[] inputs)
    {
        var sources = inputs.Select((asset, i) => (Asset: asset, Weight: _allowTerrainBlending ? _paintWeights[i] : 1))
            .Where(item => item.Asset != null).GroupBy(item => item.Asset!.Id)
            .Select(group => (Asset: group.First().Asset!, Weight: group.Sum(item => item.Weight)))
            .OrderBy(item => item.Asset.Id).ToArray();
        var divisor = sources.Select(source => source.Weight).Aggregate((left, right) =>
        {
            while (right != 0) (left, right) = (right, left % right);
            return left;
        });
        var key = string.Join("+", sources.Select(source => source.Asset.Id + ":" + source.Weight / divisor));
        var slot = paint.FindRecipe(key);
        if (slot < 0)
        {
            slot = paint.ReserveRecipeSlot();
            var maps = sources.Select(source => TerrainPaintData.MapNames
                .Select(name => TerrainPaintData.ReadBakedMap(Path.Combine(source.Asset.FullPath, name))).ToArray()).ToArray();
            var count = sources.Sum(source => source.Weight);
            var weights = sources.Select(source => (float)source.Weight / count).ToArray();
            paint.Recipes[slot] = new TerrainPaintData.Recipe(key, string.Join(" + ", sources.Select(source => source.Asset.Name)),
                TerrainMaterialMaps.Blend(maps, weights));
        }
        return (byte)(slot + 1);
    }

    private static Color TerrainPaintOverlayColor(int slot)
    {
        var color = Color.HSVToRGB(Mathf.Repeat(slot * 0.618034f, 1f), .76f, 1f);
        color.a = .66f;
        return color;
    }

    private void RefreshTerrainPaintOverlay(TerrainPaintData paint)
    {
        if (_terrainPaintOverlay == null || _terrainPaintOverlay.width != paint.Width)
        {
            if (_terrainPaintOverlay != null) Destroy(_terrainPaintOverlay);
            _terrainPaintOverlay = new Texture2D(paint.Width, paint.Width, TextureFormat.RGBA32, false)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }
        var colors = Enumerable.Range(0, paint.Recipes.Length).Select(slot => (Color32)TerrainPaintOverlayColor(slot)).ToArray();
        var pixels = new Color32[paint.Tiles.Length];
        for (var i = 0; i < pixels.Length; i++)
            if (paint.Tiles[i] != 0) pixels[i] = colors[paint.Tiles[i] - 1];
        _terrainPaintOverlay.SetPixels32(pixels);
        _terrainPaintOverlay.Apply(false);
        _overlaySource = paint;
    }

    private void ResetTerrainPaintEditor()
    {
        if (_terrainPaintOverlay != null) Destroy(_terrainPaintOverlay);
        _terrainPaintOverlay = null;
        _overlaySource = null;
        _paintUndo = null;
        _paintPrevious = null;
        _paintControl = 0;
    }
}
