using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private IReadOnlyList<CreatedAssetPreset>? _createdAssetPresets;
    private string[] _createdAssetLabels = Array.Empty<string>();
    private bool _reloadCreatedAssetPresets;
    private int _createdAssetSelection;
    private CreatedAssetPreset? _pendingCreatedAsset;
    private WorldProject? _pendingCreatedAssetProject;

    private void DrawCreatedAssetLibrary()
    {
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("SAVED ASSETS", _sectionStyle!);
        try
        {
            if (_createdAssetPresets == null || _reloadCreatedAssetPresets && Event.current.type == EventType.Layout)
            {
                _createdAssetPresets = CreatedAssetLibrary.Load();
                var groups = _createdAssetPresets.ToLookup(preset => (preset.Kind, preset.Name));
                _createdAssetLabels = _createdAssetPresets.Select((preset, i) => preset.Name + " · " + CreatedAssetKindLabel(preset.Kind) +
                    (groups[(preset.Kind, preset.Name)].Count() > 1 ? " · " + (i + 1) : "")).ToArray();
                _reloadCreatedAssetPresets = false;
            }
            var presets = _createdAssetPresets;
            if (presets.Count == 0)
                GUILayout.Label("Created bodies, skyboxes and space maps will appear here for reuse in other worlds.", _mutedStyle!);
            else
            {
                _createdAssetSelection = NativeDropdown("created-asset-preset", Mathf.Clamp(_createdAssetSelection, 0, presets.Count - 1),
                    _createdAssetLabels, _buttonStyle!, GUILayout.Height(32), GUILayout.ExpandWidth(true));
                var selected = presets[Mathf.Clamp(_createdAssetSelection, 0, presets.Count - 1)];
                if (selected.Kind == CreatedAssetKind.Star || selected.Kind == CreatedAssetKind.BlackHole)
                    GUILayout.Label("Using this preset changes the draft's primary body.", _mutedStyle!);
                if (NativeButton("Use preset in this world", _primaryButtonStyle!, GUILayout.Width(210), GUILayout.Height(32)))
                {
                    _pendingCreatedAsset = selected;
                    _pendingCreatedAssetProject = _project;
                }
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            GUILayout.Label(error.Message, _mutedStyle!);
        }
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
    }

    private static string CreatedAssetKindLabel(CreatedAssetKind kind) => kind switch
    {
        CreatedAssetKind.Planet => "Planet / moon",
        CreatedAssetKind.BlackHole => "Black hole",
        CreatedAssetKind.SpaceMap => "Space map",
        CreatedAssetKind.Skybox => "Skybox",
        _ => "Star"
    };

    private void ApplyCreatedAssetPreset()
    {
        var preset = _pendingCreatedAsset;
        _pendingCreatedAsset = null;
        if (preset == null || _project == null || _project != _pendingCreatedAssetProject) return;
        try
        {
            if (preset.Kind == CreatedAssetKind.SpaceMap)
            {
                _project.UseSpaceMapPreset(preset);
                LoadSpaceMapCreator(_project.ReadAuthoredSpaceMap());
                _spaceMapPresetName = preset.Name;
                _spaceMapEditorProject = _project;
            }
            else if (preset.Kind == CreatedAssetKind.Skybox)
            {
                _project.UseSkyboxPreset(preset);
                ReadSkyboxDraft();
            }
            else
            {
                var id = _project.AddCelestialPreset(preset);
                if (preset.Kind != CreatedAssetKind.Planet)
                {
                    _starAppearanceProject = _project;
                    _starAppearancePrimary = null;
                    _editSunId = id;
                    _createCelestialOpen = false;
                }
                if (_rotationDraftProject == _project) _rotationDraftKey = _project.GetRotationSettings().InputKey;
                _orbitSphereTexturesDirty = true;
            }
            _status = "Added " + preset.Name + " to this draft.";
        }
        catch (Exception error) when (error is InvalidOperationException || error is ArgumentException || error is FormatException ||
            error is OverflowException || error is IOException || error is UnauthorizedAccessException)
        {
            _status = error.Message;
        }
    }

    private void SaveCreatedAsset(Action save)
    {
        try
        {
            save();
            _reloadCreatedAssetPresets = true;
            _status += " Saved to your asset presets.";
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is ArgumentException)
        {
            _status += " Could not save the preset: " + error.Message;
        }
    }
}
