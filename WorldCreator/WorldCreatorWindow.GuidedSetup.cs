using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private static readonly string[] GuidedTerrainModes = { "Use terrain from a default world", "Import my own heightmap" };
    private static readonly string[] GuidedTerrainWorlds = Names.Skip(1).ToArray();
    private int _guideStep = -1;
    private int? _pendingGuideStep;
    private Vector2 _guideWorkScroll;
    private Vector2 _guideHelpScroll;
    private float? _guidedContentWidth;
    private int _guideTerrainMode;
    private int? _pendingGuideTerrainMode;
    private int _guideTerrainPreset;
    private int _guideAppliedPreset = -1;
    private string? _pendingGuideCompiledFolder;
    private string _guideStartingProfile = "DefaultStart";
    private int _guideSpawnMode;
    private string _guideSpawnName = "Landing site";
    private string _guideSpawnX = "0";
    private string _guideSpawnZ = "0";
    private string _guideSpawnRadius = "15";
    private bool _guideEditEquipment;

    private void ResetGuide(bool guided)
    {
        _guideStep = guided ? 0 : -1;
        _pendingGuideStep = _pendingGuideTerrainMode = null;
        _guideWorkScroll = _guideHelpScroll = Vector2.zero;
        _guideTerrainMode = _guideTerrainPreset = _guideSpawnMode = 0;
        _guideStartingProfile = "DefaultStart";
        _guideSpawnName = "Landing site";
        _guideSpawnX = _guideSpawnZ = "0";
        _guideSpawnRadius = "15";
        _guideEditEquipment = false;
        _guideAppliedPreset = -1;
        ResetGuidedMasks();
        _pendingGuideCompiledFolder = null;
    }

    private void ApplyGuideNavigation()
    {
        if (Event.current.type != EventType.Layout) return;
        if (_pendingGuideStep is int step)
        {
            if (_guideStep == 2) _editPlayableArea = _paintMode = false;
            _guideStep = step;
            _pendingGuideStep = null;
            _guideWorkScroll = _guideHelpScroll = Vector2.zero;
            CloseNativePopup();
            GUI.FocusControl(null);
            if (_guideStep == 2)
            {
                _guideMask = _pendingGuideMask ?? _guideMask;
                _pendingGuideMask = null;
                SelectGuidedMaskLayer();
            }
        }
        if (_pendingGuideTerrainMode is int mode)
        {
            _guideTerrainMode = mode;
            _pendingGuideTerrainMode = null;
        }
        ApplyGuidedMaskAction();
        if (_pendingGuideCompiledFolder is { } folder && _guideStep >= 0 && _project is { } project)
        {
            _pendingGuideCompiledFolder = null;
            if (project.UsesBuiltInTerrain)
                ConfirmEditorAction("Replace terrain and masks?", "Use this compiled terrain and clear the built-in terrain's masks?", "Replace",
                    () => ApplyGuidedCompiledTerrain(project, folder));
            else ApplyGuidedCompiledTerrain(project, folder);
        }
    }

    private void DrawGuidedSetup()
    {
        var chapter = CurrentGuideChapter;
        DrawEditorHeader();
        GUILayout.Space(CardSpacing);
        var width = Mathf.Max(1, _window.width - _windowStyle!.padding.horizontal - 28);
        var helpWidth = Mathf.Clamp(width * .28f, 210, 370);
        var workWidth = Mathf.Max(1, width - helpWidth - CardSpacing);
        GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
        _guideWorkScroll = GUILayout.BeginScrollView(_guideWorkScroll, false, true, GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar,
            GUILayout.Width(workWidth), GUILayout.ExpandHeight(true));
        _guidedContentWidth = Mathf.Max(1, workWidth - GUI.skin.verticalScrollbar.fixedWidth - 8);
        GUILayout.BeginVertical(GUILayout.Width(_guidedContentWidth.Value));
        var maskProgress = _guideStep == 2 ? $" · Layer {(int)_guideMask + 1} of {EditorHelp.GuidedMaskChapters.Length}" : "";
        GUILayout.Label($"Step {_guideStep + 1} of {EditorHelp.GuidedChapters.Length}{maskProgress}", _mutedStyle!);
        GUILayout.Label(chapter.Title, _titleStyle!);
        GUILayout.Space(12);
        DrawExportIssue();
        switch (_guideStep)
        {
            case 0: DrawGuidedIdentity(); break;
            case 1: DrawGuidedTerrain(); break;
            case 2: DrawGuidedMapMask(); break;
            case 3: DrawGuidedStartingConditions(); break;
            case 4: DrawGuidedEnvironment(); break;
            case 5: DrawGuidedReview(); break;
        }
        GUILayout.EndVertical();
        _guidedContentWidth = null;
        GUILayout.EndScrollView();
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!, GUILayout.Width(helpWidth), GUILayout.ExpandHeight(true));
        GUILayout.Label("CHAPTER HELP", _sectionStyle!);
        GUILayout.Space(8);
        _guideHelpScroll = GUILayout.BeginScrollView(_guideHelpScroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar,
            GUILayout.ExpandHeight(true));
        DrawHelpSections(chapter.Sections, cards: false);
        GUILayout.EndScrollView();
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.Space(12);
        DrawGuidedNavigation();
    }

    private void DrawGuidedIdentity()
    {
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("World name", _mutedStyle!);
        _name = GUILayout.TextField(_name, 80, _inputStyle!, GUILayout.Height(34), GUILayout.MaxWidth(550));
        GUILayout.Space(14);
        GUILayout.Label("Description", _mutedStyle!);
        _project!.SetWorldDescription(GUILayout.TextArea(_project.WorldDescription, _multilineStyle!, GUILayout.MinHeight(90)));
        GUILayout.EndVertical();
    }

    private void DrawGuidedTerrain()
    {
        var project = _project!;
        GUILayout.BeginVertical(_cardStyle!);
        var mode = NativeDropdown("guide-terrain-mode", _guideTerrainMode, GuidedTerrainModes, _buttonStyle!,
            GUILayout.MaxWidth(370), GUILayout.Height(34));
        if (mode != _guideTerrainMode) _pendingGuideTerrainMode = mode;
        GUILayout.Space(14);
        if (_guideTerrainMode == 0)
        {
            _guideTerrainPreset = NativeDropdown("guide-terrain-world", _guideTerrainPreset, GuidedTerrainWorlds, _buttonStyle!,
                GUILayout.MaxWidth(300), GUILayout.Height(34));
            GUILayout.Space(10);
            var enabled = GUI.enabled;
            GUI.enabled = enabled && (!project.UsesBuiltInTerrain || _guideAppliedPreset != _guideTerrainPreset);
            if (NativeButton("Use this terrain", _primaryButtonStyle!, GUILayout.Width(160)))
            {
                var preset = _guideTerrainPreset;
                if (project.HasGuidedTerrain)
                    ConfirmEditorAction("Replace terrain and masks?", "Use the selected world's terrain and matching masks? This replaces the current terrain and map layers.", "Replace",
                        () => ApplyGuidedTerrainPreset(preset));
                else ApplyGuidedTerrainPreset(preset);
            }
            GUI.enabled = enabled;
            if (project.UsesBuiltInTerrain && _guideAppliedPreset >= 0)
            {
                GUILayout.Space(10);
                GUILayout.Label("Using " + GuidedTerrainWorlds[_guideAppliedPreset] + " terrain.", _mutedStyle!);
            }
        }
        else
        {
            project.TerrainSourceFiles.TryGetValue("Heightmap", out var heightmap);
            if (NativeButton("Choose heightmap…", _buttonStyle!, GUILayout.Width(185)))
                BrowseEditorPath(false, "Choose a float32 heightmap", heightmap ?? "", "", path =>
                    ApplyGuideChange(() => project.SetTerrainSource("Heightmap", path), "Heightmap ready for Terrain Tools."));
            if (heightmap != null)
            {
                GUILayout.Space(6);
                GUILayout.Label(Path.GetFileName(heightmap), _mutedStyle!);
            }
            GUILayout.Space(10);
            if (NativeButton("Open Terrain Tools", _buttonStyle!, GUILayout.Width(185)))
                OpenTerrainTools();
            GUILayout.Space(10);
            if (NativeButton("Choose compiled terrain…", _primaryButtonStyle!, GUILayout.Width(230)))
                BrowseEditorPath(true, "Choose compiled terrain folder", _compiledTerrainPath, "", path => _pendingGuideCompiledFolder = path);
            if (project.CompiledTerrainFiles.Count > 0)
            {
                GUILayout.Space(8);
                GUILayout.Label("Compiled terrain ready.", _mutedStyle!);
            }
        }
        GUILayout.EndVertical();
    }

    private void ApplyGuidedTerrainPreset(int preset)
    {
        ApplyGuideChange(() =>
        {
            _project!.UseBuiltInTerrain(Files[preset + 1]);
            _guideAppliedPreset = preset;
            ResetGuidedMasks();
            LoadMapPreview();
        }, GuidedTerrainWorlds[preset] + " terrain and masks selected.");
    }

    private void ApplyGuidedCompiledTerrain(WorldProject project, string path)
    {
        ApplyGuideChange(() =>
        {
            var replacingMasks = project.UsesBuiltInTerrain;
            project.UseGuidedCompiledTerrain(path);
            _compiledTerrainPath = path;
            if (replacingMasks)
            {
                ResetGuidedMasks();
                LoadMapPreview();
            }
        }, "Compiled terrain ready.");
    }

    private void ApplyGuideChange(Action apply, string message)
    {
        try { apply(); _status = message; }
        catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
            error is InvalidOperationException || error is ArgumentException || error is System.Xml.XmlException)
        { _status = error.Message; }
    }

    private void DrawGuidedStartingConditions()
    {
        var project = _project!;
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("Landing reference", _sectionStyle!);
        DrawWorldFieldRows(project.WorldFields.Where(field => field.Label.StartsWith("Location", StringComparison.Ordinal) &&
            (field.Label.EndsWith("Latitude", StringComparison.Ordinal) || field.Label.EndsWith("Longitude", StringComparison.Ordinal))).ToArray(), "Location / ");
        GUILayout.Space(12);
        GUILayout.Label("Starting profile", _sectionStyle!);
        var customStarts = project.StartConditions.Where(condition => condition.IsCustom).ToArray();
        var options = project.StartConditionOptions.Concat(customStarts.Select(condition => condition.Id)).ToArray();
        if (options.Length > 0)
        {
            var index = Mathf.Max(0, Array.IndexOf(options, _guideStartingProfile));
            var labels = project.StartConditionLabels.Concat(customStarts.Select(condition => condition.Name + " · Custom")).ToArray();
            var choice = NativeDropdown("guide-starting-profile", index, labels, _buttonStyle!,
                GUILayout.MaxWidth(330), GUILayout.Height(34));
            if (options[choice] != _guideStartingProfile) _guideEditEquipment = false;
            _guideStartingProfile = options[choice];
            if (NativeButton(_guideEditEquipment ? "Hide equipment editor" : "Customize starting equipment", _buttonStyle!, GUILayout.Width(250)))
                _pendingEquipmentChange = () => ApplyGuideChange(() =>
                {
                    if (!_guideEditEquipment)
                    {
                        project.UseInstalledStartProfile(_guideStartingProfile);
                        _guideStartingProfile = project.EditStartingEquipment(_guideStartingProfile);
                    }
                    _guideEditEquipment = !_guideEditEquipment;
                }, _guideEditEquipment ? "Equipment kept in this draft." : "Editing a private starting profile.");
        }
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("TERRAIN SPAWN", _sectionStyle!);
        if (project.HasTerrainSpawnSites)
            _guideSpawnMode = NativeDropdown("guide-spawn-mode", _guideSpawnMode,
                new[] { "Use the terrain's landing sites", "Add a custom landing site" }, _buttonStyle!,
                GUILayout.MaxWidth(350), GUILayout.Height(34));
        if (UseGuidedSpawn)
        {
            _guideSpawnName = DrawGuidedText("Landing site name", _guideSpawnName);
            GUILayout.BeginHorizontal();
            _guideSpawnX = DrawGuidedText("Map X (m)", _guideSpawnX, numeric: true);
            _guideSpawnZ = DrawGuidedText("Map Z (m)", _guideSpawnZ, numeric: true);
            _guideSpawnRadius = DrawGuidedText("Spawn radius (m)", _guideSpawnRadius, numeric: true);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        DrawGuidedLandingGlobe();
        if (_guideEditEquipment)
        {
            GUILayout.Space(CardSpacing);
            DrawStartingEquipment(_guideStartingProfile);
        }
    }

    private void DrawGuidedEnvironment()
    {
        var project = _project!;
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("GRAVITY & TEMPERATURE", _sectionStyle!);
        var gravity = project.WorldFields.FirstOrDefault(field => field.Label.StartsWith("Gravity", StringComparison.Ordinal));
        if (gravity != null) DrawWorldField(gravity, "", "Gravity (m/s²)");
        DrawWorldField(project.BaselineTemperature, "", "Baseline temperature (K)");
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("ATMOSPHERE GASES", _sectionStyle!);
        DrawGasControls();
        GUILayout.EndVertical();
    }

    private void DrawGuidedReview()
    {
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label(_name, _sectionStyle!);
        if (!string.IsNullOrWhiteSpace(_project!.WorldDescription))
            GUILayout.Label(_project.WorldDescription, _mutedStyle!);
        GUILayout.Space(10);
        var terrain = _project.UsesBuiltInTerrain && _guideAppliedPreset >= 0 ? GuidedTerrainWorlds[_guideAppliedPreset] : "Imported compiled terrain";
        GUILayout.Label("Terrain: " + terrain, _mutedStyle!);
        GUILayout.Label("Map masks: " + _project.MapLayers.Count, _mutedStyle!);
        GUILayout.Label("Starting profile · " + _guideStartingProfile, _mutedStyle!);
        GUILayout.Label(UseGuidedSpawn ? $"Terrain spawn · {_guideSpawnName} ({_guideSpawnX}, {_guideSpawnZ})" : "Terrain spawn · Existing landing sites", _mutedStyle!);
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("MOD DETAILS (OPTIONAL)", _sectionStyle!);
        var project = _project;
        var author = DrawGuidedText("Mod author", project.ModAuthor ?? "World Creator");
        if (author != (project.ModAuthor ?? "World Creator")) project.ModAuthor = author;
        var version = DrawGuidedText("Mod version", project.ModVersion ?? "1.0");
        if (version != (project.ModVersion ?? "1.0")) project.ModVersion = version;
        DrawGuidedArtwork(project, "Mod browser preview", thumbnail: false);
        DrawGuidedArtwork(project, "Workshop thumbnail", thumbnail: true);
        GUILayout.EndVertical();
    }

    private bool UseGuidedSpawn => !_project!.HasTerrainSpawnSites || _guideSpawnMode == 1;

    private string DrawGuidedText(string label, string value, bool numeric = false)
    {
        GUILayout.BeginVertical(GUILayout.MinWidth(70), GUILayout.MaxWidth(numeric ? 158 : 360));
        GUILayout.Label(label, _mutedStyle!);
        var edited = GUILayout.TextField(value, 80, _inputStyle!, GUILayout.Height(32));
        GUILayout.EndVertical();
        return numeric ? MaskNumericInput(edited) : edited;
    }

    private void DrawGuidedArtwork(WorldProject project, string label, bool thumbnail)
    {
        GUILayout.BeginHorizontal();
        var button = thumbnail ? "Choose Workshop thumbnail…" : "Choose mod preview…";
        var width = Mathf.Max(245, _buttonStyle!.CalcSize(new GUIContent(button)).x + 16);
        if (NativeButton(button, _buttonStyle!, GUILayout.Width(width), GUILayout.Height(32)))
            BrowseEditorPath(false, "Choose " + label.ToLowerInvariant(), "", "png",
                path => ApplyGuideChange(() => project.SetModArtwork(path, thumbnail), label + " selected."));
        var name = project.ModArtworkName(thumbnail);
        if (name.Length > 0)
        {
            GUILayout.Label(name, _mutedStyle!);
            if (NativeButton("Clear", _buttonStyle!, GUILayout.Width(80), GUILayout.Height(32)))
                project.SetModArtwork(null, thumbnail);
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private void DrawGuidedNavigation()
    {
        var last = _guideStep == EditorHelp.GuidedChapters.Length - 1;
        var nextBlocker = GuidedNextBlocker();
        GUILayout.BeginVertical(_cardStyle!);
        if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status, _mutedStyle!);
        GUILayout.BeginHorizontal();
        var enabled = GUI.enabled;
        GUI.enabled = enabled && _guideStep > 0;
        if (NativeButton("Back", _buttonStyle!, GUILayout.Width(96))) MoveGuide(-1);
        GUI.enabled = enabled;
        if (last) GUILayout.FlexibleSpace();
        else GUILayout.Label(nextBlocker ?? "", _mutedStyle!, GUILayout.ExpandWidth(true));
        if (_guideStep == 2) DrawGuidedMaskSave();
        GUI.enabled = enabled && nextBlocker == null;
        if (last)
        {
            if (_project!.ExportedWorldId == _id && NativeButton("Finish", _buttonStyle!, GUILayout.Width(96))) QueueGuideStep(-1);
            var mods = ModSearchPaths.LocalMods(Assets.Scripts.Serialization.Settings.CurrentData?.SavePath);
            var update = _project!.CanUpdateExport(mods, _id);
            if (NativeButton(update ? "Update world mod" : "Create world mod", _primaryButtonStyle!, GUILayout.Width(170)))
            {
                if (update) ConfirmUpdateWorld();
                else Export();
            }
        }
        else if (NativeButton("Next", _primaryButtonStyle!, GUILayout.Width(96)))
        {
            if (_guideStep == 0) AssignGuidedWorldId();
            if (_guideStep == 3)
                ApplyGuideChange(() =>
                {
                    _project!.ApplyGuidedSpawn(UseGuidedSpawn ? _guideSpawnName : null, _guideSpawnX, _guideSpawnZ, _guideSpawnRadius);
                    _project.UseInstalledStartProfile(_guideStartingProfile);
                    MoveGuide(1);
                }, "Landing and starting profile set.");
            else MoveGuide(1);
        }
        GUI.enabled = enabled;
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private string? GuidedNextBlocker() => _guideStep switch
    {
        0 when string.IsNullOrWhiteSpace(_name) => "Enter a world name to continue.",
        1 when _guideTerrainMode == 0 && !_project!.UsesBuiltInTerrain => "Select a default world and click Use this terrain.",
        1 when _guideTerrainMode != 0 && (_project!.UsesBuiltInTerrain || _project.CompiledTerrainFiles.Count == 0) =>
            "Compile your heightmap in Terrain Tools, then click Choose compiled terrain.",
        2 when _guideMask == GuidedMapMask.DeepMining && _deepMiningMixDirty => "Click Apply ore mix or Cancel to finish editing the ore mix.",
        2 when !_guideMaskSaved.Contains(_guideMask) => GuidedMaskNextInstruction(),
        _ => null
    };

    private void MoveGuide(int direction)
    {
        var layer = (int)_guideMask + direction;
        if (_guideStep == 2 && layer >= 0 && layer < EditorHelp.GuidedMaskChapters.Length)
        {
            _pendingGuideMask = (GuidedMapMask)layer;
            QueueGuideStep(2);
            return;
        }
        if (_guideStep + direction == 2)
            _pendingGuideMask = direction > 0 ? GuidedMapMask.Playable : GuidedMapMask.DeepMining;
        QueueGuideStep(_guideStep + direction);
    }

    private void AssignGuidedWorldId()
    {
        if (_project!.ExportedWorldId != null) return;
        var mods = ModSearchPaths.LocalMods(Assets.Scripts.Serialization.Settings.CurrentData?.SavePath);
        _id = WorldProject.AvailableGuidedWorldId(mods, _name);
    }

    private void QueueGuideStep(int step)
    {
        _pendingGuideStep = step;
        _pendingPage = step < 0 ? 0 : EditorHelp.GuidedChapters[step].Page;
    }
}
