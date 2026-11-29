using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private readonly StarAppearanceDraft _currentStarAppearance = new StarAppearanceDraft();
    private WorldProject? _starAppearanceProject;
    private string? _starAppearancePrimary;
    private string? _editSunId;
    private bool _editingBlackHole;
    private bool _starAppearancePending;
    private bool _saveStarAppearancePreset;

    private sealed class StarAppearanceDraft
    {
        internal string Texture = "";
        internal string Diameter = "4";
        internal string Glow = "1";
        internal string LightRgb = "1,1,1";
        internal string SurfaceRgb = "1,1,1";
        internal string SunPrefab = "";
    }

    /// <summary>Draws the creation tools independently of their world assignment controls.</summary>
    private void DrawAssetCreator()
    {
        DrawCreatedAssetLibrary();
        DrawCelestialLibrary();
        if (!_createCelestialOpen) DrawCurrentStarAppearance();
        DrawSkyboxCreator();
        DrawSpaceMapCreator();
    }

    /// <summary>Edits the active star appearance and keeps the already packaged texture selectable.</summary>
    private void DrawCurrentStarAppearance()
    {
        var project = _project!;
        var ids = project.EditableSunIds();
        if (_starAppearanceProject != project) _editSunId = ids[0];
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("EDIT BODY APPEARANCE", _sectionStyle!);
        var selected = Math.Max(0, Array.IndexOf(ids, _editSunId));
        var labels = ids.Select((id, i) => i == 0 ? id + " · Active primary" : project.CelestialBodyLabel(id)).ToArray();
        var choice = NativeDropdown("edit-sun", selected, labels, _buttonStyle!, GUILayout.Height(32f), GUILayout.ExpandWidth(true));
        var bodyId = ids[choice];
        var star = project.GetCustomStarAppearance(bodyId);
        if (_starAppearanceProject != project || _starAppearancePrimary != bodyId)
        {
            _starAppearanceProject = project;
            _starAppearancePrimary = bodyId;
            _currentStarAppearance.Texture = star?.TexturePath ?? "";
            _currentStarAppearance.Diameter = (star?.Diameter ?? 4f).ToString(CultureInfo.InvariantCulture);
            _currentStarAppearance.Glow = (star?.Glow ?? 1f).ToString(CultureInfo.InvariantCulture);
            _currentStarAppearance.LightRgb = star?.LightRgb ?? "1,1,1";
            _currentStarAppearance.SurfaceRgb = star?.SurfaceRgb ?? "1,1,1";
            _currentStarAppearance.SunPrefab = project.SunPrefabForBody(bodyId);
            _editingBlackHole = choice == 0 && project.JanusSkyboxPrefab != null && project.IsBlackHolePrimary(bodyId);
            if (_editingBlackHole) ReadCurrentBlackHole();
        }

        _editSunId = bodyId;
        GUILayout.Space(8f);
        var sideBySide = PageContentWidth >= 700f;
        if (sideBySide) GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        if (_editingBlackHole) DrawBlackHoleInputs(_currentBlackHole, "current-black-hole");
        else DrawStarAppearanceInputs(_currentStarAppearance, "current-star-texture", star?.TexturePath);
        GUILayout.Space(8f);
        if (NativeButton("Apply appearance", _primaryButtonStyle!, GUILayout.Width(180f), GUILayout.Height(32)))
            _starAppearancePending = true;
        GUILayout.Space(6f);
        if (NativeButton("Apply and save preset", _buttonStyle!, GUILayout.Width(180f), GUILayout.Height(32)))
        {
            _saveStarAppearancePreset = true;
            _starAppearancePending = true;
        }
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        if (_editingBlackHole) DrawBlackHolePreview(_currentBlackHole);
        else DrawCelestialDraftPreview(_currentStarAppearance);
        if (sideBySide) GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    /// <summary>Uses compatible library textures and displays the settings used by the runtime.</summary>
    private void DrawStarAppearanceInputs(StarAppearanceDraft draft, string dropdownId, string? retainedPath = null)
    {
        GUILayout.Space(8);
        GUILayout.Label("Sun template", _mutedStyle!);
        var names = new[] { string.Empty }.Concat(InstalledSunPrefabs()).ToArray();
        var selected = Math.Max(0, Array.IndexOf(names, draft.SunPrefab));
        var labels = names.Select(name => name.Length == 0 ? "Use world's sun" : name).ToArray();
        var choice = NativeDropdown(dropdownId + "-prefab", selected, labels, _buttonStyle!, GUILayout.Height(32), GUILayout.ExpandWidth(true));
        draft.SunPrefab = names[choice];
        GUILayout.Space(8);
        GUILayout.Label("Surface texture", _mutedStyle!);
        draft.Texture = DrawCelestialTexturePicker(dropdownId, draft.Texture, "Use default surface", isStar: true, retainedPath);

        GUILayout.Label("Appearance overrides use World Creator Runtime Library.", _mutedStyle!);
        draft.Diameter = DrawRotationNumber("Visual diameter", draft.Diameter, "0.1–180 Unity units at the standard sky distance.");
        draft.Glow = DrawRotationNumber("Glow", draft.Glow, "Emission multiplier from 0 to 8.");
        GUILayout.Label("Surface tint RGB (0–1)", _mutedStyle!);
        draft.SurfaceRgb = GUILayout.TextField(draft.SurfaceRgb, _inputStyle!, GUILayout.Height(30));
        GUILayout.Label("Light RGB (0–1)", _mutedStyle!);
        draft.LightRgb = GUILayout.TextField(draft.LightRgb, _inputStyle!, GUILayout.Height(30));
        if (NativeButton("Reset sun appearance", _buttonStyle!, GUILayout.Width(180f), GUILayout.Height(30f)))
        {
            draft.Texture = "";
            draft.Diameter = "4";
            draft.Glow = "1";
            draft.SurfaceRgb = draft.LightRgb = "1,1,1";
        }
    }

    /// <summary>Creates the star with its optional appearance in one model operation.</summary>
    private string CreateStarFromDraft()
    {
        var name = _newCelestialName;
        var irradiance = ParseCelestialNumber(_newCelestialIrradiance);
        var appearance = _newStarAppearance;
        return _project!.CreateCentralCelestial(name, irradiance, appearance.Texture,
            (float)ParseCelestialNumber(appearance.Diameter), (float)ParseCelestialNumber(appearance.Glow), appearance.LightRgb, appearance.SurfaceRgb, appearance.SunPrefab);
    }

    /// <summary>Applies the edit at Layout and restores the stock appearance if requested.</summary>
    private void ApplyStarAppearance()
    {
        if (!_starAppearancePending) return;
        _starAppearancePending = false;
        var savePreset = _saveStarAppearancePreset;
        _saveStarAppearancePreset = false;
        if (_project == null || _project != _starAppearanceProject || !_project.EditableSunIds().Contains(_starAppearancePrimary)) return;
        try
        {
            if (_editingBlackHole)
                _project.SetBlackHoleAppearance((float)ParseCelestialNumber(_currentBlackHole.Scale),
                    _currentBlackHole.Texture, _currentBlackHole.Tint, ReadBlackHoleValues(_currentBlackHole));
            else
            {
                var draft = _currentStarAppearance;
                _project.SetCustomStar(draft.Texture, (float)ParseCelestialNumber(draft.Diameter),
                    (float)ParseCelestialNumber(draft.Glow), draft.LightRgb, draft.SurfaceRgb, _starAppearancePrimary);
                _project.SetSunPrefab(draft.SunPrefab, _starAppearancePrimary);
            }
            _orbitSphereTexturesDirty = true;
            _status = "Applied primary body appearance.";
            if (savePreset)
            {
                var id = _starAppearancePrimary!;
                var kind = _editingBlackHole ? CreatedAssetKind.BlackHole : CreatedAssetKind.Star;
                SaveCreatedAsset(() => _project.SaveCelestialPreset(kind, id, id.Replace('_', ' ')));
            }
        }
        catch (Exception error) when (error is InvalidOperationException || error is ArgumentException
            || error is FormatException || error is OverflowException || error is System.IO.IOException || error is UnauthorizedAccessException)
        {
            _status = error.Message;
        }
    }
}
