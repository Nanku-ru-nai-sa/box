using Godot;
using System.Collections.Generic;

public partial class Player
{
    private int _tunerMode; // 0 off, 1 move, 2 rotate, 3 scale
    private int _tunerAxis = -1;
    private Vector2 _tunerLastMouse;
    private Vector2 _tunerDragScreenDirection = Vector2.Zero;
    private float _tunerMoveRemainder;
    private TunerOverlay _tunerOverlay;
    private readonly Dictionary<string, Transform3D> _tunerTransforms = new();
    private Vector3 _tunerBasePosition;
    private Vector3 _tunerBaseRotation;
    private Vector3 _tunerBaseScale;
    private bool _tunerWasCaptured;

    private partial class TunerOverlay : Control
    {
        public Vector2 Center;
        public Vector2[] Ends = new Vector2[3];
        public int Mode;
        public int Active = -1;
        public override void _Draw()
        {
            if (Mode == 0) return;
            Color[] colors = { new Color(1, .25f, .25f), new Color(.25f, 1, .35f), new Color(.3f, .6f, 1) };
            string[] names = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
            {
                var end = Ends[i];
                var c = colors[i];
                DrawLine(Center, end, c, Active == i ? 5 : 3, true);
                if (Mode == 3) DrawRect(new Rect2(end - new Vector2(6, 6), new Vector2(12, 12)), c);
                else DrawCircle(end, 7, c);
                DrawString(ThemeDB.FallbackFont, end + new Vector2(9, -7), names[i], HorizontalAlignment.Left, -1, 16, c);
            }
            DrawCircle(Center, 4, Colors.White);
            string mode = Mode == 1 ? "MOVE" : Mode == 2 ? "ROTATE" : "SCALE";
            string tunerKey = KeybindsManager.Instance?.GetCombinedKeyLabel("toggle_model_tuner") ?? "J";
            DrawString(
                ThemeDB.FallbackFont,
                new Vector2(20, 36),
                "Model tuner: " + mode + " | Drag / arrows: move 1px | Ctrl: fine | PgUp/PgDn: depth | " + tunerKey + ": next / exit",
                HorizontalAlignment.Left, -1, 18, Colors.White);
        }
    }

    private void EnsureTunerOverlay()
    {
        if (_tunerOverlay != null && GodotObject.IsInstanceValid(_tunerOverlay)) return;
        var layer = new CanvasLayer { Layer = 100 };
        AddChild(layer);
        _tunerOverlay = new TunerOverlay { MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_tunerOverlay);
        _tunerOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _tunerOverlay.Visible = false;
    }

    private bool HandleModelTunerInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo &&
            (KeybindsManager.Instance?.IsBoundKey("toggle_model_tuner", k) ?? (k.Keycode == Key.J)) &&
            !_chatOpen && !_inventoryOpen && !_creativeMenuOpen && !_containerOpen &&
            GameModeManager.Instance?.IsCreate == true)
        {
            if (_heldItemMesh == null || !GodotObject.IsInstanceValid(_heldItemMesh))
            {
                ShowFeedback("Select a held item first.");
                GetViewport().SetInputAsHandled();
                return true;
            }
            EnsureTunerOverlay();
            if (_tunerMode == 0)
            {
                _tunerWasCaptured = Input.MouseMode == Input.MouseModeEnum.Captured;
                Input.MouseMode = Input.MouseModeEnum.Visible;
                if (_heldVisualItemId == "pistol" || _heldVisualItemId == "smg")
                {
                    _heldItemMesh.Transform = _gunRestTransform;
                    _gunRecoilActive = false;
                    _gunEmptyShakeActive = false;
                    _gunRecoilPositionOffset = Vector3.Zero;
                    _gunRecoilRotationOffset = Vector3.Zero;
                }
                _tunerBasePosition = _heldItemMesh.Position;
                _tunerBaseRotation = _heldItemMesh.RotationDegrees;
                _tunerBaseScale = _heldItemMesh.Scale;
            }
            _tunerMode = (_tunerMode + 1) % 4;
            _tunerAxis = -1;
            if (_tunerMode == 0) CloseModelTuner(true);
            else { _tunerOverlay.Mode = _tunerMode; _tunerOverlay.Visible = true; }
            GetViewport().SetInputAsHandled();
            return true;
        }
        if (_tunerMode == 0) return false;

        // In Move mode, arrows move one texture pixel in local model space.
        // Ctrl provides a 1/16-pixel adjustment.
        if (e is InputEventKey moveKey && moveKey.Pressed && !moveKey.Echo &&
            _tunerMode == 1 && _heldItemMesh != null &&
            GodotObject.IsInstanceValid(_heldItemMesh))
        {
            Vector3 direction = moveKey.Keycode switch
            {
                Key.Left => Vector3.Left,
                Key.Right => Vector3.Right,
                Key.Up => Vector3.Up,
                Key.Down => Vector3.Down,
                Key.Pageup => Vector3.Back,
                Key.Pagedown => Vector3.Forward,
                _ => Vector3.Zero
            };
            if (!direction.IsZeroApprox())
            {
                bool fine = moveKey.CtrlPressed || Input.IsKeyPressed(Key.Ctrl);
                float step = PixelWorldSize * (fine ? 1f / 16f : 1f);
                _heldItemMesh.Position += direction * step;
                _tunerMoveRemainder = 0f;
                _tunerTransforms[_heldVisualItemId] = _heldItemMesh.Transform;
                GetViewport().SetInputAsHandled();
                return true;
            }
        }

        if (e is InputEventKey esc && esc.Pressed && esc.Keycode == Key.Escape)
        {
            CloseModelTuner(true);
            GetViewport().SetInputAsHandled();
            return true;
        }
        if (e is InputEventMouseButton b)
        {
            if (b.ButtonIndex == MouseButton.Left)
            {
                _tunerAxis = -1;
                _tunerMoveRemainder = 0f;
                _tunerDragScreenDirection = Vector2.Zero;
                if (b.Pressed && _tunerOverlay != null)
                {
                    float best = 18f;
                    for (int i = 0; i < 3; i++)
                    {
                        float distance = Geometry2D.GetClosestPointToSegment(
                            b.Position, _tunerOverlay.Center, _tunerOverlay.Ends[i]).DistanceTo(b.Position);
                        if (distance < best)
                        {
                            best = distance;
                            _tunerAxis = i;
                            _tunerDragScreenDirection =
                                (_tunerOverlay.Ends[i] - _tunerOverlay.Center).Normalized();
                        }
                    }
                    _tunerLastMouse = b.Position;
                }
                if (_tunerOverlay != null) _tunerOverlay.Active = _tunerAxis;
            }
            GetViewport().SetInputAsHandled();
            return true;
        }
        if (e is InputEventMouseMotion motion)
        {
            if (_tunerAxis >= 0 && _heldItemMesh != null && GodotObject.IsInstanceValid(_heldItemMesh))
            {
                Vector2 dir = _tunerDragScreenDirection;
                if (dir.IsZeroApprox()) dir = Vector2.Right;
                float amount = (motion.Position - _tunerLastMouse).Dot(dir);
                _tunerLastMouse = motion.Position;
                Vector3 axis = _tunerAxis == 0 ? Vector3.Right : _tunerAxis == 1 ? Vector3.Up : Vector3.Back;
                if (_tunerMode == 1)
                {
                    float worldDelta = amount / 100f;
                    if (Input.IsKeyPressed(Key.Ctrl))
                    {
                        _heldItemMesh.Position += axis * worldDelta;
                        _tunerMoveRemainder = 0f;
                    }
                    else
                    {
                        _tunerMoveRemainder += worldDelta;
                        int pixels = Mathf.FloorToInt(Mathf.Abs(_tunerMoveRemainder) / PixelWorldSize);
                        if (pixels > 0)
                        {
                            float snappedDelta = Mathf.Sign(_tunerMoveRemainder) * pixels * PixelWorldSize;
                            _heldItemMesh.Position += axis * snappedDelta;
                            _tunerMoveRemainder -= snappedDelta;
                        }
                    }
                }
                else if (_tunerMode == 2)
                    _heldItemMesh.RotationDegrees += axis * (amount * .75f);
                else if (_tunerMode == 3)
                {
                    Vector3 scale = _heldItemMesh.Scale;
                    float v = Mathf.Max(.01f, scale[_tunerAxis] + amount / 100f);
                    scale[_tunerAxis] = v;
                    _heldItemMesh.Scale = scale;
                }
                _tunerTransforms[_heldVisualItemId] = _heldItemMesh.Transform;
            }
            GetViewport().SetInputAsHandled();
            return true;
        }
        return false;
    }

    private void UpdateModelTuner()
    {
        if (_tunerMode == 0) return;
        if (GameModeManager.Instance?.IsCreate != true || _inventoryOpen || _chatOpen || _creativeMenuOpen ||
            _heldItemMesh == null || !GodotObject.IsInstanceValid(_heldItemMesh))
        { CloseModelTuner(false); return; }
        var cam = GetViewport().GetCamera3D();
        if (cam == null || _tunerOverlay == null) return;
        Vector3 origin = _heldItemMesh.GlobalPosition;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        Vector2 projected = cam.UnprojectPosition(origin);
        const float margin = 105f;
        bool outside = cam.IsPositionBehind(origin) ||
            projected.X < margin || projected.X > viewport.X - margin ||
            projected.Y < margin || projected.Y > viewport.Y - margin;

        // Keep the gizmo reachable when first-person gun mesh origin sits
        // outside the camera frame. Drag direction is frozen separately.
        _tunerOverlay.Visible = true;
        _tunerOverlay.Center = outside
            ? new Vector2(viewport.X * 0.5f, viewport.Y * 0.55f)
            : projected;

        var basis = _heldItemMesh.GetParent<Node3D>().GlobalBasis.Orthonormalized();
        Vector3[] axes = { Vector3.Right, Vector3.Up, Vector3.Back };
        Vector2[] fallbacks =
        {
            Vector2.Right,
            Vector2.Down,
            new Vector2(-0.72f, -0.72f).Normalized()
        };
        for (int i = 0; i < 3; i++)
        {
            Vector2 dir = outside
                ? fallbacks[i]
                : cam.UnprojectPosition(origin + basis * axes[i] * 0.2f) - projected;
            if (dir.Length() < 4f) dir = fallbacks[i];
            _tunerOverlay.Ends[i] = _tunerOverlay.Center + dir.Normalized() * 78f;
        }
        _tunerOverlay.QueueRedraw();
    }

    private void CloseModelTuner(bool copy)
    {
        if (_tunerMode == 0 && (_tunerOverlay == null || !_tunerOverlay.Visible)) return;
        _tunerMode = 0;
        _tunerAxis = -1;
        if (_tunerOverlay != null) { _tunerOverlay.Mode = 0; _tunerOverlay.Visible = false; }
        if (_tunerWasCaptured) Input.MouseMode = Input.MouseModeEnum.Captured;
        if (_heldItemMesh != null && GodotObject.IsInstanceValid(_heldItemMesh))
        {
            _tunerTransforms[_heldVisualItemId] = _heldItemMesh.Transform;
            if (_heldVisualItemId == "pistol" || _heldVisualItemId == "smg")
                _gunRestTransform = _heldItemMesh.Transform;
        }
        if (copy && _heldItemMesh != null && GodotObject.IsInstanceValid(_heldItemMesh))
        {
            var p = _heldItemMesh.Position;
            var r = _heldItemMesh.RotationDegrees;
            var s = _heldItemMesh.Scale;
            string v(Vector3 a) => System.FormattableString.Invariant($"new Vector3({a.X:0.####}f, {a.Y:0.####}f, {a.Z:0.####}f)");
            string report = $"Item: {_heldVisualItemId}\nPosition: {v(p)}\nRotationDegrees: {v(r)}\nScale: {v(s)}";
            DisplayServer.ClipboardSet(report);
            GD.Print(report);
            ShowFeedback("Model transform copied to clipboard.");
        }
    }
}
