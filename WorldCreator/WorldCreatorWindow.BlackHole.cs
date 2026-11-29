using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private readonly BlackHoleDraft _newBlackHole = new BlackHoleDraft();
    private readonly BlackHoleDraft _currentBlackHole = new BlackHoleDraft();
    private string _newBlackHoleIrradiance = "2402";
    private GameObject? _janusPreview;
    private MeshRenderer? _janusRenderer;
    private int _janusMaterialIndex;
    private float _janusPreviewDiameter;
    private Vector3 _janusPreviewCenter;
    private Quaternion _janusPreviewFacing;
    private MaterialPropertyBlock? _janusPreviewProperties;

    private sealed class BlackHoleDraft
    {
        internal string Scale = "70";
        internal string Tint = WorldProject.JanusTint;
        internal string Texture = "";
        internal string[] Values = WorldProject.JanusControls.Select(control => control.Default.ToString("R", CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>Loads the selected world's native scale and saved material overrides into the editor.</summary>
    private void ReadCurrentBlackHole()
    {
        var saved = _project!.CustomBlackHole;
        _currentBlackHole.Scale = (string?)_project.JanusSkyboxPrefab?.Element("Scale")?.Element("x") ?? "70";
        _currentBlackHole.Tint = saved?.Tint ?? WorldProject.JanusTint;
        _currentBlackHole.Texture = saved?.TexturePath ?? "";
        _currentBlackHole.Values = WorldProject.JanusControls.Select((control, i) => (saved?.Values[i] ?? control.Default).ToString("R", CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>Exposes the relevant texture slot and settings on Janus's native accretion material.</summary>
    private void DrawBlackHoleInputs(BlackHoleDraft draft, string key)
    {
        draft.Scale = DrawRotationNumber("Skybox scale", draft.Scale, "Uniform scale of the native Janus skybox object. 1–350.");
        GUILayout.Label("Accretion disk texture", _mutedStyle!);
        draft.Texture = DrawCelestialTexturePicker(key + "-disk", draft.Texture, "Use native disk texture", isStar: true);
        GUILayout.Label("Disk tint RGB (0–1)", _mutedStyle!);
        draft.Tint = GUILayout.TextField(draft.Tint, _inputStyle!, GUILayout.Height(30f));
        for (var i = 0; i < draft.Values.Length; i++)
        {
            var control = WorldProject.JanusControls[i];
            draft.Values[i] = DrawRotationNumber(control.Label, draft.Values[i], $"Supported range {control.Min}–{control.Max}.");
        }
        if (NativeButton("Reset disk appearance", _buttonStyle!, GUILayout.Width(180f), GUILayout.Height(30f)))
        {
            draft.Texture = "";
            draft.Tint = WorldProject.JanusTint;
            draft.Values = WorldProject.JanusControls.Select(control => control.Default.ToString("R", CultureInfo.InvariantCulture)).ToArray();
        }
    }

    /// <summary>Parses draft parameters before the model validates and saves them.</summary>
    private static float[] ReadBlackHoleValues(BlackHoleDraft draft) => draft.Values.Select(text => (float)ParseCelestialNumber(text)).ToArray();

    /// <summary>Draws the native Janus geometry with the draft's material overrides.</summary>
    private void DrawBlackHolePreview(BlackHoleDraft draft)
    {
        var width = Mathf.Clamp(PageContentWidth - 56f, 48f, 292f);
        GUILayout.BeginVertical(_cardStyle!, GUILayout.Width(width + _cardStyle!.padding.horizontal));
        GUILayout.Label("3D PREVIEW", _sectionStyle!);
        var rect = GUILayoutUtility.GetRect(width, width, GUILayout.ExpandWidth(false));
        HandleCelestialDraftDrag(rect);
        if (Event.current.type == EventType.Repaint)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, new Color(.10f, .10f, .12f), 0, 0);
            if (TryRenderBlackHolePreview(draft)) GUI.DrawTexture(rect, _celestialDraftTarget!, ScaleMode.ScaleToFit, false);
            else GUI.Label(rect, "Janus preview unavailable", _mutedStyle!);
        }
        GUILayout.Label("Drag to rotate · Size fitted to preview", _mutedStyle!);
        GUILayout.Label(_celestialDraftTextureUnavailable ? "Texture unavailable. Showing native texture." : string.Empty,
            _mutedStyle!, GUILayout.Height(20f));
        GUILayout.EndVertical();
    }

    /// <summary>Renders a native mesh copy in the shared preview camera without affecting the game prefab.</summary>
    private bool TryRenderBlackHolePreview(BlackHoleDraft draft)
    {
        try
        {
            if (_janusPreview == null && !CreateBlackHolePreview()) return false;
            RefreshCelestialDraftSurface(draft.Texture, true);
            _renderedCelestialDraft = null;
            if (_orbitSphereCamera == null) CreateOrbitSphereScene();
            if (_celestialDraftTarget == null) _celestialDraftTarget = CreateOrbitRenderTexture("World Creator celestial draft", 256, 1);
            if (!_celestialDraftTarget.IsCreated() && !_celestialDraftTarget.Create()) return false;

            var properties = _janusPreviewProperties!;
            properties.Clear();
            properties.SetColor("_Color", ReadDraftColour(draft.Tint, ReadDraftColour(WorldProject.JanusTint, Color.white)));
            for (var i = 0; i < draft.Values.Length; i++)
            {
                var control = WorldProject.JanusControls[i];
                properties.SetFloat(control.Property, ReadDraftNumber(draft.Values[i], control.Default, control.Min, control.Max));
            }
            if (!string.IsNullOrEmpty(draft.Texture) && !_celestialDraftTextureUnavailable)
                properties.SetTexture("_AccretionTexture", _celestialDraftSurface!);
            _janusRenderer!.SetPropertyBlock(properties, _janusMaterialIndex);
            RenderBlackHolePreview(draft);
            return true;
        }
        catch (UnityException error)
        {
            _status = "Janus preview unavailable. " + error.Message;
            return false;
        }
    }

    /// <summary>Copies only mesh geometry, local transforms and the Janus shader material from the game resource.</summary>
    private bool CreateBlackHolePreview()
    {
        var prefab = Resources.Load<GameObject>("WorldEnvironment/SkyBoxes/Janus");
        if (prefab == null) return false;
        var native = prefab.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(renderer =>
            Array.Exists(renderer.sharedMaterials, material => material != null && material.shader.name == "Custom/Blackhole"));
        var mesh = native?.GetComponent<MeshFilter>()?.sharedMesh;
        if (native == null || mesh == null) return false;

        _janusPreview = new GameObject("World Creator Janus draft") { layer = 31, hideFlags = HideFlags.HideAndDontSave };
        _janusPreview.SetActive(false);
        _janusPreview.AddComponent<MeshFilter>().sharedMesh = mesh;
        _janusRenderer = _janusPreview.AddComponent<MeshRenderer>();
        _janusRenderer.sharedMaterials = native.sharedMaterials;
        _janusRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _janusRenderer.receiveShadows = false;
        _janusMaterialIndex = Array.FindIndex(native.sharedMaterials, material => material != null && material.shader.name == "Custom/Blackhole");
        _janusPreviewDiameter = Mathf.Max(.001f, Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z));
        _janusPreviewCenter = mesh.bounds.center;
        var normals = mesh.isReadable ? mesh.normals : Array.Empty<Vector3>();
        var front = normals.Length > 0 ? normals[0] : Vector3.back;
        _janusPreviewFacing = Quaternion.FromToRotation(front, Vector3.back);
        _janusPreviewProperties = new MaterialPropertyBlock();
        return true;
    }

    /// <summary>Frames the mesh, renders into the square target, then restores the shared camera.</summary>
    private void RenderBlackHolePreview(BlackHoleDraft draft)
    {
        var camera = _orbitSphereCamera!;
        var target = camera.targetTexture;
        var aspect = camera.aspect;
        var active = RenderTexture.active;
        var cameraPosition = camera.transform.position;
        var background = camera.backgroundColor;
        var wasOrthographic = camera.orthographic;
        var fieldOfView = camera.fieldOfView;
        var farClip = camera.farClipPlane;
        var scale = ReadDraftNumber(draft.Scale, 70f, 1f, 350f);
        var size = Mathf.Lerp(4f, 15f, Mathf.InverseLerp(0f, Mathf.Log10(350f), Mathf.Log10(scale))) / _janusPreviewDiameter;
        try
        {
            var transform = _janusPreview!.transform;
            transform.localScale = Vector3.one * size;
            var facing = Quaternion.RotateTowards(Quaternion.identity, _celestialDraftRotation, 55f) * _janusPreviewFacing;
            transform.SetPositionAndRotation(-(facing * _janusPreviewCenter) * size, facing);
            _janusPreview.SetActive(true);
            camera.targetTexture = _celestialDraftTarget;
            camera.aspect = 1f;
            // Janus is a single-sided lensing quad. The shader needs a perspective view and an opaque background.
            camera.orthographic = false;
            camera.fieldOfView = 38f;
            camera.farClipPlane = 80f;
            camera.transform.position = new Vector3(0f, 0f, -25f);
            camera.backgroundColor = new Color(.10f, .10f, .12f, 1f);
            camera.Render();
        }
        finally
        {
            _janusPreview!.SetActive(false);
            camera.targetTexture = target;
            camera.aspect = aspect;
            camera.transform.position = cameraPosition;
            camera.backgroundColor = background;
            camera.orthographic = wasOrthographic;
            camera.fieldOfView = fieldOfView;
            camera.farClipPlane = farClip;
            RenderTexture.active = active;
        }
    }

    /// <summary>Discards the temporary preview renderer while leaving the game mesh and material intact.</summary>
    private void ReleaseBlackHolePreview()
    {
        if (_janusPreview != null) Destroy(_janusPreview);
        _janusPreview = null;
        _janusRenderer = null;
        _janusPreviewProperties = null;
    }
}
