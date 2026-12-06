using System;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using TerrainSystem;

namespace WorldCreator;

[HarmonyPatch]
internal static class CaveTerrainImport
{
    private static readonly Type? Utility = typeof(WorldManager).Assembly.GetType("UI.ImGuiUi.ImGuiTerrainUtilityWindow");
    private static readonly FieldInfo? Imported = Utility?.GetField("ImportedData");
    private static readonly PropertyInfo? Generating = Utility?.GetProperty("IsGenerating");
    private static readonly MethodInfo? Close = Utility?.GetMethod("OnClose");

    internal static Action<VoxelOctree?>? Receive { get; set; }
    internal static bool Available => Imported?.FieldType == typeof(VoxelOctree) && Generating != null && Close != null;

    private static bool Prepare() => Available;
    private static MethodBase? TargetMethod() => Close;

    private static void Prefix()
    {
        var receive = Receive;
        if (receive == null) return;
        Receive = null;
        var terrain = GameManager.GameState == GameState.None && Generating!.GetValue(null) is false
            ? Imported!.GetValue(null) as VoxelOctree : null;
        if (terrain != null)
            Imported!.SetValue(null, null); // The utility normally clears its octree when it closes.
        receive(terrain);
    }
}
