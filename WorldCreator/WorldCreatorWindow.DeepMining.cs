using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private WorldProject.MapLayer? _deepMiningEditLayer;
    private string? _deepMiningEditRegion;
    private readonly Dictionary<string, string> _deepMiningPercentages = new Dictionary<string, string>();
    private readonly List<string> _deepMiningOreNames = new List<string>();
    private bool _deepMiningMixDirty;

    private void DrawDeepMiningMix(WorldProject.MapLayer layer, WorldProject.MapLayer.Region region)
    {
        if (_deepMiningEditLayer != layer || _deepMiningEditRegion != region.Id)
        {
            var enabled = GUI.enabled;
            GUI.enabled = enabled && !_deepMiningMixDirty;
            if (NativeButton("Edit ore mix", _buttonStyle!, GUILayout.Width(145)))
                _pendingGuideMaskAction = () => ApplyGuideChange(() =>
                {
                    var mix = _project!.GetDeepMiningMix(region.Id);
                    CloseDeepMiningMix();
                    _deepMiningEditLayer = layer;
                    _deepMiningEditRegion = region.Id;
                    foreach (var (ore, percent) in mix)
                    {
                        _deepMiningOreNames.Add(ore);
                        _deepMiningPercentages.Add(ore, percent.ToString("0.########", CultureInfo.InvariantCulture));
                    }
                }, "Enter the recoverable percentage for each ore.");
            GUI.enabled = enabled;
            return;
        }

        GUILayout.Space(8);
        GUILayout.Label("Recoverable ore (%)", _sectionStyle!);
        GUILayout.Label("Enter 0% to leave an ore out. Totals below 100% reduce the recoverable yield.", _mutedStyle!);
        foreach (var ore in _deepMiningOreNames)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(ore == "Hydrocarbon" ? "Coal (hydrocarbon)" : HumanizeXmlName(ore), _mutedStyle!);
            GUILayout.FlexibleSpace();
            var value = _deepMiningPercentages[ore];
            var edited = MaskNumericInput(GUILayout.TextField(value, _inputStyle!, GUILayout.Width(88)));
            if (edited != value)
            {
                _deepMiningPercentages[ore] = edited;
                _deepMiningMixDirty = true;
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.BeginHorizontal();
        if (NativeButton("Apply ore mix", _primaryButtonStyle!, GUILayout.Width(140)))
            _pendingGuideMaskAction = () => ApplyGuideChange(ApplyDeepMiningMix, "Ore mix updated.");
        if (NativeButton("Cancel", _buttonStyle!, GUILayout.Width(90)))
            _pendingGuideMaskAction = CloseDeepMiningMix;
        GUILayout.EndHorizontal();
    }

    private void ApplyDeepMiningMix()
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var pair in _deepMiningPercentages)
        {
            if (!decimal.TryParse(pair.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                throw new InvalidOperationException("Enter a numeric percentage for " + pair.Key + ".");
            values.Add(pair.Key, percent);
        }
        _project!.SetDeepMiningMix(_deepMiningEditLayer!, _deepMiningEditRegion!, values);
        MarkGuidedMaskUnsaved();
        CloseDeepMiningMix();
    }

    private void CloseDeepMiningMix()
    {
        _deepMiningEditLayer = null;
        _deepMiningEditRegion = null;
        _deepMiningOreNames.Clear();
        _deepMiningPercentages.Clear();
        _deepMiningMixDirty = false;
    }
}
