using Godot;
using System.Collections.Generic;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _barricadePromptLayer;
    private BitmapFontLabel _barricadePromptLabel;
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

        _barricadePromptLabel = new BitmapFontLabel
        {
            Name = "BarricadePrompt",
            Text = "Hold E to Rebuild Barricade  (+1 XP / barricade)",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _barricadePromptLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _barricadePromptLabel.Position = new Vector2(-250f, -158f);
        _barricadePromptLabel.Size = new Vector2(500f, 34f);
        _barricadePromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _barricadePromptLayer.AddChild(_barricadePromptLabel);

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

        bool commonUiAllowed =
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        bool canRepair = hasBarricade &&
            HasRepairableConnectedBarricade(ChunkManager.Instance, aimedPosition) &&
            commonUiAllowed;

        int debrisCost = 0;
        bool hasDebris = commonUiAllowed &&
            TryGetDebris(out _, out debrisCost);

        PerkMachineOffer perkOffer = null;
        bool hasPerkMachine = commonUiAllowed &&
            TryGetAimedPerkMachine(out _, out _, out perkOffer);

        if (_barricadePromptLabel != null)
        {
            Color hoverTextColor =
                SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
            _barricadePromptLabel.FontColor = hoverTextColor;

            if (hasDebris && !_barricadeHoldPending)
            {
                _barricadePromptLabel.HorizontalAlignment = HorizontalAlignment.Center;
                _barricadePromptLabel.Position = new Vector2(-250f, -158f);
                _barricadePromptLabel.Size = new Vector2(500f, 34f);
                _barricadePromptLabel.Text =
                    $"Press E to clear debris  ({debrisCost} XP)";
                _barricadePromptLabel.Visible = true;
                if (_perkMachinePriceLabel != null)
                    _perkMachinePriceLabel.Visible = false;
                if (_perkMachineCurrencyLabel != null)
                    _perkMachineCurrencyLabel.Visible = false;
            }
            else if (hasPerkMachine && !_barricadeHoldPending && perkOffer != null)
            {
                string promptText = $"Hold E to buy {perkOffer.DisplayName}";
                string priceText = perkOffer.Price.ToString();
                const float glyphAdvanceAtScale3 = 18f;
                float promptWidth = promptText.Length * glyphAdvanceAtScale3;
                float priceWidth = priceText.Length * glyphAdvanceAtScale3;
                float currencyWidth = 2f * glyphAdvanceAtScale3;
                float totalWidth = promptWidth + priceWidth + currencyWidth;
                float left = -totalWidth * 0.5f;

                _barricadePromptLabel.HorizontalAlignment = HorizontalAlignment.Right;
                _barricadePromptLabel.Position = new Vector2(left, -158f);
                _barricadePromptLabel.Size = new Vector2(promptWidth, 34f);
                _barricadePromptLabel.Text = promptText;
                _barricadePromptLabel.Visible = true;

                if (_perkMachinePriceLabel != null)
                {
                    _perkMachinePriceLabel.Text = priceText;
                    _perkMachinePriceLabel.Position =
                        new Vector2(left + promptWidth, -158f);
                    _perkMachinePriceLabel.Size = new Vector2(priceWidth, 34f);
                    _perkMachinePriceLabel.FontColor =
                        _survivalProgression != null &&
                        _survivalProgression.ExperienceProgress >= perkOffer.Price
                            ? hoverTextColor
                            : new Color(1f, 0.16f, 0.16f);
                    _perkMachinePriceLabel.Visible = true;
                }

                if (_perkMachineCurrencyLabel != null)
                {
                    _perkMachineCurrencyLabel.Text = "XP";
                    _perkMachineCurrencyLabel.FontColor = hoverTextColor;
                    _perkMachineCurrencyLabel.Position =
                        new Vector2(left + promptWidth + priceWidth, -158f);
                    _perkMachineCurrencyLabel.Size = new Vector2(currencyWidth, 34f);
                    _perkMachineCurrencyLabel.Visible = true;
                }
            }
            else
            {
                _barricadePromptLabel.HorizontalAlignment = HorizontalAlignment.Center;
                _barricadePromptLabel.Position = new Vector2(-250f, -158f);
                _barricadePromptLabel.Size = new Vector2(500f, 34f);
                _barricadePromptLabel.Text =
                    "Hold E to Rebuild Barricade  (+1 XP / barricade)";
                _barricadePromptLabel.Visible =
                    canRepair && !_barricadeHoldPending;
                if (_perkMachinePriceLabel != null)
                    _perkMachinePriceLabel.Visible = false;
                if (_perkMachineCurrencyLabel != null)
                    _perkMachineCurrencyLabel.Visible = false;
            }
        }

        if (!_barricadeHoldPending)
            return;

        if (!canRepair ||
            aimedPosition != _barricadeHoldPosition ||
            !Input.IsKeyPressed(Key.E))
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

        _barricadeHoldTimer += delta;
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
