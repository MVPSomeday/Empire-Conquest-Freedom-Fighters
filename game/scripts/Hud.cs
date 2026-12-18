using System;
using Godot;

namespace Hexfront;

/// <summary>On-screen text and the End Turn button. Built in code so there's no scene to keep in sync.</summary>
public partial class Hud : CanvasLayer
{
    public event Action? EndTurnPressed;

    private Label _turnLabel = null!;
    private Label _selectionLabel = null!;
    private Label _mapLabel = null!;
    private Label _help = null!;
    private Label _toast = null!;
    private Button _endTurn = null!;
    private Tween? _toastTween;

    public override void _Ready()
    {
        // Top-left: whose turn, who's ready.
        var topPanel = MakePanel();
        topPanel.Position = new Vector2(12, 12);
        _turnLabel = MakeLabel(20);
        _selectionLabel = MakeLabel(16);
        _selectionLabel.Modulate = new Color(0.82f, 0.9f, 1f);
        _mapLabel = MakeLabel(14);
        _mapLabel.Modulate = new Color(0.8f, 0.95f, 0.8f);
        var box = new VBoxContainer();
        box.AddChild(_turnLabel);
        box.AddChild(_selectionLabel);
        box.AddChild(_mapLabel);
        topPanel.AddChild(Margin(box));
        AddChild(topPanel);

        // Bottom-left: controls reminder.
        var helpPanel = MakePanel();
        var help = MakeLabel(14);
        help.Text = "Left-click: select    Right-click: move    WASD / middle-drag: pan    Wheel: zoom\n"
                  + "Tab: switch player    Enter: end turn    Esc: deselect    F5: save    F9: load\n"
                  + "R: new map    M: map type    P: player count    F: reveal whole map";
        _help = help;
        help.Modulate = new Color(1, 1, 1, 0.8f);
        helpPanel.AddChild(Margin(help));
        helpPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        helpPanel.GrowVertical = Control.GrowDirection.Begin;
        helpPanel.OffsetLeft = 12;
        helpPanel.OffsetBottom = -12;
        AddChild(helpPanel);

        // Bottom-right: end turn.
        _endTurn = new Button { Text = "End Turn", CustomMinimumSize = new Vector2(160, 52) };
        _endTurn.AddThemeFontSizeOverride("font_size", 20);
        _endTurn.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _endTurn.GrowHorizontal = Control.GrowDirection.Begin;
        _endTurn.GrowVertical = Control.GrowDirection.Begin;
        _endTurn.OffsetRight = -16;
        _endTurn.OffsetBottom = -16;
        _endTurn.Pressed += () => EndTurnPressed?.Invoke();
        AddChild(_endTurn);

        // Top-center: short-lived messages.
        _toast = MakeLabel(22);
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _toast.GrowHorizontal = Control.GrowDirection.Both;
        _toast.OffsetTop = 70;
        _toast.Modulate = new Color(1, 1, 1, 0);
        AddChild(_toast);
    }

    public void SetTurnInfo(string text, Color playerColor, bool viewerReady)
    {
        _turnLabel.Text = text;
        _turnLabel.AddThemeColorOverride("font_color", playerColor.Lightened(0.35f));
        _endTurn.Disabled = viewerReady;
        _endTurn.Text = viewerReady ? "Waiting..." : "End Turn";
    }

    public void SetSelection(string text) => _selectionLabel.Text = text;

    public void SetMapInfo(string text) => _mapLabel.Text = text;

    /// <summary>Online, you play one seat and the map is the server's, so the offline-only keys aren't shown.</summary>
    public void SetOnline(bool online) => _help.Text = online
        ? "Left-click: select    Right-click: move    WASD / middle-drag: pan    Wheel: zoom\nEnter: end turn    Esc: deselect    F5: save"
        : "Left-click: select    Right-click: move    WASD / middle-drag: pan    Wheel: zoom\n"
          + "Tab: switch player    Enter: end turn    Esc: deselect    F5: save    F9: load\n"
          + "R: new map    M: map type    P: player count    F: reveal whole map";

    public void Toast(string message)
    {
        _toast.Text = message;
        _toastTween?.Kill();
        _toast.Modulate = Colors.White;
        _toastTween = CreateTween();
        _toastTween.TweenInterval(1.8);
        _toastTween.TweenProperty(_toast, "modulate:a", 0f, 0.6);
    }

    private static Label MakeLabel(int size)
    {
        var label = new Label();
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 4);
        return label;
    }

    private static PanelContainer MakePanel()
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.07f, 0.1f, 0.72f),
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
        });
        panel.MouseFilter = Control.MouseFilterEnum.Ignore;
        return panel;
    }

    private static MarginContainer Margin(Control child)
    {
        var m = new MarginContainer();
        m.AddThemeConstantOverride("margin_left", 10);
        m.AddThemeConstantOverride("margin_right", 10);
        m.AddThemeConstantOverride("margin_top", 6);
        m.AddThemeConstantOverride("margin_bottom", 6);
        m.AddChild(child);
        return m;
    }
}
