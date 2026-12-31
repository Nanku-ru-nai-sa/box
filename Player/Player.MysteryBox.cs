using Godot;
using System.Collections.Generic;

public partial class Player
{
    private enum MysteryBoxPhase
    {
        Idle,
        Rolling,
        PrizeReady,
        Lowering,
        Closing
    }

    private const int MysteryBoxSpinCost = 100;
    private const float MysteryBoxRollDuration = 7.4f;
    private const float MysteryBoxPrizeHoldDuration = 0.45f;
    private const float MysteryBoxPrizeWindow = 10.0f;
    private const float MysteryBoxLowerDuration = 1.8f;
    private const float MysteryBoxCloseDuration = 0.9f;

    private MysteryBoxPhase _mysteryBoxPhase = MysteryBoxPhase.Idle;
    private Chunk _mysteryBoxChunk;
    private Vector3I _mysteryBoxLocalPosition;
    private Vector3I _mysteryBoxWorldPosition;
    private readonly List<InventorySlot> _mysteryBoxPrizePool = new();
    private InventorySlot _mysteryBoxSelectedPrize;
    private readonly RandomNumberGenerator _mysteryBoxRandom = new();
    private float _mysteryBoxTimer;
    private float _mysteryBoxNextRollTime;
    private float _mysteryBoxHoldTimer;
    private bool _mysteryBoxInteractReleased;
    private CanvasLayer _mysteryBoxPromptLayer;
    private HBoxContainer _mysteryBoxPromptRow;
    private BitmapFontLabel _mysteryBoxPromptLabel;
    private BitmapFontLabel _mysteryBoxKeyLabel;
    private BitmapFontLabel _mysteryBoxActionLabel;

    private void BuildMysteryBoxPromptUi()
    {
        if (_mysteryBoxPromptLayer != null)
            return;

        _mysteryBoxPromptLayer = new CanvasLayer
        {
            Name = "MysteryBoxPromptLayer",
            Layer = 45
        };
        AddChild(_mysteryBoxPromptLayer);

        _mysteryBoxPromptRow = new HBoxContainer
        {
            Name = "MysteryBoxPromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _mysteryBoxPromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _mysteryBoxPromptRow.Position = new Vector2(-270f, -158f);
        _mysteryBoxPromptRow.Size = new Vector2(540f, 34f);
        _mysteryBoxPromptRow.AddThemeConstantOverride("separation", 7);
        _mysteryBoxPromptLayer.AddChild(_mysteryBoxPromptRow);

        _mysteryBoxPromptLabel = new BitmapFontLabel
        {
            Name = "MysteryBoxPrompt",
            Text = "Hold",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _mysteryBoxPromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _mysteryBoxPromptRow.AddChild(_mysteryBoxPromptLabel);

        _mysteryBoxKeyLabel = new BitmapFontLabel
        {
            Name = "MysteryBoxPromptKey",
            Text = "E",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _mysteryBoxKeyLabel.AddThemeFontSizeOverride("font_size", 18);
        _mysteryBoxPromptRow.AddChild(_mysteryBoxKeyLabel);

        _mysteryBoxActionLabel = new BitmapFontLabel
        {
            Name = "MysteryBoxPromptAction",
            Text = "to take item",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _mysteryBoxActionLabel.AddThemeFontSizeOverride("font_size", 18);
        _mysteryBoxPromptRow.AddChild(_mysteryBoxActionLabel);
    }

    private bool TryGetMysteryBoxChunk(
        Vector3I worldPosition,
        out Chunk chunk,
        out Vector3I localPosition)
    {
        chunk = null;
        localPosition = Vector3I.Zero;

        if (_rayCast == null || !_rayCast.IsColliding())
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null || !GodotObject.IsInstanceValid(chunk))
            return false;

        Vector3I chunkOrigin = new(
            Mathf.FloorToInt(chunk.GlobalPosition.X),
            Mathf.FloorToInt(chunk.GlobalPosition.Y),
            Mathf.FloorToInt(chunk.GlobalPosition.Z));

        localPosition = worldPosition - chunkOrigin;
        return localPosition.X >= 0 && localPosition.X < Chunk.SIZE &&
               localPosition.Y >= 0 && localPosition.Y < Chunk.HEIGHT &&
               localPosition.Z >= 0 && localPosition.Z < Chunk.SIZE;
    }

    private bool TryFindMysteryBoxTargetAtHit(
        Chunk chunk,
        Vector3 worldHitPoint,
        out Vector3I localTarget)
    {
        localTarget = Vector3I.Zero;
        if (chunk == null || !GodotObject.IsInstanceValid(chunk))
            return false;

        Vector3 chunkOrigin = chunk.GlobalPosition;
        Vector3 localHit = worldHitPoint - chunkOrigin;
        int approximateX = Mathf.FloorToInt(localHit.X);
        int approximateY = Mathf.FloorToInt(localHit.Y);
        int approximateZ = Mathf.FloorToInt(localHit.Z);

        float bestDistanceSquared = float.MaxValue;
        bool found = false;

        for (int y = Mathf.Max(0, approximateY - 1);
             y <= Mathf.Min(Chunk.HEIGHT - 1, approximateY + 1); y++)
        for (int x = Mathf.Max(0, approximateX - 2);
             x <= Mathf.Min(Chunk.SIZE - 1, approximateX + 2); x++)
        for (int z = Mathf.Max(0, approximateZ - 2);
             z <= Mathf.Min(Chunk.SIZE - 1, approximateZ + 2); z++)
        {
            BlockState candidate = chunk.GetBlock(x, y, z);
            if (candidate.BlockId != ContainerManager.MysteryBoxBlockId)
                continue;

            Vector3 relative = worldHitPoint -
                (chunkOrigin + new Vector3(x, y, z));

            // Invert the same quarter-turn mapping used by Chunk's
            // custom-model mesher, so the original [-14..30] X footprint
            // and [2..14] Z footprint remain selectable after rotation.
            Vector2 point = new(relative.X, relative.Z);
            Vector2 modelPoint = (candidate.Rotation % 4) switch
            {
                1 => new Vector2(point.Y, 1f - point.X),
                2 => new Vector2(1f - point.X, 1f - point.Y),
                3 => new Vector2(1f - point.Y, point.X),
                _ => point
            };

            bool insideModelFootprint =
                modelPoint.X >= -0.95f && modelPoint.X <= 1.95f &&
                modelPoint.Y >= 0.05f && modelPoint.Y <= 0.95f &&
                relative.Y >= -0.05f && relative.Y <= 0.60f;
            if (!insideModelFootprint)
                continue;

            Vector3 center = new(x + 0.5f, y + 0.28f, z + 0.5f);
            float distanceSquared = worldHitPoint.DistanceSquaredTo(chunkOrigin + center);
            if (distanceSquared >= bestDistanceSquared)
                continue;

            bestDistanceSquared = distanceSquared;
            localTarget = new Vector3I(x, y, z);
            found = true;
        }

        return found;
    }

    private bool IsPlayerInMysteryBoxTakeRange()
    {
        bool menuOpen = _inventoryOpen || _containerOpen ||
            _creativeMenuOpen || _chatOpen || _pauseMenu?.IsOpen == true;
        Vector3 boxCenter =
            (Vector3)_mysteryBoxWorldPosition + new Vector3(0.5f, 0.5f, 0.5f);

        return !menuOpen &&
            GlobalPosition.DistanceTo(boxCenter) <= CrateCloseRange;
    }

    // E starts the Story-mode spin. Once a prize is waiting, E is accepted
    // anywhere within the box's interaction range, without needing to aim at
    // the narrow collision faces around its overhanging model.
    private bool TryBeginMysteryBoxSpinHold()
    {
        if (GameModeManager.Instance?.IsStory != true)
            return false;

        if (_mysteryBoxPhase != MysteryBoxPhase.Idle)
            return IsPlayerInMysteryBoxTakeRange();

        if (!TryGetTargetBlock(out Vector3I position, out string blockId) ||
            blockId != ContainerManager.MysteryBoxBlockId)
            return false;

        return TryStartMysteryBoxSpin(position);
    }

    // Called by TryOpenCrate only when the target is a Mystery Box in Story mode.
    // Create/Survival modes use the ordinary 3x12 inventory UI to edit its pool.
    private bool TryStartMysteryBoxSpin(Vector3I worldPosition)
    {
        // Consume interaction attempts while this sequence is already running.
        // A fresh E press during PrizeReady is interpreted as the take hold.
        if (_mysteryBoxPhase != MysteryBoxPhase.Idle)
            return true;

        ContainerManager manager = ContainerManager.Instance;
        if (manager == null ||
            !TryGetMysteryBoxChunk(worldPosition, out Chunk chunk, out Vector3I localPosition))
        {
            ShowFeedback("Mystery Box is not ready.");
            return true;
        }

        List<InventorySlot> configuredSlots = manager.GetMysteryBoxSlots(worldPosition);
        _mysteryBoxPrizePool.Clear();
        if (configuredSlots != null)
        {
            foreach (InventorySlot slot in configuredSlots)
            {
                if (slot != null && !slot.IsEmpty && slot.Count > 0)
                    _mysteryBoxPrizePool.Add(slot);
            }
        }

        if (_mysteryBoxPrizePool.Count == 0)
        {
            ShowFeedback("The Mystery Box is empty. Add prizes in Create mode.");
            return true;
        }

        if (_survivalProgression == null ||
            !_survivalProgression.TrySpendExperience(MysteryBoxSpinCost))
        {
            ShowFeedback($"Need {MysteryBoxSpinCost} XP");
            return true;
        }

        BuildMysteryBoxPromptUi();
        _mysteryBoxChunk = chunk;
        _mysteryBoxLocalPosition = localPosition;
        _mysteryBoxWorldPosition = worldPosition;
        _mysteryBoxSelectedPrize = null;
        _mysteryBoxTimer = 0f;
        _mysteryBoxNextRollTime = 0.75f;
        _mysteryBoxHoldTimer = 0f;
        _mysteryBoxInteractReleased = false;
        _mysteryBoxPhase = MysteryBoxPhase.Rolling;
        _mysteryBoxRandom.Randomize();

        _mysteryBoxChunk.SetMysteryBoxVisualState(
            _mysteryBoxLocalPosition, true, "", true, false);

        if (_mysteryBoxPromptRow != null)
            _mysteryBoxPromptRow.Visible = false;

        ShowFeedback($"Mystery Box spun (-{MysteryBoxSpinCost} XP)");
        return true;
    }

    private float GetMysteryBoxRollInterval(float elapsed)
    {
        // The roulette cycles quickly, then visibly slows as it approaches
        // the final prize, matching the Black Ops 2 Mystery Box feel.
        if (elapsed < 3.6f) return 0.13f;
        if (elapsed < 5.2f) return 0.18f;
        if (elapsed < 6.5f) return 0.27f;
        return 0.42f;
    }

    private InventorySlot PickMysteryBoxPrize()
    {
        if (_mysteryBoxPrizePool.Count == 0)
            return null;

        int index = (int)_mysteryBoxRandom.RandiRange(0, _mysteryBoxPrizePool.Count - 1);
        return _mysteryBoxPrizePool[index];
    }

    private bool IsAimingAtActiveMysteryBox()
    {
        if (!TryGetTargetBlock(out Vector3I position, out string blockId))
            return false;

        return position == _mysteryBoxWorldPosition &&
               blockId == ContainerManager.MysteryBoxBlockId;
    }

    private void RefreshMysteryBoxPrompt(bool visible)
    {
        if (_mysteryBoxPromptRow == null)
            return;

        if (!visible || _mysteryBoxSelectedPrize == null)
        {
            _mysteryBoxPromptRow.Visible = false;
            return;
        }

        Color textColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        _mysteryBoxPromptLabel.Text = "Hold";
        _mysteryBoxPromptLabel.FontColor = textColor;
        _mysteryBoxKeyLabel.Text =
            KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
        _mysteryBoxKeyLabel.FontColor = new Color(1f, 0.8f, 0.3f);

        string itemName = ItemRegistry.Instance?.GetItem(_mysteryBoxSelectedPrize.ItemId)?.DisplayName;
        if (string.IsNullOrWhiteSpace(itemName))
            itemName = _mysteryBoxSelectedPrize.ItemId.Replace('_', ' ');
        _mysteryBoxActionLabel.Text = $"to take {itemName}";
        _mysteryBoxActionLabel.FontColor = textColor;
        _mysteryBoxPromptRow.Visible = true;
    }

    private void UpdateMysteryBoxSpin(float delta)
    {
        if (_mysteryBoxPhase == MysteryBoxPhase.Idle)
            return;

        if (_stats?.IsDead == true ||
            _mysteryBoxChunk == null ||
            !GodotObject.IsInstanceValid(_mysteryBoxChunk))
        {
            CancelMysteryBoxSpin(_mysteryBoxWorldPosition);
            return;
        }

        BlockState currentBlock = _mysteryBoxChunk.GetBlock(
            _mysteryBoxLocalPosition.X,
            _mysteryBoxLocalPosition.Y,
            _mysteryBoxLocalPosition.Z);
        if (currentBlock.BlockId != ContainerManager.MysteryBoxBlockId)
        {
            CancelMysteryBoxSpin(_mysteryBoxWorldPosition);
            return;
        }

        bool interactPressed = Input.IsActionPressed("interact");
        if (!_mysteryBoxInteractReleased && !interactPressed)
            _mysteryBoxInteractReleased = true;

        _mysteryBoxTimer += delta;

        switch (_mysteryBoxPhase)
        {
            case MysteryBoxPhase.Rolling:
                if (_mysteryBoxTimer >= _mysteryBoxNextRollTime)
                {
                    InventorySlot displayPrize = PickMysteryBoxPrize();
                    if (displayPrize != null)
                    {
                        _mysteryBoxChunk.SetMysteryBoxVisualState(
                            _mysteryBoxLocalPosition, true,
                            displayPrize.ItemId, true, true);
                    }

                    _mysteryBoxNextRollTime += GetMysteryBoxRollInterval(_mysteryBoxTimer);
                }

                if (_mysteryBoxTimer >= MysteryBoxRollDuration)
                {
                    _mysteryBoxSelectedPrize = PickMysteryBoxPrize();
                    if (_mysteryBoxSelectedPrize == null)
                    {
                        BeginMysteryBoxClosing();
                        return;
                    }

                    _mysteryBoxChunk.SetMysteryBoxVisualState(
                        _mysteryBoxLocalPosition, true,
                        _mysteryBoxSelectedPrize.ItemId, false, true);
                    _mysteryBoxPhase = MysteryBoxPhase.PrizeReady;
                    _mysteryBoxTimer = 0f;
                    _mysteryBoxHoldTimer = 0f;
                }
                break;

            case MysteryBoxPhase.PrizeReady:
            {
                bool canTake = IsPlayerInMysteryBoxTakeRange();
                RefreshMysteryBoxPrompt(canTake);

                if (_mysteryBoxInteractReleased && canTake && interactPressed)
                {
                    _mysteryBoxHoldTimer += delta;
                    if (_mysteryBoxHoldTimer >= MysteryBoxPrizeHoldDuration)
                    {
                        AwardMysteryBoxPrize();
                        BeginMysteryBoxClosing();
                        return;
                    }
                }
                else
                {
                    _mysteryBoxHoldTimer = 0f;
                }

                if (_mysteryBoxTimer >= MysteryBoxPrizeWindow)
                    BeginMysteryBoxLowering();
                break;
            }

            case MysteryBoxPhase.Lowering:
                if (_mysteryBoxTimer >= MysteryBoxLowerDuration)
                {
                    _mysteryBoxChunk.SetMysteryBoxVisualState(
                        _mysteryBoxLocalPosition, false, "", false, false);
                    _mysteryBoxPhase = MysteryBoxPhase.Closing;
                    _mysteryBoxTimer = 0f;
                }
                break;

            case MysteryBoxPhase.Closing:
                if (_mysteryBoxTimer >= MysteryBoxCloseDuration)
                    ResetMysteryBoxSpinState();
                break;
        }
    }

    private void BeginMysteryBoxLowering()
    {
        if (_mysteryBoxChunk != null && GodotObject.IsInstanceValid(_mysteryBoxChunk) &&
            _mysteryBoxSelectedPrize != null)
        {
            _mysteryBoxChunk.SetMysteryBoxVisualState(
                _mysteryBoxLocalPosition, true,
                _mysteryBoxSelectedPrize.ItemId, false, false);
        }

        RefreshMysteryBoxPrompt(false);
        _mysteryBoxPhase = MysteryBoxPhase.Lowering;
        _mysteryBoxTimer = 0f;
    }

    private void BeginMysteryBoxClosing()
    {
        if (_mysteryBoxChunk != null && GodotObject.IsInstanceValid(_mysteryBoxChunk))
        {
            _mysteryBoxChunk.SetMysteryBoxVisualState(
                _mysteryBoxLocalPosition, false, "", false, false);
        }

        RefreshMysteryBoxPrompt(false);
        _mysteryBoxPhase = MysteryBoxPhase.Closing;
        _mysteryBoxTimer = 0f;
    }

    private void AwardMysteryBoxPrize()
    {
        if (_mysteryBoxSelectedPrize == null ||
            _mysteryBoxSelectedPrize.IsEmpty)
            return;

        int remaining = AddItemToInventory(
            _mysteryBoxSelectedPrize.ItemId,
            1,
            _mysteryBoxSelectedPrize.CurrentDurability,
            _mysteryBoxSelectedPrize.CustomName,
            _mysteryBoxSelectedPrize.AmmoInMagazine);

        if (remaining > 0)
        {
            SpawnItemDrop(
                _mysteryBoxSelectedPrize.ItemId,
                remaining,
                (Vector3)_mysteryBoxWorldPosition + new Vector3(0.5f, 1.0f, 0.5f));
        }

        FireChanged();
        RefreshAllSlotVisuals();

        string displayName = ItemRegistry.Instance?.GetItem(
            _mysteryBoxSelectedPrize.ItemId)?.DisplayName;
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = _mysteryBoxSelectedPrize.ItemId.Replace('_', ' ');
        ShowFeedback($"Mystery Box: {displayName}");
    }

    private void CancelMysteryBoxSpin(Vector3I worldPosition)
    {
        if (_mysteryBoxPhase == MysteryBoxPhase.Idle ||
            _mysteryBoxWorldPosition != worldPosition)
            return;

        if (_mysteryBoxChunk != null && GodotObject.IsInstanceValid(_mysteryBoxChunk))
        {
            _mysteryBoxChunk.SetMysteryBoxVisualState(
                _mysteryBoxLocalPosition, false, "", false, false);
        }

        ResetMysteryBoxSpinState();
    }

    private void ResetMysteryBoxSpinState()
    {
        RefreshMysteryBoxPrompt(false);
        _mysteryBoxPhase = MysteryBoxPhase.Idle;
        _mysteryBoxChunk = null;
        _mysteryBoxLocalPosition = Vector3I.Zero;
        _mysteryBoxWorldPosition = Vector3I.Zero;
        _mysteryBoxPrizePool.Clear();
        _mysteryBoxSelectedPrize = null;
        _mysteryBoxTimer = 0f;
        _mysteryBoxNextRollTime = 0f;
        _mysteryBoxHoldTimer = 0f;
        _mysteryBoxInteractReleased = false;
    }
}
