using Godot;
using System.Collections.Generic;

public partial class Player
{
    private int _tunerMode; // 0 off, 1 move, 2 rotate, 3 scale
    private int _tunerAxis = -1;
    private Vector2 _tunerLastMouse;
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
                "Model tuner: " + mode + " | Drag an axis | " + tunerKey + ": next / exit",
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
                if (b.Pressed && _tunerOverlay != null)
                {
                    float best = 15f;
                    for (int i = 0; i < 3; i++)
                    {
                        float d = Geometry2D.GetClosestPointToSegment(b.Position, _tunerOverlay.Center, _tunerOverlay.Ends[i]).DistanceTo(b.Position);
                        if (d < best) { best = d; _tunerAxis = i; }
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
                Vector2 dir = (_tunerOverlay.Ends[_tunerAxis] - _tunerOverlay.Center).Normalized();
                float amount = (motion.Position - _tunerLastMouse).Dot(dir);
                _tunerLastMouse = motion.Position;
                Vector3 axis = _tunerAxis == 0 ? Vector3.Right : _tunerAxis == 1 ? Vector3.Up : Vector3.Back;
                if (_tunerMode == 1)
                    _heldItemMesh.Position += axis * (amount / 100f);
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
        if (cam.IsPositionBehind(origin)) { _tunerOverlay.Visible = false; return; }
        _tunerOverlay.Visible = true;
        _tunerOverlay.Center = cam.UnprojectPosition(origin);
        var basis = _heldItemMesh.GetParent<Node3D>().GlobalBasis.Orthonormalized();
        Vector3[] axes = { Vector3.Right, Vector3.Up, Vector3.Back };
        for (int i = 0; i < 3; i++)
        {
            Vector2 dir = cam.UnprojectPosition(origin + basis * axes[i] * .2f) - _tunerOverlay.Center;
            if (dir.Length() < 3) dir = i == 2 ? new Vector2(-.5f, -.5f) : Vector2.Right;
            _tunerOverlay.Ends[i] = _tunerOverlay.Center + dir.Normalized() * 85;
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
