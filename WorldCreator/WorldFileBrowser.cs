using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator;

internal static class WorldFileBrowser
{
    private const int MaximumPreviewBytes = 4 * 1024 * 1024;

    internal readonly struct Entry
    {
        internal readonly string Name;
        internal readonly string Path;
        internal readonly bool IsDirectory;

        internal Entry(string name, string path, bool isDirectory)
        {
            Name = name;
            Path = path;
            IsDirectory = isDirectory;
        }
    }

    internal static IReadOnlyList<Entry> ReadDirectory(string root, string directory)
    {
        VerifyLocation(root, directory);
        return new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            })
            .Select(item => new Entry(item.Name, item.FullName, item is DirectoryInfo))
            .OrderByDescending(item => item.IsDirectory)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static bool CanPreview(string path) =>
        string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetExtension(path), ".config", StringComparison.OrdinalIgnoreCase);

    internal static string ReadXml(string root, string path)
    {
        VerifyLocation(root, path);
        if (!CanPreview(path)) throw new InvalidOperationException("Select an XML or config file to preview.");
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length > MaximumPreviewBytes) throw new IOException("This XML file exceeds the 4 MiB preview limit.");
        using var binary = new BinaryReader(file);
        var data = binary.ReadBytes((int)length);
        if (data.Length != length || file.ReadByte() != -1)
            throw new IOException("The file changed while it was being read. Refresh to try again.");
        using var text = new StreamReader(new MemoryStream(data), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        return text.ReadToEnd();
    }

    internal static XDocument ParseWorldEdit(string xml)
    {
        if (Encoding.UTF8.GetByteCount(xml) > MaximumPreviewBytes)
            throw new IOException("World XML must be 4 MiB or smaller.");
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumPreviewBytes
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
    }

    private static void VerifyLocation(string root, string path)
    {
        root = Path.GetFullPath(root);
        path = Path.GetFullPath(path);
        var relativePath = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relativePath) || relativePath == ".." || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("The selected file is outside the world folder.");
        if (relativePath == ".") return;
        var location = root;
        foreach (var segment in relativePath.Split(Path.DirectorySeparatorChar))
        {
            location = Path.Combine(location, segment);
            if ((File.GetAttributes(location) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The selected path leads through a filesystem link.");
        }
    }
}
