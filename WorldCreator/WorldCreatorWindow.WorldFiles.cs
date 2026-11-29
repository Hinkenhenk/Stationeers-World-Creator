using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private const float FileRowHeight = 34f;
    private const float XmlLineHeight = 20f;
    private const int XmlLinePreviewLength = 1024;
    private readonly Dictionary<string, IReadOnlyList<WorldFileBrowser.Entry>> _fileDirectoryCache =
        new Dictionary<string, IReadOnlyList<WorldFileBrowser.Entry>>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fileExpandedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<(WorldFileBrowser.Entry Entry, int Depth)> _fileTreeRows = new List<(WorldFileBrowser.Entry, int)>();
    private WorldProject? _fileBrowserProject;
    private int _fileExportRevision;
    private bool _fileShowExport;
    private bool? _pendingFileSnapshot;
    private bool _pendingFileRefresh;
    private string? _pendingFileFolder;
    private string? _pendingFileSelection;
    private string? _fileRoot;
    private string? _fileSelection;
    private string? _fileDirectoryError;
    private string? _fileReadError;
    private Vector2 _fileTreeScroll;
    private Vector2 _fileXmlScroll;
    private GUIStyle? _fileXmlStyle;
    private string? _fileXml;
    private string[] _fileXmlLines = Array.Empty<string>();
    private int _fileLongestLine;
    private string _fileSearch = "";
    private int[] _fileMatches = Array.Empty<int>();
    private int _fileMatchIndex;
    private float _fileXmlHeight;
    private float _fileTreeContentWidth;
    private WorldProject? _fileEditProject;
    private string? _fileEditText;
    private string? _fileEditOriginal;
    private string? _fileEditError;
    private Vector2 _fileEditScroll;
    private GUIStyle? _fileEditStyle;

    private void ReleaseWorldFiles()
    {
        if (_fileBrowserProject == null) return;
        _fileBrowserProject = null;
        _fileRoot = null;
        _fileSearch = "";
        _pendingFileSnapshot = null;
        _pendingFileRefresh = false;
        _pendingFileFolder = null;
        _pendingFileSelection = null;
        _fileDirectoryCache.Clear();
        _fileExpandedDirectories.Clear();
        _fileTreeRows.Clear();
        ShowWorldFile(null);
    }

    private void DrawWorldFiles()
    {
        var project = _project!;
        if (_fileEditProject != null && _fileEditProject != project) ClearXmlEdit();
        if (Event.current.type == EventType.Layout) ApplyWorldFilesNavigation(project);
        if (_fileRoot == null)
        {
            GUILayout.Label("Load a world or export this draft to browse its files.", _mutedStyle!);
            return;
        }

        GUILayout.BeginHorizontal();
        var guiEnabled = GUI.enabled;
        GUI.enabled = guiEnabled && _fileEditText == null;
        var hasSource = project.SourceFilesRoot != null;
        var hasExport = project.ExportFilesRoot != null;
        var sameLocation = string.Equals(project.SourceFilesRoot, project.ExportFilesRoot, StringComparison.OrdinalIgnoreCase);
        if (hasSource && !sameLocation && NativeButton("Source", _fileShowExport ? _buttonStyle! : _primaryButtonStyle!, GUILayout.Width(115)))
            _pendingFileSnapshot = false;
        if (hasExport && NativeButton("Export", _fileShowExport ? _primaryButtonStyle! : _buttonStyle!, GUILayout.Width(115)))
            _pendingFileSnapshot = true;
        GUILayout.Space(10);
        if (NativeButton("Refresh files", _buttonStyle!, GUILayout.Width(132))) _pendingFileRefresh = true;
        GUI.enabled = guiEnabled;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Space(8);
        GUILayout.Label(_fileRoot, _mutedStyle!);
        if (_fileDirectoryError != null) GUILayout.Label(_fileDirectoryError, _mutedStyle!);
        GUILayout.Space(CardSpacing);

        var sideBySide = PageContentWidth >= 660;
        var paneHeight = Mathf.Clamp(_window.height - 300f, 310f, 660f);
        if (sideBySide) GUILayout.BeginHorizontal();
        DrawWorldFileTree(sideBySide, paneHeight);
        GUILayout.Space(12);
        DrawWorldXmlViewer(paneHeight);
        if (sideBySide) GUILayout.EndHorizontal();
    }

    private void ApplyWorldFilesNavigation(WorldProject project)
    {
        if (_fileBrowserProject != project || _fileExportRevision != project.ExportFilesRevision)
        {
            _fileBrowserProject = project;
            _fileExportRevision = project.ExportFilesRevision;
            _pendingFileSnapshot = project.ExportFilesRoot != null;
            _pendingFileSelection = null;
            _pendingFileFolder = null;
        }
        if (_pendingFileSnapshot is bool showExport)
        {
            _pendingFileSnapshot = null;
            _fileShowExport = showExport;
            _fileRoot = showExport ? project.ExportFilesRoot : project.SourceFilesRoot;
            _fileDirectoryCache.Clear();
            _fileExpandedDirectories.Clear();
            _fileTreeScroll = Vector2.zero;
            var worldXml = showExport && _fileRoot != null
                ? Path.Combine(_fileRoot, "GameData", "world.xml") : project.SourceWorldFile;
            if (_fileRoot != null && worldXml != null)
            {
                for (var folder = Path.GetDirectoryName(worldXml); folder != null &&
                    !string.Equals(folder, _fileRoot, StringComparison.OrdinalIgnoreCase); folder = Path.GetDirectoryName(folder))
                    _fileExpandedDirectories.Add(folder);
            }
            RebuildFileTree();
            ShowWorldFile(worldXml);
        }
        if (_pendingFileRefresh)
        {
            _pendingFileRefresh = false;
            _fileDirectoryCache.Clear();
            RebuildFileTree();
            ShowWorldFile(_fileSelection);
        }
        if (_pendingFileFolder != null)
        {
            if (!_fileExpandedDirectories.Add(_pendingFileFolder)) _fileExpandedDirectories.Remove(_pendingFileFolder);
            _pendingFileFolder = null;
            RebuildFileTree();
        }
        if (_pendingFileSelection != null)
        {
            ShowWorldFile(_pendingFileSelection);
            _pendingFileSelection = null;
        }
    }

    private void RebuildFileTree()
    {
        _fileTreeRows.Clear();
        _fileTreeContentWidth = 0;
        _fileDirectoryError = null;
        if (_fileRoot == null) return;
        AppendDirectory(_fileRoot, 0);

        void AppendDirectory(string directory, int depth)
        {
            try
            {
                if (!_fileDirectoryCache.TryGetValue(directory, out var entries))
                    _fileDirectoryCache[directory] = entries = WorldFileBrowser.ReadDirectory(_fileRoot, directory);
                foreach (var entry in entries)
                {
                    _fileTreeRows.Add((entry, depth));
                    var labelWidth = _navStyle!.CalcSize(new GUIContent(entry.Name)).x;
                    _fileTreeContentWidth = Mathf.Max(_fileTreeContentWidth, labelWidth + depth * 16 + 40);
                    if (entry.IsDirectory && _fileExpandedDirectories.Contains(entry.Path))
                        AppendDirectory(entry.Path, depth + 1);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                _fileDirectoryError = error.Message;
            }
        }
    }

    private void DrawWorldFileTree(bool sideBySide, float paneHeight)
    {
        var layout = sideBySide ? GUILayout.Width(Mathf.Clamp(PageContentWidth * .28f, 235f, 480f)) : GUILayout.ExpandWidth(true);
        GUILayout.BeginVertical(_cardStyle!, layout);
        GUILayout.Label("FOLDERS AND FILES", _sectionStyle!);
        GUILayout.Space(7);
        var viewport = GUILayoutUtility.GetRect(0, sideBySide ? paneHeight : 240f, GUILayout.ExpandWidth(true));
        var width = Mathf.Max(viewport.width - 20, _fileTreeContentWidth, 1);
        _fileTreeScroll = GUI.BeginScrollView(viewport, _fileTreeScroll, new Rect(0, 0, width, _fileTreeRows.Count * FileRowHeight));
        var first = Mathf.Max(0, (int)(_fileTreeScroll.y / FileRowHeight));
        var end = Mathf.Min(_fileTreeRows.Count, first + Mathf.CeilToInt(viewport.height / FileRowHeight) + 1);
        for (var i = first; i < end; i++)
        {
            var (entry, depth) = _fileTreeRows[i];
            var indent = Mathf.Min(depth * 16, width - 1);
            var row = new Rect(indent, i * FileRowHeight, width - indent, FileRowHeight - 4);
            var label = entry.IsDirectory ? (_fileExpandedDirectories.Contains(entry.Path) ? "▾ " : "▸ ") + entry.Name : entry.Name;
            if (GUI.Button(row, new GUIContent(label, entry.Name), _navStyle!) && _fileEditText == null)
            {
                if (entry.IsDirectory) _pendingFileFolder = entry.Path;
                else _pendingFileSelection = entry.Path;
            }
            if (_fileSelection == entry.Path && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(row, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Accent, 2, 4);
        }
        GUI.EndScrollView();
        GUILayout.EndVertical();
    }

    private void ShowWorldFile(string? selected)
    {
        _fileSelection = selected;
        _fileReadError = null;
        _fileXml = null;
        _fileXmlLines = Array.Empty<string>();
        _fileLongestLine = 0;
        _fileXmlScroll = Vector2.zero;
        if (_fileRoot != null && selected != null && WorldFileBrowser.CanPreview(selected))
        {
            try
            {
                _fileXml = WorldFileBrowser.ReadXml(_fileRoot, selected);
                _fileXmlLines = _fileXml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                _fileLongestLine = _fileXmlLines.Max(line => line.Length);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            { _fileReadError = error.Message; }
        }
        UpdateWorldXmlMatches();
    }

    private void DrawWorldXmlViewer(float paneHeight)
    {
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("XML VIEWER", _sectionStyle!);
        if (_fileSelection == null)
        {
            GUILayout.Label("Select an XML file in the tree.", _mutedStyle!);
            GUILayout.EndVertical();
            return;
        }

        GUILayout.Label(Path.GetRelativePath(_fileRoot!, _fileSelection), _mutedStyle!);
        if (_fileEditText != null)
        {
            DrawXmlEdit(paneHeight);
            GUILayout.EndVertical();
            return;
        }
        GUILayout.BeginHorizontal();
        if (_fileXml != null && NativeButton("Copy XML", _buttonStyle!, GUILayout.Width(105)))
            GUIUtility.systemCopyBuffer = _fileXml;
        if (NativeButton("Copy path", _buttonStyle!, GUILayout.Width(105)))
            GUIUtility.systemCopyBuffer = _fileSelection;
        var mods = ModSearchPaths.LocalMods(Assets.Scripts.Serialization.Settings.CurrentData?.SavePath);
        if (_fileXml != null && _fileShowExport && _project!.CanUpdateExport(mods, _id) &&
            string.Equals(Path.GetRelativePath(_fileRoot!, _fileSelection), Path.Combine("GameData", "world.xml"), StringComparison.OrdinalIgnoreCase) &&
            NativeButton("Edit XML", _buttonStyle!, GUILayout.Width(105)))
        {
            _fileEditProject = _project;
            _fileEditText = _fileEditOriginal = _fileXml;
            _fileEditScroll = Vector2.zero;
        }
        GUILayout.EndHorizontal();
        if (_fileXml == null)
        {
            GUILayout.Label(_fileReadError ?? "Select an XML or config file to preview its contents.", _mutedStyle!);
            GUILayout.EndVertical();
            return;
        }

        GUILayout.Space(8);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Find", _mutedStyle!, GUILayout.Width(42));
        var search = GUILayout.TextField(_fileSearch, 120, _inputStyle!, GUILayout.MinWidth(70), GUILayout.ExpandWidth(true));
        if (search != _fileSearch)
        {
            _fileSearch = search;
            UpdateWorldXmlMatches();
        }
        if (NativeButton("Previous", _buttonStyle!, GUILayout.Width(95))) ScrollToWorldXmlMatch(-1);
        if (NativeButton("Next", _buttonStyle!, GUILayout.Width(70))) ScrollToWorldXmlMatch(1);
        GUILayout.EndHorizontal();
        GUILayout.Label(_fileSearch.Length == 0 ? $"{_fileXmlLines.Length:N0} lines" :
            _fileMatches.Length == 0 ? "No matching lines" : $"Match {_fileMatchIndex + 1:N0} of {_fileMatches.Length:N0}", _mutedStyle!);
        if (_fileLongestLine > XmlLinePreviewLength)
            GUILayout.Label("Long lines are shortened in the preview. Copy XML includes the complete file.", _mutedStyle!);
        DrawXmlLines(GUILayoutUtility.GetRect(0, paneHeight - 76f, GUILayout.ExpandWidth(true)));
        GUILayout.EndVertical();
    }

    private void DrawXmlEdit(float paneHeight)
    {
        GUILayout.Label("Saving reloads the form from this file. Export any form changes you want to keep before editing the XML.", _mutedStyle!);
        GUILayout.BeginHorizontal();
        var guiEnabled = GUI.enabled;
        GUI.enabled = guiEnabled && _fileEditText != _fileEditOriginal;
        if (NativeButton("Save XML", _primaryButtonStyle!, GUILayout.Width(115)))
            ConfirmEditorAction("Save world XML?", "Validate and replace this local world file, then reload the editor?\n\nA backup will be kept. Unsaved form changes will be discarded.", "Save", SaveEditedXml);
        GUI.enabled = guiEnabled;
        if (NativeButton("Cancel edit", _buttonStyle!, GUILayout.Width(115))) ClearXmlEdit();
        GUILayout.EndHorizontal();
        if (_fileEditError != null) GUILayout.Label(_fileEditError, _mutedStyle!);
        _fileEditScroll = GUILayout.BeginScrollView(_fileEditScroll, GUILayout.Height(paneHeight - 60));
        _fileEditStyle ??= new GUIStyle(_inputStyle!) { alignment = TextAnchor.UpperLeft, wordWrap = true };
        var edit = GUILayout.TextArea(_fileEditText ?? "", _fileEditStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        if (_fileEditText != null && edit != _fileEditText)
        {
            _fileEditText = edit;
            _fileEditError = null;
        }
        GUILayout.EndScrollView();
    }

    private void SaveEditedXml()
    {
        if (_fileEditProject != _project || _fileEditText == null || _fileEditOriginal == null || _fileSelection == null) return;
        try
        {
            var mods = ModSearchPaths.LocalMods(Assets.Scripts.Serialization.Settings.CurrentData?.SavePath);
            _project = _project!.SaveWorldXml(mods, _id, _fileSelection, _fileEditOriginal, _fileEditText, out var backup,
                ValidateNativeWorldXml);
            if (!string.IsNullOrWhiteSpace(_project.DisplayName)) _name = _project.DisplayName;
            ClearXmlEdit();
            LoadMapPreview();
            _status = "Saved world XML and reloaded the editor. Backup: " + backup;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
            error is System.Xml.XmlException || error is InvalidOperationException)
        {
            _fileEditError = error.InnerException?.Message ?? error.Message;
        }
    }

    private static void ValidateNativeWorldXml(System.Xml.Linq.XDocument document)
    {
        using var reader = document.CreateReader();
        if (Assets.Scripts.Util.Serializers.GameData.Deserialize(reader) is not global::WorldManager.GameData data ||
            data.WorldSettings.Count != 1 || !data.WorldSettings[0].IsValid())
            throw new InvalidDataException("Stationeers could not read a valid world from this file.");
    }

    private void ClearXmlEdit()
    {
        _fileEditProject = null;
        _fileEditText = _fileEditOriginal = _fileEditError = null;
    }

    private void DrawXmlLines(Rect viewport)
    {
        _fileXmlStyle ??= new GUIStyle(GUI.skin.label) { richText = false, wordWrap = false, fontSize = 14, clipping = TextClipping.Clip };
        _fileXmlHeight = viewport.height;
        var width = Mathf.Max(viewport.width - 20, 62 + Mathf.Min(_fileLongestLine, XmlLinePreviewLength) * 15);
        _fileXmlScroll = GUI.BeginScrollView(viewport, _fileXmlScroll, new Rect(0, 0, width, _fileXmlLines.Length * XmlLineHeight));
        var first = Mathf.Max(0, (int)(_fileXmlScroll.y / XmlLineHeight));
        var end = Mathf.Min(_fileXmlLines.Length, first + Mathf.CeilToInt(viewport.height / XmlLineHeight) + 1);
        for (var i = first; i < end; i++)
        {
            var y = i * XmlLineHeight;
            if (_fileMatches.Length > 0 && _fileMatches[_fileMatchIndex] == i && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(0, y, width, XmlLineHeight), Texture2D.whiteTexture, ScaleMode.StretchToFill,
                    true, 0, new Color(Accent.r, Accent.g, Accent.b, .25f), 0, 2);
            GUI.Label(new Rect(4, y, 56, XmlLineHeight), (i + 1).ToString(CultureInfo.InvariantCulture), _mutedStyle!);
            var text = _fileXmlLines[i];
            if (text.Length > XmlLinePreviewLength) text = text.Substring(0, XmlLinePreviewLength) + "…";
            GUI.Label(new Rect(62, y, width - 62, XmlLineHeight), text, _fileXmlStyle);
        }
        GUI.EndScrollView();
    }

    private void UpdateWorldXmlMatches()
    {
        _fileMatches = string.IsNullOrEmpty(_fileSearch) ? Array.Empty<int>() : _fileXmlLines
            .Select((line, index) => (line, index))
            .Where(item => item.line.IndexOf(_fileSearch, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(item => item.index).ToArray();
        _fileMatchIndex = 0;
        ScrollToWorldXmlMatch(0);
    }

    private void ScrollToWorldXmlMatch(int delta)
    {
        if (_fileMatches.Length == 0) return;
        _fileMatchIndex = (_fileMatchIndex + delta + _fileMatches.Length) % _fileMatches.Length;
        _fileXmlScroll.y = Mathf.Clamp(_fileMatches[_fileMatchIndex] * XmlLineHeight - _fileXmlHeight / 3,
            0, Mathf.Max(0, _fileXmlLines.Length * XmlLineHeight - _fileXmlHeight));
    }
}
