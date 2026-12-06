using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private WorldProject? _heightmapProject;
    private string _heightmapPath = "";
    private string _heightmapLow = "8";
    private string _heightmapHigh = "128";
    private string _terrainBuildName = "";
    private string? _terrainBuildDirectory;
    private bool _flipHeightmap;
    private TerrainHeightmap? _heightmap;
    private Texture2D? _heightmapPreview;
    private bool _readingHeightmap;

    private void DrawTerrainCompiler(bool guided)
    {
        var project = _project!;
        if (_heightmapProject != project)
        {
            ClearHeightmapPreview();
            _heightmapProject = project;
            _flipHeightmap = false;
        }

        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("BUILD TERRAIN FROM HEIGHTMAP", _sectionStyle!);
        GUILayout.Label("In World Machine, set Height Output to RAW-FP32 and write the heightmap to disk.", _mutedStyle!);
        if (NativeTerrainBuild.IsRunning)
        {
            GUILayout.Label(NativeTerrainBuild.Progress, _mutedStyle!);
            GUILayout.EndVertical();
            return;
        }

        var selected = DrawLibraryAssetDropdown("build-heightmap-" + guided, _heightmapPath, true, "Choose a library heightmap",
            _heightmapPath, retainedLabel: "Selected file", buttonWidth: 270);
        if (selected != _heightmapPath) SelectHeightmap(project, selected);
        if (NativeButton("Browse for RAW-FP32…", _buttonStyle!, GUILayout.Width(225), GUILayout.Height(32)))
            BrowseEditorPath(false, "Choose a World Machine RAW-FP32 heightmap", _heightmapPath, "", path => SelectHeightmap(project, path));

        if (_readingHeightmap) GUILayout.Label("Reading heightmap…", _mutedStyle!);
        if (_heightmap is { } source)
        {
            GUILayout.Label($"{Path.GetFileName(_heightmapPath)} · {source.Size} × {source.Size} m", _mutedStyle!);
            var flip = GUILayout.Toggle(_flipHeightmap, "Flip north–south");
            if (flip != _flipHeightmap)
            {
                _flipHeightmap = flip;
                RefreshHeightmapPreview(source);
            }
            if (_heightmapPreview != null)
                GUILayout.Label(_heightmapPreview, GUILayout.Width(180), GUILayout.Height(180));
            if (source.NeedsNormalizing)
                GUILayout.Label("Source elevations are mapped proportionally to the selected height range.", _mutedStyle!);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Height of black (m)", GUILayout.Width(135));
            _heightmapLow = GUILayout.TextField(_heightmapLow, 4, _inputStyle!, GUILayout.Width(65), GUILayout.Height(29));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Height of white (m)", GUILayout.Width(135));
            _heightmapHigh = GUILayout.TextField(_heightmapHigh, 4, _inputStyle!, GUILayout.Width(65), GUILayout.Height(29));
            GUILayout.EndHorizontal();
            var rangeValid = int.TryParse(_heightmapLow, NumberStyles.None, CultureInfo.InvariantCulture, out var low);
            rangeValid &= int.TryParse(_heightmapHigh, NumberStyles.None, CultureInfo.InvariantCulture, out var high);
            rangeValid &= low >= 2 && low < high && high <= 1023 && high - low <= 895;
            if (rangeValid)
            {
                float span = high - low;
                GUILayout.Label($"Estimated surface · {low + span * source.Normalized(source.Lowest):0.#}–{low + span * source.Normalized(source.Highest):0.#} m", _mutedStyle!);
            }
            else GUILayout.Label("Use heights from 2 to 1023 m with a rise of at most 895 m.", _mutedStyle!);

            GUILayout.Space(8);
            GUILayout.Label("Terrain folder name", _mutedStyle!);
            _terrainBuildName = GUILayout.TextField(_terrainBuildName, 100, _inputStyle!, GUILayout.Width(290), GUILayout.Height(29));
            _terrainBuildDirectory ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(AssetLibrary.DirectoryPath))!, "TerrainBuilds");
            if (NativeButton("Choose output folder…", _buttonStyle!, GUILayout.Width(225), GUILayout.Height(32)))
                BrowseEditorPath(true, "Choose where to save the terrain folder", _terrainBuildDirectory, "",
                    directory => _terrainBuildDirectory = directory);
            GUILayout.Label(_terrainBuildDirectory, _mutedStyle!);

            var enabled = GUI.enabled;
            GUI.enabled = enabled && rangeValid;
            if (NativeButton("Build terrain", _primaryButtonStyle!, GUILayout.Width(172), GUILayout.Height(32)))
            {
                var path = _heightmapPath;
                var flipRows = _flipHeightmap;
                var name = _terrainBuildName;
                var directory = _terrainBuildDirectory;
                if (guided && project.UsesBuiltInTerrain)
                    ConfirmEditorAction("Replace terrain and masks?", "Building this heightmap replaces the preset terrain and its map layers.", "Build",
                        () => BuildHeightmap(project, path, flipRows, low, high, guided, directory, name));
                else BuildHeightmap(project, path, flipRows, low, high, guided, directory, name);
            }
            GUI.enabled = enabled;
        }
        GUILayout.EndVertical();
    }

    private async void SelectHeightmap(WorldProject project, string path)
    {
        ClearHeightmapPreview();
        _heightmapPath = path;
        _terrainBuildName = Path.GetFileNameWithoutExtension(path);
        if (path.Length == 0) return;
        _readingHeightmap = true;
        try
        {
            var source = await Task.Run(() => TerrainHeightmap.Read(path, out _));
            if (this == null || _project != project || _heightmapPath != path) return;
            _heightmap = source;
            RefreshHeightmapPreview(source);
        }
        catch (Exception error)
        {
            if (this != null && _project == project && _heightmapPath == path) _status = error.Message;
        }
        finally
        {
            if (this != null && _project == project && _heightmapPath == path) _readingHeightmap = false;
        }
    }

    private void RefreshHeightmapPreview(TerrainHeightmap source)
    {
        const int size = TerrainHeightmap.PreviewSize;
        if (_heightmapPreview == null)
            _heightmapPreview = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (var z = 0; z < size; z++)
        for (var x = 0; x < size; x++)
        {
            var sample = source.Preview[(_flipHeightmap ? size - 1 - z : z) * size + x];
            var value = (byte)Mathf.RoundToInt(255 * source.Normalized(sample));
            pixels[z * size + x] = new Color32(value, value, value, 255);
        }
        _heightmapPreview.SetPixels32(pixels);
        _heightmapPreview.Apply(false);
    }

    private void ClearHeightmapPreview()
    {
        if (_heightmapPreview != null) Destroy(_heightmapPreview);
        _heightmapPreview = null;
        _heightmap = null;
        _heightmapPath = "";
        _readingHeightmap = false;
    }

    private async void BuildHeightmap(WorldProject project, string path, bool flip, int low, int high, bool guided, string directory, string name)
    {
        try
        {
            var oldSize = project.TerrainWorldSize;
            var resetMasks = guided && project.UsesBuiltInTerrain;
            project.TerrainSourceFiles.TryGetValue("Crust", out var crust);
            project.TerrainSourceFiles.TryGetValue("Cracks", out var cracks);
            project.TerrainSourceFiles.TryGetValue("Lava", out var lava);
            var output = TerrainHeightmap.OutputFolder(directory, name);
            var result = await NativeTerrainBuild.Build(path, flip, low, high, crust, cracks, lava, project.LavaMinimumHeight,
                project.LavaMaximumHeight, output);
            if (this == null) return;
            if (_project != project)
            {
                _status = "Terrain saved to " + result.Folder;
                return;
            }
            var terrain = new CaveTerrain(result.Terrain);
            project.LinkHeightmapTerrain(result.Folder, path, terrain.Size, guided);
            _compiledTerrainPath = result.Folder;
            if (resetMasks)
            {
                ResetGuidedMasks();
                LoadMapPreview();
            }
            SetCaveTerrain(terrain);
            _status = "Terrain built and linked to this world." + (oldSize != project.TerrainWorldSize
                ? " World size changed. Review map masks and landing sites." : "");
            Debug.Log($"[World Creator] Built and linked {terrain.Size} m terrain at {result.Folder}.");
        }
        catch (Exception error)
        {
            if (this != null) _status = error.GetBaseException().Message;
            Debug.LogWarning("[World Creator] Terrain build: " + error);
        }
    }
}
