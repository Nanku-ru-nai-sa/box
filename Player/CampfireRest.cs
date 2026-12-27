using Godot;
using System;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _campfirePromptLayer;
    private BitmapFontLabel _campfirePromptLabel;
    private bool _campfireRestHoldPending;
    private bool _campfireRestHoldCompleted;
    private float _campfireRestHoldTimer;
    private Vector3I _campfireRestHoldPosition;
    private bool _isRestingByCampfire;
    private Vector3I _restCampfirePosition;
    private float _campfireRestPoseBlend;

    private const float CampfireRestHoldSeconds = 0.8f;
    private const float CampfireInteractionRange = 3.0f;

    private void BuildCampfirePromptUi()
    {
        if (_campfirePromptLayer != null)
            return;

        _campfirePromptLayer = new CanvasLayer { Name = "CampfirePromptLayer", Layer = 45 };
        AddChild(_campfirePromptLayer);

        _campfirePromptLabel = new BitmapFontLabel
        {
            Name = "CampfirePrompt",
            Text = "E to Rest by the fire",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _campfirePromptLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        // Keep action prompts aligned with the other centre-bottom interaction hints.
        _campfirePromptLabel.Position = new Vector2(-250f, -158f);
        _campfirePromptLabel.Size = new Vector2(500f, 34f);
        _campfirePromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _campfirePromptLayer.AddChild(_campfirePromptLabel);
    }

    private bool TryGetAimedLitCampfire(out Vector3I campfirePosition)
    {
        campfirePosition = Vector3I.Zero;
        if (!IsOnFloor() || _isFlying || IsMounted || _isWallRunning || _isInWater ||
            _rayCast == null || !_rayCast.IsColliding())
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager manager = ChunkManager.Instance;
        if (chunk == null || manager == null)
            return false;

        Vector3 inside = _rayCast.GetCollisionPoint() -
                         _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            chunk.ChunkPosition.X * Chunk.SIZE + Mathf.FloorToInt(local.X),
            chunk.ChunkPosition.Y * Chunk.HEIGHT + Mathf.FloorToInt(local.Y),
            chunk.ChunkPosition.Z * Chunk.SIZE + Mathf.FloorToInt(local.Z));

        BlockState state = manager.GetBlockAtWorld(cell);
        if (!CampfireUtils.IsLit(state))
            return false;

        Vector3 center = new(cell.X + 0.5f, cell.Y + 0.5f, cell.Z + 0.5f);
        if (GlobalPosition.DistanceTo(center) > CampfireInteractionRange)
            return false;

        campfirePosition = cell;
        return true;
    }

    private bool TryBeginCampfireRestHold()
    {
        if (_isRestingByCampfire || _inventoryOpen || _containerOpen ||
            _creativeMenuOpen || _chatOpen || _pauseMenu?.IsOpen == true)
            return false;

        if (!TryGetAimedLitCampfire(out Vector3I position))
            return false;

        _campfireRestHoldPending = true;
        _campfireRestHoldCompleted = false;
        _campfireRestHoldTimer = 0f;
        _campfireRestHoldPosition = position;
        return true;
    }

    private void UpdateCampfireInteraction(float delta)
    {
        if (_stats == null || _stats.IsDead)
        {
            if (_campfirePromptLabel != null)
                _campfirePromptLabel.Visible = false;
            _campfireRestHoldPending = false;
            return;
        }

        if (_campfireRestHoldPending &&
            (_inventoryOpen || _containerOpen || _creativeMenuOpen || _chatOpen ||
             _pauseMenu?.IsOpen == true))
        {
            _campfireRestHoldPending = false;
            return;
        }

        bool hasCampfire = TryGetAimedLitCampfire(out Vector3I aimedPosition);
        if (_campfirePromptLabel != null)
        {
            _campfirePromptLabel.FontColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
            _campfirePromptLabel.Visible = hasCampfire && !_isRestingByCampfire &&
                !_inventoryOpen && !_containerOpen && !_creativeMenuOpen && !_chatOpen &&
                _pauseMenu?.IsOpen != true;
        }

        if (!_campfireRestHoldPending || _campfireRestHoldCompleted)
            return;

        if (!hasCampfire || aimedPosition != _campfireRestHoldPosition ||
            !Input.IsKeyPressed(Key.E))
        {
            _campfireRestHoldPending = false;
            return;
        }

        Vector2 moveInput = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (moveInput.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Input.IsActionPressed("crouch"))
        {
            _campfireRestHoldPending = false;
            return;
        }

        _campfireRestHoldTimer += delta;
        if (_campfireRestHoldTimer >= CampfireRestHoldSeconds)
        {
            _isRestingByCampfire = true;
            _restCampfirePosition = aimedPosition;
            _campfireRestHoldCompleted = true;
            Velocity = Vector3.Zero;
            if (ChunkManager.Instance?.SaveCampfireRespawn(aimedPosition) == true)
                ShowFeedback("Respawn Set");
            else
                ShowFeedback("Could not set respawn");
        }
    }

    private bool HandleCampfireRestMovement()
    {
        if (!_isRestingByCampfire)
            return false;

        Vector2 moveInput = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        bool wantsToMove = moveInput.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Input.IsActionPressed("sprint") ||
            Input.IsActionPressed("crouch") ||
            Input.IsActionJustPressed("slide") ||
            Input.IsActionJustPressed("toggle_sneak") ||
            Velocity.LengthSquared() > 0.05f ||
            _damageKnockbackVelocity.LengthSquared() > 0.01f;

        if (wantsToMove)
        {
            _isRestingByCampfire = false;
            _restCampfirePosition = Vector3I.Zero;
            _campfireRestPoseBlend = Mathf.Max(_campfireRestPoseBlend, 0.98f);
            return false;
        }

        Velocity = Vector3.Zero;
        MoveAndSlide();
        return true;
    }

    public void HealFromCampfire(float amount)
    {
        if (_stats != null && !_stats.IsDead && amount > 0f)
            _stats.Heal(amount);
    }

    private bool UpdateCampfireRestPose(float delta)
    {
        _campfireRestPoseBlend = Mathf.MoveToward(
            _campfireRestPoseBlend,
            _isRestingByCampfire ? 1f : 0f,
            delta * (_isRestingByCampfire ? 1.25f : 2.2f));

        float blend = _campfireRestPoseBlend;
        if (blend <= 0.001f)
            return false;

        // A weary, low seated pose: knees raised, shins folded forward,
        // shoulders slumped and forearms relaxed over the thighs.
        ApplyLimbRotation(_leftLegParts, 1.30f * blend, 0f, -0.13f * blend);
        ApplyLimbRotation(_rightLegParts, 1.30f * blend, 0f, 0.13f * blend);
        ApplyLimbRotation(_leftLowerLegParts, -1.48f * blend, 0f, -0.04f * blend);
        ApplyLimbRotation(_rightLowerLegParts, -1.48f * blend, 0f, 0.04f * blend);
        ApplyLimbRotation(_leftArmParts, 0.48f * blend, 0f, -0.07f * blend);
        ApplyLimbRotation(_rightArmParts, 0.48f * blend, 0f, 0.07f * blend);
        ApplyLimbRotation(_leftForearmParts, 0.68f * blend, 0f, -0.015f * blend);
        ApplyLimbRotation(_rightForearmParts, 0.68f * blend, 0f, 0.015f * blend);
        UpdateLocomotionBodyPose(-0.22f * blend, -0.16f * blend, 0f, delta);

        // Keep ownership of the pose while it blends back to standing, but
        // let the actual player movement resume as soon as they choose to rise.
        return blend > 0.001f;
    }
}
