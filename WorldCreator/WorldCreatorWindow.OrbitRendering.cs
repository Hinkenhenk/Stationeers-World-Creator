using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private Vector3 _orbitLightDirectionView = Vector3.forward;
    private Vector3 _orbitRenderedLightDirectionView = Vector3.forward;
    private Texture2D? _orbitPlanetSurfaceTexture;
    private Texture2D? _orbitPrimarySurfaceTexture;
    private string? _orbitPrimaryTexturePath;
    private RenderTexture? _orbitSunRenderTexture;
    private RenderTexture? _orbitPlanetRenderTexture;
    private Camera? _orbitSphereCamera;
    private GameObject? _orbitSphereObject;
    private MeshRenderer? _orbitSphereRenderer;
    private Light? _orbitSphereLight;
    private Material? _orbitSphereMaterial;
    private Quaternion _orbitSphereRenderedRotation = Quaternion.identity;
    private bool _orbitSphereTexturesDirty = true;
    private byte[]? _orbitSourceSurfaceData;
    private string? _orbitPrimaryBodyIdRendered;
    private bool _orbitPrimaryIsBlackHole;
    private bool _orbitPrimaryIsStar;
    private WorldProject.StarAppearance? _orbitStarAppearance;
    private Color _orbitStarTint = Color.white;
    private Color _orbitDaylight = Color.white;
    private float? _orbitStarGlow;
    private (bool Generated, bool Neutral) _orbitPrimarySurfaceMode;
    private string? _orbitGroundTexturePath;
    private byte[]? _orbitGroundTextureData;
    /// <summary>Refreshes sphere textures and render resources, then renders only when preview inputs changed.</summary>
    private void EnsureOrbitSpherePreviews()
    {
        PrepareOrbitSphereResources();

        if (_orbitSphereCamera == null || _orbitSphereObject == null || _orbitSphereRenderer == null || _orbitSphereMaterial == null)
            return;
        Quaternion bodyRotation;
        try { bodyRotation = BodyRotationAtPhase(_orbitPhase); }
        catch (InvalidOperationException) { bodyRotation = Quaternion.identity; }
        var viewRotation = OrbitCameraRotation(_orbitView, _orbitGlobeRotation);
        var sphereRotation = viewRotation * (_orbitView == 3 ? _orbitFrameAxisOrientation : bodyRotation);
        var sourceDirection = CurrentPrimaryLightDirection();
        if (_orbitView == 3)
        {
            try
            {
                var lighting = WorldProject.CalculateRotationLighting(_orbitFrameRotation!, _orbitPhase, 0, 0, sourceDirection.x, sourceDirection.y, sourceDirection.z);
                sourceDirection = new Vector3((float)lighting.BodySunDirection.X, (float)lighting.BodySunDirection.Y, (float)lighting.BodySunDirection.Z);
            }
            catch (InvalidOperationException) { sourceDirection = Vector3.back; }
        }
        var lightDirectionView = (viewRotation * sourceDirection).normalized;
        if (!_orbitSphereTexturesDirty && Quaternion.Angle(_orbitSphereRenderedRotation, sphereRotation) < .01f && Vector3.Angle(_orbitRenderedLightDirectionView, lightDirectionView) < .01f)
            return;
        _orbitSphereObject.transform.rotation = sphereRotation;
        _orbitLightDirectionView = lightDirectionView;
        _orbitSphereLight!.transform.position = _orbitLightDirectionView * 3.5f;
        _orbitSphereLight.transform.rotation = Quaternion.LookRotation(-_orbitLightDirectionView);
        var rendererWasEnabled = _orbitSphereRenderer.enabled;
        try
        {
            _orbitSphereRenderer.enabled = true;
            RenderIsolatedOrbitSpheres();
        }
        finally
        {
            _orbitSphereRenderer.enabled = rendererWasEnabled;
        }

        _orbitSphereRenderedRotation = sphereRotation;
        _orbitRenderedLightDirectionView = _orbitLightDirectionView;
        _orbitSphereTexturesDirty = false;
    }

    /// <summary>Shares textures, sphere, light and camera between the orbital scene and close-up landing globe.</summary>
    private void PrepareOrbitSphereResources()
    {
        RefreshPrimaryBodyTexture();
        RefreshPlayableBodyTexture();
        if (_orbitPrimarySurfaceTexture == null) _orbitPrimarySurfaceTexture = CreateSunTexture();
        if (_orbitSunRenderTexture == null) _orbitSunRenderTexture = CreateOrbitRenderTexture("World Creator sun sphere");
        if (_orbitPlanetRenderTexture == null) _orbitPlanetRenderTexture = CreateOrbitRenderTexture("World Creator planet sphere");
        if (_orbitSphereCamera == null) CreateOrbitSphereScene();
    }

    /// <summary>Resolves and caches the loaded world surface image from local, workshop or game assets.</summary>
    private byte[]? LoadOrbitWorldGroundTexture()
    {
        var sourcePath = _project?.MiniMapAssetPath;
        if (string.IsNullOrWhiteSpace(sourcePath))
            return null;
        var relativePath = sourcePath.Replace('/', Path.DirectorySeparatorChar);
        var path = sourcePath;
        if (!Path.IsPathRooted(sourcePath))
        {
            var modPath = string.IsNullOrEmpty(_project?.SourceAssetRoot) ? string.Empty : Path.Combine(_project.SourceAssetRoot, relativePath);
            var gameDataPath = string.IsNullOrEmpty(_project?.SourceGameDataRoot) ? string.Empty : Path.Combine(_project.SourceGameDataRoot, relativePath);
            var gamePath = Path.Combine(Application.dataPath, "StreamingAssets", relativePath);
            path = File.Exists(modPath) ? modPath : File.Exists(gameDataPath) ? gameDataPath : gamePath;
        }

        if (string.Equals(path, _orbitGroundTexturePath, StringComparison.OrdinalIgnoreCase))
            return _orbitGroundTextureData;
        _orbitGroundTexturePath = path;
        try
        {
            _orbitGroundTextureData = File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch
        {
            _orbitGroundTextureData = null;
        }

        return _orbitGroundTextureData;
    }

    /// <summary>Renders a textured sphere into its target while restoring material, lighting and render state.</summary>
    private void RenderOrbitSphere(Texture2D surface, RenderTexture target, bool emissive, Color? tint = null, float? glow = null)
    {
        var material = _orbitSphereMaterial!;
        var camera = _orbitSphereCamera!;
        var originalShader = material.shader;
        var originalMainTexture = material.mainTexture;
        var originalColour = material.HasProperty("_Color") ? material.color : Color.white;
        var originalEmissionTexture = material.HasProperty("_EmissionMap") ? material.GetTexture("_EmissionMap") : null;
        var originalEmissionColour = material.HasProperty("_EmissionColor") ? material.GetColor("_EmissionColor") : Color.black;
        var originalEmission = material.IsKeywordEnabled("_EMISSION");
        var originalTarget = camera.targetTexture;
        var originalAspect = camera.aspect;
        var originalActive = RenderTexture.active;
        try
        {
            ConfigureOrbitSphereMaterial(material, originalShader, surface, emissive, tint, glow);
            camera.targetTexture = target;
            // The same camera also renders the wide orbit chart; never inherit that aspect for the square globe.
            camera.aspect = (float)target.width / target.height;
            Debug.Assert(Mathf.Abs(camera.aspect - 1f) < .0001f, "Landing globe must use a square camera projection.");
            camera.Render();
        }
        finally
        {
            camera.targetTexture = originalTarget;
            camera.aspect = originalAspect;
            RenderTexture.active = originalActive;
            material.shader = originalShader;
            material.mainTexture = originalMainTexture;
            if (material.HasProperty("_Color")) material.color = originalColour;
            if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", originalEmissionTexture);
            if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", originalEmissionColour);
            if (originalEmission) material.EnableKeyword("_EMISSION");
            else material.DisableKeyword("_EMISSION");
        }
    }

    /// <summary>Applies the same surface tint and emission in Asset Creator and every orbit camera view.</summary>
    private static void ConfigureOrbitSphereMaterial(Material material, Shader baseShader, Texture2D surface, bool emissive, Color? tint, float? glow)
    {
        if (material.shader != baseShader) material.shader = baseShader;
        var texturedEmission = glow.HasValue && material.HasProperty("_EmissionMap");
        if (emissive && !texturedEmission)
        {
            var unlit = Shader.Find("Unlit/Texture");
            if (unlit != null) material.shader = unlit;
        }

        material.mainTexture = surface;
        if (material.HasProperty("_Color")) material.color = texturedEmission ? Color.black : tint ?? Color.white;
        if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", texturedEmission ? surface : null);
        if (material.HasProperty("_EmissionColor"))
        {
            var emissionColour = emissive ? new Color(.75f, .31f, .04f) : Color.black;
            if (texturedEmission) emissionColour = (tint ?? Color.white) * glow.GetValueOrDefault();
            material.SetColor("_EmissionColor", emissionColour);
        }
        if (emissive) material.EnableKeyword("_EMISSION");
        else material.DisableKeyword("_EMISSION");
    }

    /// <summary>Creates an isolated transparent render target for an orbital body preview.</summary>
    private static RenderTexture CreateOrbitRenderTexture(string name, int size = 128, int samples = 2)
    {
        var texture = new RenderTexture(size, size, 16, RenderTextureFormat.ARGB32)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            antiAliasing = samples
        };
        texture.Create();
        return texture;
    }

    /// <summary>Decodes image bytes into a preview texture and releases a failed decode.</summary>
    private static Texture2D? LoadOrbitTexture(byte[] data)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        var loaded = false;
        try
        {
            loaded = ImageConversion.LoadImage(texture, data, markNonReadable: true);
            return loaded ? texture : null;
        }
        finally
        {
            if (!loaded) Destroy(texture);
        }
    }

    /// <summary>Reads an existing image file for the orbital preview, otherwise returns no texture.</summary>
    private static Texture2D? LoadOrbitTextureFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return File.Exists(path) ? LoadOrbitTexture(File.ReadAllBytes(path)) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Creates a fallback surface using the configured primary-body colour.</summary>
    private static Texture2D CreatePrimaryBodyTexture((float R, float G, float B)? bodyColor)
    {
        const int width = 256;
        const int height = 128;
        var baseColor = bodyColor.HasValue ? new Color(bodyColor.Value.R, bodyColor.Value.G, bodyColor.Value.B) : new Color(.43f, .38f, .31f);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "World Creator primary-body surface",
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var noise = Mathf.PerlinNoise(x * .045f, y * .045f) * .28f + Mathf.PerlinNoise(x * .012f + 11f, y * .012f) * .32f;
                pixels[y * width + x] = Color.Lerp(baseColor * .65f, baseColor * 1.35f, noise);
            }

        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    /// <summary>Creates the fallback black-hole appearance used when no body texture is available.</summary>
    private static Texture2D CreateBlackHoleTexture()
    {
        const int width = 256;
        const int height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "World Creator black-hole event horizon",
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var latitude = Math.Abs((y + .5f) / height - .5f) * 2f;
                var band = Mathf.Clamp01(1f - Mathf.Abs(latitude - .12f) / .11f);
                var turbulence = Mathf.PerlinNoise(x * .09f, y * .045f);
                pixels[y * width + x] = Color.Lerp(new Color(.008f, .006f, .015f), new Color(1f, .21f, .035f), band * (.55f + turbulence * .45f));
            }

        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    /// <summary>Creates the blue fallback planet surface used when no ground image can be loaded.</summary>
    private static Texture2D CreateBluePlanetTexture()
    {
        const int width = 256;
        const int height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "World Creator blue planet surface",
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var noise = Mathf.PerlinNoise(x * .035f, y * .035f) * .12f + Mathf.PerlinNoise(x * .012f + 13.7f, y * .012f) * .1f;
                var land = Mathf.PerlinNoise(x * .022f + 21f, y * .022f + 5f) > .63f;
                var shade = .86f + noise;
                pixels[y * width + x] = land ? new Color(.20f * shade, .54f * shade, .67f * shade) : new Color(.12f * shade, .43f * shade, .62f * shade);
            }

        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    /// <summary>Creates the fallback glowing stellar surface for a primary star.</summary>
    private static Texture2D CreateSunTexture(bool neutral = false)
    {
        const int width = 256;
        const int height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "World Creator solar photosphere",
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var grain = Mathf.PerlinNoise(x * .075f, y * .075f) * .5f + Mathf.PerlinNoise(x * .025f + 7f, y * .025f + 11f) * .5f;
                pixels[y * width + x] = neutral ? Color.Lerp(new Color(.35f, .35f, .35f), Color.white, grain)
                    : Color.Lerp(new Color(1f, .24f, .025f), new Color(1f, .82f, .22f), .35f + grain * .65f);
            }

        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private byte[]? _orbitPrimaryCustomTextureData;

    /// <summary>Reloads the primary texture and appearance flags when its ID or source path changes.</summary>
    private void RefreshPrimaryBodyTexture()
    {
        var primaryId = _project?.GetRotationSettings().ParentId ?? "Sun";
        var appearance = _project?.GetCustomStarAppearance(primaryId);
        if (!ReferenceEquals(_orbitStarAppearance, appearance))
        {
            _orbitStarAppearance = appearance;
            _orbitStarTint = ReadDraftColour(appearance?.SurfaceRgb ?? "1,1,1", Color.white);
            _orbitDaylight = ReadDraftColour(appearance?.LightRgb ?? "1,1,1", Color.white);
            _orbitStarGlow = appearance != null && (appearance.Texture != null || _orbitStarTint != Color.white
                || appearance.Diameter != 4f || appearance.Glow != 1f) ? appearance.Glow : null;
            _orbitSphereTexturesDirty = true;
        }
        var customTexture = appearance?.Texture;
        var generated = customTexture == null && _orbitStarGlow.HasValue;
        var surfaceMode = (Generated: generated, Neutral: generated && _orbitStarTint != Color.white);
        var primaryTexturePath = _project?.GetPrimaryBodyTexturePath(primaryId);
        var primaryIsBlackHole = appearance == null && (_project?.IsBlackHolePrimary(primaryId) ?? false);
        var primaryIsStar = !primaryIsBlackHole && (appearance != null || (_project?.IsStarPrimary(primaryId) ?? false));
        if (!ReferenceEquals(customTexture, _orbitPrimaryCustomTextureData) || _orbitPrimarySurfaceMode != surfaceMode
            || _orbitPrimaryIsStar != primaryIsStar || _orbitPrimaryIsBlackHole != primaryIsBlackHole
            || !string.Equals(primaryId, _orbitPrimaryBodyIdRendered, StringComparison.Ordinal) || !string.Equals(primaryTexturePath, _orbitPrimaryTexturePath, StringComparison.OrdinalIgnoreCase))
        {
            if (_orbitPrimarySurfaceTexture != null)
                Destroy(_orbitPrimarySurfaceTexture);
            var primaryData = customTexture == null ? (surfaceMode.Generated ? null : LoadOrbitTextureFile(primaryTexturePath)) : LoadOrbitTexture(customTexture);
            _orbitPrimaryCustomTextureData = customTexture;
            _orbitPrimarySurfaceTexture = primaryData ?? (primaryIsBlackHole ? CreateBlackHoleTexture() : primaryIsStar
                ? CreateSunTexture(surfaceMode.Neutral) : CreatePrimaryBodyTexture(_project?.GetPrimaryBodyColor(primaryId)));
            _orbitPrimarySurfaceMode = surfaceMode;
            _orbitPrimaryBodyIdRendered = primaryId;
            _orbitPrimaryTexturePath = primaryTexturePath;
            _orbitPrimaryIsBlackHole = primaryIsBlackHole;
            _orbitPrimaryIsStar = primaryIsStar;
            _orbitSphereTexturesDirty = true;
        }
    }

    /// <summary>Selects the loaded world ground image or a surface library asset for the playable body.</summary>
    private void RefreshPlayableBodyTexture()
    {
        var surfaceAsset = _project?.ProjectAssets.Where(asset => asset.Category.Equals("Surface", StringComparison.OrdinalIgnoreCase) && (asset.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase) || asset.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || asset.Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(asset => asset.Name.IndexOf("ground", StringComparison.OrdinalIgnoreCase) >= 0 || asset.Name.IndexOf("surface", StringComparison.OrdinalIgnoreCase) >= 0 || asset.Name.IndexOf("terrain", StringComparison.OrdinalIgnoreCase) >= 0).FirstOrDefault();
        var surfaceData = LoadOrbitWorldGroundTexture() ?? surfaceAsset?.Data;
        if (_orbitPlanetSurfaceTexture == null || !ReferenceEquals(surfaceData, _orbitSourceSurfaceData))
        {
            if (_orbitPlanetSurfaceTexture != null)
                Destroy(_orbitPlanetSurfaceTexture);
            _orbitPlanetSurfaceTexture = surfaceData == null ? CreateBluePlanetTexture() : LoadOrbitTexture(surfaceData) ?? CreateBluePlanetTexture();
            _orbitSourceSurfaceData = surfaceData;
            _orbitSphereTexturesDirty = true;
        }
    }

    /// <summary>Creates the isolated camera, sphere material and light used only for preview rendering.</summary>
    private void CreateOrbitSphereScene()
    {
        var cameraObject = new GameObject("World Creator orbit preview camera")
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = 31
        };
        _orbitSphereCamera = cameraObject.AddComponent<Camera>();
        _orbitSphereCamera.enabled = false;
        _orbitSphereCamera.clearFlags = CameraClearFlags.SolidColor;
        _orbitSphereCamera.backgroundColor = new Color(0, 0, 0, 0);
        _orbitSphereCamera.orthographic = true;
        _orbitSphereCamera.orthographicSize = 1.08f;
        _orbitSphereCamera.renderingPath = RenderingPath.Forward;
        _orbitSphereCamera.nearClipPlane = .1f;
        _orbitSphereCamera.farClipPlane = 10f;
        _orbitSphereCamera.cullingMask = 1 << 31;
        cameraObject.transform.position = new Vector3(0, 0, -4);
        cameraObject.transform.rotation = Quaternion.identity;
        _orbitSphereObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _orbitSphereObject.name = "World Creator orbit preview sphere";
        _orbitSphereObject.hideFlags = HideFlags.HideAndDontSave;
        _orbitSphereObject.layer = 31;
        _orbitSphereObject.transform.position = Vector3.zero;
        _orbitSphereObject.transform.localScale = Vector3.one * 1.8f;
        var collider = _orbitSphereObject.GetComponent("SphereCollider");
        if (collider != null)
            Destroy(collider);
        _orbitSphereRenderer = _orbitSphereObject.GetComponent<MeshRenderer>();
        _orbitSphereRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _orbitSphereRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        _orbitSphereRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _orbitSphereRenderer.receiveShadows = false;
        _orbitSphereRenderer.enabled = false;
        var shader = Shader.Find("Standard");
        if (shader == null)
            shader = Shader.Find("Diffuse");
        if (shader != null)
            _orbitSphereMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
        if (_orbitSphereMaterial != null)
            _orbitSphereRenderer.sharedMaterial = _orbitSphereMaterial;
        if (_orbitSphereMaterial != null)
        {
            if (_orbitSphereMaterial.HasProperty("_Metallic"))
                _orbitSphereMaterial.SetFloat("_Metallic", 0f);
            if (_orbitSphereMaterial.HasProperty("_Glossiness"))
                _orbitSphereMaterial.SetFloat("_Glossiness", 0f);
        }

        var lightObject = new GameObject("World Creator orbit preview light")
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = 31
        };
        _orbitSphereLight = lightObject.AddComponent<Light>();
        _orbitSphereLight.type = LightType.Spot;
        _orbitSphereLight.renderMode = LightRenderMode.ForcePixel;
        _orbitSphereLight.intensity = 1.2f;
        _orbitSphereLight.range = 8f;
        _orbitSphereLight.spotAngle = 55f;
        _orbitSphereLight.cullingMask = 1 << 31;
    }
}
