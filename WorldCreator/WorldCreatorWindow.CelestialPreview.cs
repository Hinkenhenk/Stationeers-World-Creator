using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private Texture2D? _celestialDraftSurface;
    private RenderTexture? _celestialDraftTarget;
    private string? _celestialDraftTexturePath;
    private bool _celestialDraftIsStar;
    private bool _celestialDraftNeutralSurface;
    private bool _celestialDraftTextureUnavailable;
    private Quaternion _celestialDraftRotation = DefaultOrbitRotation();
    private int _celestialDraftDragControl;
    private (Quaternion Rotation, float Scale, Color Tint, float? Glow)? _renderedCelestialDraft;

    /// <summary>Draws and rotates the fitted globe as the creation inputs change.</summary>
    private void DrawCelestialDraftPreview(StarAppearanceDraft? star)
    {
        var width = Mathf.Clamp(PageContentWidth - 56f, 48f, 292f);
        var isStar = star != null;
        var hasTexture = !string.IsNullOrEmpty(star?.Texture);
        var daylight = ReadDraftColour(star?.LightRgb ?? "1,1,1", Color.white);
        var tint = isStar ? ReadDraftColour(star!.SurfaceRgb, Color.white) : ReadDraftColour(_newCelestialRgb, new Color(.5f, .6f, .8f));
        var size = 4f;
        if (isStar) size = ReadDraftNumber(star!.Diameter, size, WorldProject.MinStarDiameter, WorldProject.MaxStarDiameter);
        if (!isStar) size = ReadDraftNumber(_newCelestialRadius, 6371f, float.Epsilon, float.MaxValue);
        var fittedSize = isStar ? Mathf.InverseLerp(Mathf.Log10(WorldProject.MinStarDiameter), Mathf.Log10(WorldProject.MaxStarDiameter), Mathf.Log10(size))
            : Mathf.InverseLerp(2f, 5f, Mathf.Log10(size));
        var starGlow = isStar ? ReadDraftNumber(star!.Glow, 1f, 0f, 8f) : 1f;
        var customSurface = isStar && (hasTexture || tint != Color.white || size != 4f || starGlow != 1f);
        float? glow = customSurface ? starGlow : null;

        GUILayout.BeginVertical(_cardStyle!, GUILayout.Width(width + _cardStyle!.padding.horizontal));
        GUILayout.Label("3D PREVIEW", _sectionStyle!);
        var rect = GUILayoutUtility.GetRect(width, width, GUILayout.ExpandWidth(false));
        HandleCelestialDraftDrag(rect);
        if (Event.current.type == EventType.Repaint)
        {
            var path = star?.Texture ?? _newCelestialTexture;
            if (!isStar && string.IsNullOrEmpty(path)) path = _project!.GetCelestialTemplateTexturePath(_newCelestialTemplate);
            var drawn = TryRenderCelestialDraft(path, isStar, Mathf.Lerp(.65f, 1.8f, fittedSize), tint, glow);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, new Color(.10f, .10f, .12f), 0, 0);
            if (drawn) GUI.DrawTexture(rect, _celestialDraftTarget!, ScaleMode.ScaleToFit, true);
            else GUI.Label(rect, "3D preview unavailable", _mutedStyle!);
        }

        GUILayout.Label("Drag to rotate · Size fitted to preview", _mutedStyle!);
        if (isStar)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Daylight colour", _mutedStyle!, GUILayout.ExpandWidth(false));
            var swatch = GUILayoutUtility.GetRect(22f, 18f, GUILayout.ExpandWidth(false));
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(swatch, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, daylight, 0, 0);
            GUILayout.EndHorizontal();
        }
        if (isStar) GUILayout.Label(customSurface ? "" : "Illustrative stock sun", _mutedStyle!, GUILayout.Height(20f));
        GUILayout.Label(_celestialDraftTextureUnavailable ? "Texture unavailable. Showing fallback." : string.Empty,
            _mutedStyle!, GUILayout.Height(20f));
        GUILayout.EndVertical();
    }

    /// <summary>Reuses the orbit renderer without changing its orientation or lighting state.</summary>
    private bool TryRenderCelestialDraft(string path, bool isStar, float scale, Color tint, float? glow)
    {
        try
        {
            RefreshCelestialDraftSurface(path, isStar, neutralSurface: isStar && string.IsNullOrEmpty(path) && tint != Color.white);
            var settings = (_celestialDraftRotation, scale, tint, glow);
            if (_renderedCelestialDraft == settings && _celestialDraftTarget != null && _celestialDraftTarget.IsCreated()) return true;
            if (_orbitSphereCamera == null) CreateOrbitSphereScene();
            if (_orbitSphereMaterial == null) return false;
            if (_celestialDraftTarget == null) _celestialDraftTarget = CreateOrbitRenderTexture("World Creator celestial draft", 256, 1);
            if (!_celestialDraftTarget.IsCreated() && !_celestialDraftTarget.Create()) return false;

            var sphere = _orbitSphereObject!.transform;
            var light = _orbitSphereLight!.transform;
            var rotation = sphere.rotation;
            var originalScale = sphere.localScale;
            var lightPosition = light.position;
            var lightRotation = light.rotation;
            var rendererWasEnabled = _orbitSphereRenderer!.enabled;
            try
            {
                sphere.rotation = _celestialDraftRotation;
                sphere.localScale = Vector3.one * scale;
                light.position = new Vector3(-1.4f, 1.2f, -3.0f);
                light.rotation = Quaternion.LookRotation(-light.position);
                _orbitSphereRenderer.enabled = true;
                WithIsolatedOrbitLighting(() => RenderOrbitSphere(_celestialDraftSurface!, _celestialDraftTarget, isStar, tint, glow));
            }
            finally
            {
                _orbitSphereRenderer.enabled = rendererWasEnabled;
                sphere.rotation = rotation;
                sphere.localScale = originalScale;
                light.SetPositionAndRotation(lightPosition, lightRotation);
            }

            _renderedCelestialDraft = settings;
            return true;
        }
        catch (UnityException error)
        {
            _status = "Celestial preview unavailable. " + error.Message;
            return false;
        }
    }

    /// <summary>Decodes the chosen surface once per selection and substitutes a neutral body if it fails.</summary>
    private void RefreshCelestialDraftSurface(string path, bool isStar, bool neutralSurface = false)
    {
        if (_celestialDraftSurface != null && _celestialDraftTexturePath == path && _celestialDraftIsStar == isStar
            && _celestialDraftNeutralSurface == neutralSurface) return;
        if (_celestialDraftSurface != null) Destroy(_celestialDraftSurface);
        _celestialDraftTexturePath = path;
        _celestialDraftIsStar = isStar;
        _celestialDraftNeutralSurface = neutralSurface;
        _renderedCelestialDraft = null;
        _celestialDraftSurface = null;
        if (!string.IsNullOrEmpty(path))
        {
            try { _celestialDraftSurface = LoadOrbitTexture(WorldProject.ReadCelestialPreviewPng(path)); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is ArgumentException || error is UnityException)
            { _celestialDraftSurface = null; }
        }
        _celestialDraftTextureUnavailable = !string.IsNullOrEmpty(path) && _celestialDraftSurface == null;
        _celestialDraftSurface ??= isStar ? CreateSunTexture(neutralSurface) : CreatePrimaryBodyTexture((.72f, .72f, .72f));
    }

    /// <summary>Rotates the globe around screen axes while the pointer is captured.</summary>
    private void HandleCelestialDraftDrag(Rect rect)
    {
        var control = GUIUtility.GetControlID(FocusType.Passive, rect);
        var current = Event.current;
        switch (current.GetTypeForControl(control))
        {
            case EventType.MouseDown when GUI.enabled && _nativePopupOpen == null && current.button == 0 && rect.Contains(current.mousePosition):
                GUIUtility.hotControl = _celestialDraftDragControl = control;
                current.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == control:
                var axis = new Vector3(-current.delta.y, -current.delta.x, 0f);
                if (axis.sqrMagnitude > 0.000001f)
                    _celestialDraftRotation = (Quaternion.AngleAxis(axis.magnitude * .6f, axis.normalized) * _celestialDraftRotation).normalized;
                current.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == control:
                GUIUtility.hotControl = _celestialDraftDragControl = 0;
                current.Use();
                break;
        }
    }

    /// <summary>Uses safe preview values while a numeric input is incomplete or out of range.</summary>
    private static float ReadDraftNumber(string text, float fallback, float minimum, float maximum)
    {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum
            ? value : fallback;
    }

    /// <summary>Reads RGB using the same validation as celestial export.</summary>
    private static Color ReadDraftColour(string text, Color fallback)
    {
        return WorldProject.TryParseCelestialColour(text, out var value) ? new Color(value.R, value.G, value.B) : fallback;
    }

    /// <summary>Releases the draft's texture and render target when its form or page closes.</summary>
    private void ReleaseCelestialDraftPreview()
    {
        if (_celestialDraftDragControl != 0 && Event.current != null && GUIUtility.hotControl == _celestialDraftDragControl)
            GUIUtility.hotControl = 0;
        _celestialDraftDragControl = 0;
        if (_celestialDraftSurface != null) Destroy(_celestialDraftSurface);
        if (_celestialDraftTarget != null)
        {
            _celestialDraftTarget.Release();
            Destroy(_celestialDraftTarget);
        }
        _celestialDraftSurface = null;
        _celestialDraftTarget = null;
        _celestialDraftTextureUnavailable = false;
        _renderedCelestialDraft = null;
        ReleaseBlackHolePreview();
    }
}
