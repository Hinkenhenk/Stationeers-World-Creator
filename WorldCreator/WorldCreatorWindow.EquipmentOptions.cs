using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using System.Xml.Serialization;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Objects.Items;
using Reagents;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private static readonly string[] EquipmentChargeStates = Enum.GetValues(typeof(BatteryCellState))
        .Cast<BatteryCellState>().Select(state => state.ToString()).ToArray();
    private static readonly string[] EquipmentReagentNames = typeof(ReagentAction)
        .GetFields(BindingFlags.Instance | BindingFlags.Public)
        .Where(field => field.FieldType == typeof(double) && field.IsDefined(typeof(XmlAttributeAttribute)))
        .Select(field => field.GetCustomAttribute<XmlAttributeAttribute>()!.AttributeName)
        .Where(name => !string.IsNullOrEmpty(name)).OrderBy(name => name, StringComparer.Ordinal).ToArray();

    private XElement? _equipmentOptionsItem;
    private string _equipmentFillDraft = "";
    private string _equipmentReagentDraft = "";
    private int _equipmentReagentSelection;

    private void DrawEquipmentOptions(string conditionId, XElement item, Thing? prefab)
    {
        if (item.Name == "Spawn") return;
        var charge = item.Element("Charge");
        var fill = item.Element("Percent");
        var reagents = item.Element("Reagents");
        var canCharge = charge != null || prefab is IChargable;
        var canFill = fill != null || prefab is Consumable;
        var canSetReagents = reagents != null || (prefab is Item source
            ? source.CreatedReagentMixture != null : prefab?.ReagentMixture != null);
        if (!canCharge && !canFill && !canSetReagents && item.Element("Color") == null && prefab?.IsPaintable != true)
            return;

        var open = _equipmentOptionsItem == item;
        if (NativeButton(open ? "▾ More options" : "▸ More options", open ? _primaryButtonStyle! : _buttonStyle!,
            GUILayout.Width(170), GUILayout.Height(32)))
            _pendingEquipmentChange = () =>
            {
                _equipmentOptionsItem = open ? null : item;
                var storedFill = ReadEquipmentNumber(fill?.Attribute("Value"));
                _equipmentFillDraft = storedFill.HasValue ? FormatEquipmentNumber(Math.Min(100, storedFill.Value * 100)) : "";
                _equipmentReagentSelection = Math.Max(0, Array.FindIndex(EquipmentReagentNames, name => reagents?.Attribute(name) != null));
                if (EquipmentReagentNames.Length > 0)
                    LoadEquipmentReagentDraft(reagents, _equipmentReagentSelection);
            };
        if (!open) return;

        GUILayout.BeginVertical(_rowStyle!);
        DrawEquipmentColour(conditionId, item, prefab);
        if (canCharge) DrawEquipmentCharge(conditionId, item, charge);
        if (canFill) DrawEquipmentFill(conditionId, item, fill);
        if (canSetReagents && EquipmentReagentNames.Length > 0) DrawEquipmentReagents(conditionId, item, reagents);
        GUILayout.EndVertical();
        GUILayout.Space(10);
    }

    private void DrawEquipmentCharge(string conditionId, XElement item, XElement? charge)
    {
        var states = new[] { "Prefab default" }.Concat(EquipmentChargeStates.Select(HumanizeXmlName)).ToList();
        var stored = (string?)charge?.Attribute("State");
        var selected = charge == null ? 0 : Array.IndexOf(EquipmentChargeStates, stored ?? "Full") + 1;
        if (charge != null && selected == 0)
        {
            selected = states.Count;
            states.Add(stored + " (unavailable)");
        }
        GUILayout.BeginHorizontal();
        GUILayout.Label("Battery charge", _mutedStyle!, GUILayout.Width(115));
        var next = NativeDropdown("equipment-charge", selected, states.ToArray(), _buttonStyle!, GUILayout.Width(210), GUILayout.Height(32));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (next != selected && next >= 0 && next <= EquipmentChargeStates.Length)
            _pendingEquipmentChange = () => _project!.SetEquipmentCharge(conditionId, item,
                next == 0 ? null : EquipmentChargeStates[next - 1], state => EquipmentChargeStates.Contains(state, StringComparer.Ordinal));
    }

    private void DrawEquipmentFill(string conditionId, XElement item, XElement? fill)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Consumable fill (%)", _mutedStyle!, GUILayout.Width(145));
        _equipmentFillDraft = GUILayout.TextField(_equipmentFillDraft, _inputStyle!, GUILayout.Width(70), GUILayout.Height(32));
        if (NativeButton("Apply", _buttonStyle!, GUILayout.Width(74), GUILayout.Height(32)))
        {
            if (double.TryParse(_equipmentFillDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                _pendingEquipmentChange = () => _project!.SetEquipmentFill(conditionId, item, percent);
            else
                _status = "Enter a fill percentage from 0 to 100.";
        }
        if (fill != null && NativeButton("Use prefab default", _buttonStyle!, GUILayout.Width(158), GUILayout.Height(32)))
            _pendingEquipmentChange = () =>
            {
                _project!.SetEquipmentFill(conditionId, item, null);
                _equipmentFillDraft = "";
            };
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private void DrawEquipmentReagents(string conditionId, XElement item, XElement? mixture)
    {
        GUILayout.Space(8);
        GUILayout.Label("Reagents (g)", _sectionStyle!);
        if (mixture?.HasAttributes == true)
            GUILayout.Label(string.Join(" · ", mixture.Attributes().Select(attribute =>
                HumanizeXmlName(attribute.Name.LocalName) + " " + attribute.Value + " g")), _mutedStyle!);
        var labels = EquipmentReagentNames.Select(HumanizeXmlName).ToArray();
        GUILayout.BeginHorizontal();
        var next = NativeDropdown("equipment-reagent", _equipmentReagentSelection, labels, _buttonStyle!, GUILayout.Width(190), GUILayout.Height(32));
        if (next != _equipmentReagentSelection)
        {
            _equipmentReagentSelection = next;
            LoadEquipmentReagentDraft(mixture, next);
        }
        _equipmentReagentDraft = GUILayout.TextField(_equipmentReagentDraft, _inputStyle!, GUILayout.Width(70), GUILayout.Height(32));
        if (NativeButton("Apply", _buttonStyle!, GUILayout.Width(74), GUILayout.Height(32)))
        {
            var reagent = EquipmentReagentNames[_equipmentReagentSelection];
            if (double.TryParse(_equipmentReagentDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out var grams))
                _pendingEquipmentChange = () => _project!.SetEquipmentReagent(conditionId, item, reagent, grams,
                    id => EquipmentReagentNames.Contains(id, StringComparer.Ordinal));
            else
                _status = "Enter a non-negative reagent amount in grams.";
        }
        if (mixture != null && NativeButton("Use prefab default", _buttonStyle!, GUILayout.Width(158), GUILayout.Height(32)))
            _pendingEquipmentChange = () =>
            {
                _project!.ResetEquipmentReagents(conditionId, item);
                LoadEquipmentReagentDraft(null, _equipmentReagentSelection);
            };
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Label("Enter 0 g to remove the selected reagent.", _mutedStyle!);
    }

    private void LoadEquipmentReagentDraft(XElement? mixture, int index) =>
        _equipmentReagentDraft = FormatEquipmentNumber(ReadEquipmentNumber(mixture?.Attribute(EquipmentReagentNames[index])) ?? 0);

    private static double? ReadEquipmentNumber(XAttribute? attribute) =>
        double.TryParse(attribute?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string FormatEquipmentNumber(double value) => value.ToString("G", CultureInfo.InvariantCulture);
}
