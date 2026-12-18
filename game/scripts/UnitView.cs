using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>Draws units as simple colored shapes and animates their movement.</summary>
public partial class UnitView : Node3D
{
    private const float StepSeconds = 0.17f;

    private GameState _state = null!;
    private readonly Dictionary<int, Node3D> _nodes = new();
    private readonly HashSet<int> _animating = new();
    private MeshInstance3D? _selectionRing;

    public void Init(GameState state) => _state = state;

    private float GroundY(HexCoord h)
    {
        var tile = _state.Map[h];
        // Ships ride on the water surface; everyone else stands on the top of their tile.
        return MapView.TopY(tile) + (tile.IsWater ? 0.04f : 0.02f);
    }

    private Vector3 NodePosition(HexCoord h) => MapView.WorldPos(h, GroundY(h));

    /// <summary>Brings the drawn units in line with the game state, hiding what this player can't see.</summary>
    public void Refresh(int viewerId, bool revealAll = false)
    {
        var alive = _state.Units.ToDictionary(u => u.Id);

        foreach (var id in _nodes.Keys.Where(id => !alive.ContainsKey(id)).ToList())
        {
            _nodes[id].QueueFree();
            _nodes.Remove(id);
        }

        var vis = _state.VisibilityOf(viewerId);
        foreach (var unit in alive.Values)
        {
            if (!_nodes.TryGetValue(unit.Id, out var node))
            {
                node = CreateNode(unit);
                _nodes[unit.Id] = node;
                AddChild(node);
                node.Position = NodePosition(unit.Position);
            }

            if (!_animating.Contains(unit.Id)) node.Position = NodePosition(unit.Position);
            node.Visible = revealAll || unit.OwnerId == viewerId || vis.IsVisible(_state.Map.IndexOf(unit.Position));
        }
    }

    public void SetSelected(int? unitId)
    {
        _selectionRing?.GetParent()?.RemoveChild(_selectionRing);
        _selectionRing?.QueueFree();
        _selectionRing = null;

        if (unitId is not { } id || !_nodes.TryGetValue(id, out var node)) return;

        _selectionRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.40f, OuterRadius = 0.50f, Rings = 24, RingSegments = 8 },
            Position = new Vector3(0, 0.03f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1f, 0.92f, 0.25f),
            },
        };
        node.AddChild(_selectionRing);
    }

    /// <summary>Walks a unit along the path the rules just gave it. The state is already updated; this is only the show.</summary>
    public void AnimateMove(UnitMovedEvent e, int viewerId)
    {
        if (!_nodes.TryGetValue(e.UnitId, out var node)) return;

        var vis = _state.VisibilityOf(viewerId);
        bool seen = e.OwnerId == viewerId
            || vis.IsVisible(_state.Map.IndexOf(e.From))
            || e.Path.Any(p => vis.IsVisible(_state.Map.IndexOf(p)));
        if (!seen) return; // moved in the dark: it just appears (or not) when we refresh

        _animating.Add(e.UnitId);
        node.Position = NodePosition(e.From);
        node.Visible = true;

        var tween = CreateTween();
        var previous = e.From;
        foreach (var step in e.Path)
        {
            var from = MapView.WorldPos(previous);
            var to = MapView.WorldPos(step);
            var facing = Mathf.Atan2(-(to.Z - from.Z), to.X - from.X);
            tween.TweenCallback(Callable.From(() => node.Rotation = new Vector3(0, facing, 0)));
            tween.TweenProperty(node, "position", NodePosition(step), StepSeconds).SetTrans(Tween.TransitionType.Sine);
            previous = step;
        }

        int id = e.UnitId;
        tween.Finished += () =>
        {
            _animating.Remove(id);
            Refresh(viewerId);
        };
    }

    public bool IsAnimating => _animating.Count > 0;

    public Vector3? PositionOf(int unitId) => _nodes.TryGetValue(unitId, out var n) ? n.Position : null;

    // ---- Shapes ------------------------------------------------------------

    private static Node3D CreateNode(Unit unit)
    {
        var color = Palette.ForPlayer(unit.OwnerId);
        var root = new Node3D { Name = $"Unit{unit.Id}" };

        var paint = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.6f };
        var dark = new StandardMaterial3D { AlbedoColor = color.Darkened(0.45f), Roughness = 0.8f };
        var neutral = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.88f, 0.8f), Roughness = 0.9f };

        switch (unit.Type)
        {
            case UnitType.Warrior:
                Add(root, new CylinderMesh { TopRadius = 0.30f, BottomRadius = 0.33f, Height = 0.10f }, dark, new Vector3(0, 0.05f, 0));
                Add(root, new CapsuleMesh { Radius = 0.14f, Height = 0.58f }, paint, new Vector3(0, 0.40f, 0));
                Add(root, new SphereMesh { Radius = 0.10f, Height = 0.20f }, neutral, new Vector3(0, 0.76f, 0));
                break;

            case UnitType.Scout:
                Add(root, new CylinderMesh { TopRadius = 0.26f, BottomRadius = 0.29f, Height = 0.08f }, dark, new Vector3(0, 0.04f, 0));
                Add(root, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.18f, Height = 0.66f, RadialSegments = 8 }, paint, new Vector3(0, 0.41f, 0));
                break;

            case UnitType.Galley:
                Add(root, new BoxMesh { Size = new Vector3(0.80f, 0.14f, 0.30f) }, dark, new Vector3(0, 0.07f, 0));
                Add(root, new BoxMesh { Size = new Vector3(0.14f, 0.10f, 0.26f) }, paint, new Vector3(0.40f, 0.17f, 0));
                Add(root, new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.02f, Height = 0.55f }, neutral, new Vector3(0, 0.40f, 0));
                Add(root, new BoxMesh { Size = new Vector3(0.03f, 0.40f, 0.34f) }, paint, new Vector3(0.03f, 0.46f, 0));
                break;
        }
        return root;
    }

    private static void Add(Node3D parent, Mesh mesh, Material material, Vector3 position)
    {
        parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = position });
    }
}
