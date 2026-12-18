using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>
/// Milestone 1 scene: a 3D hex map you can look around, with a few units per player.
/// Both players live in this one window for now ("hot-seat"); Tab switches whose view you have.
/// All rule changes go through <see cref="GameState.Execute"/>, the same path a network server will use.
/// </summary>
public partial class Main : Node3D
{
    private const int MapWidth = 64;
    private const int MapHeight = 40;
    private static readonly string[] PlayerNames = { "Red", "Blue" };

    private GameState _state = null!;
    private MapView _map = null!;
    private UnitView _units = null!;
    private CameraRig _rig = null!;
    private Hud _hud = null!;

    private int _seed;
    private int _viewer;
    private int? _selectedUnitId;
    private HexCoord? _hover;
    private HexCoord? _pathPreviewFor;

    // Command-line hooks for automated checks: godot ... -- --seed=42 --screenshot=out.png --demo-move
    private string? _screenshotPath;
    private int _screenshotFrame = 40;
    private bool _demoMove;
    private bool _demoSwitch;
    private float? _demoDistance;
    private int _frame;

    public override void _Ready()
    {
        _seed = (int)(Time.GetTicksMsec() % 100000);
        ParseArgs();

        AddChild(MakeEnvironment());
        AddChild(MakeSun());

        _rig = new CameraRig { Name = "CameraRig" };
        AddChild(_rig);

        _hud = new Hud { Name = "Hud" };
        AddChild(_hud);
        _hud.EndTurnPressed += () => Submit(new EndTurnCommand());

        StartNewGame(_seed);
    }

    private void ParseArgs()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--seed=")) _seed = int.Parse(arg["--seed=".Length..]);
            else if (arg.StartsWith("--screenshot=")) _screenshotPath = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--frames=")) _screenshotFrame = int.Parse(arg["--frames=".Length..]);
            else if (arg.StartsWith("--distance=")) _demoDistance = float.Parse(arg["--distance=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (arg == "--demo-move") _demoMove = true;
            else if (arg == "--demo-switch") _demoSwitch = true;
        }
    }

    // ---- Setup -------------------------------------------------------------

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
        DirectionalShadowMaxDistance = 70f,
    };

    private void StartNewGame(int seed)
    {
        _seed = seed;
        _selectedUnitId = null;
        _hover = null;
        _pathPreviewFor = null;

        _map?.QueueFree();
        _units?.QueueFree();

        _state = GameSetup.NewGame(seed, MapWidth, MapHeight, PlayerNames);

        _map = new MapView { Name = "Map" };
        AddChild(_map);
        _map.Build(_state);

        _units = new UnitView { Name = "Units" };
        AddChild(_units);
        _units.Init(_state);

        var (min, max) = _map.Bounds();
        _rig.SetBounds(min, max);

        _viewer = 0;
        FocusOnOwnUnits();
        _rig.SetDistance(_demoDistance ?? 13f);

        RefreshAll();
        _hud.Toast($"New map (seed {seed})");
    }

    private void FocusOnOwnUnits()
    {
        var first = _state.Units.FirstOrDefault(u => u.OwnerId == _viewer);
        if (first is not null) _rig.FocusOn(MapView.WorldPos(first.Position));
    }

    // ---- Per-frame ---------------------------------------------------------

    public override void _Process(double delta)
    {
        _frame++;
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

    // ---- Input -------------------------------------------------------------

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.Left) OnLeftClick(mb.Position);
            else if (mb.ButtonIndex == MouseButton.Right) OnRightClick(mb.Position);
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            switch (key.Keycode)
            {
                case Key.Tab: SwitchViewer(); break;
                case Key.Enter:
                case Key.KpEnter: Submit(new EndTurnCommand()); break;
                case Key.Escape: Select(null); break;
                case Key.R: StartNewGame((int)(Time.GetTicksMsec() % 100000)); break;
            }
        }
    }

    private void OnLeftClick(Vector2 screen)
    {
        var tile = PickTile(screen);
        var unit = tile is { } t ? _state.UnitAt(t) : null;

        if (unit is not null && unit.OwnerId == _viewer) Select(unit.Id);
        else if (unit is not null && _state.VisibilityOf(_viewer).IsVisible(_state.Map.IndexOf(unit.Position)))
            _hud.Toast($"Enemy {unit.Stats.Name} ({PlayerNames[unit.OwnerId]})");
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
        _hud.Toast($"Viewing as {PlayerNames[_viewer]}");
    }

    // ---- Selection ---------------------------------------------------------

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
            _hud.SetSelection($"{unit.Stats.Name}   moves {unit.MovesLeft}/{unit.Stats.MaxMoves}   on {TerrainInfo.DisplayName(tile.Terrain)}"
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

    // ---- Commands and events -----------------------------------------------

    private void Submit(GameCommand command)
    {
        int turnBefore = _state.Turn;
        var result = _state.Execute(_viewer, command);
        if (!result.Ok)
        {
            _hud.Toast(result.Error ?? "Can't do that.");
            return;
        }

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
                _hud.Toast($"{PlayerNames[_viewer]}'s turn to plan");
            }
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
        _map.UpdateFog(_state.VisibilityOf(_viewer));
        _units.Refresh(_viewer);
        RefreshSelection();

        var ready = string.Join("   ", _state.Players.Select(p => $"{p.Name} {(p.Ready ? "[done]" : "[...]")}"));
        _hud.SetTurnInfo($"Turn {_state.Turn}   -   viewing {PlayerNames[_viewer]}\n{ready}",
            Palette.ForPlayer(_viewer), _state.Players[_viewer].Ready);
    }

    // ---- Picking -----------------------------------------------------------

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

    // ---- Automated check hooks ---------------------------------------------

    private void RunDemoScript()
    {
        if (_frame == 6 && (_demoMove || _demoSwitch))
        {
            var unit = _state.Units.First(u => u.OwnerId == _viewer && u.Type == UnitType.Scout);
            Select(unit.Id);
        }

        if (_frame == 10 && _demoMove && _selectedUnitId is { } id && _state.GetUnit(id) is { } scout)
        {
            var farthest = _state.ReachableTiles(scout)
                .OrderByDescending(kv => kv.Key.DistanceTo(scout.Position))
                .First().Key;
            Submit(new MoveUnitCommand(id, farthest));
        }

        if (_frame == 12 && _demoSwitch)
        {
            // Show the other player's view to prove fog is per player.
            SwitchViewer();
        }

        if (_screenshotPath is not null && _frame == _screenshotFrame)
        {
            var image = GetViewport().GetTexture().GetImage();
            var error = image.SavePng(_screenshotPath);
            GD.Print($"Screenshot saved to {_screenshotPath} ({error})");
            GetTree().Quit();
        }
    }
}
