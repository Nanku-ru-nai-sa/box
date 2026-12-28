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
    private float _damageBounceTimer = 0f;
    private float _damageRollDirection = 1f;
    private float _gunRecoilPitch;
    private float _gunRecoilRoll;
    private float _gunRecoilTimer;
    private float _gunRecoilDuration;
    private Vector3 _cameraViewPosition = Vector3.Zero;
    private Vector3 _cameraViewRotation = Vector3.Zero;
    private const float DamageBounceDuration = 0.18f;
    private const float DamageBounceHeight = 0.035f;
    private const float DamageRollAmount = 0.045f;
    private const float WallRunCameraRoll = 0.24f; // ~13.8 degrees, Titanfall-style lean

    public void SetWallRunTilt(bool attached, float wallSide)
    {
        // Invert the previous roll direction: the old sign made the
        // horizon lean away from the wall from the player's viewpoint.
        _wallRunRollTarget = attached
            ? Mathf.Sign(wallSide) * WallRunCameraRoll
            : 0f;
    }

    public void SetCameraViewTransform(Vector3 position, Vector3 rotation)
    {
        _cameraViewPosition = position;
        _cameraViewRotation = rotation;

        if (_camera != null && IsInstanceValid(_camera))
        {
            _camera.Position = _cameraViewPosition;
            _camera.Rotation = _cameraViewRotation;
        }
    }

    public void PlayGunRecoil(float pitchRadians, float rollRadians = 0f)
    {
        // Each shot replaces the previous camera kick instead of stacking it.
        _gunRecoilPitch = pitchRadians;
        _gunRecoilRoll = rollRadians;
        _gunRecoilTimer = 0f;
        _gunRecoilDuration = 0.13f;
    }

    public void PlayDamageBounce()
    {
        _damageBounceTimer = DamageBounceDuration;
        _damageRollDirection *= -1f;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        float blend = Mathf.Clamp(dt * 9f, 0f, 1f);
        _wallRunRoll = Mathf.Lerp(_wallRunRoll, _wallRunRollTarget, blend);
        if (_damageBounceTimer > 0f)
            _damageBounceTimer = Mathf.Max(0f, _damageBounceTimer - dt);

        float progress = 1f - (_damageBounceTimer / DamageBounceDuration);
        float bounce = _damageBounceTimer > 0f
            ? Mathf.Sin(progress * Mathf.Pi) * DamageBounceHeight
            : 0f;
        float damageRoll = _damageBounceTimer > 0f
            ? Mathf.Sin(progress * Mathf.Pi) * DamageRollAmount * _damageRollDirection
            : 0f;

        float recoilBlend = 0f;
        if (_gunRecoilDuration > 0f && _gunRecoilTimer < _gunRecoilDuration)
        {
            _gunRecoilTimer = Mathf.Min(_gunRecoilDuration, _gunRecoilTimer + dt);
            float recoilProgress = Mathf.Clamp(_gunRecoilTimer / _gunRecoilDuration, 0f, 1f);
            recoilBlend = 1f - recoilProgress;
            recoilBlend *= recoilBlend;
        }
        else
        {
            _gunRecoilPitch = 0f;
            _gunRecoilRoll = 0f;
        }

        Rotation = new Vector3(
            _pitch + _gunRecoilPitch * recoilBlend,
            0f,
            _wallRunRoll + _gunRecoilRoll * recoilBlend);

        if (_camera != null && IsInstanceValid(_camera))
        {
            _camera.Position = _cameraViewPosition + Vector3.Up * bounce;
            _camera.Rotation = _cameraViewRotation + new Vector3(0f, 0f, damageRoll);
        }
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
        _cameraViewPosition = Vector3.Zero;
        _cameraViewRotation = Vector3.Zero;
        _camera.Position = _cameraViewPosition;
        _camera.Rotation = _cameraViewRotation;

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

            float requestedPitch = Mathf.Clamp(
                _pitch - mouseMotion.Relative.Y * sens,
                MinPitch,
                MaxPitch);

            // Stop the head from turning down through a nearby block. The
            // small sphere follows the front of the head along the requested
            // look direction; upward movement remains unrestricted.
            if (requestedPitch < _pitch && !HasHeadClearance(requestedPitch))
                requestedPitch = _pitch;

            _pitch = requestedPitch;
            Rotation = new Vector3(_pitch, 0, _wallRunRoll);
        }
    }

    private bool HasHeadClearance(float pitch)
    {
        World3D world = GetWorld3D();
        if (world == null)
            return true;

        PhysicsDirectSpaceState3D space = world.DirectSpaceState;
        if (space == null)
            return true;

        Vector3 lookDirection = new(
            0f,
            -Mathf.Sin(pitch),
            -Mathf.Cos(pitch));

        var probe = new SphereShape3D { Radius = 0.14f };
        var exclude = new Godot.Collections.Array<Rid>();
        if (GetParent() is CollisionObject3D parentBody)
            exclude.Add(parentBody.GetRid());

        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = probe,
            Transform = new Transform3D(
                Basis.Identity,
                GlobalPosition + lookDirection * 0.20f),
            CollisionMask = 1,
            CollideWithBodies = true,
            CollideWithAreas = false,
            Exclude = exclude,
            Margin = 0f
        };

        return space.IntersectShape(query, 8).Count == 0;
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