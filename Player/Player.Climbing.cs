using Godot;

/// <summary>
/// Breath-of-the-Wild-inspired free climbing.
/// Press E while airborne and facing a solid, mostly vertical surface to grab it.
/// Placed ladders are climbed by moving into them and do not use stamina.
/// </summary>
public partial class Player
{
    private bool _isClimbing = false;
    private bool _isOnLadder = false;
    private Vector3 _climbWallNormal = Vector3.Zero;
    private CanvasLayer _climbPromptLayer;
    private BitmapFontLabel _climbPromptLabel;

    private const float ClimbGrabDistance = 1.05f;
    private const float ClimbSpeed = 2.15f;
    private const float ClimbStaminaDrain = 2.0f;
    private const float ClimbSidewaysStaminaDrain = 1.5f;
    private const float ClimbFallSpeed = 1.8f;

    private bool TryStartClimbing()
    {
        if (_isFlying || IsMounted || _isInWater || _stats == null ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen || _chatOpen ||
            _pauseMenu?.IsOpen == true || _stats.IsDead)
            return false;

        if (!TryGetClimbSurface(out Vector3 normal, out bool onLadder))
            return false;

        // Free climbing is stamina-based and E-triggered while airborne.
        // Ladders can be mounted from the ground and never consume stamina.
        if (!onLadder && (IsOnFloor() || _stats.Stamina <= 0.001f))
            return false;

        _isClimbing = true;
        _isOnLadder = onLadder;
        _climbWallNormal = normal;
        _stats.SetStaminaActivity(!onLadder);

        // Face the surface so left/right movement follows its plane.
        LookAt(GlobalPosition - normal, Vector3.Up);
        Velocity = Vector3.Zero;
        return true;
    }

    private bool TryGetClimbSurface(
        out Vector3 wallNormal,
        out bool isLadder,
        Vector3 preferredDirection = default)
    {
        wallNormal = Vector3.Zero;
        isLadder = false;

        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return false;

        Vector3 forward = -GlobalTransform.Basis.Z;
        forward.Y = 0f;
        if (forward.LengthSquared() < 0.0001f)
            return false;
        forward = forward.Normalized();

        // When the player moves sideways, probe around the leading shoulder
        // as well as straight ahead. This lets the grab transfer to the next
        // face of a block instead of treating every corner as a drop-off.
        var directions = new System.Collections.Generic.List<Vector3>();
        if (preferredDirection.LengthSquared() > 0.01f)
        {
            preferredDirection.Y = 0f;
            preferredDirection = preferredDirection.Normalized();
            directions.Add((forward + preferredDirection * 1.35f).Normalized());
            directions.Add(preferredDirection);
            directions.Add(forward);
        }
        else
        {
            directions.Add(forward);
        }

        float[] probeHeights = { 0.15f, 0.65f, 1.05f };
        foreach (Vector3 probeDirection in directions)
        {
            foreach (float height in probeHeights)
            {
                Vector3 from = GlobalPosition + Vector3.Up * height;
                Vector3 to = from + probeDirection * ClimbGrabDistance;

                var query = PhysicsRayQueryParameters3D.Create(
                    from, to, CollisionMask);
                query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };

                Godot.Collections.Dictionary hit = space.IntersectRay(query);
                if (hit.Count == 0)
                    continue;

                Vector3 normal = hit["normal"].AsVector3();
                if (Mathf.Abs(normal.Y) > 0.55f)
                    continue;

                wallNormal = normal.Normalized();
                Vector3 hitPosition = hit["position"].AsVector3();
                Vector3 insideBlock = hitPosition - wallNormal * 0.01f;
                Vector3I blockPosition = new(
                    Mathf.FloorToInt(insideBlock.X),
                    Mathf.FloorToInt(insideBlock.Y),
                    Mathf.FloorToInt(insideBlock.Z));
                isLadder = ChunkManager.Instance?.GetBlockAtWorld(blockPosition).BlockId == "ladder";
                return true;
            }
        }

        return false;
    }

    // A mantle is available when the wall continues at hand/waist height
    // but ends above the player's head, with a walkable block top just beyond it.
    private bool TryMantleOverClimb()
    {
        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null || _playerCylinder == null || _playerCollision == null)
            return false;

        Vector3 forward = -_climbWallNormal;
        forward.Y = 0f;
        if (forward.LengthSquared() < 0.0001f)
            return false;
        forward = forward.Normalized();

        Vector3 lowFrom = GlobalPosition + Vector3.Up * 0.25f;
        var lowQuery = PhysicsRayQueryParameters3D.Create(
            lowFrom, lowFrom + forward * 0.9f, CollisionMask);
        lowQuery.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
        if (space.IntersectRay(lowQuery).Count == 0)
            return false;

        Vector3 targetXZ = GlobalPosition + forward * 0.85f;
        Vector3 downFrom = targetXZ + Vector3.Up * 2.25f;
        Vector3 downTo = targetXZ - Vector3.Up * 0.45f;
        var topQuery = PhysicsRayQueryParameters3D.Create(
            downFrom, downTo, CollisionMask);
        topQuery.Exclude = new Godot.Collections.Array<Rid> { GetRid() };

        Godot.Collections.Dictionary topHit = space.IntersectRay(topQuery);
        if (topHit.Count == 0)
            return false;

        Vector3 topNormal = topHit["normal"].AsVector3();
        if (topNormal.Y < 0.65f)
            return false;

        float topY = topHit["position"].AsVector3().Y;
        float feetY = GlobalPosition.Y + _playerCollision.Position.Y -
                      _standingCapsuleHeight * 0.5f;
        float rise = topY - feetY;
        if (rise < -0.1f || rise > 1.45f)
            return false;

        float targetBodyY = topY + _standingCapsuleHeight * 0.5f + 0.04f -
                            _playerCollision.Position.Y;
        Vector3 targetBodyPosition = new Vector3(
            targetXZ.X, targetBodyY, targetXZ.Z);

        // Check the full standing cylinder at the landing point before moving.
        Transform3D targetShapeTransform = _playerCollision.GlobalTransform;
        targetShapeTransform.Origin += targetBodyPosition - GlobalPosition;

        var mantleCapsule = new CylinderShape3D
        {
            Radius = _playerCylinder.Radius,
            Height = _standingCapsuleHeight
        };
        var clearance = new PhysicsShapeQueryParameters3D
        {
            Shape = mantleCapsule,
            Transform = targetShapeTransform,
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
            Margin = 0.02f
        };

        if (space.IntersectShape(clearance, 8).Count > 0)
            return false;

        GlobalPosition = targetBodyPosition;
        Velocity = Vector3.Zero;
        _isClimbing = false;
        _isOnLadder = false;
        _stats?.SetStaminaActivity(false);
        MoveAndSlide();
        return true;
    }


    private void UpdateClimbPrompt()
    {
        if (_climbPromptLayer == null)
        {
            _climbPromptLayer = new CanvasLayer
            {
                Name = "ClimbPromptLayer",
                Layer = 46
            };
            AddChild(_climbPromptLayer);
            _climbPromptLabel = new BitmapFontLabel
            {
                Name = "ClimbPrompt",
                Text = "Press E to climb!",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Visible = false
            };
            _climbPromptLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            _climbPromptLabel.Position = new Vector2(-150f, -158f);
            _climbPromptLabel.Size = new Vector2(300f, 34f);
            _climbPromptLabel.AddThemeFontSizeOverride("font_size", 18);
            _climbPromptLayer.AddChild(_climbPromptLabel);
        }

        bool blockedByUi = _inventoryOpen || _containerOpen || _creativeMenuOpen ||
                           _chatOpen || _pauseMenu?.IsOpen == true || _stats?.IsDead == true;
        bool canPrompt = !blockedByUi && !_isClimbing && !IsOnFloor() &&
                         !_isFlying && !IsMounted && !_isInWater &&
                         TryGetClimbSurface(out _, out bool onLadder) && !onLadder;
        _climbPromptLabel.Visible = canPrompt;
    }

    private void HandleClimbing(float delta)
    {
        // Jump kicks away from the wall; crouch deliberately lets go.
        if (Input.IsActionJustPressed("jump"))
        {
            ReleaseClimb(true);
            return;
        }

        if (Input.IsActionJustPressed("crouch"))
        {
            ReleaseClimb(false);
            return;
        }

        Vector2 input = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        Vector3 preferredSide = GlobalTransform.Basis.X * Mathf.Sign(input.X);
        if (Mathf.Abs(input.X) < 0.05f)
            preferredSide = Vector3.Zero;

        // Try to pull up as soon as the player reaches a block's top edge.
        if (input.Y < -0.1f && TryMantleOverClimb())
            return;

        if (!TryGetClimbSurface(out Vector3 currentNormal, out bool currentIsLadder, preferredSide))
        {
            // If the player was moving upward and reached the top edge,
            // give a small outward/upward boost to help them get over it.
            Vector2 edgeInput = input;

            _isClimbing = false;
            _isOnLadder = false;
            _stats?.SetStaminaActivity(false);
            if (-edgeInput.Y > 0.1f)
            {
                Velocity = -_climbWallNormal * 2.0f + Vector3.Up * 2.3f;
            }
            else
            {
                Velocity = Vector3.Down * ClimbFallSpeed;
            }

            MoveAndSlide();
            return;
        }

        _climbWallNormal = currentNormal;
        _isOnLadder = currentIsLadder;
        _stats?.SetStaminaActivity(!_isOnLadder);
        LookAt(GlobalPosition - _climbWallNormal, Vector3.Up);

        float vertical = -input.Y;

        // Project world-up onto the wall so movement follows sloped rock
        // faces instead of pushing the player away from the surface.
        Vector3 climbUp =
            Vector3.Up - _climbWallNormal * Vector3.Up.Dot(_climbWallNormal);
        if (climbUp.LengthSquared() > 0.0001f)
            climbUp = climbUp.Normalized();

        Vector3 wallRight = climbUp.Cross(_climbWallNormal);
        if (wallRight.LengthSquared() > 0.0001f)
            wallRight = wallRight.Normalized();

        Vector3 climbDirection =
            climbUp * vertical + wallRight * input.X;

        if (climbDirection.LengthSquared() > 1f)
            climbDirection = climbDirection.Normalized();

        if (climbDirection.LengthSquared() > 0.001f && !_isOnLadder)
        {
            float drainRate = Mathf.Abs(input.X) > 0.05f &&
                              Mathf.Abs(vertical) < 0.05f
                ? ClimbSidewaysStaminaDrain
                : ClimbStaminaDrain;

            if (_stats == null ||
                !_stats.DrainStamina(drainRate * delta))
            {
                _isClimbing = false;
                _isOnLadder = false;
                _stats?.SetStaminaActivity(false);
                Velocity = Vector3.Down * ClimbFallSpeed;
                MoveAndSlide();
                return;
            }
        }

        Velocity = climbDirection * ClimbSpeed;
        MoveAndSlide();
    }

    private void ReleaseClimb(bool jumpAway)
    {
        _isClimbing = false;
        _isOnLadder = false;
        _stats?.SetStaminaActivity(false);

        if (jumpAway)
        {
            Velocity =
                _climbWallNormal * 2.0f +
                Vector3.Up * (JumpVelocity * 0.78f);
        }
        else
        {
            Velocity = Vector3.Down * ClimbFallSpeed;
        }

        MoveAndSlide();
    }
}
