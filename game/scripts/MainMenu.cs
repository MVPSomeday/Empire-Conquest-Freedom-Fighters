using System;
using System.Globalization;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>The first screen: play offline, host a game, or join one.</summary>
public partial class MainMenu : CanvasLayer
{
    public event Action<GameConfig>? PlayOffline;
    public event Action<GameConfig, int>? Host;
    public event Action<string, int>? Join;
    public event Action? ContinueOffline;
    public event Action<string, int>? HostSaved;

    private OptionButton _mapType = null!;
    private OptionButton _players = null!;
    private LineEdit _seed = null!;
    private LineEdit _address = null!;
    private Label _status = null!;

    private static readonly int[] PlayerCounts = { 2, 4, 6, 8 };

    public override void _Ready()
    {
        var backdrop = new ColorRect { Color = new Color(0.03f, 0.05f, 0.08f, 0.94f) };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(backdrop);

        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        column.AddThemeConstantOverride("separation", 10);
        center.AddChild(column);

        var title = new Label { Text = "Empire Conquest\nFreedom Fighters", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 34);
        column.AddChild(title);

        column.AddChild(Heading("New game"));
        _mapType = new OptionButton();
        foreach (var t in Enum.GetValues<MapType>()) _mapType.AddItem(t == MapType.InlandSea ? "Inland Sea" : t.ToString());
        _mapType.Selected = (int)MapType.Continents;
        column.AddChild(Row("Map", _mapType));

        _players = new OptionButton();
        foreach (int n in PlayerCounts) _players.AddItem($"{n} players");
        column.AddChild(Row("Players", _players));

        _seed = new LineEdit { PlaceholderText = "random", Text = "" };
        column.AddChild(Row("Seed", _seed));

        var offline = new Button { Text = "Play offline (take turns on this computer)" };
        offline.Pressed += () => PlayOffline?.Invoke(ReadConfig());
        column.AddChild(offline);

        var host = new Button { Text = "Host an online game (friends join you)" };
        host.Pressed += () => Host?.Invoke(ReadConfig(), NetSession.DefaultPort);
        column.AddChild(host);

        column.AddChild(Heading("Saved games"));
        var resumeOffline = new Button
        {
            Text = "Continue offline game",
            Disabled = !SaveStore.Exists(SaveStore.OfflineAutosavePath),
            TooltipText = "Picks up where your last offline game left off (saved automatically after every move).",
        };
        resumeOffline.Pressed += () => ContinueOffline?.Invoke();
        column.AddChild(resumeOffline);

        string? latestOnline = SaveStore.LatestOnline();
        var resumeOnline = new Button
        {
            Text = "Host your last online game again",
            Disabled = latestOnline is null,
            TooltipText = "Players get their old seats back when they rejoin.",
        };
        resumeOnline.Pressed += () => HostSaved?.Invoke(latestOnline!, NetSession.DefaultPort);
        column.AddChild(resumeOnline);

        column.AddChild(Heading("Join a game"));
        _address = new LineEdit { PlaceholderText = $"address, e.g. 192.168.1.20:{NetSession.DefaultPort}", Text = "127.0.0.1" };
        column.AddChild(Row("Server", _address));

        var join = new Button { Text = "Join" };
        join.Pressed += OnJoinPressed;
        column.AddChild(join);

        _status = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.Modulate = new Color(1f, 0.85f, 0.5f);
        column.AddChild(_status);
    }

    public void SetStatus(string text) => _status.Text = text;

    private GameConfig ReadConfig()
    {
        int seed = int.TryParse(_seed.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)
            ? s
            : (int)(Time.GetTicksMsec() % 100000);
        return new GameConfig((MapType)_mapType.Selected, seed, PlayerCounts[_players.Selected]);
    }

    private void OnJoinPressed()
    {
        string text = _address.Text.Trim();
        int port = NetSession.DefaultPort;
        int colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out int p))
        {
            port = p;
            text = text[..colon];
        }
        if (text.Length == 0) { SetStatus("Type the server's address first."); return; }
        Join?.Invoke(text, port);
    }

    private static Label Heading(string text)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", 20);
        l.Modulate = new Color(0.7f, 0.85f, 1f);
        return l;
    }

    private static HBoxContainer Row(string label, Control field)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(90, 0) });
        field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(field);
        return row;
    }
}
