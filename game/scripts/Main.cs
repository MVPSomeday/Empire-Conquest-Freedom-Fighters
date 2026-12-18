using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>
/// The game scene. It can run three ways:
///   - offline: everyone shares this window ("hot-seat"); Tab switches whose view you have
///   - online client: connect to a server; you play one seat, the server decides what's legal
///   - server (headless): no graphics, just <see cref="NetSession"/> running the game
/// In every mode, rule changes go through <see cref="GameState.Execute"/>. Online, the server runs it first and
/// every client replays the accepted commands.
/// </summary>
public partial class Main : Node3D
{
    private static readonly int[] PlayerCounts = { 2, 4, 6, 8 };

    private GameState _state = null!;
    private MapView _map = null!;
    private UnitView _units = null!;
    private CameraRig _rig = null!;
    private Hud _hud = null!;
    private MainMenu? _menu;
    private NetSession? _net;

    private GameConfig _config = new(MapType.Continents, 0, 2);
    private bool _gameStarted;
    private bool _online;
    private bool[] _presence = Array.Empty<bool>();
    private int _serverProcessId;

    private bool _revealAll;
    private int _viewer;
    private int? _selectedUnitId;
    private HexCoord? _hover;
    private HexCoord? _pathPreviewFor;

    // Connecting (online)
    private string _connectHost = "";
    private int _connectPort = NetSession.DefaultPort;
    private int _connectRetries;
    private string? _tokenOverride;

    // Command-line options. Everything after "--" is ours, e.g.:
    //   godot --headless -- --server --port=7777 --type=continents --players=4 --seed=7
    //   godot -- --connect=127.0.0.1:7777
    //   godot -- --offline --seed=42 --screenshot=out.png --demo-move
    private bool _serverMode;
    private int _port = NetSession.DefaultPort;
    private string? _connectArg;
    private string? _loadArg;
    private bool _offlineArg;
    private bool _continueArg;
    private readonly List<LogEntry> _offlineLog = new();
    private MapType _argType = MapType.Continents;
    private int _argPlayers = 2;
    private int _argSeed;
    private string? _screenshotPath;
    private int _screenshotFrame = 40;
    private bool _demoMove;
    private bool _demoSwitch;
    private bool _demoEndTurn;
    private bool _demoSave;
    private bool _demoCenter;
    private float? _demoDistance;
    private int _gameFrames;

    // =======================================================================
    // Startup
    // =======================================================================

    public override void _Ready()
    {
        _argSeed = (int)(Time.GetTicksMsec() % 100000);
        ParseArgs();

        if (_serverMode)
        {
            RunServer();
            return;
        }

        AddChild(MakeEnvironment());
        AddChild(MakeSun());

        _rig = new CameraRig { Name = "CameraRig" };
        AddChild(_rig);

        _hud = new Hud { Name = "Hud", Visible = false };
        AddChild(_hud);
        _hud.EndTurnPressed += () => Submit(new EndTurnCommand());

        if (_connectArg is not null)
        {
            ParseAddress(_connectArg, out string host, out int port);
            Connect(host, port, retries: 0);
        }
        else if (_continueArg)
        {
            LoadOffline(SaveStore.OfflineAutosavePath);
        }
        else if (_offlineArg || _screenshotPath is not null)
        {
            StartGame(new GameConfig(_argType, _argSeed, _argPlayers), viewer: 0, replay: null);
        }
        else
        {
            ShowMenu();
        }
    }

    private void ParseArgs()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            string Value(string prefix) => arg[prefix.Length..];

            if (arg == "--server") _serverMode = true;
            else if (arg.StartsWith("--port=")) _port = int.Parse(Value("--port="), CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--connect=")) _connectArg = Value("--connect=");
            else if (arg.StartsWith("--token=")) _tokenOverride = Value("--token=");
            else if (arg.StartsWith("--load=")) _loadArg = Value("--load=");
            else if (arg == "--offline") _offlineArg = true;
            else if (arg == "--continue") _continueArg = true;
            else if (arg.StartsWith("--seed=")) _argSeed = int.Parse(Value("--seed="), CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--type=")) _argType = Enum.Parse<MapType>(Value("--type="), ignoreCase: true);
            else if (arg.StartsWith("--players=")) _argPlayers = int.Parse(Value("--players="), CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--screenshot=")) _screenshotPath = Value("--screenshot=");
            else if (arg.StartsWith("--frames=")) _screenshotFrame = int.Parse(Value("--frames="), CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--distance=")) _demoDistance = float.Parse(Value("--distance="), CultureInfo.InvariantCulture);
            else if (arg == "--reveal") _revealAll = true;
            else if (arg == "--center") _demoCenter = true;
            else if (arg == "--demo-move") _demoMove = true;
            else if (arg == "--demo-switch") _demoSwitch = true;
            else if (arg == "--demo-endturn") _demoEndTurn = true;
            else if (arg == "--demo-save") _demoSave = true;
        }
    }

    private static void ParseAddress(string text, out string host, out int port)
    {
        host = text;
        port = NetSession.DefaultPort;
        int colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out int p))
        {
            port = p;
            host = text[..colon];
        }
    }

    private static WorldEnvironment MakeEnvironment() => new()
    {
        Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.02f, 0.03f, 0.05f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.62f, 0.68f, 0.80f),
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        },
    };

    private static DirectionalLight3D MakeSun() => new()
    {
        RotationDegrees = new Vector3(-52f, -35f, 0f),
        LightEnergy = 1.15f,
        ShadowEnabled = true,
        DirectionalShadowMaxDistance = 120f,
    };

    // =======================================================================
    // Server mode (no graphics)
    // =======================================================================

    private void RunServer()
    {
        _net = new NetSession { Name = "Net" };
        AddChild(_net);

        Error error;
        if (_loadArg is not null)
        {
            var save = SaveStore.Read(_loadArg, out var problem);
            if (save is null)
            {
                GD.PrintErr($"[server] can't load {_loadArg}: {problem}");
                GetTree().Quit(1);
                return;
            }
            error = _net.StartServer(_port, _loadArg, restore: save); // keep saving into the same file
        }
        else
        {
            var config = new GameConfig(_argType, _argSeed, Math.Clamp(_argPlayers, 1, GameConfig.MaxPlayers));
            error = _net.StartServer(_port, SaveStore.NewOnlinePath(), newGame: config);
        }

        if (error != Error.Ok)
        {
            GD.PrintErr($"[server] couldn't start on port {_port}: {error}");
            GetTree().Quit(1);
        }
    }

    // =======================================================================
    // Menu, hosting and joining
    // =======================================================================

    private void ShowMenu()
    {
        _menu = new MainMenu { Name = "Menu" };
        AddChild(_menu);

        _menu.PlayOffline += config => StartGame(config, viewer: 0, replay: null);
        _menu.ContinueOffline += () => LoadOffline(SaveStore.OfflineAutosavePath);
        _menu.HostSaved += (path, port) =>
        {
            if (SaveStore.Read(path, out var problem) is null)
            {
                _menu.SetStatus(problem ?? "Couldn't load that save.");
                return;
            }
            _menu.SetStatus("Resuming your game...");
            StartLocalServer(null, port, path);
            Connect("127.0.0.1", port, retries: 8);
        };
        _menu.Join += (host, port) =>
        {
            _menu.SetStatus($"Connecting to {host}:{port}...");
            Connect(host, port, retries: 0);
        };
        _menu.Host += (config, port) =>
        {
            _menu.SetStatus("Starting your game...");
            StartLocalServer(config, port, null);
            Connect("127.0.0.1", port, retries: 8); // the server needs a moment to come up
        };
    }

    /// <summary>Runs a second copy of this program in the background as a headless server: a new game, or a saved one.</summary>
    private void StartLocalServer(GameConfig? config, int port, string? loadPath)
    {
        var args = new List<string>();
        if (OS.HasFeature("editor"))
        {
            args.Add("--path");
            args.Add(ProjectSettings.GlobalizePath("res://"));
        }
        args.AddRange(new[] { "--headless", "--", "--server", $"--port={port}" });
        if (loadPath is not null)
        {
            args.Add($"--load={ProjectSettings.GlobalizePath(loadPath)}");
        }
        else
        {
            args.Add($"--type={config!.MapType}");
            args.Add($"--players={config.PlayerCount}");
            args.Add($"--seed={config.Seed.ToString(CultureInfo.InvariantCulture)}");
        }

        _serverProcessId = OS.CreateProcess(OS.GetExecutablePath(), args.ToArray());
    }

    private void StopLocalServer()
    {
        if (_serverProcessId > 0) OS.Kill(_serverProcessId);
        _serverProcessId = 0;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
        {
            if (_gameStarted && !_online && _offlineLog.Count > 0) WriteOfflineAutosave(); // one write on exit, so nothing is lost
            StopLocalServer();
        }
    }

    public override void _ExitTree() => StopLocalServer();

    private void Connect(string host, int port, int retries)
    {
        _connectHost = host;
        _connectPort = port;
        _connectRetries = retries;
        BeginConnect();
    }

    private void BeginConnect()
    {
        if (_net is not null)
        {
            RemoveChild(_net); // free the name "Net" right away; RPC paths must match the server's
            _net.QueueFree();
        }

        _net = new NetSession { Name = "Net" };
        AddChild(_net);
        _net.Joined += OnJoined;
        _net.CommandApplied += OnCommandApplied;
        _net.CommandRejected += reason => _hud.Toast(reason);
        _net.NoticeReceived += message => _hud.Toast(message);
        _net.PresenceChanged += mask =>
        {
            _presence = mask;
            if (_gameStarted) RefreshAll();
        };
        _net.Failed += OnNetFailed;

        var error = _net.StartClient(_connectHost, _connectPort, _tokenOverride);
        if (error != Error.Ok) OnNetFailed($"Couldn't start connecting ({error}).");
    }

    private void OnNetFailed(string message)
    {
        if (_gameStarted)
        {
            _hud.Toast(message);
            return;
        }

        if (_connectRetries-- > 0)
        {
            GetTree().CreateTimer(1.0).Timeout += BeginConnect;
            return;
        }
        _menu?.SetStatus(message);
    }

    private void OnJoined(int playerId, GameConfig config, List<LogEntry> log)
    {
        _online = true;
        StartGame(config, playerId, log);
        _hud.Toast($"Joined as {GameConfig.PlayerNames[playerId]}");
    }

    // =======================================================================
    // Starting a game
    // =======================================================================

    private void StartGame(GameConfig config, int viewer, List<LogEntry>? replay)
    {
        _config = config;
        _selectedUnitId = null;
        _hover = null;
        _pathPreviewFor = null;

        if (_menu is not null)
        {
            _menu.QueueFree();
            _menu = null;
        }
        _map?.QueueFree();
        _units?.QueueFree();

        _state = config.CreateState();
        _offlineLog.Clear();
        if (replay is not null) _offlineLog.AddRange(replay);
        if (replay is not null)
            foreach (var entry in replay) _state.Execute(entry.PlayerId, entry.Command); // catching up: no animation

        _map = new MapView { Name = "Map" };
        AddChild(_map);
        _map.Build(_state);

        _units = new UnitView { Name = "Units" };
        AddChild(_units);
        _units.Init(_state);

        var (min, max) = _map.Bounds();
        _rig.SetBounds(min, max);

        _viewer = viewer;
        FocusOnOwnUnits();
        if (_demoCenter) _rig.FocusOn((new Vector3(min.X, 0, min.Y) + new Vector3(max.X, 0, max.Y)) / 2f);
        _rig.SetDistance(_demoDistance ?? 13f);

        _gameStarted = true;
        _gameFrames = 0;
        _hud.Visible = true;
        _hud.SetOnline(_online);
        RefreshAll();
        _hud.Toast(_online ? "Connected" : $"New map (seed {config.Seed})");
    }

    private void FocusOnOwnUnits()
    {
        var first = _state.Units.FirstOrDefault(u => u.OwnerId == _viewer);
        if (first is not null) _rig.FocusOn(MapView.WorldPos(first.Position));
    }

    // =======================================================================
    // Per-frame
    // =======================================================================

    public override void _Process(double delta)
    {
        if (!_gameStarted) return;
        _gameFrames++;
        UpdateHover();
        RunDemoScript();
    }

    private void UpdateHover()
    {
        var tile = PickTile(GetViewport().GetMousePosition());
        if (tile == _hover) return;
        _hover = tile;
        _map.ShowHover(tile);
        UpdatePathPreview();
    }

    private void UpdatePathPreview()
    {
        if (_selectedUnitId is not { } id || _state.GetUnit(id) is not { } unit || _hover is not { } target)
        {
            _map.ShowPath(Array.Empty<HexCoord>());
            _pathPreviewFor = null;
            return;
        }

        if (_pathPreviewFor == target) return;
        _pathPreviewFor = target;

        var known = _state.VisibilityOf(_viewer).IsExplored(_state.Map.IndexOf(target));
        var path = known && target != unit.Position ? _state.PathTo(unit, target) : null;
        _map.ShowPath(path ?? new List<HexCoord>());
    }

    // =======================================================================
    // Input
    // =======================================================================

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_gameStarted) return;

        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.Left) OnLeftClick(mb.Position);
            else if (mb.ButtonIndex == MouseButton.Right) OnRightClick(mb.Position);
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            switch (key.Keycode)
            {
                case Key.Enter:
                case Key.KpEnter: Submit(new EndTurnCommand()); break;
                case Key.Escape: Select(null); break;
                case Key.F5:
                    if (_online) _net!.RequestSaveFromServer();
                    else SaveOffline();
                    break;
            }

            if (_online) return; // the rest are offline-only: they would change the game for just one player

            switch (key.Keycode)
            {
                case Key.Tab: SwitchViewer(); break;
                case Key.F9: LoadOffline(SaveStore.QuickSavePath); break;
                case Key.R: StartGame(_config with { Seed = (int)(Time.GetTicksMsec() % 100000) }, 0, null); break;
                case Key.M:
                    // Same seed, so you can compare map types side by side.
                    StartGame(_config with { MapType = (MapType)(((int)_config.MapType + 1) % Enum.GetValues<MapType>().Length) }, 0, null);
                    break;
                case Key.P:
                    int next = PlayerCounts[(Array.IndexOf(PlayerCounts, _config.PlayerCount) + 1) % PlayerCounts.Length];
                    StartGame(_config with { PlayerCount = next }, 0, null);
                    break;
                case Key.F:
                    _revealAll = !_revealAll;
                    RefreshAll();
                    _hud.Toast(_revealAll ? "Whole map revealed (debug)" : "Fog of war restored");
                    break;
            }
        }
    }

    private void OnLeftClick(Vector2 screen)
    {
        var tile = PickTile(screen);
        var unit = tile is { } t ? _state.UnitAt(t) : null;

        if (unit is not null && unit.OwnerId == _viewer) Select(unit.Id);
        else if (unit is not null && _state.VisibilityOf(_viewer).IsVisible(_state.Map.IndexOf(unit.Position)))
            _hud.Toast($"Enemy {unit.Stats.Name} ({GameConfig.PlayerNames[unit.OwnerId]})");
        else Select(null);
    }

    private void OnRightClick(Vector2 screen)
    {
        if (_selectedUnitId is not { } id) return;
        if (PickTile(screen) is not { } target) return;
        Submit(new MoveUnitCommand(id, target));
    }

    private void SwitchViewer()
    {
        _viewer = (_viewer + 1) % _state.Players.Count;
        Select(null);
        FocusOnOwnUnits();
        RefreshAll();
        _hud.Toast($"Viewing as {GameConfig.PlayerNames[_viewer]}");
    }

    // =======================================================================
    // Selection
    // =======================================================================

    private void Select(int? unitId)
    {
        _selectedUnitId = unitId;
        _pathPreviewFor = null;
        _units.SetSelected(unitId);
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        if (_selectedUnitId is { } id && _state.GetUnit(id) is { } unit && unit.OwnerId == _viewer)
        {
            _map.ShowReachable(_state.ReachableTiles(unit).Keys);
            var tile = _state.Map[unit.Position];
            _hud.SetSelection($"{unit.Stats.Name}   moves {unit.MovesLeft}/{unit.Stats.MaxMoves}   on {TerrainInfo.DisplayName(tile)}"
                              + (unit.Destination is { } d ? $"   heading to {d}" : ""));
        }
        else
        {
            _selectedUnitId = null;
            _map.ClearSelectionOverlays();
            _hud.SetSelection("No unit selected");
        }
        UpdatePathPreview();
    }

    // =======================================================================
    // Commands and events
    // =======================================================================

    /// <summary>Offline: run the command right here. Online: ask the server; the answer comes back as a command to apply.</summary>
    private void Submit(GameCommand command)
    {
        if (_online)
        {
            _net!.Submit(command);
            return;
        }

        int turnBefore = _state.Turn;
        var result = _state.Execute(_viewer, command);
        if (!result.Ok)
        {
            _hud.Toast(result.Error ?? "Can't do that.");
            return;
        }

        _offlineLog.Add(new LogEntry(_viewer, command));
        if (_state.Turn != turnBefore) WriteOfflineAutosave(); // a finished turn is the checkpoint, not every command

        foreach (var ev in result.Events) Present(ev);

        // Hot-seat convenience: after ending a turn, hand over to whoever still has to play.
        if (command is EndTurnCommand && _state.Turn == turnBefore)
        {
            var next = _state.Players.FirstOrDefault(p => !p.Ready);
            if (next is not null && next.Id != _viewer)
            {
                _viewer = next.Id;
                Select(null);
                FocusOnOwnUnits();
                _hud.Toast($"{GameConfig.PlayerNames[_viewer]}'s turn to plan");
            }
        }

        RefreshAll();
    }

    private void WriteOfflineAutosave() =>
        SaveStore.Write(SaveStore.OfflineAutosavePath, new SaveData(_config, _offlineLog, Array.Empty<string?>()), out _);

    private ulong? _lastManualSaveMs;

    private void SaveOffline()
    {
        ulong now = Time.GetTicksMsec();
        if (_lastManualSaveMs is { } last && now - last < NetSession.ManualSaveCooldownMs)
        {
            int wait = (int)Math.Ceiling((NetSession.ManualSaveCooldownMs - (now - last)) / 1000.0);
            _hud.Toast($"Already saved recently. You can save again in {wait}s.");
            return;
        }
        _lastManualSaveMs = now;

        var data = new SaveData(_config, _offlineLog, Array.Empty<string?>());
        _hud.Toast(SaveStore.Write(SaveStore.QuickSavePath, data, out var error)
            ? $"Saved (turn {_state.Turn})"
            : error ?? "Couldn't save.");
    }

    private void LoadOffline(string path)
    {
        var data = SaveStore.Read(path, out var error);
        if (data is null)
        {
            if (_gameStarted) _hud.Toast(error ?? "Couldn't load that save.");
            else _menu?.SetStatus(error ?? "Couldn't load that save.");
            return;
        }

        _online = false;
        StartGame(data.Config, viewer: 0, replay: data.Log.ToList());

        // Resume with whoever still has orders to give this turn.
        var next = _state.Players.FirstOrDefault(p => !p.Ready) ?? _state.Players[0];
        _viewer = next.Id;
        FocusOnOwnUnits();
        RefreshAll();
        _hud.Toast($"Loaded: turn {_state.Turn}, {GameConfig.PlayerNames[_viewer]} to play");
    }

    /// <summary>The server accepted a command (ours or someone else's): apply it to our copy and show what happened.</summary>
    private void OnCommandApplied(LogEntry entry, uint serverChecksum)
    {
        if (!_gameStarted) return;

        var result = _state.Execute(entry.PlayerId, entry.Command);
        if (!result.Ok)
        {
            _hud.Toast("Out of sync with the server (it accepted a command we rejected).");
            GD.PrintErr($"DESYNC: server accepted {CommandText.Format(entry)} but we rejected it: {result.Error}");
            return;
        }

        foreach (var ev in result.Events) Present(ev);

        if (_state.Checksum() != serverChecksum)
        {
            _hud.Toast("Out of sync with the server!");
            GD.PrintErr($"DESYNC after {CommandText.Format(entry)}: ours {_state.Checksum()}, server {serverChecksum}");
        }

        RefreshAll();
    }

    private void Present(GameEvent ev)
    {
        switch (ev)
        {
            case UnitMovedEvent moved:
                _units.AnimateMove(moved, _viewer);
                break;
            case TurnAdvancedEvent advanced:
                _hud.Toast($"Turn {advanced.Turn}");
                break;
        }
    }

    private void RefreshAll()
    {
        _map.UpdateFog(_state.VisibilityOf(_viewer), _revealAll);
        _units.Refresh(_viewer, _revealAll);
        RefreshSelection();
        _hud.SetMapInfo(DescribeMap());

        string Away(Player p) => _online && p.Id < _presence.Length && !_presence[p.Id] ? " (away)" : "";
        var ready = string.Join("   ", _state.Players.Select(p => $"{p.Name} {(p.Ready ? "[done]" : "[...]")}{Away(p)}"));
        string who = _online ? $"you are {GameConfig.PlayerNames[_viewer]}" : $"viewing {GameConfig.PlayerNames[_viewer]}";
        _hud.SetTurnInfo($"Turn {_state.Turn}   -   {who}\n{ready}", Palette.ForPlayer(_viewer), _state.Players[_viewer].Ready);
    }

    private string DescribeMap()
    {
        var m = _state.Map;
        string text = $"{_config.MapType}  -  seed {_config.Seed}  -  {m.Width}x{m.Height}  -  {_config.PlayerCount} players"
                      + (_online ? "  -  online" : "");
        if (_state.Report is { } r)
        {
            text += $"\nland {r.LandFraction:P0}   start spread {r.StartQualitySpread:P0}   closest starts {r.MinStartDistance} apart   "
                    + (r.IsBalanced ? "balanced" : "UNBALANCED: " + string.Join("; ", r.Problems));
        }
        return text;
    }

    // =======================================================================
    // Picking
    // =======================================================================

    /// <summary>Finds the hex under the cursor by marching along the camera ray until it dips below a tile's top.</summary>
    private HexCoord? PickTile(Vector2 screen)
    {
        var camera = _rig.Camera;
        var origin = camera.ProjectRayOrigin(screen);
        var dir = camera.ProjectRayNormal(screen);

        for (float t = 0f; t < 150f; t += 0.08f)
        {
            var p = origin + dir * t;
            var h = HexLayout.FromWorld(p.X, p.Z, MapView.HexSize);
            if (!_state.Map.Contains(h)) continue;
            if (p.Y <= MapView.TopY(_state.Map[h])) return h;
        }
        return null;
    }

    // =======================================================================
    // Automated check hooks
    // =======================================================================

    private void RunDemoScript()
    {
        if (_gameFrames == 6 && (_demoMove || _demoSwitch))
        {
            var unit = _state.Units.FirstOrDefault(u => u.OwnerId == _viewer && u.Type == UnitType.Scout);
            if (unit is not null) Select(unit.Id);
        }

        if (_gameFrames == 10 && _demoMove && _selectedUnitId is { } id && _state.GetUnit(id) is { } scout)
        {
            var farthest = _state.ReachableTiles(scout)
                .OrderByDescending(kv => kv.Key.DistanceTo(scout.Position))
                .First().Key;
            Submit(new MoveUnitCommand(id, farthest));
        }

        if (_gameFrames == 14 && _demoEndTurn) Submit(new EndTurnCommand());
        if (_gameFrames == 18 && _demoSave)
        {
            if (_online) _net!.RequestSaveFromServer();
            else SaveOffline();
        }

        if (_gameFrames == 12 && _demoSwitch && !_online)
        {
            // Show the other player's view to prove fog is per player.
            SwitchViewer();
        }

        if (_screenshotPath is not null && _gameFrames == _screenshotFrame)
        {
            var image = GetViewport().GetTexture().GetImage();
            var error = image.SavePng(_screenshotPath);
            GD.Print($"Screenshot saved to {_screenshotPath} ({error})");
            GetTree().Quit();
        }
    }
}
