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
    private const float MysteryBoxBuyHoldSeconds = 0.8f;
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
    private bool _mysteryBoxBuyHoldPending;
    private bool _mysteryBoxEHandled;
    private float _mysteryBoxBuyHoldTimer;
    private Vector3I _mysteryBoxBuyHoldPosition;
    private CanvasLayer _mysteryBoxPromptLayer;
    private HBoxContainer _mysteryBoxPromptRow;
    private BitmapFontLabel _mysteryBoxPromptLabel;
    private BitmapFontLabel _mysteryBoxKeyLabel;
    private BitmapFontLabel _mysteryBoxForLabel;
    private BitmapFontLabel _mysteryBoxItemLabel;
    private BitmapFontLabel _mysteryBoxCostsLabel;
    private BitmapFontLabel _mysteryBoxPriceLabel;
    private BitmapFontLabel _mysteryBoxCurrencyLabel;
    private ProgressBar _mysteryBoxProgressBar;

    private void BuildMysteryBoxPromptUi()
    {
        if (_mysteryBoxPromptLayer != null)
            return;

        _mysteryBoxPromptLayer = new CanvasLayer
        {
            Name = "MysteryBoxPromptLayer",
            Layer = 48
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
        _mysteryBoxPromptRow.Position = new Vector2(-420f, -158f);
        _mysteryBoxPromptRow.Size = new Vector2(840f, 34f);
        _mysteryBoxPromptRow.AddThemeConstantOverride("separation", 8);
        _mysteryBoxPromptLayer.AddChild(_mysteryBoxPromptRow);

        _mysteryBoxPromptLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxPrompt", "Hold");
        _mysteryBoxPromptRow.AddChild(_mysteryBoxPromptLabel);

        _mysteryBoxKeyLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxKey", "E");
        _mysteryBoxPromptRow.AddChild(_mysteryBoxKeyLabel);

        _mysteryBoxForLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxFor", "to buy");
        _mysteryBoxPromptRow.AddChild(_mysteryBoxForLabel);

        _mysteryBoxItemLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxItem", "");
        _mysteryBoxItemLabel.Visible = false;
        _mysteryBoxPromptRow.AddChild(_mysteryBoxItemLabel);

        _mysteryBoxCostsLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxCosts", "[Costs:");
        _mysteryBoxPromptRow.AddChild(_mysteryBoxCostsLabel);

        _mysteryBoxPriceLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxPrice", MysteryBoxSpinCost.ToString());
        _mysteryBoxPromptRow.AddChild(_mysteryBoxPriceLabel);

        _mysteryBoxCurrencyLabel = CreateMysteryBoxPromptLabel(
            "MysteryBoxCurrency", "XP]");
        _mysteryBoxPromptRow.AddChild(_mysteryBoxCurrencyLabel);

        _mysteryBoxProgressBar = new ProgressBar
        {
            Name = "MysteryBoxPurchaseProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _mysteryBoxProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _mysteryBoxProgressBar.Position = new Vector2(-90f, -122f);
        _mysteryBoxProgressBar.Size = new Vector2(180f, 7f);
        _mysteryBoxProgressBar.AddThemeStyleboxOverride(
            "background",
            new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.95f) });
        _mysteryBoxProgressBar.AddThemeStyleboxOverride(
            "fill",
            new StyleBoxFlat { BgColor = new Color(0.58f, 0.78f, 0.34f, 1f) });
        _mysteryBoxPromptLayer.AddChild(_mysteryBoxProgressBar);
    }

    private static BitmapFontLabel CreateMysteryBoxPromptLabel(
        string name,
        string text)
    {
        var label = new BitmapFontLabel
        {
            Name = name,
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeFontSizeOverride("font_size", 18);
        return label;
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

    // E starts a held purchase while the prize is idle. Once the roulette
    // has stopped, a single fresh E press takes the displayed prize.
    private bool TryBeginMysteryBoxSpinHold()
    {
        if (GameModeManager.Instance?.IsStory != true)
            return false;

        if (_mysteryBoxPhase == MysteryBoxPhase.PrizeReady)
        {
            if (!IsPlayerInMysteryBoxTakeRange())
                return false;

            AwardMysteryBoxPrize();
            BeginMysteryBoxClosing();
            return true;
        }

        if (_mysteryBoxPhase != MysteryBoxPhase.Idle)
            return IsPlayerInMysteryBoxTakeRange();

        if (!TryGetTargetBlock(out Vector3I position, out string blockId) ||
            blockId != ContainerManager.MysteryBoxBlockId)
            return false;

        Vector3 boxCenter = (Vector3)position + new Vector3(0.5f, 0.5f, 0.5f);
        if (GlobalPosition.DistanceTo(boxCenter) > CrateCloseRange)
            return false;

        BuildMysteryBoxPromptUi();

        List<InventorySlot> slots =
            ContainerManager.Instance?.GetMysteryBoxSlots(position);
        bool hasPrize = false;
        if (slots != null)
        {
            foreach (InventorySlot slot in slots)
            {
                if (slot != null && !slot.IsEmpty && slot.Count > 0)
                {
                    hasPrize = true;
                    break;
                }
            }
        }

        if (!hasPrize)
        {
            ShowFeedback("The Mystery Box is empty. Add prizes in Create mode.");
            return true;
        }

        if (_survivalProgression == null ||
            _survivalProgression.ExperienceProgress < MysteryBoxSpinCost)
        {
            ShowFeedback($"Need {MysteryBoxSpinCost} XP");
            return true;
        }

        _mysteryBoxBuyHoldPending = true;
        _mysteryBoxBuyHoldTimer = 0f;
        _mysteryBoxBuyHoldPosition = position;
        if (_mysteryBoxProgressBar != null)
        {
            _mysteryBoxProgressBar.Value = 0f;
            _mysteryBoxProgressBar.Visible = true;
        }

        return true;
    }

    private void CancelMysteryBoxPurchaseHold()
    {
        _mysteryBoxBuyHoldPending = false;
        _mysteryBoxBuyHoldTimer = 0f;
        if (_mysteryBoxProgressBar != null)
        {
            _mysteryBoxProgressBar.Value = 0f;
            _mysteryBoxProgressBar.Visible = false;
        }
    }

    private void RefreshMysteryBoxPurchasePrompt(bool visible)
    {
        if (_mysteryBoxPromptRow == null)
            return;

        if (!visible || _mysteryBoxPhase != MysteryBoxPhase.Idle)
        {
            if (!_mysteryBoxBuyHoldPending)
                _mysteryBoxPromptRow.Visible = false;
            return;
        }

        Color textColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        Color keyColor = new Color(1f, 0.8f, 0.3f);
        bool canAfford = _survivalProgression != null &&
            _survivalProgression.ExperienceProgress >= MysteryBoxSpinCost;

        _mysteryBoxPromptLabel.Text = "Hold";
        _mysteryBoxKeyLabel.Text =
            KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
        _mysteryBoxForLabel.Text = "to buy";
        _mysteryBoxItemLabel.Visible = false;
        _mysteryBoxCostsLabel.Visible = true;
        _mysteryBoxPriceLabel.Visible = true;
        _mysteryBoxCurrencyLabel.Visible = true;

        _mysteryBoxPromptLabel.FontColor = textColor;
        _mysteryBoxKeyLabel.FontColor = keyColor;
        _mysteryBoxForLabel.FontColor = textColor;
        _mysteryBoxCostsLabel.FontColor = textColor;
        _mysteryBoxPriceLabel.Text = MysteryBoxSpinCost.ToString();
        _mysteryBoxPriceLabel.FontColor =
            canAfford ? textColor : new Color(1f, 0.16f, 0.16f);
        _mysteryBoxCurrencyLabel.FontColor = textColor;
        _mysteryBoxPromptRow.Visible = true;
        if (_mysteryBoxProgressBar != null)
            _mysteryBoxProgressBar.Visible = _mysteryBoxBuyHoldPending;
    }

    private void UpdateMysteryBoxInteraction(float delta)
    {
        if (GameModeManager.Instance?.IsStory != true ||
            _mysteryBoxPhase != MysteryBoxPhase.Idle)
        {
            if (!_mysteryBoxBuyHoldPending)
                RefreshMysteryBoxPurchasePrompt(false);
            return;
        }

        bool hasTarget = TryGetTargetBlock(
            out Vector3I aimedPosition,
            out string aimedBlockId);

        Vector3 targetCenter = hasTarget
            ? (Vector3)aimedPosition + new Vector3(0.5f, 0.5f, 0.5f)
            : Vector3.Zero;
        bool canInteract = hasTarget &&
            aimedBlockId == ContainerManager.MysteryBoxBlockId &&
            GlobalPosition.DistanceTo(targetCenter) <= CrateCloseRange &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        if (!_mysteryBoxBuyHoldPending)
        {
            if (canInteract)
            {
                BuildMysteryBoxPromptUi();
                RefreshMysteryBoxPurchasePrompt(true);
            }
            else
            {
                RefreshMysteryBoxPurchasePrompt(false);
            }
            return;
        }

        if (!canInteract ||
            aimedPosition != _mysteryBoxBuyHoldPosition ||
            !Input.IsActionPressed("interact"))
        {
            CancelMysteryBoxPurchaseHold();
            RefreshMysteryBoxPurchasePrompt(canInteract);
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Velocity.LengthSquared() > 0.15f)
        {
            CancelMysteryBoxPurchaseHold();
            return;
        }

        if (_survivalProgression == null ||
            _survivalProgression.ExperienceProgress < MysteryBoxSpinCost)
        {
            _mysteryBoxBuyHoldTimer = 0f;
            if (_mysteryBoxProgressBar != null)
                _mysteryBoxProgressBar.Value = 0f;
            RefreshMysteryBoxPurchasePrompt(true);
            return;
        }

        _mysteryBoxBuyHoldTimer += delta;
        if (_mysteryBoxProgressBar != null)
            _mysteryBoxProgressBar.Value =
                Mathf.Clamp(_mysteryBoxBuyHoldTimer / MysteryBoxBuyHoldSeconds, 0f, 1f);

        RefreshMysteryBoxPurchasePrompt(true);
        if (_mysteryBoxBuyHoldTimer >= MysteryBoxBuyHoldSeconds)
        {
            Vector3I purchasePosition = _mysteryBoxBuyHoldPosition;
            CancelMysteryBoxPurchaseHold();
            TryStartMysteryBoxSpin(purchasePosition);
        }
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
        _mysteryBoxPromptLabel.Text = "Press";
        _mysteryBoxPromptLabel.FontColor = textColor;
        _mysteryBoxKeyLabel.Text =
            KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
        _mysteryBoxKeyLabel.FontColor = new Color(1f, 0.8f, 0.3f);
        _mysteryBoxForLabel.Text = "to take";
        _mysteryBoxForLabel.FontColor = textColor;

        string itemName = ItemRegistry.Instance?.GetItem(_mysteryBoxSelectedPrize.ItemId)?.DisplayName;
        if (string.IsNullOrWhiteSpace(itemName))
            itemName = _mysteryBoxSelectedPrize.ItemId.Replace('_', ' ');
        _mysteryBoxItemLabel.Text = itemName;
        _mysteryBoxItemLabel.FontColor = textColor;
        _mysteryBoxItemLabel.Visible = true;
        _mysteryBoxCostsLabel.Visible = false;
        _mysteryBoxPriceLabel.Visible = false;
        _mysteryBoxCurrencyLabel.Visible = false;
        if (_mysteryBoxProgressBar != null)
            _mysteryBoxProgressBar.Visible = false;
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
        CancelMysteryBoxPurchaseHold();
    }
}
