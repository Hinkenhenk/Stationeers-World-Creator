using System;
using System.IO;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private WorldProject? _skyboxDraftProject;
    private string _skyboxName = "Custom skybox";
    private string _skyboxImage = "";
    private string _skyboxTint = "1,1,1";

    private void ReadSkyboxDraft()
    {
        var skybox = _project!.CustomSkybox;
        _skyboxDraftProject = _project;
        _skyboxName = skybox?.Name ?? "Custom skybox";
        _skyboxImage = skybox?.TexturePath ?? "";
        _skyboxTint = skybox?.Tint ?? "1,1,1";
    }

    private void DrawSkyboxCreator()
    {
        if (_skyboxDraftProject != _project) ReadSkyboxDraft();

        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("SKYBOX", _sectionStyle!);
        GUILayout.Label("Use the world sky with a tint, or import a 2:1 panoramic PNG in Asset Libraries and select it here.", _mutedStyle!);
        GUILayout.Space(10);
        GUILayout.Label("Preset name", _mutedStyle!);
        _skyboxName = GUILayout.TextField(_skyboxName, 80, _inputStyle!, GUILayout.MaxWidth(340));
        GUILayout.Space(8);
        GUILayout.Label("Panorama", _mutedStyle!);
        _skyboxImage = DrawCelestialTexturePicker("skybox-panorama", _skyboxImage, "Use world sky", isStar: true);
        GUILayout.Space(8);
        GUILayout.Label("Sky tint RGB (0–1)", _mutedStyle!);
        GUILayout.BeginHorizontal();
        _skyboxTint = GUILayout.TextField(_skyboxTint, _inputStyle!, GUILayout.Width(160), GUILayout.Height(30));
        var swatch = GUILayoutUtility.GetRect(30, 30, GUILayout.Width(30), GUILayout.Height(30));
        if (Event.current.type == EventType.Repaint && WorldProject.TryParseCelestialColour(_skyboxTint, out var tint))
            GUI.DrawTexture(swatch, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0,
                new Color(tint.R, tint.G, tint.B), 0, 0);
        if (_project!.CustomStar is { } star && NativeButton("Use sunlight color", _buttonStyle!, GUILayout.Width(160), GUILayout.Height(30)))
            _skyboxTint = star.LightRgb;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Space(8);
        GUILayout.Label("Custom skyboxes use World Creator Runtime Library. Panoramas can be up to 4096 × 2048 and 32 MiB.", _mutedStyle!);
        GUILayout.Space(8);
        GUILayout.BeginHorizontal();
        if (NativeButton("Apply and save skybox", _primaryButtonStyle!, GUILayout.Width(185), GUILayout.Height(32)))
            ApplySkyboxDraft();
        if (NativeButton("Restore world sky", _buttonStyle!, GUILayout.Width(165), GUILayout.Height(32)))
        {
            _project.SetCustomSkybox("Custom skybox", "", "1,1,1");
            ReadSkyboxDraft();
            _status = "Restored the world's skybox.";
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
    }

    private void ApplySkyboxDraft()
    {
        try
        {
            _project!.SetCustomSkybox(_skyboxName, _skyboxImage, _skyboxTint);
            if (_project.CustomSkybox == null)
            {
                _status = "Using the world's skybox.";
                return;
            }
            _status = "Applied the custom skybox.";
            SaveCreatedAsset(_project.SaveSkyboxPreset);
        }
        catch (Exception error) when (error is InvalidOperationException || error is IOException ||
            error is ArgumentException || error is UnauthorizedAccessException)
        {
            _status = error.Message;
        }
    }
}
