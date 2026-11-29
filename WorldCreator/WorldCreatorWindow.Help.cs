using UnityEngine;

namespace WorldCreator;

public sealed partial class WorldCreatorWindow
{
    private bool _helpOpen;
    private bool _pendingHelpClose;
    private int _helpPage;
    private int _helpTopic;
    private int? _pendingHelpTopic;
    private Vector2 _helpScroll;
    private GUIStyle? _helpBodyStyle;
    /// <summary>Applies queued help navigation during Layout so repaint uses the same control hierarchy.</summary>
    private void ApplyHelpNavigation()
    {
        // Change the help tree only on Layout, keeping IMGUI's event passes identical.
        if (_pendingHelpClose)
        {
            _helpOpen = false;
            _pendingHelpClose = false;
        }

        if (!_pendingHelpTopic.HasValue)
            return;
        if (!_helpOpen)
            _helpPage = _page;
        _helpTopic = _pendingHelpTopic.Value;
        _pendingHelpTopic = null;
        _helpScroll = Vector2.zero;
        _helpOpen = true;
        CloseNativePopup();
        GUI.FocusControl(null);
    }

    /// <summary>Places the selected help page above the creator without replacing the current project.</summary>
    private void DrawHelpOverlay()
    {
        var width = Mathf.Min(1100f, Screen.width - 32f);
        var height = Mathf.Min(1000f, Screen.height - 32f);
        var bounds = new Rect((Screen.width - width) / 2f, (Screen.height - height) / 2f, width, height);
        GUI.ModalWindow(904524, bounds, DrawHelpPage, GUIContent.none, _dialogStyle!);
    }

    /// <summary>Shows the selected topic's descriptions and the guide for building a world from scratch.</summary>
    private void DrawHelpPage(int windowId)
    {
        var topicName = _guideStep >= 0 ? CurrentGuideChapter.Title : Pages[_helpPage];
        GUILayout.Label("HELP · " + (_helpTopic < 0 ? "CREATE A WORLD FROM SCRATCH" : topicName.ToUpperInvariant()), _titleStyle!);
        GUILayout.Space(12);
        GUILayout.BeginHorizontal();
        if (NativeButton("This page: " + topicName, _helpTopic >= 0 ? _primaryButtonStyle! : _buttonStyle!, GUILayout.Height(36)))
            _pendingHelpTopic = _helpPage;
        GUILayout.Space(10);
        if (NativeButton("Create a world from scratch", _helpTopic < 0 ? _primaryButtonStyle! : _buttonStyle!, GUILayout.Height(36)))
            _pendingHelpTopic = -1;
        GUILayout.EndHorizontal();
        GUILayout.Space(CardSpacing);
        _helpScroll = GUILayout.BeginScrollView(_helpScroll, false, true, GUILayout.ExpandHeight(true));
        var sections = _helpTopic < 0 ? EditorHelp.GettingStarted : _guideStep >= 0
            ? CurrentGuideChapter.Sections : EditorHelp.Pages[_helpPage];
        DrawHelpSections(sections, cards: true);
        GUILayout.EndScrollView();
        GUILayout.Space(12);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Escape also returns to your unchanged editor page.", _mutedStyle!);
        GUILayout.FlexibleSpace();
        if (NativeButton("Close help", _buttonStyle!, GUILayout.Width(160), GUILayout.Height(36)))
            _pendingHelpClose = true;
        GUILayout.EndHorizontal();
    }

    private void DrawHelpSections((string Title, string Body)[] sections, bool cards)
    {
        _helpBodyStyle ??= new GUIStyle(GUI.skin.label)
        {
            fontSize = 16, wordWrap = true, alignment = TextAnchor.UpperLeft, stretchWidth = true
        };
        foreach (var section in sections)
        {
            if (cards) GUILayout.BeginVertical(_cardStyle!);
            GUILayout.Label(section.Title, _sectionStyle!);
            GUILayout.Space(6);
            GUILayout.Label(section.Body, _helpBodyStyle);
            if (cards) GUILayout.EndVertical();
            GUILayout.Space(CardSpacing);
        }
    }
}
