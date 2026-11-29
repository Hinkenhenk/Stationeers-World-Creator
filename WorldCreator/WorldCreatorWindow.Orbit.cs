using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private int _orbitView;
    private float _orbitPhase = 45f;
    private float _orbitZoom = 1f;
    private Quaternion _orbitGlobeRotation = DefaultOrbitRotation();
    private Quaternion _orbitFrameAxisOrientation = Quaternion.identity;
    private float _orbitSimulationSpeed = 1f;
    private float _landingSimulationSpeed = 1f;
    private bool _orbitSimulationPlaying;
    private bool _orbitDragging;
    private Vector2 _orbitDragPosition;

    private void DrawCompanionFeatures()
    {
        if (_project?.CompanionSettings is not { } settings) return;
        var legacyDefault = (float?)settings.Attribute("Irradiance") > 0;
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("COMPANION STAR EFFECTS", _sectionStyle!);
        DrawToggle("TerrainLight", "Terrain light", legacyDefault);
        DrawToggle("LensFlare", "Lens flare", legacyDefault);
        DrawToggle("SolarPower", "Solar panel output", legacyDefault);
        DrawToggle("SolarHeating", "Solar heating", false);
        GUILayout.EndVertical();

        void DrawToggle(string key, string label, bool fallback)
        {
            var enabled = (bool?)settings.Attribute(key) ?? fallback;
            var value = GUILayout.Toggle(enabled, label);
            if (value != enabled) _project.SetCompanionFeature(key, value);
        }
    }
    /// <summary>Reads the orbit period from the draft fields with a one-day fallback for invalid drafts.</summary>
    private double OrbitPeriodDays()
    {
        var field = _project?.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / Period"));
        return field != null && double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 1d;
    }

    /// <summary>Arranges the orbital preview beside its editable orbital and landing settings.</summary>
    private void DrawOrbitPreview()
    {
        PrepareOrbitFrame();
        var distance = _project!.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / SemiMajorAxisAu") || f.Label.EndsWith(" / SemiMajorAxisKm"));
        var eccentricity = _project!.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / Eccentricity"));
        var validOrbit = OrbitPreviewFraming.TryReadOrbit(distance?.Value, eccentricity?.Value, out var a, out var e);
        var sideBySide = UnityEngine.Screen.width >= 1400;
        if (sideBySide)
            GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        var unit = distance?.Label.EndsWith("Au") == true ? "AU" : "km";
        if (validOrbit) DrawOrbitDistanceSummary(distance!, a, e);
        else GUILayout.Label("The preview needs a positive orbital distance and an orbit shape from 0 to below 1. You can keep editing the controls.", _mutedStyle!);
        DrawOrbitCameraControls();
        // Keep the orbit map large while placing editable values alongside it on wide displays.
        var chartHeight = Mathf.Clamp(UnityEngine.Screen.height * 0.38f, 240f, 560f);
        var chart = GUILayoutUtility.GetRect(100, chartHeight, GUILayout.ExpandWidth(true));
        GUI.Box(chart, "");
        GUI.BeginGroup(chart);
        var localChart = new Rect(0, 0, chart.width, chart.height);
        var landingPointHidden = false;
        var radius = 0d;
        try
        {
            if (!validOrbit)
                GUI.Label(localChart, "Complete the orbital distance and shape values to resume the preview.", _mutedStyle!);
            else if (_orbitView == 3)
                landingPointHidden = DrawLandingSiteSurface(localChart, WorldAngle("Latitude"), WorldAngle("Longitude"));
            else
                radius = DrawOrbitalSystemChart(chart, a, e);
        }
        finally
        {
            GUI.EndGroup();
        }
        if (_orbitView == 3)
        {
            if (landingPointHidden)
                GUILayout.Label("The selected landing point is on the far side; drag the globe to bring it into view.", _mutedStyle!);
            GUILayout.Label(
                "Red: landing site. Lighting follows the draft rotation and axis. This is an illustrative coordinate preview; terrain, eclipses and parent-star lighting in nested systems are not simulated.",
                _mutedStyle!
            );
        }
        else
        {
            GUILayout.Label("Primary body  ·  playable body  ·  Current distance " + (validOrbit ? radius.ToString("0.###", CultureInfo.InvariantCulture) + " " + unit : "—"), _mutedStyle!);
            GUILayout.Label(
                "Illustrative projection from the configured orbital elements; phase and camera controls do not change world XML. Confirm runtime timing and coordinate conventions in game.",
                _mutedStyle!
            );
        }

        HandleOrbitPreviewDrag(chart);
        GUILayout.EndVertical();
        GUILayout.Space(CardSpacing);
        if (sideBySide)
            GUILayout.BeginVertical(_cardStyle!, GUILayout.Width(Mathf.Clamp(UnityEngine.Screen.width * 0.27f, 320f, 520f)), GUILayout.ExpandHeight(true));
        else
            GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        DrawOrbitSettings();
        GUILayout.EndVertical();
        if (sideBySide)
            GUILayout.EndHorizontal();
    }

    private void PrepareOrbitFrame()
    {
        _orbitFrameRotation = _project!.GetRotationSettings();
        try
        {
            var axis = _orbitFrameRotation.NormalizedAxis;
            _orbitFrameAxisOrientation = Quaternion.FromToRotation(Vector3.up, new Vector3((float)axis.X, (float)axis.Y, (float)axis.Z));
        }
        catch (InvalidOperationException) { _orbitFrameAxisOrientation = Quaternion.identity; }
    }

    private void DrawGuidedLandingGlobe()
    {
        GUILayout.BeginVertical(_cardStyle!);
        GUILayout.Label("LANDING SITE PREVIEW", _sectionStyle!);
        var chart = GUILayoutUtility.GetRect(100, Mathf.Clamp(_window.height * .36f, 230f, 460f), GUILayout.ExpandWidth(true));
        GUI.Box(chart, "");
        var previousView = _orbitView;
        _orbitView = 3;
        GUI.BeginGroup(chart);
        var hidden = false;
        try
        {
            PrepareOrbitFrame();
            hidden = DrawLandingSiteSurface(new Rect(0, 0, chart.width, chart.height), WorldAngle("Latitude"), WorldAngle("Longitude"));
        }
        finally
        {
            GUI.EndGroup();
            _orbitView = previousView;
        }
        HandleOrbitPreviewDrag(chart, landing: true);
        GUILayout.Label(hidden ? "Drag the globe to find the landing marker." : "Drag to rotate the globe.", _mutedStyle!);
        GUILayout.EndVertical();
    }

    /// <summary>Groups orbital elements, landing coordinates and body-rotation controls.</summary>
    private void DrawOrbitSettings()
    {
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("ORBITAL ELEMENTS", _sectionStyle!);
        DrawOrbitParentSelector();
        foreach (var field in _project!.OrbitFields.Where(field => !field.Label.StartsWith("Celestial body/", StringComparison.Ordinal)))
            DrawOrbitField(field);
        GUILayout.EndVertical();
        DrawRotationSettings();
        if (NativeButton("Open Asset Creator", _buttonStyle!, GUILayout.Height(32))) _pendingPage = 10;
        GUILayout.Space(CardSpacing);
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("CELESTIAL BODY", _sectionStyle!);
        GUILayout.Label("Reference position, appearance, and sunrise timing for the playable body.", _mutedStyle!);
        foreach (var field in _project!.OrbitFields.Where(field => field.Label.StartsWith("Celestial body/", StringComparison.Ordinal)))
            DrawOrbitField(field);
        GUILayout.EndVertical();
        GUILayout.Space(8);
        GUILayout.Label("LANDING SITE", _sectionStyle!);
        GUILayout.Label("Coordinates on the playable body's surface.", _mutedStyle!);
        DrawLandingCoordinate("Latitude", "Latitude", "−90° to 90°");
        DrawLandingCoordinate("Longitude", "Longitude", "−180° to 180°");
    }

    /// <summary>Draws an orbital value with its player-facing label and numeric input rules.</summary>
    private void DrawOrbitField(WorldProject.Field field)
    {
        GUILayout.BeginVertical(_rowStyle!);
        var content = new GUIContent(ReadableFieldLabel(field.Label, false) + "  ⓘ", field.Tooltip);
        GUILayout.Label(content, _mutedStyle!);
        RegisterHoverTooltip(GUILayoutUtility.GetLastRect(), field.Tooltip);
        if (field.Label == WorldProject.CelestialColourLabel)
            DrawCelestialColourInput(field);
        else if (field.IsBoolean)
            field.Value = GUILayout.Toggle(bool.TryParse(field.Value, out var current) && current, new GUIContent("Enabled", field.Tooltip)) ? "true" : "false";
        else
        {
            var value = GUILayout.TextField(field.Value, _inputStyle!, GUILayout.ExpandWidth(true));
            field.Value = field.IsNumeric ? MaskNumericInput(value) : value;
        }

        GUILayout.EndVertical();
    }

    /// <summary>Draws a landing latitude or longitude field with its allowed range.</summary>
    private void DrawLandingCoordinate(string suffix, string label, string range)
    {
        var field = _project!.WorldFields.FirstOrDefault(f => f.Label.EndsWith(" / " + suffix, StringComparison.Ordinal));
        if (field == null)
            return;
        GUILayout.BeginVertical(_rowStyle!);
        GUILayout.Label(label + " (°)   " + range, _mutedStyle!);
        var value = GUILayout.TextField(field.Value, _inputStyle!, GUILayout.ExpandWidth(true));
        field.Value = MaskNumericInput(value);
        GUILayout.EndVertical();
    }

    /// <summary>Reads a draft landing coordinate without changing the stored XML.</summary>
    private double WorldAngle(string suffix)
    {
        var field = _project!.WorldFields.FirstOrDefault(f => f.Label.EndsWith(" / " + suffix, StringComparison.Ordinal));
        return field != null && double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.IsNaN(value) && !double.IsInfinity(value) ? value : 0d;
    }

    /// <summary>Draws the textured landing globe, coordinate grid and landing marker, reporting a hidden marker.</summary>
    private bool DrawLandingSiteSurface(Rect chart, double latitude, double longitude)
    {
        try { LandingSiteSunAngle(_orbitPhase, _orbitFrameRotation!); }
        catch (InvalidOperationException error) { GUI.Label(chart, error.Message, _mutedStyle!); return true; }
        EnsureOrbitSpherePreviews();
        var radius = Mathf.Min(Mathf.Max(18f, Mathf.Min(chart.width, chart.height) * .39f * _orbitZoom), Mathf.Min(chart.width, chart.height) * .47f);
        var center = new Vector2(chart.center.x, chart.center.y);
        if (_orbitPlanetRenderTexture != null)
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2, radius * 2), _orbitPlanetRenderTexture, ScaleMode.StretchToFill, true);
        var surfaceRadius = radius * (0.9f / 1.08f);
        var lightScreenDirection = new Vector2(_orbitLightDirectionView.x, -_orbitLightDirectionView.y);
        DrawOrbitPin(center, lightScreenDirection, surfaceRadius, new Color(1f, .76f, .28f));
        var dim = new Color(.72f, .84f, .87f, .48f);
        for (var meridian = -150; meridian <= 180; meridian += 30)
            DrawGlobeMeridian(center, surfaceRadius, meridian, dim, 1f);
        for (var latitudeLine = -60; latitudeLine <= 60; latitudeLine += 30)
            DrawGlobeLatitude(center, surfaceRadius, latitudeLine, dim, 1f);
        DrawGlobeMeridian(center, surfaceRadius, longitude, Accent, 2f);
        DrawGlobeLatitude(center, surfaceRadius, latitude, TemperatureOrange, 2f);
        var marker = ProjectGlobePoint(latitude, longitude, center, surfaceRadius);
        if (marker.Depth <= 0)
        {
            DrawOrbitPin(center, (marker.Point - center) / surfaceRadius, surfaceRadius, new Color(1f, .2f, .24f));
            return false;
        }

        return true;
    }

    /// <summary>Draws matching solar and landing-site pins with a short stem and a coloured square head.</summary>
    private static void DrawOrbitPin(Vector2 center, Vector2 direction, float radius, Color colour)
    {
        var head = center + direction * (radius + 15f);
        DrawOrbitLine(center + direction * (radius * .88f), head, new Color(colour.r, colour.g, colour.b, .8f), 2f);
        DrawOrbitMarker(head, 9f, colour);
    }

    /// <summary>Draws the visible part of one longitude line on the rotated globe.</summary>
    private void DrawGlobeMeridian(Vector2 center, float radius, double longitude, Color color, float thickness)
    {
        var hasPrevious = false;
        var previous = Vector2.zero;
        for (var latitude = -90; latitude <= 90; latitude += 3)
        {
            var projected = ProjectGlobePoint(latitude, longitude, center, radius);
            if (projected.Depth > 0)
            {
                hasPrevious = false;
                continue;
            }

            if (hasPrevious)
                DrawOrbitLine(previous, projected.Point, color, thickness);
            previous = projected.Point;
            hasPrevious = true;
        }
    }

    /// <summary>Draws the visible part of one latitude line on the rotated globe.</summary>
    private void DrawGlobeLatitude(Vector2 center, float radius, double latitude, Color color, float thickness)
    {
        var hasPrevious = false;
        var previous = Vector2.zero;
        for (var longitude = -180; longitude <= 180; longitude += 3)
        {
            var projected = ProjectGlobePoint(latitude, longitude, center, radius);
            if (projected.Depth > 0)
            {
                hasPrevious = false;
                continue;
            }

            if (hasPrevious)
                DrawOrbitLine(previous, projected.Point, color, thickness);
            previous = projected.Point;
            hasPrevious = true;
        }
    }

    /// <summary>Projects a surface coordinate into chart pixels and retains depth for visibility checks.</summary>
    private (Vector2 Point, double Depth) ProjectGlobePoint(double latitude, double longitude, Vector2 center, float radius)
    {
        var point = WorldProject.GeographicSurfaceNormal(latitude, longitude);
        var rotated = _orbitGlobeRotation * (_orbitFrameAxisOrientation * new Vector3((float)point.X, (float)point.Y, (float)point.Z));
        return (new Vector2(center.x + rotated.x * radius, center.y - rotated.y * radius), rotated.z);
    }

    /// <summary>Defines the initial viewing orientation shared by the orbital and landing previews.</summary>
    private static Quaternion DefaultOrbitRotation()
    {
        return Quaternion.AngleAxis(-28f, Vector3.right) * Quaternion.AngleAxis(35f, Vector3.up);
    }

    /// <summary>Applies mouse dragging to the shared globe orientation while retaining control capture.</summary>
    private void HandleOrbitPreviewDrag(Rect chart, bool landing = false)
    {
        var current = Event.current;
        var control = GUIUtility.GetControlID(FocusType.Passive, chart);
        if ((_orbitView >= 2 || landing) && current.type == EventType.MouseDown && current.button == 0 && chart.Contains(current.mousePosition))
        {
            _orbitDragging = true;
            _orbitDragPosition = current.mousePosition;
            GUIUtility.hotControl = control;
            current.Use();
        }
        else if (_orbitDragging && GUIUtility.hotControl == control && current.type == EventType.MouseDrag)
        {
            var delta = current.mousePosition - _orbitDragPosition;
            _orbitDragPosition = current.mousePosition;
            // Rotate around screen axes, so front-facing surface points follow the pointer at every globe orientation.
            var dragAxis = new Vector3(-delta.y, -delta.x, 0f);
            if (dragAxis.sqrMagnitude > 0.000001f)
                _orbitGlobeRotation = (Quaternion.AngleAxis(delta.magnitude * .6f, dragAxis.normalized) * _orbitGlobeRotation).normalized;
            current.Use();
        }
        else if (_orbitDragging && GUIUtility.hotControl == control && (current.type == EventType.MouseUp || current.type == EventType.MouseLeaveWindow))
        {
            _orbitDragging = false;
            GUIUtility.hotControl = 0;
            current.Use();
        }
    }

    /// <summary>Reads a draft orbital angle with a zero fallback for invalid input.</summary>
    private double OrbitAngle(string suffix)
    {
        var field = _project!.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / " + suffix, StringComparison.Ordinal));
        return field != null && double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.IsNaN(value) && !double.IsInfinity(value) ? value * Math.PI / 180d : 0d;
    }

    /// <summary>Calculates the direction from the playable body toward the primary body at the preview phase.</summary>
    private Vector3 CurrentPrimaryLightDirection()
    {
        return PrimaryLightDirectionAtPhase(_orbitPhase);
    }

    /// <summary>Calculates the body-to-parent light direction at one mean orbital phase in the native XYZ plane.</summary>
    private Vector3 PrimaryLightDirectionAtPhase(float phase)
    {
        var eccentricityField = _project!.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / Eccentricity", StringComparison.Ordinal));
        if (eccentricityField == null || !double.TryParse(eccentricityField.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var eccentricity) || double.IsNaN(eccentricity) || double.IsInfinity(eccentricity) || eccentricity < 0 || eccentricity >= 1)
            return Vector3.back;
        var position = CalculateOrbitPosition(
            SolveEccentricAnomaly(phase * Math.PI / 180d, eccentricity),
            eccentricity,
            OrbitAngle("Inclination"),
            OrbitAngle("LongitudeOfAscendingNode"),
            OrbitAngle("ArgumentOfPeriapsis")
        );
        return new Vector3((float)-position.x, (float)-position.z, (float)-position.y).normalized;
    }

    /// <summary>Solves the eccentric anomaly used to place the body along its elliptical orbit.</summary>
    private static double SolveEccentricAnomaly(double meanAnomaly, double eccentricity)
    {
        var eccentricAnomaly = meanAnomaly;
        for (var i = 0; i < 8; i++)
            eccentricAnomaly -= (eccentricAnomaly - eccentricity * Math.Sin(eccentricAnomaly) - meanAnomaly) / (1 - eccentricity * Math.Cos(eccentricAnomaly));
        return eccentricAnomaly;
    }

    /// <summary>Transforms an elliptical orbit position by inclination, ascending node and periapsis.</summary>
    private static Vector3 CalculateOrbitPosition(double eccentricAnomaly, double eccentricity, double inclination, double node, double periapsis)
    {
        var x = Math.Cos(eccentricAnomaly) - eccentricity;
        var y = Math.Sqrt(1 - eccentricity * eccentricity) * Math.Sin(eccentricAnomaly);
        var cosPeriapsis = Math.Cos(periapsis);
        var sinPeriapsis = Math.Sin(periapsis);
        var inPlaneX = cosPeriapsis * x - sinPeriapsis * y;
        var inPlaneY = sinPeriapsis * x + cosPeriapsis * y;
        var cosNode = Math.Cos(node);
        var sinNode = Math.Sin(node);
        var cosInclination = Math.Cos(inclination);
        var sinInclination = Math.Sin(inclination);
        var orbitX = cosNode * inPlaneX - sinNode * cosInclination * inPlaneY;
        var orbitY = sinNode * inPlaneX + cosNode * cosInclination * inPlaneY;
        var orbitZ = sinInclination * inPlaneY;
        return new Vector3((float)orbitX, (float)orbitY, (float)orbitZ);
    }

    /// <summary>Shares the preset camera orientation between orbit positions, depth, rendered bodies and sunlight.</summary>
    private static Quaternion OrbitCameraRotation(int view, Quaternion dragRotation) =>
        view == 0 ? Quaternion.AngleAxis(-90f, Vector3.right) : view == 1 ? Quaternion.identity : dragRotation;

    /// <summary>Draws a coloured square marker centred on an orbital chart position.</summary>
    private static void DrawOrbitMarker(Vector2 point, float size, Color color)
    {
        var previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(point.x - size / 2f, point.y - size / 2f, size, size), Texture2D.whiteTexture);
        GUI.color = previous;
    }

    /// <summary>Draws chart lines as pixel runs so nested scroll clipping cannot rotate or displace the orbit path.</summary>
    private static void DrawOrbitLine(Vector2 from, Vector2 to, Color color, float thickness)
    {
        if (Event.current.type != EventType.Repaint) return;
        var delta = to - from;
        if (delta.sqrMagnitude < 0.01f)
            return;
        var origin = Vector2.Min(from, to);
        var width = Mathf.CeilToInt(Mathf.Abs(delta.x)) + 1;
        var height = Mathf.CeilToInt(Mathf.Abs(delta.y)) + 1;
        var previousColor = GUI.color;
        try
        {
            GUI.color = color;
            foreach (var run in MapOutlineDrawing.Runs(from.x - origin.x, from.y - origin.y,
                to.x - origin.x, to.y - origin.y, width, height))
                GUI.DrawTexture(new Rect(origin.x + run.X - (thickness - 1) / 2f,
                    origin.y + run.Y - (thickness - 1) / 2f,
                    run.Width + thickness - 1, run.Height + thickness - 1), Texture2D.whiteTexture);
        }
        finally
        {
            GUI.color = previousColor;
        }
    }

    /// <summary>Shows the periapsis, apoapsis, orbital period and applicable sunlight estimate.</summary>
    private void DrawOrbitDistanceSummary(WorldProject.Field distance, double a, double e)
    {
        var unit = distance.Label.EndsWith("Au") ? "AU" : "km";
        var periapsis = a * (1 - e);
        var apoapsis = a * (1 + e);
        GUILayout.Label("Periapsis: " + periapsis.ToString("0.###", CultureInfo.InvariantCulture) + " " + unit + "    Apoapsis: " + apoapsis.ToString("0.###", CultureInfo.InvariantCulture) + " " + unit);
        var period = _project!.OrbitFields.FirstOrDefault(f => f.Label.EndsWith(" / Period"));
        if (period != null && double.TryParse(period.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var days) && !double.IsNaN(days) && !double.IsInfinity(days))
            GUILayout.Label("Orbital period: " + days.ToString("0.###", CultureInfo.InvariantCulture) + " simulated days");
        if (unit == "AU" && _project.IsStarPrimary(_project.GetRotationSettings().ParentId))
        {
            var solar = _project.PrimaryIrradianceDraft;
            var reference = WorldProject.DefaultPrimaryIrradiance;
            if (!string.IsNullOrWhiteSpace(solar) && (!double.TryParse(solar, NumberStyles.Float, CultureInfo.InvariantCulture, out reference)
                || double.IsNaN(reference) || double.IsInfinity(reference) || reference < 0)) return;
            var farSunlight = reference / Math.Pow(apoapsis, 2);
            var nearSunlight = reference / Math.Pow(periapsis, 2);
            if (double.IsFinite(farSunlight) && double.IsFinite(nearSunlight))
                GUILayout.Label(FormattableString.Invariant($"Estimated sunlight: {farSunlight:0.#}–{nearSunlight:0.#} W/m² ({reference:0.###} W/m² at 1 AU)"));
        }
    }

    /// <summary>Edits view mode, zoom, simulation speed and phase without modifying world XML.</summary>
    private void DrawOrbitCameraControls()
    {
        GUILayout.BeginHorizontal();
        var selectedOrbitView = NativeSelectionGrid(_orbitView, new[] { "Above (XZ)", "Side (XY)", "3D", "Landing site" }, 4, _buttonStyle!, GUILayout.MaxWidth(540));
        _orbitView = selectedOrbitView;
        GUILayout.FlexibleSpace();
        if (NativeButton("−", _buttonStyle!, GUILayout.Width(34)))
            _orbitZoom = Mathf.Clamp(_orbitZoom - 0.2f, 0.6f, 2.4f);
        GUILayout.Label(Mathf.RoundToInt(_orbitZoom * 100f) + "%", _mutedStyle!, GUILayout.Width(44));
        if (NativeButton("+", _buttonStyle!, GUILayout.Width(34)))
            _orbitZoom = Mathf.Clamp(_orbitZoom + 0.2f, 0.6f, 2.4f);
        GUILayout.Space(10);
        if (NativeButton("Reset view", _buttonStyle!, GUILayout.Width(150), GUILayout.Height(32)))
        {
            _orbitSystemError = null;
            _orbitZoom = 1f;
            _orbitGlobeRotation = DefaultOrbitRotation();
        }

        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (NativeButton(_orbitSimulationPlaying ? "Pause preview" : "▶ Simulate", _primaryButtonStyle!, GUILayout.Width(150)))
            _orbitSimulationPlaying = !_orbitSimulationPlaying;
        GUILayout.Label(_orbitView == 3 ? "1× = 1 body rotation/min" : "1× = 1 orbit/min", _mutedStyle!, GUILayout.Width(230));
        var speeds = new[] { .1f, .25f, .5f, 1f, 10f };
        var selectedSpeed = _orbitView == 3 ? _landingSimulationSpeed : _orbitSimulationSpeed;
        var speedIndex = Mathf.Max(0, Array.IndexOf(speeds, selectedSpeed));
        var nextSpeed = NativeDropdown("orbit-preview-speed", speedIndex, new[] { "0.1×", "0.25×", "0.5×", "1×", "10×" }, _buttonStyle!, GUILayout.Width(150));
        if (nextSpeed >= 0 && nextSpeed < speeds.Length)
        {
            if (_orbitView == 3) _landingSimulationSpeed = speeds[nextSpeed];
            else _orbitSimulationSpeed = speeds[nextSpeed];
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (_orbitView == 3)
            GUILayout.Label("Landing site · drag to rotate the view; simulation uses the applied rotation and axis", _mutedStyle!);
        else
        {
            GUILayout.Label(
                "Position along orbit: " + Mathf.RoundToInt(_orbitPhase) + "°" + (_orbitView == 2 ? "   ·   Drag the preview to rotate" : "") + (_orbitSimulationPlaying ? "   ·   Simulating at " + _orbitSimulationSpeed.ToString("0", CultureInfo.InvariantCulture) + "×" : ""),
                _mutedStyle!
            );
            _orbitPhase = GUILayout.HorizontalSlider(_orbitPhase, 0f, 360f);
        }
    }

}
