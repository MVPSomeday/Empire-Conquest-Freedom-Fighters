using System;
using Godot;

namespace Hexfront;

/// <summary>
/// A camera locked to a fixed tilt and heading. You can pan and zoom, nothing else.
/// The rig sits on the ground at the focus point; the camera hangs behind and above it.
/// </summary>
public partial class CameraRig : Node3D
{
    private const float TiltDegrees = 55f;
    private const float MinDistance = 4f;
    private const float MaxDistance = 100f; // far enough to see a whole large map

    private Vector3 _focus;
    private Vector3 _targetFocus;
    private float _distance = 14f;
    private float _targetDistance = 14f;
    private Vector2 _minBounds = new(-10, -10);
    private Vector2 _maxBounds = new(10, 10);

    public Camera3D Camera { get; private set; } = null!;

    public override void _Ready()
    {
        Camera = new Camera3D { Fov = 38f, Far = 400f, Near = 0.2f, Current = true };
        AddChild(Camera);
        Camera.RotationDegrees = new Vector3(-TiltDegrees, 0, 0);
        Apply();
    }

    public void SetBounds(Vector2 min, Vector2 max)
    {
        _minBounds = min;
        _maxBounds = max;
    }

    public void FocusOn(Vector3 position, bool instant = true)
    {
        _targetFocus = ClampToBounds(new Vector3(position.X, 0, position.Z));
        if (instant) _focus = _targetFocus;
    }

    public void SetDistance(float distance, bool instant = true)
    {
        _targetDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
        if (instant) _distance = _targetDistance;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) SetDistance(_targetDistance * 0.88f, false);
            else if (mb.ButtonIndex == MouseButton.WheelDown) SetDistance(_targetDistance * 1.14f, false);
        }
        else if (e is InputEventMouseMotion motion && motion.ButtonMask.HasFlag(MouseButtonMask.Middle))
        {
            // Drag the ground along with the cursor.
            float scale = _distance * 0.0017f;
            _targetFocus = ClampToBounds(_targetFocus + new Vector3(-motion.Relative.X * scale, 0, -motion.Relative.Y * scale * 1.5f));
            _focus = _targetFocus;
        }
    }

    public override void _Process(double delta)
    {
        var dir = Vector3.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Z -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Z += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;

        if (dir != Vector3.Zero)
            _targetFocus = ClampToBounds(_targetFocus + dir.Normalized() * (_distance * 0.9f * (float)delta));

        float t = 1f - MathF.Exp(-12f * (float)delta);
        _focus = _focus.Lerp(_targetFocus, t);
        _distance = Mathf.Lerp(_distance, _targetDistance, t);
        Apply();
    }

    private void Apply()
    {
        Position = _focus;
        float tilt = Mathf.DegToRad(TiltDegrees);
        Camera.Position = new Vector3(0, _distance * MathF.Sin(tilt), _distance * MathF.Cos(tilt));
    }

    private Vector3 ClampToBounds(Vector3 p) =>
        new(Mathf.Clamp(p.X, _minBounds.X, _maxBounds.X), 0, Mathf.Clamp(p.Z, _minBounds.Y, _maxBounds.Y));
}
