using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private readonly List<CaveRoute> _caves = new List<CaveRoute>();
    private int _selectedCave;
    private int _selectedCavePoint = -1;
    private bool _cavePlanChanged;
    private CaveTerrain? _caveTerrain;
    private Texture2D? _caveMap;
    private (float Distance, float Surface, float Centre)[]? _caveProfile;
    private float[] _cavePointDistances = Array.Empty<float>();
    private static readonly Color CaveColour = new Color(.32f, .8f, 1f);

    private void ResetCaves()
    {
        CaveTerrainImport.Receive = null;
        if (_caveMap != null) Destroy(_caveMap);
        _caveMap = null;
        _caveTerrain = null;
        _caves.Clear();
        _selectedCave = 0;
        _selectedCavePoint = -1;
        _caveProfile = null;
        _cavePlanChanged = false;
    }

    private void DrawCaves()
    {
        if (_caveTerrain == null && !CaveTerrainImport.Available)
        {
            GUILayout.Label("Cave compilation is unavailable in this Stationeers build.", _mutedStyle!);
            return;
        }

        GUILayout.BeginHorizontal();
        if (NativeButton("Import cave terrain", _buttonStyle!, GUILayout.Width(185), GUILayout.Height(32)))
            ImportCaveTerrain();
        var enabled = GUI.enabled;
        GUI.enabled = enabled && _caveTerrain != null && _caves.All(route => route.Points.Count >= 2);
        if (NativeButton("Bake caves…", _primaryButtonStyle!, GUILayout.Width(155), GUILayout.Height(32)))
            BrowseEditorPath(true, "Choose where to save the baked terrain folder", "", "", BakeCaves);
        GUI.enabled = enabled;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (_caveTerrain == null)
            GUILayout.Label("Build a heightmap on Terrain to bring its surface into Map Studio.", _mutedStyle!);
        else if (_cavePlanChanged)
            GUILayout.Label("Bake caves to include this layout in the next world export.", _mutedStyle!);

        GUILayout.BeginHorizontal();
        if (_caves.Count > 0)
        {
            var next = NativeDropdown("cave-route", _selectedCave, _caves.Select((_, i) => "Cave " + (i + 1)).ToArray(),
                _buttonStyle!, GUILayout.Width(130), GUILayout.Height(32));
            if (next != _selectedCave)
            {
                _selectedCave = next;
                _selectedCavePoint = -1;
                _caveProfile = null;
            }
        }
        GUI.enabled = enabled && _caves.Count < 8;
        if (NativeButton("Add cave", _buttonStyle!, GUILayout.Width(110), GUILayout.Height(32)))
        {
            _caves.Add(new CaveRoute());
            _selectedCave = _caves.Count - 1;
            _selectedCavePoint = -1;
            CavePlanChanged();
        }
        GUI.enabled = enabled && _caves.Count > 0;
        if (NativeButton("Remove cave", _buttonStyle!, GUILayout.Width(130), GUILayout.Height(32)))
        {
            _caves.RemoveAt(_selectedCave);
            _selectedCave = Math.Max(0, _selectedCave - 1);
            _selectedCavePoint = -1;
            CavePlanChanged();
        }
        GUI.enabled = enabled;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        if (_caves.Count == 0) return;
        var route = _caves[_selectedCave];
        GUILayout.Label("Click to place the entrance and lay out the tunnel. Drag a point to move it.", _mutedStyle!);
        var sideBySide = PageContentWidth >= 990;
        if (sideBySide) GUILayout.BeginHorizontal();
        var size = Mathf.Clamp(PageContentWidth * (sideBySide ? .46f : .91f), 250, 560);
        DrawMapCanvas(size, caves: true);
        if (sideBySide) GUILayout.Space(CardSpacing);
        DrawCaveProfile(route);
        if (sideBySide) GUILayout.EndHorizontal();
    }

    private void ImportCaveTerrain()
    {
        if (GameManager.GameState != GameState.None)
        {
            _status = "Import cave terrain from the main menu.";
            return;
        }
        var project = _project;
        CaveTerrainImport.Receive = tree =>
        {
            if (_project != project) return;
            if (tree?.Root == null)
            {
                _status = "No completed terrain import was available. Wait for Import Voxel Data to finish before closing Terrain Tools.";
                return;
            }
            var terrain = new CaveTerrain(tree);
            if (!int.TryParse(project!.TerrainWorldSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) || terrain.Size != size)
            {
                _status = $"Imported terrain is {terrain.Size} × {terrain.Size}. Import terrain matching this world's size ({project.TerrainWorldSize}).";
                return;
            }
            try
            {
                SetCaveTerrain(terrain);
                _status = "Cave terrain ready. Lay out a tunnel in Map Studio.";
            }
            catch (Exception error)
            {
                _status = "Could not preview the terrain. " + error.Message;
            }
        };
        if (!OpenTerrainTools()) CaveTerrainImport.Receive = null;
    }

    private void SetCaveTerrain(CaveTerrain terrain)
    {
        var map = DrawCaveHeightMap(terrain);
        if (_caveMap != null) Destroy(_caveMap);
        _caveMap = map;
        _caveTerrain = terrain;
        CavePlanChanged();
        _cavePlanChanged = _caves.Count != 0;
    }

    private static Texture2D DrawCaveHeightMap(CaveTerrain terrain)
    {
        const int size = 128;
        var samples = new float[size * size];
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
            samples[z * size + x] = terrain.Surface(x * (terrain.Size - 1f) / (size - 1), z * (terrain.Size - 1f) / (size - 1));
        float min = samples.Min(), range = Mathf.Max(1, samples.Max() - min);
        var pixels = samples.Select(y =>
        {
            var value = (byte)(48 + 150 * (y - min) / range);
            return new Color32(value, value, value, 255);
        }).ToArray();
        var map = new Texture2D(size, size, TextureFormat.RGBA32, false);
        map.SetPixels32(pixels);
        map.Apply(false, true);
        return map;
    }

    private void BakeCaves(string parent)
    {
        try
        {
            if (NativeTerrainBuild.IsRunning)
                throw new InvalidOperationException("Wait for the terrain build to finish.");
            if (_caveTerrain == null || GameManager.GameState != GameState.None)
                throw new InvalidOperationException("Import cave terrain from the main menu first.");
            var folder = _caveTerrain.Bake(_caves, parent);
            _project!.SetCompiledTerrainFolder(folder, _caveTerrain.Size);
            _cavePlanChanged = false;
            _status = "Caves baked and terrain linked for export. " + folder;
        }
        catch (Exception error)
        {
            _status = "Could not bake caves. " + error.Message;
        }
    }

    private void CavePlanChanged()
    {
        _cavePlanChanged = true;
        _caveProfile = null;
    }

    private static Vector2 CaveMapPoint(Rect rect, CaveRoute.Point point) =>
        new Vector2(rect.x + rect.width * point.X, rect.y + rect.height * (1 - point.Z));

    private void DrawCaveMap(Rect rect)
    {
        var route = _caves[_selectedCave];
        var current = Event.current;
        var control = GUIUtility.GetControlID(FocusType.Passive);
        var mouse = current.mousePosition;
        if (GUI.enabled && current.type == EventType.MouseDown && current.button == 0 && rect.Contains(mouse) && _mapInputViewport.Contains(mouse))
        {
            var index = route.Points.FindIndex(point => Vector2.Distance(CaveMapPoint(rect, point), mouse) <= 9);
            if (index < 0 && route.Points.Count < CaveRoute.MaximumPoints)
            {
                index = route.Points.Count;
                var x = (mouse.x - rect.x) / rect.width;
                var z = 1 - (mouse.y - rect.y) / rect.height;
                var ground = _caveTerrain?.Centre(new CaveRoute.Point(x, z, 0)).y ?? 100;
                var depth = index == 0 ? 0 : Mathf.Clamp(ground - route.Radius - 2, 0, 12);
                route.Points.Add(new CaveRoute.Point(x, z, depth));
                CavePlanChanged();
            }
            if (index >= 0)
            {
                _selectedCavePoint = index;
                GUIUtility.hotControl = control;
                current.Use();
            }
        }
        else if (GUIUtility.hotControl == control)
        {
            if (current.type == EventType.MouseDrag && _selectedCavePoint >= 0)
            {
                var previous = route.Points[_selectedCavePoint];
                route.Points[_selectedCavePoint] = new CaveRoute.Point(Mathf.Clamp01((mouse.x - rect.x) / rect.width),
                    Mathf.Clamp01(1 - (mouse.y - rect.y) / rect.height), previous.Depth);
                CavePlanChanged();
                current.Use();
            }
            else if (current.rawType == EventType.MouseUp || current.rawType == EventType.MouseLeaveWindow ||
                (current.type == EventType.Repaint && !Input.GetMouseButton(0)))
            {
                GUIUtility.hotControl = 0;
                if (current.type != EventType.Repaint) current.Use();
            }
        }
        if (current.type != EventType.Repaint) return;

        var previousColour = GUI.color;
        var size = _caveTerrain?.Size ?? 4096;
        for (int i = 0; i < _caves.Count; i++)
        {
            var cave = _caves[i];
            GUI.color = i == _selectedCave ? CaveColour : new Color(.6f, .7f, .75f);
            for (int p = 1; p < cave.Points.Count; p++)
            {
                var previous = cave.Points[p - 1];
                var point = cave.Points[p];
                var from = CaveMapPoint(rect, previous);
                var to = CaveMapPoint(rect, point);
                var width = Mathf.Clamp(cave.Radius * rect.width / size, 1, 16);
                if (previous.Depth <= cave.Radius && point.Depth <= cave.Radius)
                    DrawCaveMapLine(from, to, width);
                else
                {
                    var dashes = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(from, to) / (20 + 4 * width)), 1, 128);
                    for (int dash = 0; dash < dashes; dash++)
                        DrawCaveMapLine(Vector2.Lerp(from, to, (float)dash / dashes),
                            Vector2.Lerp(from, to, (dash + .6f) / dashes), width);
                }
            }
        }
        GUI.color = previousColour;
        for (int p = 0; p < route.Points.Count; p++)
            DrawPlayableHandle(CaveMapPoint(rect, route.Points[p]), p == _selectedCavePoint);
    }

    private void DrawCaveMapLine(Vector2 from, Vector2 to, float width)
    {
        foreach (var run in MapOutlineDrawing.Runs(from.x, from.y, to.x, to.y,
            Mathf.CeilToInt(_mapInputViewport.width), Mathf.CeilToInt(_mapInputViewport.height)))
            GUI.DrawTexture(new Rect(run.X - width, run.Y - width, run.Width + 2 * width, run.Height + 2 * width), Texture2D.whiteTexture);
    }

    private void DrawCaveProfile(CaveRoute route)
    {
        GUILayout.BeginVertical(_cardStyle!, GUILayout.ExpandWidth(true));
        GUILayout.Label("PLANNED CAVE SIDE PROFILE", _sectionStyle!);
        GUILayout.Label($"Tunnel radius  {route.Radius:0} m", _mutedStyle!);
        var radius = Mathf.Round(GUILayout.HorizontalSlider(route.Radius, 2, 12));
        if (radius != route.Radius)
        {
            route.Radius = radius;
            CavePlanChanged();
        }
        if (_selectedCavePoint >= 0)
        {
            var point = route.Points[_selectedCavePoint];
            var maxDepth = _caveTerrain != null ? Mathf.Max(0, _caveTerrain.Centre(new CaveRoute.Point(point.X, point.Z, 0)).y - radius - 2) : 150;
            GUILayout.Label($"Point {_selectedCavePoint + 1} depth below surface  {point.Depth:0} m", _mutedStyle!);
            GUILayout.Label(point.Depth >= radius ? $"Rock over the roof  {point.Depth - radius:0} m" : "The cave meets the surface here.", _mutedStyle!);
            var depth = Mathf.Round(GUILayout.HorizontalSlider(point.Depth, 0, Mathf.Min(150, maxDepth)));
            if (depth != point.Depth && Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint)
            {
                route.Points[_selectedCavePoint] = new CaveRoute.Point(point.X, point.Z, Mathf.Min(depth, maxDepth));
                CavePlanChanged();
            }
            if (NativeButton("Remove point", _buttonStyle!, GUILayout.Width(146), GUILayout.Height(32)))
            {
                route.Points.RemoveAt(_selectedCavePoint);
                _selectedCavePoint = -1;
                CavePlanChanged();
            }
        }
        if (_caveTerrain == null || route.Points.Count < 2)
            GUILayout.Label("Import terrain and place at least two points to see the profile.", _mutedStyle!);
        else
        {
            if (_caveProfile == null) BuildCaveProfile(route, _caveTerrain);
            var plot = GUILayoutUtility.GetRect(200, 190, GUILayout.ExpandWidth(true));
            DrawCaveProfilePlot(plot, route.Radius);
        }
        GUILayout.EndVertical();
    }

    private void BuildCaveProfile(CaveRoute route, CaveTerrain terrain)
    {
        var centres = route.Points.Select(terrain.Centre).ToArray();
        var length = 0f;
        _cavePointDistances = new float[centres.Length];
        var data = new List<(float, float, float)>();
        for (int i = 1; i < centres.Length; i++)
        {
            var a = centres[i - 1];
            var b = centres[i];
            float span = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            var count = Mathf.Clamp(Mathf.CeilToInt(span / 3), 1, 96);
            for (int j = 0; j <= count; j++)
            {
                var t = (float)j / count;
                var p = Vector3.Lerp(a, b, t);
                data.Add((length + span * t, terrain.Surface(p.x, p.z), p.y));
            }
            length += span;
            _cavePointDistances[i] = length;
        }
        _caveProfile = data.ToArray();
    }

    private void DrawCaveProfilePlot(Rect plot, float radius)
    {
        var profile = _caveProfile!;
        var length = Mathf.Max(1, profile.Last().Distance);
        if (GUI.enabled && Event.current.type == EventType.MouseDown && Event.current.button == 0 && plot.Contains(Event.current.mousePosition))
        {
            var distance = (Event.current.mousePosition.x - plot.x) / plot.width * length;
            _selectedCavePoint = Enumerable.Range(0, _cavePointDistances.Length).OrderBy(i => Mathf.Abs(_cavePointDistances[i] - distance)).First();
            Event.current.Use();
        }
        var min = profile.Min(p => p.Centre) - radius - 3;
        var max = Mathf.Max(profile.Max(p => p.Surface), profile.Max(p => p.Centre) + radius) + 3;
        if (Event.current.type == EventType.Repaint)
        {
            GUI.Box(plot, "");
            var previous = GUI.color;
            for (int i = 1; i < profile.Length; i++)
            {
                var a = profile[i - 1];
                var b = profile[i];
                GUI.color = new Color(.68f, .65f, .56f);
                DrawChartLine(plot, new Vector2(a.Distance, a.Surface), new Vector2(b.Distance, b.Surface), length, min, max);
                GUI.color = CaveColour;
                DrawChartLine(plot, new Vector2(a.Distance, a.Centre + radius), new Vector2(b.Distance, b.Centre + radius), length, min, max);
                DrawChartLine(plot, new Vector2(a.Distance, a.Centre - radius), new Vector2(b.Distance, b.Centre - radius), length, min, max);
            }
            for (int p = 0; p < _cavePointDistances.Length; p++)
            {
                var x = plot.x + _cavePointDistances[p] / length * plot.width;
                GUI.color = p == _selectedCavePoint ? Accent : new Color(1, 1, 1, .35f);
                GUI.DrawTexture(new Rect(x - 1, plot.y, 2, plot.height), Texture2D.whiteTexture);
            }
            GUI.color = previous;
        }
        GUILayout.Label($"0–{length:0} m along route · Elevation {min:0}–{max:0} m · Surface / cave outline", _mutedStyle!);
    }
}
