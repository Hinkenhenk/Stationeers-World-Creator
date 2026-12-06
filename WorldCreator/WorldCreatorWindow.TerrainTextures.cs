using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private static readonly string[] TerrainColourSlots = { "Distant terrain", "Close-up surface 1", "Close-up surface 2" };
    private static readonly string[] TerrainColourHelp =
    {
        "Use a top-down colour map that matches your heightmap. Paint broad areas such as dunes and exposed rock.",
        "Use a seamless tile for the main surface, such as sand. This repeats near the player.",
        "Use a second seamless tile, such as stone or sandstone. The terrain's material blend controls where it appears."
    };
    private int _terrainColourSlot;
    private string _terrainColourDraft = "";

    private void DrawTerrainTexturesCard()
    {
        var project = _project!;
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("TERRAIN TEXTURES", _sectionStyle!);
        if (!project.HasTerrainMaterials)
        {
            GUILayout.Label("Start with the complete Mars texture set, then replace individual colour maps.", _mutedStyle!);
            if (NativeButton("Use Mars starter textures", _buttonStyle!, GUILayout.Width(225)))
            {
                try { project.UseStarterTerrainTextures(); }
                catch (Exception error) { _status = error.Message; }
            }
        }
        else
        {
            var slot = NativeDropdown("terrain-colour-slot", _terrainColourSlot, TerrainColourSlots, _buttonStyle!,
                GUILayout.Height(32), GUILayout.ExpandWidth(true));
            if (slot != _terrainColourSlot) _terrainColourDraft = "";
            _terrainColourSlot = slot;
            GUILayout.Label(TerrainColourHelp[slot], _mutedStyle!);
            var field = project.TerrainColourTexture(slot);
            if (field == null)
                GUILayout.Label("This material has no colour map for this slot.", _mutedStyle!);
            else
            {
                GUILayout.Label("Current texture · " + Path.GetFileName(field.Value), _mutedStyle!);
                _terrainColourDraft = DrawLibraryTexturePicker("terrain-colour-texture", _terrainColourDraft, "Choose a PNG from the library");
                var choice = _assetLibraryItems.FirstOrDefault(asset => asset.FullPath == _terrainColourDraft);
                var enabled = GUI.enabled;
                GUI.enabled = enabled && choice != null;
                if (NativeButton("Apply colour texture", _primaryButtonStyle!, GUILayout.Width(190)) && choice != null)
                {
                    try
                    {
                        project.UseTerrainColourTexture(slot, choice);
                        _status = "Applied " + choice.Name + " to " + TerrainColourSlots[slot].ToLowerInvariant() + ".";
                    }
                    catch (Exception error) { _status = error.Message; }
                }
                GUI.enabled = enabled;
            }
            GUILayout.Space(10);
            GUILayout.Label("Start with colour. Normal maps add fine surface detail, roughness controls shine, and displacement adds relief. Those settings are in Advanced.", _mutedStyle!);
        }
        GUILayout.EndVertical();
    }
}
