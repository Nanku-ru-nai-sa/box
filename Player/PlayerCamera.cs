using Godot;

public partial class PlayerCamera : Node3D
{
    // These exports are fallbacks if SettingsManager isn't loaded yet
    [Export] public float MouseSensitivity { get; set; } = 0.002f;
    [Export] public float MinPitch { get; set; } = -1.5f;
    [Export] public float MaxPitch { get; set; } = 1.5f;

    private Camera3D _camera;
    private float _pitch = 0f;
    private float _wallRunRoll = 0f;
    private float _wallRunRollTarget = 0f;
    private float _firstPersonFovOffset = 0f;
    private const float WallRunCameraRoll = 0.24f; // ~13.8 degrees, Titanfall-style lean

    public void SetWallRunTilt(bool attached, float wallSide)
    {
        // Invert the previous roll direction: the old sign made the
        // horizon lean away from the wall from the player's viewpoint.
        _wallRunRollTarget = attached
            ? Mathf.Sign(wallSide) * WallRunCameraRoll
            : 0f;
    }

    public override void _Process(double delta)
    {
        float blend = Mathf.Clamp((float)delta * 9f, 0f, 1f);
        _wallRunRoll = Mathf.Lerp(_wallRunRoll, _wallRunRollTarget, blend);
        Vector3 rotation = Rotation;
        rotation.Z = _wallRunRoll;
        Rotation = rotation;
    }

    public override void _Ready()
    {
        _camera = GetNodeOrNull<Camera3D>("Camera3D");

        if (_camera == null)
        {
            _camera = new Camera3D();
            AddChild(_camera);
        }

        _camera.Current = true;
        _camera.Position = Vector3.Zero;

        // Apply the configured FOV, including the small first-person-only
        // view adjustment when the player selects first-person mode.
        RefreshFov();

        GD.Print("PlayerCamera ready.");
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseMotion mouseMotion
            && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            // Convert 0-100 slider value to a usable multiplier (0 = stopped, 100 = fast)
            float stored = SettingsManager.Instance?.MouseSensitivity ?? 50f;
            float sens = (stored / 100f) * 0.003f; // max 0.003 feels like a fast but sane ceiling

            GetParent<CharacterBody3D>()?.RotateY(
                -mouseMotion.Relative.X * sens);

            _pitch -= mouseMotion.Relative.Y * sens;
            _pitch = Mathf.Clamp(_pitch, MinPitch, MaxPitch);
            Rotation = new Vector3(_pitch, 0, _wallRunRoll);
        }
    }

    // Called by SettingsManager when FOV changes at runtime
    public void RefreshFov()
    {
        if (_camera != null)
        {
            float configuredFov = SettingsManager.Instance?.Fov ?? 75f;
            _camera.Fov = Mathf.Clamp(configuredFov + _firstPersonFovOffset, 50f, 110f);
        }
    }

    public void SetFirstPersonFovOffset(float offset)
    {
        _firstPersonFovOffset = offset;
        RefreshFov();
    }

public float GetPitch()
{
    return _pitch;
}

public void SetPitch(float pitch)
{
    _pitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
    Rotation = new Vector3(_pitch, 0, _wallRunRoll);
}

    public Camera3D GetCamera() => _camera;
    public Vector3 GetCameraForward() => -_camera.GlobalTransform.Basis.Z;
}