using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WorldCreator;

internal sealed partial class WorldProject
{
    private string? _exportDirectory;
    internal string? ExportFilesRoot => _exportDirectory;
    internal int ExportFilesRevision { get; private set; }
    internal string? ExportedWorldId { get; private set; }
    internal string? LastExportBackup { get; private set; }

    /// <summary>Recognizes an exported world without granting permission to replace unrelated or Workshop mods.</summary>
    private void RecognizeExportedWorld()
    {
        var id = (string?)_world.Attribute("Id");
        if (id == null || _sourceAssetRoot == null || !IsGeneratedWorld(_sourceAssetRoot, id)) return;
        ExportedWorldId = id;
        _exportDirectory = Path.GetFullPath(_sourceAssetRoot);
    }

    /// <summary>Offers updates only for this draft's loaded or previously exported local mod and unchanged ID.</summary>
    internal bool CanUpdateExport(string modsDirectory, string id)
    {
        if (!IsValidWorldId(id) || id != ExportedWorldId || _exportDirectory == null) return false;
        var target = Path.GetFullPath(Path.Combine(modsDirectory, "WorldCreator_" + id));
        return string.Equals(target.TrimEnd(Path.DirectorySeparatorChar), _exportDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(target);
    }

    internal string ReadLocalWorkshopHandle(string modsDirectory, string id)
    {
        if (!CanUpdateExport(modsDirectory, id)) return "";
        try { return (string?)XDocument.Load(Path.Combine(_exportDirectory!, "About", "About.xml")).Root?.Element("WorkshopHandle") ?? ""; }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Xml.XmlException)
        { return ""; }
    }

    internal WorldProject SaveWorldXml(string modsDirectory, string id, string path, string original, string xml, out string backup,
        Action<XDocument>? gameValidation = null)
    {
        if (!CanUpdateExport(modsDirectory, id) ||
            !string.Equals(Path.GetFullPath(path), Path.Combine(_exportDirectory!, "GameData", "world.xml"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Open this local export's GameData/world.xml to edit it.");

        var document = WorldFileBrowser.ParseWorldEdit(xml);
        var settings = document.Root?.Name == "GameData" ? document.Root.Element("WorldSettings")?.Elements("World").ToArray() : null;
        if (settings?.Length != 1 || (string?)settings[0].Attribute("Id") != id ||
            settings[0].Element("TerrainSettings") == null || settings[0].Element("PlayableBody") == null)
            throw new InvalidDataException("Keep one World record with the original ID, TerrainSettings and PlayableBody.");
        gameValidation?.Invoke(document);
        var candidate = new WorldProject(_assets, path, true, null, document);
        var name = string.IsNullOrWhiteSpace(candidate.DisplayName) ? id : candidate.DisplayName;
        var failure = candidate.ValidateForExport(modsDirectory, id, name, updateExisting: true).FirstOrDefault(issue => issue.IsError);
        if (failure.IsError) throw new InvalidDataException(failure.Text);
        var bodyId = (string?)settings[0].Element("PlayableBody")?.Attribute("Id");
        if (string.IsNullOrWhiteSpace(bodyId) || candidate._orbitBody == null)
            throw new InvalidDataException("The playable body must reference an available celestial definition.");
        candidate.ValidateWorldAssetPaths(settings[0], _exportDirectory!);
        if (!string.Equals(WorldFileBrowser.ReadXml(_exportDirectory!, path), original, StringComparison.Ordinal))
            throw new IOException("The world XML changed on disk. Cancel the edit and refresh the file before trying again.");

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backupDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modsDirectory))!, "WorldCreator", "ExportBackups");
        Directory.CreateDirectory(backupDirectory);
        backup = Path.Combine(backupDirectory, id + "_world_" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
                document.Save(stream, SaveOptions.DisableFormatting);
            File.Replace(temporary, path, backup);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        candidate.ExportFilesRevision = ExportFilesRevision + 1;
        return candidate;
    }

    /// <summary>Checks both the generated mod identity and its world definition before permitting replacement.</summary>
    private static bool IsGeneratedWorld(string directory, string id)
    {
        try
        {
            var metadata = XDocument.Load(Path.Combine(directory, "About", "About.xml")).Root;
            var world = XDocument.Load(Path.Combine(directory, "GameData", "world.xml")).Descendants("World").SingleOrDefault();
            return (string?)metadata?.Element("ModID") == "worldcreator.world." + id && (string?)world?.Attribute("Id") == id;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Xml.XmlException || e is InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Preserves the Workshop handle, description and artwork when updating a generated local mod.</summary>
    private void PreserveExportMetadata(string target, string temporary, string displayName, string? oldWorldDescription)
    {
        CopyImportedDirectory(Path.Combine(target, "About"), Path.Combine(temporary, "About"));
        var metadata = XDocument.Load(Path.Combine(target, "About", "About.xml"));
        metadata.Root!.SetElementValue("Name", displayName.Trim());
        if (ModAuthor != null)
            metadata.Root.SetElementValue("Author", string.IsNullOrWhiteSpace(ModAuthor) ? "World Creator" : ModAuthor.Trim());
        if (ModVersion != null)
            metadata.Root.SetElementValue("Version", string.IsNullOrWhiteSpace(ModVersion) ? "1.0" : ModVersion.Trim());
        var description = (string?)metadata.Root.Element("Description");
        if (description == oldWorldDescription || description == DefaultModDescription)
            metadata.Root.SetElementValue("Description", string.IsNullOrWhiteSpace(WorldDescription) ? DefaultModDescription : WorldDescription);
        metadata.Save(Path.Combine(temporary, "About", "About.xml"));
    }

    /// <summary>Replaces a fully validated package while retaining the previous mod outside the scanned mods directory.</summary>
    private void PublishExport(string temporary, string target, bool updateExisting)
    {
        LastExportBackup = null;
        if (!updateExisting)
        {
            MoveExportDirectory(temporary, target);
            return;
        }
        if (!IsGeneratedWorld(target, ExportedWorldId!))
            throw new IOException("The existing mod changed since it was loaded. Reload it before updating.");
        var backupRoot = Path.Combine(Directory.GetParent(Path.GetDirectoryName(target)!)!.FullName, "WorldCreator", "ExportBackups");
        Directory.CreateDirectory(backupRoot);
        var backup = Path.Combine(backupRoot, Path.GetFileName(target) + "_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N"));
        MoveExportDirectory(target, backup);
        LastExportBackup = backup;
        try
        {
            MoveExportDirectory(temporary, target);
        }
        catch
        {
            MoveExportDirectory(backup, target);
            LastExportBackup = null;
            throw;
        }
        LastExportBackup = backup;
    }

    /// <summary>Allows brief Windows file-scanner locks to clear without retrying permanent errors or replacing an existing destination.</summary>
    internal static void MoveExportDirectory(string source, string destination)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (IOException error) when (attempt < 3 && ((error.HResult & 0xffff) == 5 || (error.HResult & 0xffff) == 32)
                && Directory.Exists(source) && !Directory.Exists(destination))
            {
                System.Threading.Thread.Sleep(75 << attempt);
            }
        }
    }
}
