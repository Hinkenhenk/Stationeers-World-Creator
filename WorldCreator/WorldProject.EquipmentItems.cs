using System;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    /// <summary>Changes one owned item's quantity within its installed prefab's stack limit.</summary>
    internal void SetEquipmentQuantity(string conditionId, XElement item, int quantity, int maximum)
    {
        RequireEditableEquipment(conditionId, item);
        if (item.Name == "Spawn" || maximum < 1 || quantity < 1 || quantity > maximum)
            throw new InvalidOperationException("Quantity must be between 1 and " + maximum + " for this item.");
        var element = item.Element("Quantity");
        if (element == null)
        {
            element = new XElement("Quantity");
            item.Add(element);
        }
        element.SetAttributeValue("Value", quantity.ToString(CultureInfo.InvariantCulture));
        _structureChanged = true;
    }

    internal void SetEquipmentColour(string conditionId, XElement item, string? colourId, Func<string, bool> isInstalledColour)
    {
        if (colourId != null && (string.IsNullOrWhiteSpace(colourId) || !isInstalledColour(colourId)))
            throw new InvalidOperationException("Select an installed paint colour for this item.");
        SetEquipmentSpawnValue(conditionId, item, "Color", "Id", colourId);
    }

    internal void SetEquipmentCharge(string conditionId, XElement item, string? state, Func<string, bool> isChargeState)
    {
        if (state != null && !isChargeState(state))
            throw new InvalidOperationException("Select an installed battery charge state.");
        SetEquipmentSpawnValue(conditionId, item, "Charge", "State", state);
    }

    internal void SetEquipmentFill(string conditionId, XElement item, double? percent)
    {
        if (percent is double value && (double.IsNaN(value) || value < 0 || value > 100))
            throw new InvalidOperationException("Enter a fill percentage from 0 to 100.");
        SetEquipmentSpawnValue(conditionId, item, "Percent", "Value",
            (percent / 100)?.ToString("R", CultureInfo.InvariantCulture));
    }

    internal void SetEquipmentReagent(string conditionId, XElement item, string reagent, double grams, Func<string, bool> isReagent)
    {
        if (!isReagent(reagent) || double.IsNaN(grams) || double.IsInfinity(grams) || grams < 0)
            throw new InvalidOperationException("Select a supported reagent and enter a non-negative amount in grams.");
        var mixture = RequireEquipmentSpawnAction(conditionId, item, "Reagents");
        if (mixture == null)
        {
            mixture = new XElement("Reagents");
            item.Add(mixture);
        }
        mixture.SetAttributeValue(reagent, grams == 0 ? null : grams.ToString("R", CultureInfo.InvariantCulture));
        _structureChanged = true;
    }

    internal void ResetEquipmentReagents(string conditionId, XElement item)
    {
        RequireEquipmentSpawnAction(conditionId, item, "Reagents")?.Remove();
        _structureChanged = true;
    }

    private XElement? RequireEquipmentSpawnAction(string conditionId, XElement item, string name)
    {
        RequireEditableEquipment(conditionId, item);
        if (item.Name == "Spawn") throw new InvalidOperationException("Select a physical equipment item.");
        return item.Element(name);
    }

    private void SetEquipmentSpawnValue(string conditionId, XElement item, string actionName, string attribute, string? value)
    {
        var action = RequireEquipmentSpawnAction(conditionId, item, actionName);
        if (value == null)
            action?.Remove();
        else if (action == null)
            item.Add(new XElement(actionName, new XAttribute(attribute, value)));
        else
            action.SetAttributeValue(attribute, value);
        _structureChanged = true;
    }

    /// <summary>Returns a private container label or the readable catalog name without changing the XML.</summary>
    internal string GetEquipmentName(XElement item)
    {
        var literal = (string?)item.Element("Name")?.Attribute("Value");
        if (!string.IsNullOrWhiteSpace(literal)) return literal!;
        var key = (string?)item.Element("Name")?.Attribute("Key") ?? "";
        if (key.EndsWith("Name", StringComparison.Ordinal) && _spawnNames.TryGetValue(key.Substring(0, key.Length - 4), out var name))
            return name;
        var id = (string?)item.Attribute("Id") ?? "";
        return ItemPrefabCatalog.Entries.FirstOrDefault(entry => entry.Id == id)?.Name ?? id;
    }

    /// <summary>Renames one physical container using a private localization key, preserving its contents and metadata.</summary>
    internal void SetEquipmentName(string conditionId, XElement container, string name)
    {
        RequireEditableEquipment(conditionId, container);
        if (container.Name == "Spawn" || string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Enter a name for the container.");
        if (GetEquipmentName(container) == name.Trim())
            return;
        var label = container.Element("Name");
        if (label == null)
        {
            label = new XElement("Name");
            container.Add(label);
        }
        // Each occurrence gets its own key even when the source used a shared localized name.
        var key = "WCEquipmentLabel_" + Guid.NewGuid().ToString("N");
        label.SetAttributeValue("Key", key + "Name");
        _spawnNames[key] = name.Trim();
        _structureChanged = true;
    }
}
