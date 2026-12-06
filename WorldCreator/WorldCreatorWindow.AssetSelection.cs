using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    /// <summary>Selects a compatible library copy while keeping all filesystem import controls on Asset Libraries.</summary>
    private string DrawLibraryAssetDropdown(string key, string currentPath, bool terrainData, string emptyLabel, string? retainedPath = null,
        bool celestial = false, string retainedLabel = "Current project texture", float buttonWidth = 0)
    {
        EnsureAssetLibraryLoaded();
        var items = _assetLibraryItems.Where(asset => terrainData
            ? new[] { ".raw", ".data" }.Contains(Path.GetExtension(asset.FullPath).ToLowerInvariant())
            : Path.GetExtension(asset.FullPath).Equals(".png", StringComparison.OrdinalIgnoreCase))
            .Where(asset => !celestial || asset.Category == "Surface" || asset.Category == "Atmosphere / Sky" || asset.Category == "Other").ToArray();
        var paths = new[] { "" }.Concat(items.Select(asset => asset.FullPath)).ToList();
        var labels = new[] { emptyLabel }.Concat(items.Select(asset => asset.Name + " · " + asset.Category)).ToList();
        if (!string.IsNullOrEmpty(retainedPath) && !paths.Contains(retainedPath!))
        {
            paths.Add(retainedPath!);
            labels.Add(retainedLabel);
        }
        var selected = Math.Max(0, paths.IndexOf(currentPath));
        var width = buttonWidth > 0 ? GUILayout.Width(buttonWidth) : GUILayout.ExpandWidth(true);
        var next = NativeDropdown(key, selected, labels.ToArray(), _buttonStyle!, GUILayout.Height(32), width);
        if (_assetLibraryError != null) GUILayout.Label(_assetLibraryError, _mutedStyle!);
        if (items.Length == 0) GUILayout.Label("Import compatible files on Asset Libraries first.", _mutedStyle!);
        return next >= 0 && next < paths.Count ? paths[next] : currentPath;
    }

    /// <summary>Shows a small raw texture preview alongside the celestial appearance picker.</summary>
    private string DrawCelestialTexturePicker(string key, string path, string emptyLabel, bool isStar, string? retainedPath = null)
        => DrawLibraryTexturePicker(key, path, emptyLabel, isStar, retainedPath, celestial: true);

    private string DrawLibraryTexturePicker(string key, string path, string emptyLabel, bool isStar = false, string? retainedPath = null, bool celestial = false)
    {
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        path = DrawLibraryAssetDropdown(key, path, false, emptyLabel, retainedPath ?? path, celestial: celestial);
        GUILayout.EndVertical();
        GUILayout.Space(8f);
        var thumbnail = GUILayoutUtility.GetRect(52f, 38f, GUILayout.ExpandWidth(false));
        if (Event.current.type == EventType.Repaint && !string.IsNullOrEmpty(path))
        {
            RefreshCelestialDraftSurface(path, isStar);
            if (!_celestialDraftTextureUnavailable)
                GUI.DrawTexture(thumbnail, _celestialDraftSurface!, ScaleMode.ScaleToFit, true);
        }
        GUILayout.EndHorizontal();
        return path;
    }
}
