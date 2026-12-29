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
    private HBoxContainer _climbPromptRow;
    private BitmapFontLabel _climbPromptLabel;
    private BitmapFontLabel _climbKeyLabel;
    private BitmapFontLabel _climbActionLabel;

    private const float ClimbGrabDistance = 1.05f;
    private const float ClimbSpeed = 2.15f;
    // Java-style ladder ascent/descent speed; ladder movement is stamina-free.
    private const float LadderClimbSpeed = 2.35f;
    private const float ClimbStaminaDrain = 2.0f;
    private const float ClimbSidewaysStaminaDrain = 1.5f;
    private const float ClimbFallSpeed = 1.8f;

    private bool TryStartClimbing()
    {
        if (_isFlying || IsMounted || _isInWater || _stats == null ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen || _chatOpen ||
            _pauseMenu?.IsOpen == true || _stats.IsDead)
            return false;

        if (TryGetLadderContact(out _))
            return false;

        if (!TryGetClimbSurface(out Vector3 normal, out _))
            return false;

        // Free climbing remains stamina-based and E-triggered while airborne.
        if (IsOnFloor() || _stats.Stamina <= 0.001f)
            return false;

        _isClimbing = true;
        _isOnLadder = false;
        _climbWallNormal = normal;
        _stats.SetStaminaActivity(true);

        // Keep the current facing so mouse-look remains independent while climbing.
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

                // This ray check is exclusively for free climbing.
                // Ignore the ladder's selectable (non-solid) target volume;
                // real ladder contact is detected from the player's body overlap.
                Vector3 hitPosition = hit["position"].AsVector3();
                Vector3 insideBlock = hitPosition - normal.Normalized() * 0.01f;
                Vector3I hitBlock = new(
                    Mathf.FloorToInt(insideBlock.X),
                    Mathf.FloorToInt(insideBlock.Y),
                    Mathf.FloorToInt(insideBlock.Z));
                if (IsLadderBlockId(ChunkManager.Instance?.GetBlockAtWorld(hitBlock).BlockId))
                    continue;

                wallNormal = normal.Normalized();
                isLadder = false;
                return true;
            }
        }

        return false;
    }

    private static Vector3 GetLadderFacingNormal(byte rotation)
    {
        // The panel is physically at the +Z edge of its block. That edge
        // mounts against the supporting wall, so the player approaches from
        // the opposite (-Z) side. Keep this as the player-facing normal.
        // 0 = -Z, 1 = +X, 2 = +Z, 3 = -X.
        return (rotation % 4) switch
        {
            0 => new Vector3(0f, 0f, -1f),
            1 => new Vector3(1f, 0f, 0f),
            2 => new Vector3(0f, 0f, 1f),
            _ => new Vector3(-1f, 0f, 0f)
        };
    }

    // A ladder is active while the player's horizontal capsule overlaps its
    // block cell and the lower half of the body intersects that vertical cell.
    // Detect physical contact with the thin ladder panel, not merely overlap
    // with the voxel that contains it. The player must be on the exposed side.
    private bool TryGetLadderContact(out Vector3 ladderNormal)
    {
        ladderNormal = Vector3.Zero;
        ChunkManager chunks = ChunkManager.Instance;
        if (chunks == null) return false;

        Vector3 bodyCenter = _playerCollision != null
            ? _playerCollision.GlobalPosition : GlobalPosition;
        float radius = Mathf.Max(0.05f, _standingCylinderRadius);
        float feetY = bodyCenter.Y - _standingCapsuleHeight * 0.5f;
        float headY = bodyCenter.Y + _standingCapsuleHeight * 0.5f;

        int minX = Mathf.FloorToInt(bodyCenter.X - radius - 0.05f);
        int maxX = Mathf.FloorToInt(bodyCenter.X + radius + 0.05f);
        int minZ = Mathf.FloorToInt(bodyCenter.Z - radius - 0.05f);
        int maxZ = Mathf.FloorToInt(bodyCenter.Z + radius + 0.05f);
        int minY = Mathf.FloorToInt(feetY);
        int maxY = Mathf.FloorToInt(headY);
        float bestGap = float.MaxValue;

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            BlockState candidate = chunks.GetBlockAtWorld(new Vector3I(x, y, z));
            if (!IsLadderBlockId(candidate.BlockId)) continue;

            float verticalOverlap = Mathf.Min(headY, y + 1f) - Mathf.Max(feetY, y);
            if (verticalOverlap <= 0.015f) continue;

            Vector3 normal = GetLadderFacingNormal(candidate.Rotation);
            // The rendered panel sits on the block face opposite the
            // player-facing normal. Measure from that actual face, not from
            // the voxel center (which incorrectly rejected the approach side).
            Vector3 panelCenter =
                new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - normal * 0.5f;
            Vector3 offset = bodyCenter - panelCenter;

            // Contact is valid from either side of the actual thin panel.
            // The panel's plane and 16px footprint still define the ladder;
            // we do not assume which compass-facing side the player approaches.
            float gap = Mathf.Abs(offset.Dot(normal));
            // Also allow the player to be inside the ladder's own voxel.
            // The visible panel is at the edge of that voxel, so a player
            // standing near its center can be up to half a block from it
            // while still occupying the ladder block and intentionally
            // pressing into the ladder to climb.
            if (gap > radius + 0.5f + 0.035f) continue;

            Vector3 right = new(-normal.Z, 0f, normal.X);
            if (Mathf.Abs(offset.Dot(right)) > 0.5f + radius) continue;

            if (gap < bestGap)
            {
                bestGap = gap;
                ladderNormal = normal;
            }
        }

        return bestGap < float.MaxValue;
    }

    private void StartLadderClimbing(Vector3 ladderNormal)
    {
        _isClimbing = true;
        _isOnLadder = true;
        _climbWallNormal = ladderNormal;
        _stats?.SetStaminaActivity(false);
        // Keep the player's facing and camera unchanged while mounting.
        Velocity = Vector3.Zero;
    }

    private void HandleLadderClimbing(float delta)
    {
        if (!TryGetLadderContact(out Vector3 currentNormal))
        {
            _isClimbing = false;
            _isOnLadder = false;
            _stats?.SetStaminaActivity(false);
            return;
        }

        _climbWallNormal = currentNormal;
        _stats?.SetStaminaActivity(false);
        // Keep mouse-look and player facing completely independent of ladders.

        Vector2 input = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        Vector3 moveDirection = Transform.Basis *
            new Vector3(input.X, 0f, input.Y);
        moveDirection.Y = 0f;
        if (moveDirection.LengthSquared() > 0.0001f)
            moveDirection = moveDirection.Normalized();

        bool walkingBackward = input.Y > 0.05f;
        bool slideOff = Input.IsActionJustPressed("slide");

        // S/backward or slide releases the ladder regardless of its rotation.
        // Normal movement resumes in the same physics frame.
        if (walkingBackward || slideOff)
        {
            bool jumpOff = Input.IsActionJustPressed("jump");
            _isClimbing = false;
            _isOnLadder = false;
            _stats?.SetStaminaActivity(false);
            Velocity = new Vector3(
                Velocity.X,
                jumpOff ? JumpVelocity : Mathf.Min(Velocity.Y, 0f),
                Velocity.Z);
            return;
        }

        // W/forward or Space climbs. Neither input depends on the ladder's
        // compass-facing direction.
        bool moveUp = Input.IsActionPressed("jump") || input.Y < -0.05f;
        bool moveDown = Input.IsActionPressed("crouch");

        // No input means hold position on the ladder. Only Jump or pressing
        // forward into the supporting wall climbs upward.
        float webSpeedMultiplier = _touchingWeb ? 0.5f : 1f;
        float verticalSpeed = (moveUp && !moveDown
            ? LadderClimbSpeed
            : moveDown && !moveUp
                ? -LadderClimbSpeed
                : 0f) * webSpeedMultiplier;

        // Sideways movement follows the ladder wall without rotating the view.
        Vector3 lateral = moveDirection -
            currentNormal * moveDirection.Dot(currentNormal);
        lateral *= 2.0f * webSpeedMultiplier;

        Velocity = new Vector3(lateral.X, verticalSpeed, lateral.Z);
        MoveAndSlide();

        if (!TryGetLadderContact(out _))
        {
            _isClimbing = false;
            _isOnLadder = false;
            _stats?.SetStaminaActivity(false);
        }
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
            _climbPromptRow = new HBoxContainer
            {
                Name = "ClimbPromptRow",
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Visible = false
            };
            _climbPromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            _climbPromptRow.Position = new Vector2(-200f, -158f);
            _climbPromptRow.Size = new Vector2(400f, 34f);
            _climbPromptRow.AddThemeConstantOverride("separation", 7);
            _climbPromptLayer.AddChild(_climbPromptRow);

            _climbPromptLabel = new BitmapFontLabel
            {
                Name = "ClimbPrompt",
                Text = "Hold",
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _climbPromptLabel.AddThemeFontSizeOverride("font_size", 18);
            _climbPromptRow.AddChild(_climbPromptLabel);

            _climbKeyLabel = new BitmapFontLabel
            {
                Name = "ClimbPromptKey",
                Text = "E",
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _climbKeyLabel.AddThemeFontSizeOverride("font_size", 18);
            _climbPromptRow.AddChild(_climbKeyLabel);

            _climbActionLabel = new BitmapFontLabel
            {
                Name = "ClimbPromptAction",
                Text = "to climb",
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _climbActionLabel.AddThemeFontSizeOverride("font_size", 18);
            _climbPromptRow.AddChild(_climbActionLabel);
        }

        bool blockedByUi = _inventoryOpen || _containerOpen || _creativeMenuOpen ||
                           _chatOpen || _pauseMenu?.IsOpen == true || _stats?.IsDead == true;
        bool canPrompt = !blockedByUi && !_isClimbing && !IsOnFloor() &&
                         !_isFlying && !IsMounted && !_isInWater &&
                         !TryGetLadderContact(out _) &&
                         TryGetClimbSurface(out _, out _);
        Color hoverTextColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        _climbPromptLabel.Text = "Hold";
        _climbPromptLabel.FontColor = hoverTextColor;
        _climbKeyLabel.Text =
            KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
        _climbKeyLabel.FontColor = new Color(1f, 0.8f, 0.3f);
        _climbActionLabel.Text = "to climb";
        _climbActionLabel.FontColor = hoverTextColor;
        _climbPromptRow.Visible = canPrompt;
    }

    private void HandleClimbing(float delta)
    {
        // Ladder climbing has separate contact and movement rules from free climbing.
        if (_isOnLadder)
        {
            HandleLadderClimbing(delta);
            return;
        }

        // Jump kicks away from the free-climb wall; crouch deliberately lets go.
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
        // Do not force the player root to face the wall each physics frame;
        // PlayerCamera remains free to follow mouse-look while attached.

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

        Velocity = climbDirection * ClimbSpeed * (_touchingWeb ? 0.5f : 1f);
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
