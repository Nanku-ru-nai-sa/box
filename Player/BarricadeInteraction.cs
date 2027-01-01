using Godot;
using System.Collections.Generic;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _barricadePromptLayer;
    private HBoxContainer _barricadePromptRow;
    private BitmapFontLabel _barricadePromptLabel;
    private BitmapFontLabel _barricadeKeyLabel;
    private BitmapFontLabel _barricadeActionLabel;
    private ProgressBar _barricadeProgressBar;
    private bool _barricadeHoldPending;
    private float _barricadeHoldTimer;
    private Vector3I _barricadeHoldPosition;

    // A short first hold starts construction; keeping E down automatically
    // completes another board every half-second.
    private const float BarricadeRepairHoldSeconds = 0.5f;
    private const float BarricadeInteractionRange = 3.5f;
    private const float BarricadeRaySampleStep = 0.04f;
    private const float BarricadeRayHitTolerance = 0.08f;
    private const int BarricadeRepairExperience = 1;

    private void BuildBarricadePromptUi()
    {
        if (_barricadePromptLayer != null)
            return;

        _barricadePromptLayer = new CanvasLayer
        {
            Name = "BarricadePromptLayer",
            Layer = 46
        };
        AddChild(_barricadePromptLayer);

        _barricadePromptRow = new HBoxContainer
        {
            Name = "BarricadePromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _barricadePromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _barricadePromptRow.Position = new Vector2(-260f, -158f);
        _barricadePromptRow.Size = new Vector2(520f, 34f);
        _barricadePromptRow.AddThemeConstantOverride("separation", 7);
        _barricadePromptLayer.AddChild(_barricadePromptRow);

        _barricadePromptLabel = new BitmapFontLabel
        {
            Name = "BarricadePrompt",
            Text = "Hold",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _barricadePromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _barricadePromptRow.AddChild(_barricadePromptLabel);

        _barricadeKeyLabel = new BitmapFontLabel
        {
            Name = "BarricadePromptKey",
            Text = "E",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _barricadeKeyLabel.AddThemeFontSizeOverride("font_size", 18);
        _barricadePromptRow.AddChild(_barricadeKeyLabel);

        _barricadeActionLabel = new BitmapFontLabel
        {
            Name = "BarricadePromptAction",
            Text = "to repair",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _barricadeActionLabel.AddThemeFontSizeOverride("font_size", 18);
        _barricadePromptRow.AddChild(_barricadeActionLabel);

        _barricadeProgressBar = new ProgressBar
        {
            Name = "BarricadeRepairProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _barricadeProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _barricadeProgressBar.Position = new Vector2(-75f, -123f);
        _barricadeProgressBar.Size = new Vector2(150f, 6f);
        _barricadeProgressBar.AddThemeStyleboxOverride(
            "background",
            new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.95f) });
        _barricadeProgressBar.AddThemeStyleboxOverride(
            "fill",
            new StyleBoxFlat { BgColor = new Color(0.58f, 0.78f, 0.34f, 1f) });
        _barricadePromptLayer.AddChild(_barricadeProgressBar);
    }

    private bool TryGetAimedBarricade(
        out Vector3I bottomPosition,
        out BlockState lower,
        out BlockState upper)
    {
        bottomPosition = Vector3I.Zero;
        lower = BlockState.Air;
        upper = BlockState.Air;

        ChunkManager cm = ChunkManager.Instance;
        if (cm == null || _rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return false;

        // Sample the camera ray by voxel cell instead of requiring a physics
        // hit on a board. This deliberately lets the player target a barricade
        // through its transparent cracks and missing planks.
        Vector3 rayOrigin = camera.GlobalPosition;
        Vector3 rayDirection = -camera.GlobalTransform.Basis.Z.Normalized();
        float rayLength = _rayCast.TargetPosition.Length();
        if (rayLength <= 0.01f || rayDirection.LengthSquared() <= 0.001f)
            return false;

        // If the real physics ray hits something behind a gap, that hit is a
        // useful occlusion limit. We can still select the barricade if it lies
        // before that point, but not a barricade hidden behind another wall.
        float blockingHitDistance = float.PositiveInfinity;
        if (_rayCast.IsColliding())
        {
            Vector3 hitOffset = _rayCast.GetCollisionPoint() - rayOrigin;
            blockingHitDistance = hitOffset.Dot(rayDirection);
            if (blockingHitDistance < 0f)
                blockingHitDistance = 0f;
        }

        for (float distance = BarricadeRaySampleStep;
             distance <= rayLength;
             distance += BarricadeRaySampleStep)
        {
            if (distance > blockingHitDistance + BarricadeRayHitTolerance)
                break;

            Vector3 sample = rayOrigin + rayDirection * distance;
            Vector3I cell = new(
                Mathf.FloorToInt(sample.X),
                Mathf.FloorToInt(sample.Y),
                Mathf.FloorToInt(sample.Z));

            BlockState hitBlock = cm.GetBlockAtWorld(cell);
            if (!BarricadeUtils.IsBarricade(hitBlock))
                continue;

            bottomPosition = BarricadeUtils.GetBottomPosition(cell, hitBlock);
            lower = cm.GetBlockAtWorld(bottomPosition);
            upper = cm.GetBlockAtWorld(bottomPosition + Vector3I.Up);

            if (!BarricadeUtils.IsBarricade(lower) ||
                !BarricadeUtils.IsBarricade(upper))
            {
                bottomPosition = Vector3I.Zero;
                lower = BlockState.Air;
                upper = BlockState.Air;
                continue;
            }

            Vector3 center = new(
                bottomPosition.X + 0.5f,
                bottomPosition.Y + 1f,
                bottomPosition.Z + 0.5f);

            if (GlobalPosition.DistanceTo(center) <= BarricadeInteractionRange)
                return true;

            bottomPosition = Vector3I.Zero;
            lower = BlockState.Air;
            upper = BlockState.Air;
            return false;
        }

        return false;
    }

    private bool HasValidBarricadePair(ChunkManager cm, Vector3I bottomPosition)
    {
        if (cm == null)
            return false;

        BlockState lower = cm.GetBlockAtWorld(bottomPosition);
        BlockState upper = cm.GetBlockAtWorld(bottomPosition + Vector3I.Up);
        return BarricadeUtils.IsBarricade(lower) &&
               BarricadeUtils.IsBarricade(upper);
    }

    private List<Vector3I> GetConnectedBarricades(
        ChunkManager cm,
        Vector3I startPosition)
    {
        var connected = new List<Vector3I>();
        if (!HasValidBarricadePair(cm, startPosition))
            return connected;

        var pending = new Queue<Vector3I>();
        var visited = new HashSet<Vector3I>();
        Vector3I[] horizontalDirections =
        {
            new Vector3I(1, 0, 0),
            new Vector3I(-1, 0, 0),
            new Vector3I(0, 0, 1),
            new Vector3I(0, 0, -1)
        };

        visited.Add(startPosition);
        pending.Enqueue(startPosition);

        while (pending.Count > 0)
        {
            Vector3I current = pending.Dequeue();
            connected.Add(current);

            // Check both vertical halves and one-block height offsets so
            // touching barricade segments join the same repair group.
            foreach (Vector3I direction in horizontalDirections)
            {
                for (int yOffset = -1; yOffset <= 1; yOffset++)
                {
                    Vector3I sampleCell = current + direction +
                        new Vector3I(0, yOffset, 0);
                    BlockState sample = cm.GetBlockAtWorld(sampleCell);
                    if (!BarricadeUtils.IsBarricade(sample))
                        continue;

                    Vector3I candidateBottom =
                        BarricadeUtils.GetBottomPosition(sampleCell, sample);
                    if (visited.Contains(candidateBottom) ||
                        !HasValidBarricadePair(cm, candidateBottom))
                        continue;

                    visited.Add(candidateBottom);
                    pending.Enqueue(candidateBottom);
                }
            }
        }

        return connected;
    }

    private bool HasRepairableConnectedBarricade(
        ChunkManager cm,
        Vector3I startPosition)
    {
        foreach (Vector3I position in GetConnectedBarricades(cm, startPosition))
        {
            BlockState lower = cm.GetBlockAtWorld(position);
            if (BarricadeUtils.GetPlankCount(lower) < BarricadeUtils.MaxPlanks)
                return true;
        }

        return false;
    }

    private bool TryBeginBarricadeRepairHold()
    {
        if (_barricadeHoldPending ||
            _inventoryOpen ||
            _containerOpen ||
            _creativeMenuOpen ||
            _chatOpen ||
            _pauseMenu?.IsOpen == true ||
            _stats?.IsDead == true ||
            GameModeManager.Instance?.IsStory == true)
            return false;

        if (!TryGetAimedBarricade(
                out Vector3I position,
                out _,
                out _))
            return false;

        if (!HasRepairableConnectedBarricade(ChunkManager.Instance, position))
            return false;

        _barricadeHoldPending = true;
        _barricadeHoldTimer = 0f;
        _barricadeHoldPosition = position;

        if (_barricadeProgressBar != null)
        {
            _barricadeProgressBar.Value = 0;
            _barricadeProgressBar.Visible = true;
        }

        return true;
    }

    private void UpdateBarricadeInteraction(float delta)
    {
        bool hasBarricade = TryGetAimedBarricade(
            out Vector3I aimedPosition,
            out _,
            out _);

        bool canRepair = hasBarricade &&
            HasRepairableConnectedBarricade(ChunkManager.Instance, aimedPosition) &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        if (_barricadePromptRow != null)
        {
            Color hoverTextColor =
                SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
            _barricadePromptLabel.Text = "Hold";
            _barricadePromptLabel.FontColor = hoverTextColor;
            _barricadeKeyLabel.Text =
                KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
            _barricadeKeyLabel.FontColor = new Color(1f, 0.8f, 0.3f);
            _barricadeActionLabel.Text = "to repair";
            _barricadeActionLabel.FontColor = hoverTextColor;
            _barricadePromptRow.Visible =
                canRepair && !_barricadeHoldPending;
        }

        if (!_barricadeHoldPending)
            return;

        if (!canRepair ||
            aimedPosition != _barricadeHoldPosition ||
            !Input.IsActionPressed("interact"))
        {
            CancelBarricadeRepairHold();
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Velocity.LengthSquared() > 0.15f)
        {
            CancelBarricadeRepairHold();
            return;
        }

        _barricadeHoldTimer += delta * (HasPerk("perk_speed_cola") ? 2f : 1f);
        if (_barricadeProgressBar != null)
            _barricadeProgressBar.Value =
                Mathf.Clamp(_barricadeHoldTimer / BarricadeRepairHoldSeconds, 0f, 1f);

        if (_barricadeHoldTimer >= BarricadeRepairHoldSeconds)
        {
            if (!CompleteBarricadeRepair())
            {
                CancelBarricadeRepairHold();
                return;
            }

            // Keep the interaction active while E stays held. The progress
            // meter resets and immediately begins loading the next board.
            _barricadeHoldTimer = 0f;
            if (_barricadeProgressBar != null)
                _barricadeProgressBar.Value = 0f;
        }
    }

    private void CancelBarricadeRepairHold()
    {
        _barricadeHoldPending = false;
        _barricadeHoldTimer = 0f;
        if (_barricadeProgressBar != null)
        {
            _barricadeProgressBar.Value = 0;
            _barricadeProgressBar.Visible = false;
        }
    }

    private bool CompleteBarricadeRepair()
    {
        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
            return false;

        List<Vector3I> connected = GetConnectedBarricades(
            cm, _barricadeHoldPosition);
        int repairedSegments = 0;

        foreach (Vector3I position in connected)
        {
            BlockState lower = cm.GetBlockAtWorld(position);
            BlockState upper = cm.GetBlockAtWorld(position + Vector3I.Up);
            if (!BarricadeUtils.IsBarricade(lower) ||
                !BarricadeUtils.IsBarricade(upper))
                continue;

            int currentPlanks = BarricadeUtils.GetPlankCount(lower);
            if (currentPlanks >= BarricadeUtils.MaxPlanks)
                continue;

            int nextPlanks = currentPlanks + 1;
            lower = BarricadeUtils.SetPlankCount(lower, nextPlanks);
            upper = BarricadeUtils.SetPlankCount(upper, nextPlanks);
            cm.SetBlockAtWorld(position, lower);
            cm.SetBlockAtWorld(position + Vector3I.Up, upper);

            repairedSegments++;
        }

        if (repairedSegments == 0)
            return false;

        // Each repaired segment receives one plank pair and its normal XP.
        int awardedExperience = repairedSegments * BarricadeRepairExperience;
        _survivalProgression?.AddExperience(awardedExperience);
        RefreshExperienceBar();
        ShowFeedback(
            $"+{awardedExperience} XP  Repaired {repairedSegments} connected barricade(s)");

        return true;
    }
}
