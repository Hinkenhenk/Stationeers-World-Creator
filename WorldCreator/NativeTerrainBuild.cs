using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Cysharp.Threading.Tasks;
using TerrainSystem;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WorldCreator;

internal static class NativeTerrainBuild
{
    private static readonly Type? NativeWindow = typeof(WorldManager).Assembly.GetType("UI.ImGuiUi.ImGuiTerrainUtilityWindow");
    private static readonly FieldInfo? Window = NativeWindow?.GetField("Window");
    private static readonly FieldInfo? Showing = NativeWindow?.GetField("IsShowing");
    private static readonly FieldInfo? CrackDepth = NativeWindow?.GetField("CrackDepth");
    private static readonly MethodInfo? SetVoxelDepth = typeof(VoxelTerrain).GetProperty(nameof(VoxelTerrain.MaxDepth))?.GetSetMethod(true);
    private static readonly PropertyInfo?[] ScratchMaps = Array.ConvertAll(
        new[] { "HeightMapArray", "ActualHeightArray", "CrustTypeArray", "CrackArray", "LavaHeightMapArray" },
        name => typeof(VoxelTerrainHeightmapImporter).GetProperty(name));

    internal static bool IsRunning { get; private set; }
    internal static string Progress { get; private set; } = "";

    internal static async Task<(string Folder, VoxelOctree Terrain)> Build(string path, bool flip, int low, int high,
        string? crust, string? cracks, string? lava, int lavaLow, int lavaHigh, string outputFolder)
    {
        if (GameManager.GameState != GameState.None)
            throw new InvalidOperationException("Build terrain from the main menu.");
        if (IsNativeWindowShowing())
            throw new InvalidOperationException("Close the game's Terrain Tools before building here.");
        if (IsRunning || IsImporting() || FillOctreeWorker.IsAnyWorking())
            throw new InvalidOperationException("A terrain build is already running.");
        var maximum = TerrainHeightmap.CompilerMaximum(low, high);
        if (lava != null && (lavaLow < 2 || lavaHigh > 1023 || lavaLow >= lavaHigh))
            throw new InvalidOperationException("Set the lava heights between 2 and 1023 m before building.");

        Texture2D? heightTexture = null, crustTexture = null, crackTexture = null, lavaTexture = null;
        VoxelOctree? terrain = null;
        string? folder = null;
        Exception? nativeFailure = null;
        Exception? workerFailure = null;
        var returnedTerrain = false;
        var nativeStarted = false;
        var oldSize = VoxelConstants.Size;
        var oldVoxelDepth = VoxelTerrain.MaxDepth;
        var oldMin = VoxelTerrainHeightmapImporter.MINTerrainHeight;
        var oldMax = VoxelTerrainHeightmapImporter.MAXTerrainHeight;
        var oldBlur = VoxelTerrainHeightmapImporter.BlurRadius;
        var oldDepth = CrackDepth?.GetValue(null);
        var oldNoise = VoxelTerrainHeightmapImporter.SimplexNoise;
        IsRunning = true;
        Progress = "Reading heightmap…";
        try
        {
            var prepared = await Task.Run(() =>
            {
                var source = TerrainHeightmap.Read(path, out var bytes);
                source.PrepareCompilerBytes(bytes, flip);
                return (source.Size, Bytes: bytes);
            });
            if (GameManager.GameState != GameState.None || IsImporting() || IsNativeWindowShowing())
                throw new InvalidOperationException("Return to the main menu and close Terrain Tools before building.");
            if (prepared.Size > SystemInfo.maxTextureSize || !SystemInfo.SupportsTextureFormat(TextureFormat.RFloat))
                throw new InvalidOperationException("The graphics device cannot load this float32 heightmap at its current resolution.");

            heightTexture = new Texture2D(prepared.Size, prepared.Size, TextureFormat.RFloat, false, true);
            heightTexture.LoadRawTextureData(prepared.Bytes);
            heightTexture.Apply(false);
            prepared.Bytes = Array.Empty<byte>();
            crustTexture = LoadMask(crust, 1);
            crackTexture = LoadMask(cracks, 1);
            lavaTexture = LoadMask(lava, 256);
            var lavaData = lavaTexture == null ? null : new LavaData(lavaTexture, lavaLow, lavaHigh);
            nativeStarted = true;
            terrain = new VoxelOctree(prepared.Size);
            terrain.PrepareOctree();
            VoxelTerrainHeightmapImporter.MINTerrainHeight = low;
            VoxelTerrainHeightmapImporter.MAXTerrainHeight = maximum;
            VoxelTerrainHeightmapImporter.BlurRadius = VoxelTerrainHeightmapImporter.DEFAULT_BLUR_RADIUS;
            CrackDepth?.SetValue(null, 16);
            VoxelTerrainHeightmapImporter.Init();
            UniTaskScheduler.UnobservedTaskException += OnNativeFailure;
            Application.logMessageReceivedThreaded += OnNativeLog;
            VoxelTerrainHeightmapImporter.GenerateTask(heightTexture, crustTexture, crackTexture, lavaData, terrain, VoxelNodeType.Dirt);
            while (IsImporting() && Volatile.Read(ref nativeFailure) == null)
            {
                Progress = StageMessage(VoxelTerrainHeightmapImporter.CurrentTask) +
                    $" · {VoxelTerrainHeightmapImporter.GetProgress():0}%";
                await UniTask.NextFrame();
            }
            while (FillOctreeWorker.IsAnyWorking()) await UniTask.NextFrame();
            if ((nativeFailure ?? workerFailure) is { } failure)
                throw new InvalidOperationException("Stationeers could not compile the heightmap.", failure);

            Progress = "Saving and validating terrain chunks…";
            folder = Path.Combine(Path.GetDirectoryName(outputFolder)!, "Terrain-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var completed = terrain;
            await Task.Run(() =>
            {
                VoxelTerrainHeightmapImporter.SaveTerrain(folder, completed, out _);
                if (AssetLibrary.ReadCompiledTerrain(folder).Size != prepared.Size)
                    throw new InvalidDataException("The game saved a terrain of the wrong size.");
                Directory.Move(folder, outputFolder);
            });
            returnedTerrain = true;
            return (outputFolder, terrain);
        }
        finally
        {
            UniTaskScheduler.UnobservedTaskException -= OnNativeFailure;
            Application.logMessageReceivedThreaded -= OnNativeLog;
            if (nativeStarted)
            {
                VoxelTerrainHeightmapImporter.CurrentTask = VoxelTerrainHeightmapImporter.HeightmapImportTask.None;
                foreach (var property in ScratchMaps) property?.SetValue(null, null);
                VoxelTerrainHeightmapImporter.SimplexNoise = oldNoise;
                VoxelTerrainHeightmapImporter.MINTerrainHeight = oldMin;
                VoxelTerrainHeightmapImporter.MAXTerrainHeight = oldMax;
                VoxelTerrainHeightmapImporter.BlurRadius = oldBlur;
                CrackDepth?.SetValue(null, oldDepth);
                VoxelTerrainHeightmapImporter.Init();
                if (GameManager.GameState == GameState.None)
                {
                    VoxelConstants.SetWorldSizeOffset(oldSize);
                    SetVoxelDepth?.Invoke(null, new object[] { oldVoxelDepth });
                }
            }
            Object.Destroy(heightTexture);
            Object.Destroy(crustTexture);
            Object.Destroy(crackTexture);
            Object.Destroy(lavaTexture);
            IsRunning = false;
            if (!returnedTerrain)
            {
                if (folder != null && Directory.Exists(folder))
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "Terrain*.dat")) File.Delete(file);
                    Directory.Delete(folder);
                }
            }
        }

        void OnNativeFailure(Exception error)
        {
            if (error.ToString().Contains("VoxelTerrainHeightmapImporter"))
                Interlocked.CompareExchange(ref nativeFailure, error, null);
        }

        void OnNativeLog(string message, string stack, LogType type)
        {
            if (type == LogType.Exception && stack.Contains("FillOctreeWorker"))
                Interlocked.CompareExchange(ref workerFailure, new InvalidOperationException(message), null);
        }
    }

    private static bool IsImporting() =>
        VoxelTerrainHeightmapImporter.CurrentTask != VoxelTerrainHeightmapImporter.HeightmapImportTask.None;

    private static bool IsNativeWindowShowing() =>
        Window?.GetValue(null) is { } window && Showing?.GetValue(window) is true;

    private static string StageMessage(VoxelTerrainHeightmapImporter.HeightmapImportTask stage) => stage switch
    {
        VoxelTerrainHeightmapImporter.HeightmapImportTask.GenerateRegionFromHeightMap => "Building terrain",
        VoxelTerrainHeightmapImporter.HeightmapImportTask.FillJobs => "Filling terrain voxels",
        _ => "Preparing terrain maps"
    };

    private static Texture2D? LoadMask(string? path, int minimum)
    {
        if (path == null) return null;
        var size = WorldProject.ReadTerrainPngSize(path);
        if (size.Width != size.Height || size.Width < minimum || (size.Width & (size.Width - 1)) != 0 ||
            size.Width > SystemInfo.maxTextureSize || new FileInfo(path).Length > 128L * 1024 * 1024)
            throw new InvalidDataException($"{Path.GetFileName(path)} must be a square, power-of-two PNG with at least {minimum} samples per side.");
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException("The terrain mask could not be decoded.");
            return texture;
        }
        catch
        {
            Object.Destroy(texture);
            throw;
        }
    }
}
