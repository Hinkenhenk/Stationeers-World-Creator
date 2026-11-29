using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private GuidedMapMask _guideMask;
    private GuidedMapMask? _pendingGuideMask;
    private Action? _pendingGuideMaskAction;
    private readonly HashSet<GuidedMapMask> _guideMaskSaved = new HashSet<GuidedMapMask>();
    private readonly Dictionary<GuidedMapMask, string> _guideMaskLayers = new Dictionary<GuidedMapMask, string>();
    private readonly Dictionary<GuidedMapMask, string> _guideCreatedMasks = new Dictionary<GuidedMapMask, string>();
    private readonly Dictionary<GuidedMapMask, bool> _guideCreateMasks = new Dictionary<GuidedMapMask, bool>();
    private readonly Dictionary<GuidedMapMask, Action> _guideRestoreMasks = new Dictionary<GuidedMapMask, Action>();

    private (int Page, string Title, (string Title, string Body)[] Sections) CurrentGuideChapter =>
        _guideStep == 2 ? EditorHelp.GuidedMaskChapters[(int)_guideMask] : EditorHelp.GuidedChapters[_guideStep];

    private void ResetGuidedMasks()
    {
        _guideMask = GuidedMapMask.Playable;
        _pendingGuideMask = null;
        _pendingGuideMaskAction = null;
        _guideMaskSaved.Clear();
        _guideMaskLayers.Clear();
        _guideCreatedMasks.Clear();
        _guideCreateMasks.Clear();
        _guideRestoreMasks.Clear();
    }

    private void ApplyGuidedMaskAction()
    {
        if (_pendingGuideMaskAction is not { } action) return;
        _pendingGuideMaskAction = null;
        action();
    }

    private WorldProject.MapLayer? GuidedLayer()
    {
        var layers = _project!.GuidedMaskLayers(_guideMask);
        return _guideMaskLayers.TryGetValue(_guideMask, out var id) ? layers.FirstOrDefault(layer => layer.Id == id) ?? layers.FirstOrDefault()
            : layers.FirstOrDefault();
    }

    private void SelectGuidedMaskLayer()
    {
        var layer = GuidedLayer();
        _selectedMapLayers.Clear();
        _paintLayerId = layer?.Id;
        _paintRegionId = layer?.Regions.FirstOrDefault(region => !region.Id.EndsWith("Background", StringComparison.Ordinal))?.Id;
        _editPlayableArea = _guideMask == GuidedMapMask.Playable && _guideCreateMasks.TryGetValue(_guideMask, out var create) && create;
        _paintMode = _guideMask != GuidedMapMask.Playable && layer != null && _guideCreateMasks.ContainsKey(_guideMask);
        _eraseMapMode = _pipetteMapMode = false;
        _mapZoom = 1;
        _mapPan = Vector2.zero;
        if (layer == null || _editPlayableArea) return;
        _selectedMapLayers.Add(layer.Id);
        LoadMapLayerPreview(layer);
    }

    private void MarkGuidedMaskUnsaved()
    {
        if (_guideStep == 2) _guideMaskSaved.Remove(_guideMask);
    }

    private bool HasPendingMaskColours(WorldProject.MapLayer layer) =>
        _mapRgbDrafts.Keys.Any(key => key.StartsWith(layer.Id + "/", StringComparison.Ordinal));

    private string GuidedMaskNextInstruction()
    {
        if (!_guideCreateMasks.ContainsKey(_guideMask))
            return "Choose Create new or Load existing to set up this mask.";
        if (_editPlayableArea) return "Click Save and link to save the playable area.";
        var layer = GuidedLayer();
        if (layer == null)
            return _guideMask is GuidedMapMask.Poi or GuidedMapMask.DeepMining
                ? "Create a mask or click Continue without this mask."
                : "Choose a mask PNG or click Create new.";
        if (!_mapLayerPreviews.ContainsKey(layer.Id))
            return "The mask image could not be loaded. Choose a mask PNG or click Create new.";
        if (HasPendingMaskColours(layer))
            return "Correct the RGB values in the region cards, then click Save and link.";
        return "Click Save and link to continue with this mask.";
    }

    private void DrawGuidedMapMask()
    {
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.BeginHorizontal();
        var chosen = _guideCreateMasks.TryGetValue(_guideMask, out var create);
        var canReplace = GUI.enabled;
        GUI.enabled = canReplace && (_guideMask != GuidedMapMask.DeepMining || !_deepMiningMixDirty);
        if (NativeButton("Create new", chosen && create ? _primaryButtonStyle! : _buttonStyle!, GUILayout.Width(146)))
            _pendingGuideMaskAction = BeginGuidedMask;
        if (NativeButton("Load existing", chosen && !create ? _primaryButtonStyle! : _buttonStyle!, GUILayout.Width(146)))
            _pendingGuideMaskAction = BeginGuidedMaskLoad;
        GUI.enabled = canReplace;
        GUILayout.EndHorizontal();
        if (chosen && !create)
            DrawGuidedMaskLoad();
        var layer = GuidedLayer();
        if (_guideMask == GuidedMapMask.Playable && _editPlayableArea)
            DrawPlayableAreaControls(guided: true);
        else if (_guideMask != GuidedMapMask.Playable && layer != null && _guideCreateMasks.ContainsKey(_guideMask))
        {
            DrawMapBrushSettings(guided: true);
            var enabled = GUI.enabled;
            GUI.enabled = enabled && _mapUndo.Count > 0 && _mapUndo.Peek().LayerId == layer.Id;
            if (NativeButton("Undo", _buttonStyle!, GUILayout.Width(96))) UndoMapStroke();
            GUI.enabled = enabled;
        }

        if (_guideMaskSaved.Contains(_guideMask))
            GUILayout.Label(layer == null ? "No mask selected." : "Mask saved and linked.", _mutedStyle!);
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        if (_guideMask != GuidedMapMask.Playable && layer != null && _guideCreateMasks.ContainsKey(_guideMask))
        {
            if (_guideMask != GuidedMapMask.Named)
                DrawMapRegionAddButton(layer, _guideMask == GuidedMapMask.Poi);
            if (_guideMask == GuidedMapMask.Poi)
                GUILayout.Label("Add a POI region, then paint its location on the map. Edit its name and description below.", _mutedStyle!);
        }
        DrawMapCanvas(Mathf.Max(180, Mathf.Min(PageContentWidth - _cardStyle!.padding.horizontal - 8, 570)));
        if (_guideMask != GuidedMapMask.Playable && layer != null && _guideCreateMasks.ContainsKey(_guideMask))
            DrawMapLayerRegions(layer, showAdd: _guideMask == GuidedMapMask.Named);
    }

    private void DrawGuidedMaskSave()
    {
        if (!_guideCreateMasks.ContainsKey(_guideMask)) return;
        var layer = GuidedLayer();
        if (!_editPlayableArea && (layer == null || !_mapLayerPreviews.ContainsKey(layer.Id))) return;
        var enabled = GUI.enabled;
        GUI.enabled = enabled && (_editPlayableArea || !HasPendingMaskColours(layer!));
        if (NativeButton("Save and link", _buttonStyle!, GUILayout.Width(146)))
        {
            if (_editPlayableArea) _pendingGuideMaskAction = ApplyPlayableArea;
            else _pendingGuideMaskAction = () => SaveGuidedMask(layer!);
        }
        GUI.enabled = enabled;
    }

    private void BeginGuidedMaskLoad()
    {
        _guideCreateMasks[_guideMask] = false;
        if (_guideMask == GuidedMapMask.Poi && _guideCreatedMasks.TryGetValue(_guideMask, out var created) && GuidedLayer()?.Id == created)
        {
            var previous = _project!.GuidedMaskLayers(_guideMask).FirstOrDefault(layer => layer.Id != created);
            if (previous != null)
            {
                _guideMaskLayers[_guideMask] = previous.Id;
                MarkGuidedMaskUnsaved();
            }
        }
        SelectGuidedMaskLayer();
    }

    private void DrawGuidedMaskLoad()
    {
        var layers = _project!.GuidedMaskLayers(_guideMask).ToArray();
        var enabled = GUI.enabled;
        GUI.enabled = enabled && (_guideMask != GuidedMapMask.DeepMining || !_deepMiningMixDirty);
        if (_guideRestoreMasks.TryGetValue(_guideMask, out var restore) &&
            NativeButton("Use previous mask", _buttonStyle!, GUILayout.Width(190)))
            _pendingGuideMaskAction = () => ApplyGuideChange(() =>
            {
                restore();
                foreach (var layer in layers) ForgetRemovedMapLayer(layer.Id);
                _guideRestoreMasks.Remove(_guideMask);
                _guideMaskLayers.Remove(_guideMask);
                _guideCreatedMasks.Remove(_guideMask);
                MarkGuidedMaskUnsaved();
                SelectGuidedMaskLayer();
            }, "Previous mask loaded. Save and link it to continue.");
        if (layers.Length > 1)
        {
            var selected = Array.IndexOf(layers, GuidedLayer());
            var next = NativeDropdown("guided-mask-layer", selected, layers.Select(layer => HumanizeXmlName(layer.Id)).ToArray(),
                _buttonStyle!, GUILayout.MaxWidth(390), GUILayout.Height(32));
            if (next != selected) _pendingGuideMaskAction = () =>
            {
                MarkGuidedMaskUnsaved();
                _guideMaskLayers[_guideMask] = layers[next].Id;
                SelectGuidedMaskLayer();
            };
        }
        if (NativeButton("Choose mask PNG…", _buttonStyle!, GUILayout.Width(190)))
            BrowseEditorPath(false, "Choose a region mask PNG", "", "png",
                path => _pendingGuideMaskAction = () => ImportGuidedMask(path));
        GUI.enabled = enabled;
        if (layers.Length == 0 && (_guideMask == GuidedMapMask.Poi || _guideMask == GuidedMapMask.DeepMining))
        {
            GUILayout.Label("This terrain has no linked mask for this layer.", _mutedStyle!);
            if (NativeButton("Continue without this mask", _buttonStyle!, GUILayout.Width(255)))
                _guideMaskSaved.Add(_guideMask);
        }
    }

    private void BeginGuidedMask()
    {
        ApplyGuideChange(() =>
        {
            if (_guideCreateMasks.TryGetValue(_guideMask, out var creating) && creating &&
                (_guideMask == GuidedMapMask.Playable ||
                    _guideCreatedMasks.TryGetValue(_guideMask, out var current) && GuidedLayer()?.Id == current))
                return;
            if (!_guideRestoreMasks.ContainsKey(_guideMask) && _project!.CaptureGuidedMaskRestore(_guideMask) is { } restore)
                _guideRestoreMasks.Add(_guideMask, restore);
            if (_guideMask == GuidedMapMask.Playable)
            {
                _playableAreaShape = new PlayableAreaShape();
                _selectedBoundaryCorner = -1;
                _guideCreateMasks[_guideMask] = true;
                SelectGuidedMaskLayer();
                MarkGuidedMaskUnsaved();
                return;
            }
            if (_guideCreatedMasks.TryGetValue(_guideMask, out var created) && _project!.MapLayers.Any(item => item.Id == created))
            {
                if (GuidedLayer()?.Id != created) MarkGuidedMaskUnsaved();
                _guideMaskLayers[_guideMask] = created;
                _guideCreateMasks[_guideMask] = true;
                SelectGuidedMaskLayer();
                return;
            }
            var previousId = GuidedLayer()?.Id;
            using var blank = new OwnedTexture(512, 512);
            var colour = _guideMask == GuidedMapMask.Named
                ? new Color32(0, 255, 0, 255) : new Color32(0, 0, 0, 255);
            var pixels = Enumerable.Repeat(colour, 512 * 512).ToArray();
            blank.Texture.SetPixels32(pixels);
            blank.Texture.Apply(false, false);
            var png = blank.Texture.EncodeToPNG();
            var layer = _project!.AddGuidedRegionLayer(_guideMask, png, replaceExisting: true);
            ForgetRemovedMapLayer(previousId);
            _createdMapLayers.Add(layer.Id);
            _mapSourcePng[layer.Id] = png;
            SetGuidedMaskPreview(layer, blank, pixels);
            _guideCreateMasks[_guideMask] = true;
            _guideMaskLayers[_guideMask] = layer.Id;
            _guideCreatedMasks[_guideMask] = layer.Id;
            SelectGuidedMaskLayer();
            _pixelMapBrush = false;
            MarkGuidedMaskUnsaved();
        }, "Shape or paint the mask, then save and link it.");
    }

    private void ImportGuidedMask(string path)
    {
        ApplyGuideChange(() =>
        {
            var png = WorldProject.ReadBoundedPng(path, "Mask PNGs");
            using var image = new OwnedTexture(2, 2);
            if (!image.Texture.LoadImage(png)) throw new InvalidDataException("The mask PNG could not be decoded.");
            var pixels = image.Texture.GetPixels32();
            var layer = GuidedLayer();
            if (_guideMask == GuidedMapMask.Playable)
            {
                if (pixels.Any(pixel => pixel.a != 255 || (ColorKey(pixel.r, pixel.g, pixel.b) is not (0x00FF00 or 0x0000FF or 0xFF0000))) ||
                    !pixels.Any(pixel => ColorKey(pixel.r, pixel.g, pixel.b) == 0x00FF00))
                    throw new InvalidDataException("Use opaque green, blue and red for the playable area and include at least one green pixel.");
                SavePlayableArea(image, pixels);
                return;
            }
            if (pixels.Any(pixel => pixel.a != 0 && pixel.a != 255))
                throw new InvalidDataException("Use solid region colours without semi-transparent edges.");
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i].a == 0) pixels[i] = new Color32(0, 0, 0, 255);
            image.Texture.SetPixels32(pixels);
            image.Texture.Apply(false, false);
            if (layer == null)
                layer = CreateGuidedLayerFromPng(image.Texture.EncodeToPNG(), pixels);
            var palette = layer.Regions.Select(region => ColorKey(region.R, region.G, region.B)).ToHashSet();
            if (pixels.Any(pixel => ColorKey(pixel.r, pixel.g, pixel.b) != 0 && !palette.Contains(ColorKey(pixel.r, pixel.g, pixel.b))))
                throw new InvalidDataException("Use exact region colours from the cards below. Unassigned pixels can be black.");
            CaptureMapUndo(layer.Id);
            SetGuidedMaskPreview(layer, image, pixels);
            _guideMaskLayers[_guideMask] = layer.Id;
            SelectGuidedMaskLayer();
            MarkGuidedMaskUnsaved();
        }, _guideMask == GuidedMapMask.Playable ? "Mask saved and linked." : "Mask loaded. Save and link it to continue.");
    }

    private WorldProject.MapLayer CreateGuidedLayerFromPng(byte[] png, Color32[] pixels)
    {
        if (_guideMask == GuidedMapMask.DeepMining)
            throw new InvalidOperationException("Create a deep mining layer first to choose the resource colours.");
        var colours = new HashSet<uint>();
        foreach (var pixel in pixels)
        {
            var colour = ColorKey(pixel.r, pixel.g, pixel.b);
            if (colour != 0) colours.Add(colour);
            if (colours.Count > 64)
                throw new InvalidDataException("Use a region-mask PNG with at most 64 exact colours plus black for unassigned pixels.");
        }
        var project = _project!;
        var layer = project.AddGuidedRegionLayer(_guideMask, png);
        foreach (var colour in colours)
        {
            var rgb = new MapRgbValue((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
            if (_guideMask == GuidedMapMask.Named)
            {
                if (colour != 0x00FF00) project.AddGeographicRegion(layer.Id, rgb);
                continue;
            }
            var id = project.AddGuidedPoiRegion(layer);
            var region = layer.Regions.Single(item => item.Id == id);
            project.SetRegionColour(layer, region, rgb);
        }
        return layer;
    }

    private void SetGuidedMaskPreview(WorldProject.MapLayer layer, OwnedTexture image, Color32[] pixels)
    {
        var texture = image.Texture;
        texture.name = "World Creator layer " + layer.Id;
        texture.filterMode = FilterMode.Point;
        if (_mapLayerPreviews.TryGetValue(layer.Id, out var previous)) Destroy(previous);
        _mapLayerPreviews[layer.Id] = image.Take();
        _mapLayerPixels[layer.Id] = pixels;
        _editedMapLayers.Add(layer.Id);
        CachePoiPositions(layer, texture);
    }

    private void SaveGuidedMask(WorldProject.MapLayer layer)
    {
        ApplyGuideChange(() =>
        {
            if (_deepMiningMixDirty && _deepMiningEditLayer == layer) ApplyDeepMiningMix();
            if (_editedMapLayers.Contains(layer.Id))
                _project!.SetMapLayerTexture(layer.Id, _mapLayerPreviews[layer.Id].EncodeToPNG());
            _guideMaskSaved.Add(_guideMask);
        }, "Mask saved and linked.");
    }

    private sealed class OwnedTexture : IDisposable
    {
        private Texture2D? _texture;
        internal OwnedTexture(int width, int height, TextureFormat format = TextureFormat.RGBA32) =>
            _texture = new Texture2D(width, height, format, false);
        internal Texture2D Texture => _texture!;
        internal Texture2D Take() { var texture = Texture; _texture = null; return texture; }
        public void Dispose() { if (_texture != null) Destroy(_texture); }
    }
}
