using Godot;
using System;
using System.Collections.Generic;

public partial class Player : CharacterBody3D
{
    private const float WorkbenchPanelWidth = 271f;
    // Two inventory rows including their five-pixel gaps (2 * (56 + 5)).
    private const float InventoryVerticalShift = 46.5f;
    private int _hoveredInventorySlotIndex = -1;
    private bool _skillTreeTransitioning = false;
    private Tween _skillTreeTransitionTween;
    private const float SkillTreeSlideDuration = 0.80f;
    private ColorRect _xpProgressBar;
    private ColorRect _xpHudFill;
    private Control _xpHudHoverArea;
    private BitmapFontLabel _xpHudLabel;
    private ColorRect _inventoryXpFill;
    private Control _inventoryXpHoverArea;
    private BitmapFontLabel _inventoryXpLabel;
    private float _xpHudBarWidth;
    private float _inventoryXpBarWidth;
    private HBoxContainer _hotbarHudContainer;
    private int _lastVisibleHotbarCount = -1;
    // =========================================================================
    // HOTBAR HUD
    // =========================================================================

    private void BuildHotbarHUD()
    {
        _hotbarLayer = new CanvasLayer
        {
            // Draw the hotbar and XP strip above the base stats HUD; inventory
            // and modal layers remain higher and still cover it when opened.
            Layer = 5
        };
        GetTree().Root.CallDeferred("add_child", _hotbarLayer);

        float totalWidth = HotbarSize * SlotSize + (HotbarSize - 1) * SlotGap;

        var container = new HBoxContainer();
        _hotbarHudContainer = container;
        container.AnchorLeft   = 0.5f;
        container.AnchorRight  = 0.5f;
        container.AnchorTop    = 1.0f;
        container.AnchorBottom = 1.0f;

        container.OffsetLeft   = -totalWidth / 2f;
        container.OffsetRight  = totalWidth / 2f;
        container.OffsetTop    = -(SlotSize + 10);
        container.OffsetBottom = -10;

        container.AddThemeConstantOverride("separation", SlotGap);

        for (int i = 0; i < HotbarSize; i++)
        {
            var slot = MakeSlotPanel(SlotSize);

            slot.AddChild(MakeSlotTexRect());
            slot.AddChild(MakeCountLabel(9));
            slot.AddChild(MakeKeyHintLabel(i));

            _hotbarLabels[i] = slot.GetChild<BitmapFontLabel>(1);

            container.AddChild(slot);
            _hotbarSlots[i] = slot;

            // Persistent HUD hotbar tooltip.
            slot.MouseFilter = Control.MouseFilterEnum.Stop;

            int idx = i;

            slot.MouseEntered += () =>
            {
                _hoveredInventorySlotIndex = MainInvSize + idx;
                OnHudHotbarSlotMouseEntered(idx);
            };

            slot.MouseExited += () =>
            {
                if (_hoveredInventorySlotIndex == MainInvSize + idx)
                    _hoveredInventorySlotIndex = -1;
            };

            slot.MouseExited += () =>
                _hotbarTooltip?.HideTooltip();
        }

        _hotbarLayer.CallDeferred("add_child", container);

        // The closed-inventory bar mirrors the inventory separator exactly:
        // a 2px gray track with a 2px green fill.
        _xpHudBarWidth = totalWidth;
        _xpProgressBar = new ColorRect
        {
            Name = "ExperienceProgressTrack",
            Color = new Color(0.35f, 0.35f, 0.35f, 1f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 10
        };
        _xpProgressBar.AnchorLeft = 0.5f;
        _xpProgressBar.AnchorRight = 0.5f;
        _xpProgressBar.AnchorTop = 1f;
        _xpProgressBar.AnchorBottom = 1f;
        _xpProgressBar.OffsetLeft = -totalWidth / 2f;
        _xpProgressBar.OffsetRight = totalWidth / 2f;
        _xpProgressBar.OffsetTop = -72f;
        _xpProgressBar.OffsetBottom = -70f;
        _hotbarLayer.CallDeferred("add_child", _xpProgressBar);

        _xpHudFill = new ColorRect
        {
            Name = "ExperienceProgressFill",
            Color = new Color(0.48f, 0.88f, 0.25f, 1f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 11
        };
        _xpHudFill.AnchorLeft = 0.5f;
        _xpHudFill.AnchorRight = 0.5f;
        _xpHudFill.AnchorTop = 1f;
        _xpHudFill.AnchorBottom = 1f;
        _xpHudFill.OffsetLeft = -totalWidth / 2f;
        _xpHudFill.OffsetRight = -totalWidth / 2f;
        _xpHudFill.OffsetTop = -72f;
        _xpHudFill.OffsetBottom = -70f;
        _hotbarLayer.CallDeferred("add_child", _xpHudFill);

        _xpHudHoverArea = new Control
        {
            Name = "ExperienceHoverArea",
            MouseFilter = Control.MouseFilterEnum.Stop,
            ZIndex = 12
        };
        _xpHudHoverArea.AnchorLeft = 0.5f;
        _xpHudHoverArea.AnchorRight = 0.5f;
        _xpHudHoverArea.AnchorTop = 1f;
        _xpHudHoverArea.AnchorBottom = 1f;
        _xpHudHoverArea.OffsetLeft = -totalWidth / 2f;
        _xpHudHoverArea.OffsetRight = totalWidth / 2f;
        _xpHudHoverArea.OffsetTop = -77f;
        _xpHudHoverArea.OffsetBottom = -66f;
        _xpHudHoverArea.MouseEntered += () => _xpHudLabel.Visible = true;
        _xpHudHoverArea.MouseExited += () => _xpHudLabel.Visible = false;
        _xpHudHoverArea.GuiInput += OnExperienceBarGuiInput;
        _hotbarLayer.CallDeferred("add_child", _xpHudHoverArea);

        _xpHudLabel = new BitmapFontLabel
        {
            Name = "ExperienceCount",
            Text = $"{_survivalProgression?.ExperienceProgress ?? 0}/{_survivalProgression?.ExperienceToNextLevel ?? SurvivalProgression.ExperiencePerBar}",
            PixelScale = 1,
            FontColor = new Color(0.92f, 0.98f, 0.86f),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            ZIndex = 13
        };
        _xpHudLabel.AnchorLeft = 0.5f;
        _xpHudLabel.AnchorRight = 0.5f;
        _xpHudLabel.AnchorTop = 1f;
        _xpHudLabel.AnchorBottom = 1f;
        _xpHudLabel.OffsetLeft = totalWidth / 2f - 64f;
        _xpHudLabel.OffsetRight = totalWidth / 2f;
        _xpHudLabel.OffsetTop = -76f;
        _xpHudLabel.OffsetBottom = -66f;
        _hotbarLayer.CallDeferred("add_child", _xpHudLabel);

        // Keep the bar synchronized with every progression change, including
        // XP granted by future rewards and progress resets.
        if (_survivalProgression != null)
            _survivalProgression.ProgressChanged += RefreshExperienceBar;

        RefreshExperienceBar();

        _hotbarTooltip = new ItemTooltip();

        // Added after the container so it renders above the slots.
        _hotbarLayer.CallDeferred("add_child", _hotbarTooltip);
        RefreshHotbarLayout();
    }

    private void OnExperienceBarGuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton mouse ||
            !mouse.Pressed || mouse.ButtonIndex != MouseButton.Left)
            return;

        int progress = _survivalProgression?.ExperienceProgress ?? 0;
        int required = _survivalProgression?.ExperienceToNextLevel ??
                       SurvivalProgression.ExperiencePerBar;
        ShowFeedback($"{progress}/{required} xp");
        _xpHudHoverArea?.AcceptEvent();
    }

    private void OnInventoryExperienceBarGuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton mouse ||
            !mouse.Pressed || mouse.ButtonIndex != MouseButton.Left)
            return;

        int progress = _survivalProgression?.ExperienceProgress ?? 0;
        int required = _survivalProgression?.ExperienceToNextLevel ??
                       SurvivalProgression.ExperiencePerBar;
        ShowFeedback($"{progress}/{required} xp");
        _inventoryXpHoverArea?.AcceptEvent();
    }

    private void RefreshExperienceBar()
    {
        int progress = _survivalProgression?.ExperienceProgress ?? 0;
        int required = _survivalProgression?.ExperienceToNextLevel ??
                       SurvivalProgression.ExperiencePerBar;
        float ratio = required <= 0
            ? 0f
            : Mathf.Clamp((float)progress / required, 0f, 1f);

        if (_xpHudFill != null)
            _xpHudFill.OffsetRight = -_xpHudBarWidth / 2f +
                                     _xpHudBarWidth * ratio;

        if (_xpHudLabel != null)
            _xpHudLabel.Text = $"{progress}/{required}";

        if (_inventoryXpFill != null)
            _inventoryXpFill.Size = new Vector2(_inventoryXpBarWidth * ratio, 2f);

        if (_inventoryXpLabel != null)
            _inventoryXpLabel.Text = $"{progress}/{required}";
    }

    // =========================================================================
    // INVENTORY SCREEN
    // =========================================================================

    private void BuildInventoryScreen()
    {
        _inventoryLayer = new CanvasLayer();
        _inventoryLayer.Layer = 10;

        GetTree().Root.CallDeferred(
            "add_child",
            _inventoryLayer
        );

        float gridW =
            HotbarSize * SlotSize +
            (HotbarSize - 1) * SlotGap;

        float mainH =
            4 * SlotSize +
            3 * SlotGap;

        float sectionGap = 14f;
        float topPad      = 14f;
        float pad         = 16f;

        float totalW =
            gridW +
            pad * 2f;

        // Keep the panel ending at the single hotbar row. The old hidden
        // Mule Kick pouch reserved another row and lowered the bottom edge.
        float totalH =
            topPad + mainH + sectionGap + SlotSize + pad;

        _inventoryScreen = new Panel();

        _inventoryScreen.AnchorLeft   = 0.5f;
        _inventoryScreen.AnchorRight  = 0.5f;
        _inventoryScreen.AnchorTop    = 0.5f;
        _inventoryScreen.AnchorBottom = 0.5f;

        _inventoryScreen.OffsetLeft   = -totalW / 2f;
        _inventoryScreen.OffsetRight  = totalW / 2f;
        _inventoryScreen.OffsetTop    = -180f + InventoryVerticalShift;
        _inventoryScreen.OffsetBottom = -180f + totalH + InventoryVerticalShift;

        _inventoryScreen.AddThemeStyleboxOverride(
            "panel",
            MakePanelStyle(
                new Color(0.08f, 0.08f, 0.08f, 0.95f),
                new Color(0.5f, 0.5f, 0.5f)
            )
        );

        // ---------------------------------------------------------------------
        // Main inventory grid
        // ---------------------------------------------------------------------

        var mainGrid = new GridContainer();

        mainGrid.Columns  = HotbarSize;
        mainGrid.Position = new Vector2(pad, topPad);

        mainGrid.AddThemeConstantOverride(
            "h_separation",
            SlotGap
        );

        mainGrid.AddThemeConstantOverride(
            "v_separation",
            SlotGap
        );

        for (int i = 0; i < MainInvSize; i++)
        {
            var slot = MakeSlotPanel(SlotSize);

            slot.AddChild(MakeSlotTexRect());
            slot.AddChild(MakeCountLabel(10));

            _invSlotPanels[i] = slot;
            _invSlotLabels[i] = slot.GetChild<BitmapFontLabel>(1);

            int idx = i;

            slot.GuiInput +=
                (InputEvent ev) =>
                    OnInvSlotInput(ev, idx);

            slot.MouseEntered +=
                () =>
                {
                    _hoveredInventorySlotIndex = idx;
                    OnSlotMouseEntered(idx);
                };

            slot.MouseExited += () =>
            {
                if (_hoveredInventorySlotIndex == idx)
                    _hoveredInventorySlotIndex = -1;
            };

            slot.MouseFilter =
                Control.MouseFilterEnum.Stop;

            slot.MouseEntered += () =>
                slot.AddThemeStyleboxOverride(
                    "panel",
                    MakePanelStyle(
                        new Color(0.15f, 0.15f, 0.15f, 0.85f),
                        new Color(0.75f, 0.75f, 0.75f)
                    )
                );

            slot.MouseExited += () =>
                slot.AddThemeStyleboxOverride(
                    "panel",
                    MakePanelStyle(
                        new Color(0.15f, 0.15f, 0.15f, 0.85f),
                        new Color(0.4f, 0.4f, 0.4f)
                    )
                );

            slot.MouseExited += () =>
                _invTooltip?.HideTooltip();

            mainGrid.AddChild(slot);
        }

        _inventoryScreen.AddChild(mainGrid);

        // ---------------------------------------------------------------------
        // Divider
        // ---------------------------------------------------------------------

        var divider = new ColorRect();

        divider.Color =
            new Color(
                0.35f,
                0.35f,
                0.35f
            );

        divider.Position =
            new Vector2(
                pad,
                topPad +
                mainH +
                sectionGap / 2f -
                1f
            );

        divider.Size =
            new Vector2(
                gridW,
                2f
            );

        _inventoryScreen.AddChild(divider);
        _inventoryXpBarWidth = gridW;

        _inventoryXpFill = new ColorRect
        {
            Name = "InventoryExperienceFill",
            Color = new Color(0.48f, 0.88f, 0.25f, 1f),
            Position = divider.Position,
            Size = Vector2.Zero,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _inventoryScreen.AddChild(_inventoryXpFill);

        _inventoryXpHoverArea = new Control
        {
            Name = "InventoryExperienceHoverArea",
            Position = new Vector2(pad, divider.Position.Y - 4f),
            Size = new Vector2(gridW, 10f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            ZIndex = 10
        };
        _inventoryXpHoverArea.MouseEntered += () =>
            _inventoryXpLabel.Visible = true;
        _inventoryXpHoverArea.MouseExited += () =>
            _inventoryXpLabel.Visible = false;
        _inventoryXpHoverArea.GuiInput += OnInventoryExperienceBarGuiInput;
        _inventoryScreen.AddChild(_inventoryXpHoverArea);

        _inventoryXpLabel = new BitmapFontLabel
        {
            Name = "InventoryExperienceCount",
            PixelScale = 1,
            FontColor = new Color(0.92f, 0.98f, 0.86f),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            ZIndex = 11
        };
        _inventoryXpLabel.Position = new Vector2(
            pad + gridW - 58f, divider.Position.Y - 4f);
        _inventoryXpLabel.Size = new Vector2(58f, 10f);
        _inventoryScreen.AddChild(_inventoryXpLabel);
        RefreshExperienceBar();

        // ---------------------------------------------------------------------
        // Inventory hotbar row
        // ---------------------------------------------------------------------

        var hotbarRow = new HBoxContainer();

        hotbarRow.Position =
            new Vector2(
                pad,
                topPad +
                mainH +
                sectionGap
            );

        hotbarRow.AddThemeConstantOverride(
            "separation",
            SlotGap
        );

        for (int i = 0; i < HotbarSize; i++)
        {
            var slot = MakeSlotPanel(SlotSize);

            slot.AddChild(MakeSlotTexRect());
            slot.AddChild(MakeCountLabel(10));
            slot.AddChild(MakeKeyHintLabel(i));

            _invHotbarSlots[i]  = slot;
            _invHotbarLabels[i] = slot.GetChild<BitmapFontLabel>(1);

            int idx = i;

            slot.GuiInput +=
                (InputEvent ev) =>
                    OnHotbarInvSlotInput(ev, idx);

            slot.MouseEntered += () =>
            {
                _hoveredInventorySlotIndex = MainInvSize + idx;
                OnSlotMouseEntered(MainInvSize + idx);
            };

            slot.MouseExited += () =>
            {
                if (_hoveredInventorySlotIndex == MainInvSize + idx)
                    _hoveredInventorySlotIndex = -1;
                _invTooltip?.HideTooltip();
            };

            slot.MouseFilter =
                Control.MouseFilterEnum.Stop;

            hotbarRow.AddChild(slot);
        }

        _inventoryScreen.AddChild(hotbarRow);

        // Tooltip goes last so it renders above every slot.
        _invTooltip = new ItemTooltip();

        _inventoryScreen.AddChild(_invTooltip);

        _inventoryScreen.Visible = false;
        // The inventory hotbar controls have just been created; reapply mode visibility.
        _lastVisibleHotbarCount = -1;
        RefreshHotbarLayout();

        _inventoryLayer.CallDeferred(
            "add_child",
            _inventoryScreen
        );
    }

// =========================================================================
// CONTAINER WINDOW
// =========================================================================




private void BuildContainerWindow()
{
    // Remove the previous crate window and title if reopening.
    if (_containerPanel != null &&
        GodotObject.IsInstanceValid(_containerPanel))
    {
        _containerPanel.QueueFree();
    }

    if (_containerTitle != null &&
        GodotObject.IsInstanceValid(_containerTitle))
    {
        _containerTitle.QueueFree();
    }

    _containerPanel = null;
    _containerTitle = null;

    _containerSlotPanels.Clear();
    _containerSlotLabels.Clear();

    if (_activeContainerSlots == null ||
        _activeContainerSlots.Count == 0)
        return;

   int slotCount = _activeContainerSlots.Count;

int columns;
int rows;

if (_openedContainerBlockId == ContainerManager.BarrelBlockId)
{
    // Barrels always display as a 4x4 grid.
    columns = 4;
    rows = 4;
}
else if (_openedContainerBlockId == ContainerManager.MysteryBoxBlockId)
{
    // The Mystery Box prize pool is a wide 12-column by 3-row grid.
    columns = 12;
    rows = 3;
}
else
{
    // Preserve the existing connected crate layout.
    int crateCount = Mathf.CeilToInt(slotCount / 4f);
    columns = Mathf.Min(12, Mathf.Max(2, crateCount * 2));
    rows = Mathf.CeilToInt(slotCount / (float)columns);
}

    float pad = 16f;

    float gridWidth =
        columns * SlotSize +
        (columns - 1) * SlotGap;

    float gridHeight =
        rows * SlotSize +
        (rows - 1) * SlotGap;

    float panelWidth = gridWidth + pad * 2f;
    float panelHeight =
        pad +
        gridHeight +
        pad;

    _containerPanel = new Panel();

    _containerPanel.AnchorLeft = 0.5f;
    _containerPanel.AnchorRight = 0.5f;
    _containerPanel.AnchorTop = 0.5f;
    _containerPanel.AnchorBottom = 0.5f;

    bool isMysteryBox = _openedContainerBlockId == ContainerManager.MysteryBoxBlockId;
    if (isMysteryBox)
    {
        // A wide, shallow prize pool sits above the normal inventory.
        // Centering it avoids pushing the wider 12-column panel off-screen.
        _containerPanel.OffsetLeft = -panelWidth * 0.5f;
        _containerPanel.OffsetRight = panelWidth * 0.5f;
        _containerPanel.OffsetTop =
            -190f - panelHeight + InventoryVerticalShift;
        _containerPanel.OffsetBottom = -190f + InventoryVerticalShift;
    }
    else
    {
        _containerPanel.OffsetLeft = -panelWidth / 2f;
        _containerPanel.OffsetRight = panelWidth / 2f;
        _containerPanel.OffsetTop =
            -190f - panelHeight + InventoryVerticalShift;
        _containerPanel.OffsetBottom = -190f + InventoryVerticalShift;
    }

    _containerPanel.AddThemeStyleboxOverride(
        "panel",
        MakePanelStyle(
            new Color(0.08f, 0.08f, 0.08f, 0.95f),
            new Color(0.5f, 0.5f, 0.5f)
        )
    );

    // Crate heading OUTSIDE the panel.
    _containerTitle = new BitmapFontLabel();
    _containerTitle.Text =
        _openedContainerBlockId == ContainerManager.BarrelBlockId
            ? "Barrel"
            : isMysteryBox
                ? "Mystery Box"
                : "Crate";

    _containerTitle.AnchorLeft = 0.5f;
    _containerTitle.AnchorRight = 0.5f;
    _containerTitle.AnchorTop = 0.5f;
    _containerTitle.AnchorBottom = 0.5f;

    _containerTitle.OffsetLeft = _containerPanel.OffsetLeft;
    _containerTitle.OffsetRight = _containerPanel.OffsetRight;

    // Keep the title aligned with the top edge of its own panel.
    if (isMysteryBox)
    {
        _containerTitle.OffsetTop = -panelHeight * 0.5f - 22f;
        _containerTitle.OffsetBottom = -panelHeight * 0.5f - 8f;
    }
    else
    {
        _containerTitle.OffsetTop =
            -190f - panelHeight - 14f + InventoryVerticalShift;
        _containerTitle.OffsetBottom =
            -190f - panelHeight + InventoryVerticalShift;
    }

    _containerTitle.HorizontalAlignment =
        HorizontalAlignment.Left;

    _containerTitle.VerticalAlignment =
        VerticalAlignment.Center;

    _containerTitle.AddThemeFontSizeOverride("font_size", 10);

    _containerTitle.AddThemeColorOverride(
        "font_color",
        new Color(0.75f, 0.75f, 0.75f)
    );

    _containerTitle.MouseFilter =
        Control.MouseFilterEnum.Ignore;

    // Storage grid.
    _containerGrid = new GridContainer();
    _containerGrid.Columns = columns;

    _containerGrid.Position = new Vector2(
        pad,
        pad
    );

    _containerGrid.AddThemeConstantOverride(
        "h_separation",
        SlotGap
    );

    _containerGrid.AddThemeConstantOverride(
        "v_separation",
        SlotGap
    );

    for (int i = 0; i < slotCount; i++)
    {
        var slotPanel = MakeSlotPanel(SlotSize);

        slotPanel.AddChild(MakeSlotTexRect());
        slotPanel.AddChild(MakeCountLabel(10));

        int idx = i;

        slotPanel.GuiInput += (InputEvent ev) =>
            OnContainerSlotInput(ev, idx);

        slotPanel.MouseEntered += () =>
        {
            _hoveredInventorySlotIndex = TotalSlots + idx;
            OnSlotMouseEntered(TotalSlots + idx);
        };

        slotPanel.MouseExited += () =>
        {
            if (_hoveredInventorySlotIndex == TotalSlots + idx)
                _hoveredInventorySlotIndex = -1;
            _invTooltip?.HideTooltip();
        };

        slotPanel.MouseFilter =
            Control.MouseFilterEnum.Stop;

        slotPanel.MouseEntered += () =>
            slotPanel.AddThemeStyleboxOverride(
                "panel",
                MakePanelStyle(
                    new Color(0.15f, 0.15f, 0.15f, 0.85f),
                    new Color(0.75f, 0.75f, 0.75f)
                )
            );

        slotPanel.MouseExited += () =>
            slotPanel.AddThemeStyleboxOverride(
                "panel",
                MakePanelStyle(
                    new Color(0.15f, 0.15f, 0.15f, 0.85f),
                    new Color(0.4f, 0.4f, 0.4f)
                )
            );

        _containerSlotPanels.Add(slotPanel);
        _containerSlotLabels.Add(slotPanel.GetChild<BitmapFontLabel>(1));

        _containerGrid.AddChild(slotPanel);
    }

    _containerPanel.AddChild(_containerGrid);

    _inventoryLayer.AddChild(_containerPanel);
    _inventoryLayer.AddChild(_containerTitle);

    RefreshContainerSlotVisuals();
}


// =========================================================================
// CONTAINER SLOT VISUALS
// =========================================================================

private void RefreshContainerSlotVisuals()
{
    if (!_containerOpen ||
        _activeContainerSlots == null)
        return;

    int count = Mathf.Min(
        _activeContainerSlots.Count,
        _containerSlotPanels.Count
    );

    for (int i = 0; i < count; i++)
    {
        var slot = _activeContainerSlots[i];

        var panel = _containerSlotPanels[i];

        if (slot == null ||
            panel == null ||
            !GodotObject.IsInstanceValid(panel))
            continue;

        SetPixelIcon(
            panel.GetChild<TextureRect>(0),
            slot.IsEmpty ? null : GetItemIcon(slot.ItemId, slot.Count)
        );

        _containerSlotLabels[i].Text = GetSlotCounterText(slot, out Color slotCountColor);
        _containerSlotLabels[i].FontColor = slotCountColor;
    }
}

    
private static string BuildCreativeStateCopyInfo(BlockState state)
{
    var lines = new List<string>
    {
        $"Rotation: {state.Rotation}",
        $"Mask: 0x{state.BitMask:X2}"
    };

    if (state.Features != null)
    {
        foreach (string feature in state.Features)
        {
            if (string.IsNullOrWhiteSpace(feature))
                continue;

            if (feature.StartsWith("ore:", StringComparison.OrdinalIgnoreCase))
            {
                OverlayResource overlay = OverlayRegistry.Instance?.GetOverlay(feature);
                if (overlay != null)
                {
                    lines.Add($"Overlay: {overlay.DisplayName}");
                }
                else
                {
                    string ore = feature.Substring(4);
                    string displayOre = string.IsNullOrWhiteSpace(ore)
                        ? "Unknown"
                        : char.ToUpperInvariant(ore[0]) + ore.Substring(1);
                    lines.Add($"Overlay: {displayOre}");
                }
            }
            else
            {
                lines.Add($"Feature: {feature}");
            }
        }
    }

    return string.Join("\n", lines);
}

private void OnSlotMouseEntered(int slotIndex)
{
    if (_invTooltip == null)
        return;

    var slot = GetUiSlot(slotIndex);
    var control = GetSlotControl(slotIndex);

    if (slot == null ||
        slot.IsEmpty ||
        control == null)
    {
        _invTooltip.HideTooltip();
        return;
    }

    var item = ItemRegistry.Instance?.GetItem(slot.ItemId);

    if (item == null)
    {
        _invTooltip.HideTooltip();
        return;
    }

    bool isCopiedSpecial = false;
    string copiedInfo = null;
    int copiedHotbarIndex = slotIndex - MainInvSize;
    if (copiedHotbarIndex >= 0 &&
        copiedHotbarIndex < HotbarSize &&
        _creativePickedBlockStates.TryGetValue(copiedHotbarIndex, out BlockState copiedState) &&
        copiedState.BlockId == slot.ItemId)
    {
        isCopiedSpecial = true;
        copiedInfo = BuildCreativeStateCopyInfo(copiedState);
    }

    _invTooltip.ShowFor(
        item,
        control,
        slot.CurrentDurability,
        isCopiedSpecial,
        copiedInfo,
        slot.CustomName
    );
}


    // =========================================================================
    // CURSOR ITEM PANEL
    // =========================================================================

    private void BuildCursorPanel()
    {
        _cursorLayer = new CanvasLayer();
        _cursorLayer.Layer = 21;

        GetTree().Root.CallDeferred(
            "add_child",
            _cursorLayer
        );

        _cursorPanel =
            MakeSlotPanel(SlotSize);

        _cursorPanel.AddThemeStyleboxOverride(
            "panel",
            MakePanelStyle(
                new Color(0.25f, 0.25f, 0.25f, 0.9f),
                new Color(1f, 0.9f, 0.2f),
                2
            )
        );

        _cursorPanel.MouseFilter =
            Control.MouseFilterEnum.Ignore;

        _cursorPanel.Visible = false;

        _cursorTex =
            MakeSlotTexRect();

        _cursorLabel =
            MakeCountLabel(11);

        _cursorPanel.AddChild(_cursorTex);
        _cursorPanel.AddChild(_cursorLabel);

        _cursorLayer.CallDeferred(
            "add_child",
            _cursorPanel
        );
    }

    // =========================================================================
    // CALENDAR
    // =========================================================================

    private void BuildCalendarPanel()
    {
        _calendarLayer = new CanvasLayer();
        _calendarLayer.Layer = 12;

        GetTree().Root.CallDeferred(
            "add_child",
            _calendarLayer
        );

        _calendarPanel =
            new CalendarPanel();

        _calendarLayer.CallDeferred(
            "add_child",
            _calendarPanel
        );
    }

    // =========================================================================
    // CRAFTING
    // =========================================================================

    private void BuildCraftingPanel()
    {
        _craftingLayer = new CanvasLayer();
        _craftingLayer.Layer = 11;

        GetTree().Root.CallDeferred(
            "add_child",
            _craftingLayer
        );

        _craftingPanel =
            new CraftingPanel();

        _craftingPanel.Init(_inventory);

        _craftingPanel.OnSlotClicked +=
            HandleCraftSlotClicked;

        _craftingPanel.OnOutputClicked +=
            HandleOutputClicked;

        _craftingPanel.OnLearnedCraftClicked +=
            HandleLearnedCraftClicked;

        float gridW =
            HotbarSize * SlotSize +
            (HotbarSize - 1) * SlotGap;

        float pad = 16f;

        float totalW =
            gridW +
            pad * 2f;

        float invHalfW =
            totalW / 2f;

        _craftingPanel.AnchorLeft   = 0.5f;
        _craftingPanel.AnchorRight  = 0.5f;
        _craftingPanel.AnchorTop    = 0.5f;
        _craftingPanel.AnchorBottom = 0.5f;

        _craftingPanel.OffsetLeft =
            -invHalfW - 10f - WorkbenchPanelWidth;

        _craftingPanel.OffsetRight =
            -invHalfW - 10f;

        _craftingPanel.OffsetTop =
            -180f + InventoryVerticalShift;

        _craftingPanel.OffsetBottom =
            159f + InventoryVerticalShift;

        _craftingPanel.Visible = false;

        _craftingLayer.CallDeferred(
            "add_child",
            _craftingPanel
        );
    }

    // =========================================================================
    // TOOL BENCH
    // =========================================================================

    private void BuildToolBenchPanel()
    {
        // Shares the crafting layer so both panels
        // occupy the same UI layer.

        _toolBenchPanel =
            new ToolBenchPanel();

        _toolBenchPanel.Init(_inventory);

        _toolBenchPanel.OnSlotClicked +=
            HandleToolBenchSlotClicked;

        _toolBenchPanel.OnCenterClicked +=
            HandleToolBenchCenterClicked;

        _toolBenchPanel.OnOutputClicked +=
            HandleToolBenchOutputClicked;

        float gridW =
            HotbarSize * SlotSize +
            (HotbarSize - 1) * SlotGap;

        float pad = 16f;

        float totalW =
            gridW +
            pad * 2f;

        float invHalfW =
            totalW / 2f;

        _toolBenchPanel.AnchorLeft   = 0.5f;
        _toolBenchPanel.AnchorRight  = 0.5f;
        _toolBenchPanel.AnchorTop    = 0.5f;
        _toolBenchPanel.AnchorBottom = 0.5f;

        _toolBenchPanel.OffsetLeft =
            -invHalfW - 10f - WorkbenchPanelWidth;

        _toolBenchPanel.OffsetRight =
            -invHalfW - 10f;

        _toolBenchPanel.OffsetTop =
            -180f + InventoryVerticalShift;

        _toolBenchPanel.OffsetBottom =
            159f + InventoryVerticalShift;

        _toolBenchPanel.Visible = false;

        _craftingLayer.CallDeferred(
            "add_child",
            _toolBenchPanel
        );
    }

    // =========================================================================
    // STATION TAB BAR
    // =========================================================================

    // =========================================================================
    // KILN
    // =========================================================================

    private void BuildKilnPanel()
    {
        _kilnPanel = new KilnPanel();
        _kilnPanel.OnSlotClicked += HandleKilnSlotClicked;
        _kilnPanel.OnOutputClicked += HandleKilnOutputClicked;

        float gridW = HotbarSize * SlotSize + (HotbarSize - 1) * SlotGap;
        float totalW = gridW + 32f;
        float invHalfW = totalW / 2f;

        _kilnPanel.AnchorLeft = 0.5f;
        _kilnPanel.AnchorRight = 0.5f;
        _kilnPanel.AnchorTop = 0.5f;
        _kilnPanel.AnchorBottom = 0.5f;
        _kilnPanel.OffsetLeft = -invHalfW - 10f - WorkbenchPanelWidth;
        _kilnPanel.OffsetRight = -invHalfW - 10f;
        _kilnPanel.OffsetTop = -180f + InventoryVerticalShift;
        _kilnPanel.OffsetBottom = 159f + InventoryVerticalShift;
        _kilnPanel.Visible = false;
        _craftingLayer.CallDeferred("add_child", _kilnPanel);
    }

    private void BuildStationTabBar()
    {
        _stationTabBar = new Control();

        _stationTabBar.AnchorLeft = 0.5f;
        _stationTabBar.AnchorRight = 0.5f;
        _stationTabBar.AnchorTop = 0.5f;
        _stationTabBar.AnchorBottom = 0.5f;

        float gridW = HotbarSize * SlotSize + (HotbarSize - 1) * SlotGap;
        float totalW = gridW + 32f;
        float invHalfW = totalW / 2f;

        float selectorWidth = 4f * SlotSize + 3f * SlotGap;
        float selectorLeft =
            -invHalfW - 10f -
            (WorkbenchPanelWidth + selectorWidth) / 2f;

        _stationTabBar.OffsetLeft = selectorLeft;
        _stationTabBar.OffsetRight = selectorLeft + selectorWidth;
        _stationTabBar.OffsetTop = -180f - 82f + InventoryVerticalShift;
        _stationTabBar.OffsetBottom = -180f - 26f + InventoryVerticalShift;
        _stationTabBar.Visible = false;

        const float slotSize = 56f;
        const float gap = 5f;

        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var slot = new Panel();
            slot.Position = new Vector2(i * (slotSize + gap), 0f);
            slot.CustomMinimumSize = new Vector2(slotSize, slotSize);
            slot.MouseFilter = Control.MouseFilterEnum.Stop;
            slot.TooltipText = "";

            var icon = new TextureRect();
            icon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            icon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            icon.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            icon.AnchorLeft = 0.5f;
            icon.AnchorRight = 0.5f;
            icon.AnchorTop = 0.5f;
            icon.AnchorBottom = 0.5f;
            icon.OffsetLeft = -20f;
            icon.OffsetRight = 20f;
            icon.OffsetTop = -20f;
            icon.OffsetBottom = 20f;
            icon.MouseFilter = Control.MouseFilterEnum.Ignore;
            slot.AddChild(icon);

            slot.GuiInput += (InputEvent ev) =>
            {
                if (IsStationTabClick(ev))
                    HandleStationSlotClick(index);
            };

            slot.MouseEntered += () =>
            {
                if (_stationSlotIds[index] != null)
                {
                    SetStationTabStyle(slot, true);
                    ShowStationTooltip(index);
                }
            };
            slot.MouseExited += () =>
            {
                HideStationTooltip();
                RefreshStationSlotStyles();
            };

            _stationSlots[i] = slot;
            _stationSlotIcons[i] = icon;
            _stationTabBar.AddChild(slot);
        }

        _craftingLayer.CallDeferred("add_child", _stationTabBar);
        BuildStationTooltip();
        UpdateStationSelector(new List<(string Id, Vector3I Position, float Distance)>());
    }

    private void UpdateStationSelector(List<(string Id, Vector3I Position, float Distance)> nearbyStations)
    {
        if (_stationTabBar == null)
            return;

        _stationSlotIds[0] = "default";
        SetStationSlot(0, "crafter", _craftingPanel?.IsShowingLearnedRecipes == true
            ? "Hand Crafting - click to return to crafting grid"
            : "Hand Crafting - click to view learned recipes");

        for (int i = 1; i < 4; i++)
        {
            if (i - 1 < nearbyStations.Count)
            {
                var station = nearbyStations[i - 1];
                string id = station.Id;
                string name = id switch
                {
                    "crafter" => "Crafter (3x3)",
                    "tool_bench" => "Tool Bench",
                    "kiln" => "Kiln",
                    _ => id
                };
                _stationSlotIds[i] = id;
                _stationSlotPositions[i] = station.Position;
                SetStationSlot(i, id, name);
            }
            else
            {
                _stationSlotIds[i] = null;
                _stationSlots[i].Visible = false;
            }
        }

        _stationSlots[0].Visible = true;
        _stationTabBar.Visible = _inventoryOpen;
        RefreshStationSlotStyles();
    }

    private void SetStationSlot(int index, string itemId, string tooltip)
    {
        _stationSlots[index].Visible = true;
        _stationSlotTooltips[index] = tooltip;
        _stationSlots[index].TooltipText = "";

        if (index == 0 && _craftingPanel != null)
        {
            string iconPath = _craftingPanel.IsShowingLearnedRecipes
                ? "res://Assets/Textures/UI/note_grid.png"
                : "res://Assets/Textures/UI/note_list.png";
            Texture2D icon = ResourceLoader.Exists(iconPath)
                ? ResourceLoader.Load<Texture2D>(iconPath)
                : GetItemIcon(itemId);
            SetPixelIcon(_stationSlotIcons[index], icon);
        }
        else
        {
            SetPixelIcon(_stationSlotIcons[index], GetItemIcon(itemId));
        }
    }

    private void BuildStationTooltip()
    {
        _stationTooltip = new Panel();
        _stationTooltip.Visible = false;
        _stationTooltip.MouseFilter = Control.MouseFilterEnum.Ignore;
        _stationTooltip.ZIndex = 200;

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.08f, 0.10f, 0.96f),
            BorderColor = new Color(0.35f, 0.35f, 0.40f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        _stationTooltip.AddThemeStyleboxOverride("panel", style);

        _stationTooltipLabel = new BitmapFontLabel();
        _stationTooltipLabel.PixelScale = 3;
        _stationTooltipLabel.HorizontalAlignment = HorizontalAlignment.Left;
        _stationTooltipLabel.VerticalAlignment = VerticalAlignment.Center;
        _stationTooltipLabel.FontColor = new Color(0.82f, 0.82f, 0.82f);
        _stationTooltipLabel.AddThemeFontSizeOverride("font_size", 10);
        _stationTooltipLabel.Position = new Vector2(8f, 6f);
        _stationTooltip.AddChild(_stationTooltipLabel);

        _craftingLayer.AddChild(_stationTooltip);
    }

    private void ShowStationTooltip(int index)
    {
        if (_stationTooltip == null || index < 0 || index >= _stationSlots.Length)
            return;

        string label = _stationSlotTooltips[index];
        if (string.IsNullOrEmpty(label) || _stationSlots[index] == null)
            return;

        _stationTooltipLabel.Text = label;

        // Match the item tooltip's color behavior: use the station item's
        // icon color when enabled, and the standard cyan/neutral palette off.
        Color stationColor = new Color(0.4f, 0.85f, 0.95f);
        string stationId = _stationSlotIds[index];
        var stationItem = !string.IsNullOrEmpty(stationId) && stationId != "default"
            ? ItemRegistry.Instance?.GetItem(stationId)
            : null;
        if (stationItem != null)
            stationColor = ItemTooltip.GetItemTitleColor(stationItem);

        bool useColorText = SettingsManager.Instance?.UseColorText ?? true;
        Color titleColor = useColorText ? stationColor : new Color(0.4f, 0.85f, 0.95f);
        _stationTooltipLabel.FontColor = titleColor;
        if (_stationTooltip.GetThemeStylebox("panel") is StyleBoxFlat stationStyle)
            stationStyle.BorderColor = titleColor;

        Vector2 contentSize = _stationTooltipLabel.GetCombinedMinimumSize();
        float width = Mathf.Max(1f, contentSize.X);
        float height = Mathf.Max(1f, contentSize.Y);
        _stationTooltip.Size = new Vector2(width + 16f, height + 12f);
        _stationTooltipLabel.Size = new Vector2(width, height);

        Vector2 slotPos = _stationSlots[index].GlobalPosition;
        Vector2 slotSize = _stationSlots[index].Size;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float x = slotPos.X;
        float y = slotPos.Y + slotSize.Y + 4f;
        if (y + _stationTooltip.Size.Y > viewport.Y - 4f)
            y = slotPos.Y - _stationTooltip.Size.Y - 4f;

        x = Mathf.Clamp(x, 4f, Mathf.Max(4f, viewport.X - _stationTooltip.Size.X - 4f));
        y = Mathf.Clamp(y, 4f, Mathf.Max(4f, viewport.Y - _stationTooltip.Size.Y - 4f));
        _stationTooltip.GlobalPosition = new Vector2(x, y);
        _stationTooltip.Visible = true;
    }

    private void HideStationTooltip()
    {
        if (_stationTooltip != null)
            _stationTooltip.Visible = false;
    }

    private void HandleStationSlotClick(int index)
    {
        if (index < 0 || index >= _stationSlotIds.Length)
            return;

        string stationId = _stationSlotIds[index];
        if (string.IsNullOrEmpty(stationId))
            return;

        if (stationId == "default")
        {
            if (_activeStation == "default")
            {
                _craftingPanel?.ToggleRecipeMemory();
                SetStationSlot(0, "crafter", _craftingPanel?.IsShowingLearnedRecipes == true
                    ? "Hand Crafting — click to return to crafting grid"
                    : "Hand Crafting — click to view learned recipes");
            }
            else
            {
                SwitchStation("default");
                _craftingPanel?.ShowCraftingGrid();
            }
            return;
        }

        _activeStationPosition = _stationSlotPositions[index];

        if (stationId == "kiln")
        {
            _kilnPanel?.SetKiln(
                _activeStationPosition,
                KilnManager.Instance?.GetSlots(_activeStationPosition)
            );
            _kilnPanelHasPosition = true;
        }

        SwitchStation(stationId);
    }

    private bool IsStationTabClick(InputEvent ev) =>
        ev is InputEventMouseButton mb &&
        mb.Pressed &&
        mb.ButtonIndex == MouseButton.Left;

    private void SwitchStation(string stationId)
    {
        _activeStation = stationId;

        if (_craftingPanel != null)
        {
            _craftingPanel.Visible =
                stationId == "default" || stationId == "crafter";

            if (stationId == "default")
            {
                _craftingPanel.SetGridSize(2, false);
                _craftingPanel.ShowCraftingGrid();
                SetStationSlot(0, "crafter", "Hand Crafting — click to view learned recipes");
            }
            else if (stationId == "crafter")
            {
                _craftingPanel.SetGridSize(3, true);
                _craftingPanel.ShowCraftingGrid();
            }
        }

        if (_toolBenchPanel != null)
            _toolBenchPanel.Visible = stationId == "tool_bench";

        if (_kilnPanel != null)
            _kilnPanel.Visible = stationId == "kiln";

        RefreshStationSlotStyles();
        CallDeferred(nameof(RefreshInventorySidePanelVisibility));
    }

    // Keep both side panels and station panels synchronized with inventory state.
    // CanvasLayers are separate parents, so setting only the child panel Visible
    // can leave a side panel hidden if its layer was toggled independently.
    private void RefreshInventorySidePanelVisibility()
    {
        bool open = _inventoryOpen;
        bool normalInventory = open && !_skillTreeMode && !_skillTreeTransitioning;
        bool showSkillTrees = open && _skillTreeMode && !_skillTreeTransitioning;

        if (_craftingLayer != null)
            _craftingLayer.Visible = normalInventory;

        if (_equipmentLayer != null)
            _equipmentLayer.Visible = open;

        if (_inventoryScreen != null)
            _inventoryScreen.Visible = normalInventory;

        if (_craftingPanel != null)
            _craftingPanel.Visible = normalInventory &&
                (_activeStation == "default" || _activeStation == "crafter");

        if (_equipmentPanel != null)
            _equipmentPanel.Visible = open;

        if (_toolBenchPanel != null)
            _toolBenchPanel.Visible = normalInventory && _activeStation == "tool_bench";

        if (_kilnPanel != null)
            _kilnPanel.Visible = normalInventory && _activeStation == "kiln";

        if (_stationTabBar != null)
            _stationTabBar.Visible = normalInventory;

        if (_skillTreePanel != null)
            _skillTreePanel.Visible = showSkillTrees;

        if (_baPointsPanel != null)
            _baPointsPanel.Visible = showSkillTrees;

        if (_skillTreeModeButton != null)
            _skillTreeModeButton.Visible = open;

        // Reapply the exact resting layout whenever inventory visibility changes.
        // Do not touch positions while the slide tween is running.
        if (open && !_skillTreeTransitioning)
            ApplySkillTreeModeLayout();
    }

    private void RefreshStationSlotStyles()
    {
        for (int i = 0; i < _stationSlots.Length; i++)
        {
            if (_stationSlots[i] == null || !_stationSlots[i].Visible)
                continue;

            bool selected =
                !string.IsNullOrEmpty(_stationSlotIds[i]) &&
                _stationSlotIds[i] == _activeStation &&
                (_activeStation == "default" ||
                 _stationSlotPositions[i] == _activeStationPosition);

            SetStationTabStyle(
                _stationSlots[i],
                selected
            );
        }
    }

    private void SetStationTabStyle(Panel slot, bool active)
    {
        var style = new StyleBoxFlat();
        style.BgColor = active
            ? new Color(0.2f, 0.2f, 0.25f)
            : new Color(0.12f, 0.12f, 0.15f);
        style.BorderColor = active
            ? new Color(0.75f, 0.75f, 0.85f)
            : new Color(0.3f, 0.3f, 0.35f);
        style.BorderWidthTop = 2;
        style.BorderWidthBottom = 2;
        style.BorderWidthLeft = 2;
        style.BorderWidthRight = 2;
        style.CornerRadiusTopLeft = 3;
        style.CornerRadiusTopRight = 3;
        style.CornerRadiusBottomLeft = 3;
        style.CornerRadiusBottomRight = 3;
        slot.AddThemeStyleboxOverride("panel", style);
    }

    // =========================================================================
    // EQUIPMENT
    // =========================================================================

    private void BuildEquipmentPanel()
    {
        _equipmentLayer = new CanvasLayer();
        _equipmentLayer.Layer = 19;

        GetTree().Root.CallDeferred(
            "add_child",
            _equipmentLayer
        );

        _equipmentPanel = new EquipmentPanel();
        _equipmentPanel.GearSlotInput += OnGearSlotInput;

        float gridW =
            HotbarSize * SlotSize +
            (HotbarSize - 1) * SlotGap;

        float pad = 16f;
        float totalW = gridW + pad * 2f;
        float invHalfW = totalW / 2f;

        _equipmentPanel.AnchorLeft = 0.5f;
        _equipmentPanel.AnchorRight = 0.5f;
        _equipmentPanel.AnchorTop = 0.5f;
        _equipmentPanel.AnchorBottom = 0.5f;
        _equipmentPanel.OffsetLeft = invHalfW + 10f;
        _equipmentPanel.OffsetRight = invHalfW + 10f + WorkbenchPanelWidth;
        _equipmentPanel.OffsetTop = -180f + InventoryVerticalShift;
        _equipmentPanel.OffsetBottom = 159f + InventoryVerticalShift;
        _equipmentPanel.Visible = false;

        _equipmentLayer.CallDeferred("add_child", _equipmentPanel);

        _skillTreePanel = new SkillTreePanel { Visible = false };
        _equipmentLayer.CallDeferred("add_child", _skillTreePanel);

        _baPointsPanel = new BAPointsPanel { Visible = false };
        _equipmentLayer.CallDeferred("add_child", _baPointsPanel);

        // Half-height switch button: a 56x28 rectangle occupying the lower half of its slot-sized position.
        float hatSlotCenterX = invHalfW + 10f + (271f - SlotSize - 8f) + SlotSize * 0.5f;
        _skillTreeModeButton = new BitmapFontButton
        {
            Text = "ST",
            PixelScale = 1,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(56f, 28f),
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = hatSlotCenterX - 28f,
            OffsetRight = hatSlotCenterX + 28f,
            // Place the 56x28 switch in the lower half of the 56x56 hat-slot area.
            OffsetTop = -180f - 82f + InventoryVerticalShift + 28f,
            OffsetBottom = -180f - 82f + InventoryVerticalShift + 56f,
            Visible = false
        };
        _skillTreeModeButton.AddThemeFontSizeOverride("font_size", 8);
        _skillTreeModeButton.Pressed += ToggleSkillTreeMode;
        _equipmentLayer.CallDeferred("add_child", _skillTreeModeButton);
    }

    private void ApplySkillTreeModeLayout()
    {
        float gridW = HotbarSize * SlotSize + (HotbarSize - 1) * SlotGap;
        float invHalfW = (gridW + 32f) / 2f;
        float panelLeft = _skillTreeMode
            ? -invHalfW - 10f - WorkbenchPanelWidth
            : invHalfW + 10f;
        float panelRight = panelLeft + WorkbenchPanelWidth;

        if (_equipmentPanel != null)
        {
            _equipmentPanel.OffsetLeft = panelLeft;
            _equipmentPanel.OffsetRight = panelRight;
        }

        if (_skillTreeModeButton != null)
        {
            float hatSlotCenterX = panelLeft + (271f - SlotSize - 8f) + SlotSize * 0.5f;
            // Keep the button full slot width (56px); only its height is halved.
            _skillTreeModeButton.OffsetLeft = hatSlotCenterX - 28f;
            _skillTreeModeButton.OffsetRight = hatSlotCenterX + 28f;
            _skillTreeModeButton.OffsetTop = -180f - 82f + InventoryVerticalShift + 28f;
            _skillTreeModeButton.OffsetBottom = -180f - 82f + InventoryVerticalShift + 56f;
            _skillTreeModeButton.Text = _skillTreeMode ? "IN" : "ST";
        }
    }

    private void ToggleSkillTreeMode()
    {
        if (!_inventoryOpen || _skillTreeTransitioning)
            return;

        bool enteringSkillTrees = !_skillTreeMode;
        _skillTreeMode = enteringSkillTrees;
        _skillTreeTransitioning = true;
        RefreshLevelUpChoiceVisibility();

        // Hide every non-equipment panel before the equipment panel starts crossing
        // the screen. The destination view is restored only after the slide finishes.
        if (_inventoryScreen != null) _inventoryScreen.Visible = false;
        if (_containerPanel != null) _containerPanel.Visible = false;
        if (_containerTitle != null) _containerTitle.Visible = false;
        if (_craftingLayer != null) _craftingLayer.Visible = false;
        if (_craftingPanel != null) _craftingPanel.Visible = false;
        if (_toolBenchPanel != null) _toolBenchPanel.Visible = false;
        if (_kilnPanel != null) _kilnPanel.Visible = false;
        if (_stationTabBar != null) _stationTabBar.Visible = false;
        if (_skillTreePanel != null) _skillTreePanel.Visible = false;
        if (_baPointsPanel != null) _baPointsPanel.Visible = false;

        float gridW = HotbarSize * SlotSize + (HotbarSize - 1) * SlotGap;
        float invHalfW = (gridW + 32f) / 2f;
        float targetLeft = enteringSkillTrees
            ? -invHalfW - 10f - WorkbenchPanelWidth
            : invHalfW + 10f;
        float targetRight = targetLeft + WorkbenchPanelWidth;

        // Keep the outgoing view visible until the equipment panel reaches the other side.
        if (_equipmentPanel != null)
            _equipmentPanel.Visible = true;

        if (_skillTreeTransitionTween != null && _skillTreeTransitionTween.IsRunning())
            _skillTreeTransitionTween.Kill();

        _skillTreeTransitionTween = CreateTween();
        _skillTreeTransitionTween.SetParallel(true);
        _skillTreeTransitionTween.SetTrans(Tween.TransitionType.Cubic);
        _skillTreeTransitionTween.SetEase(Tween.EaseType.Out);

        if (_equipmentPanel != null)
        {
            _skillTreeTransitionTween.TweenProperty(
                _equipmentPanel, "offset_left", targetLeft, SkillTreeSlideDuration);
            _skillTreeTransitionTween.TweenProperty(
                _equipmentPanel, "offset_right", targetRight, SkillTreeSlideDuration);
        }

        if (_skillTreeModeButton != null)
        {
            float hatSlotCenterX = targetLeft + (271f - SlotSize - 8f) + SlotSize * 0.5f;
            _skillTreeModeButton.Text = enteringSkillTrees ? "IN" : "ST";
            _skillTreeTransitionTween.TweenProperty(
                _skillTreeModeButton, "offset_left", hatSlotCenterX - 28f, SkillTreeSlideDuration);
            _skillTreeTransitionTween.TweenProperty(
                _skillTreeModeButton, "offset_right", hatSlotCenterX + 28f, SkillTreeSlideDuration);
            _skillTreeTransitionTween.TweenProperty(
                _skillTreeModeButton, "offset_top",
                -180f - 82f + InventoryVerticalShift + 28f, SkillTreeSlideDuration);
            _skillTreeTransitionTween.TweenProperty(
                _skillTreeModeButton, "offset_bottom",
                -180f - 82f + InventoryVerticalShift + 56f, SkillTreeSlideDuration);
        }

        _skillTreeTransitionTween.Finished += () =>
        {
            _skillTreeTransitioning = false;
            RefreshInventorySidePanelVisibility();
            if (!_skillTreeMode)
                UpdateCraftingProximity();
        };
    }

    // =========================================================================
    // CREATIVE MENU
    // =========================================================================

    private void BuildCreativeMenu()
    {
        _creativeMenuLayer = new CanvasLayer();
        _creativeMenuLayer.Layer = 12;

        GetTree().Root.CallDeferred(
            "add_child",
            _creativeMenuLayer
        );

        _creativeMenu =
            new CreativeMenu();

        float w =
            CreativeMenu.TotalWidth;

        float h =
            CreativeMenu.TotalHeight;

        _creativeMenu.AnchorLeft   = 0.5f;
        _creativeMenu.AnchorRight  = 0.5f;
        _creativeMenu.AnchorTop    = 0.5f;
        _creativeMenu.AnchorBottom = 0.5f;

        _creativeMenu.OffsetLeft =
            -w / 2f;

        _creativeMenu.OffsetRight =
            w / 2f;

        // Match the container layout: the item catalog sits directly above
        // the main inventory, leaving both side panels visible.
        _creativeMenu.OffsetTop =
            -190f - h + InventoryVerticalShift;

        _creativeMenu.OffsetBottom =
            -190f + InventoryVerticalShift;

        _creativeMenu.Visible = false;

        _creativeMenu.OnItemChosen +=
            OnCreativeItemChosen;

        _creativeMenuLayer.CallDeferred(
            "add_child",
            _creativeMenu
        );

        _creativeMenu.CallDeferred(
            nameof(CreativeMenu.Init)
        );
    }

    // =========================================================================
    // STATS HUD
    // =========================================================================

    private void BuildStatsHud()
    {
        _statsHudLayer =
            new CanvasLayer();

        GetTree().Root.CallDeferred(
            "add_child",
            _statsHudLayer
        );

        _statsHud =
            new StatsHud();

        _statsHud.AnchorLeft     = 0.5f;
        _statsHud.AnchorRight    = 0.5f;
        _statsHud.AnchorTop      = 1f;
        _statsHud.AnchorBottom   = 1f;

        _statsHud.OffsetLeft     = 0f;
        _statsHud.OffsetRight    = 0f;
        _statsHud.OffsetTop      = -74f;
        _statsHud.OffsetBottom   = -74f;

        _statsHud.GrowHorizontal =
            Control.GrowDirection.Both;

        _statsHud.GrowVertical =
            Control.GrowDirection.Begin;

        _statsHud.MouseFilter =
            Control.MouseFilterEnum.Ignore;

        _statsHud.Init(_stats);

        _statsHudLayer.CallDeferred(
            "add_child",
            _statsHud
        );
    }

    // =========================================================================
    // SLOT FACTORY
    // =========================================================================

    private Panel MakeSlotPanel(int size)
    {
        var slot = new Panel();

        slot.CustomMinimumSize =
            new Vector2(size, size);

        slot.AddThemeStyleboxOverride(
            "panel",
            MakePanelStyle(
                new Color(
                    0.15f,
                    0.15f,
                    0.15f,
                    0.85f
                ),
                new Color(
                    0.4f,
                    0.4f,
                    0.4f
                )
            )
        );

        return slot;
    }

    // Display pixel-art icons at whole-number scale factors. Nearest filtering
    // alone can still make pixels uneven when (for example) a 32px icon is
    // squeezed into a 48px slot. This keeps each source pixel the same size.
    private void SetPixelIcon(TextureRect rect, Texture2D texture)
    {
        if (rect == null)
            return;

        rect.Texture = texture;
        rect.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;

        if (texture == null)
            return;

        Vector2 available = Vector2.Zero;
        if (rect.GetParent() is Control parent)
        {
            available = parent.Size;
            if (available.X < 1f || available.Y < 1f)
                available = parent.GetCombinedMinimumSize();

            // Keep the same six-pixel inset used by the original slot icons.
            available -= new Vector2(4f, 4f);
        }

        if (available.X < 1f || available.Y < 1f)
            return;

        int scaleX = Mathf.FloorToInt(available.X / texture.GetWidth());
        int scaleY = Mathf.FloorToInt(available.Y / texture.GetHeight());
        int scale = Mathf.Max(1, Mathf.Min(scaleX, scaleY));

        float drawWidth = texture.GetWidth() * scale;
        float drawHeight = texture.GetHeight() * scale;

        rect.AnchorLeft = 0.5f;
        rect.AnchorRight = 0.5f;
        rect.AnchorTop = 0.5f;
        rect.AnchorBottom = 0.5f;
        rect.OffsetLeft = -drawWidth * 0.5f;
        rect.OffsetRight = drawWidth * 0.5f;
        rect.OffsetTop = -drawHeight * 0.5f;
        rect.OffsetBottom = drawHeight * 0.5f;
        rect.StretchMode = TextureRect.StretchModeEnum.Scale;
    }

    private TextureRect MakeSlotTexRect()
    {
        var tex =
            new TextureRect();

        tex.ExpandMode =
            TextureRect.ExpandModeEnum.IgnoreSize;

        tex.StretchMode =
            TextureRect.StretchModeEnum.KeepAspectCentered;

        tex.TextureFilter =
            CanvasItem.TextureFilterEnum.Nearest;

        tex.AnchorRight  = 1f;
        tex.AnchorBottom = 1f;

        tex.OffsetLeft   = 6;
        tex.OffsetTop    = 6;
        tex.OffsetRight  = -6;
        tex.OffsetBottom = -6;

        tex.MouseFilter =
            Control.MouseFilterEnum.Ignore;

        return tex;
    }

    private BitmapFontLabel MakeCountLabel(int fontSize)
    {
        var lbl = new BitmapFontLabel();

        lbl.HorizontalAlignment =
            HorizontalAlignment.Right;

        lbl.VerticalAlignment =
            VerticalAlignment.Bottom;

        lbl.AnchorRight  = 1.0f;
        lbl.AnchorBottom = 1.0f;

        lbl.OffsetRight  = -3f;
        lbl.OffsetBottom = -3f;

        lbl.AddThemeFontSizeOverride(
            "font_size",
            fontSize
        );

        lbl.MouseFilter =
            Control.MouseFilterEnum.Ignore;

        return lbl;
    }

    private BitmapFontLabel MakeKeyHintLabel(int i)
    {
        var lbl = new BitmapFontLabel();

        lbl.Text =
            i < 9
                ? (i + 1).ToString()
                : i == 9
                    ? "0"
                    : i == 10
                        ? "-"
                        : "+";

        lbl.HorizontalAlignment =
            HorizontalAlignment.Right;

        lbl.AnchorRight = 1.0f;

        lbl.OffsetRight = -3f;
        lbl.OffsetTop   = 2f;

        lbl.AddThemeFontSizeOverride(
            "font_size",
            8
        );

        lbl.AddThemeColorOverride(
            "font_color",
            new Color(
                0.55f,
                0.55f,
                0.55f
            )
        );

        lbl.MouseFilter =
            Control.MouseFilterEnum.Ignore;

        return lbl;
    }

    private StyleBoxFlat MakePanelStyle(
        Color bg,
        Color border,
        int bw = 2)
    {
        var s =
            new StyleBoxFlat();

        s.BgColor =
            bg;

        s.BorderColor =
            border;

        s.BorderWidthTop =
            bw;

        s.BorderWidthBottom =
            bw;

        s.BorderWidthLeft =
            bw;

        s.BorderWidthRight =
            bw;

        s.CornerRadiusTopLeft     = 3;
        s.CornerRadiusTopRight    = 3;
        s.CornerRadiusBottomLeft  = 3;
        s.CornerRadiusBottomRight = 3;

        return s;
    }

    // =========================================================================
    // SLOT LOOKUP / TOOLTIP
    // =========================================================================

    
private Control GetSlotControl(int slotIndex)
{
    // Container slots
    if (_containerOpen && IsContainerSlot(slotIndex))
    {
        int containerIndex = slotIndex - TotalSlots;

        if (containerIndex >= 0 &&
            containerIndex < _containerSlotPanels.Count)
        {
            return _containerSlotPanels[containerIndex];
        }

        return null;
    }

    // Main inventory
    if (slotIndex >= 0 && slotIndex < MainInvSize)
        return _invSlotPanels[slotIndex];

    // Hotbar
    int hotbarIndex = slotIndex - MainInvSize;

    if (hotbarIndex >= 0 && hotbarIndex < HotbarSize)
        return _invHotbarSlots[hotbarIndex];

    return null;
}


    private void OnHudHotbarSlotMouseEntered(int hotbarIdx)
    {
        if (_hotbarTooltip == null)
            return;

        int slotIndex =
            MainInvSize +
            hotbarIdx;

        if (slotIndex < 0 ||
            slotIndex >= _inventory.Slots.Length)
        {
            _hotbarTooltip.HideTooltip();
            return;
        }

        var slot =
            _inventory.Slots[slotIndex];

        if (slot.IsEmpty)
        {
            _hotbarTooltip.HideTooltip();
            return;
        }

        var item =
            ItemRegistry.Instance.GetItem(
                slot.ItemId
            );

        bool isCopiedSpecial = false;
        string copiedInfo = null;
        if (_creativePickedBlockStates.TryGetValue(hotbarIdx, out BlockState copiedState) &&
            copiedState.BlockId == slot.ItemId)
        {
            isCopiedSpecial = true;
            copiedInfo = BuildCreativeStateCopyInfo(copiedState);
        }

        _hotbarTooltip.ShowFor(
            item,
            _hotbarSlots[hotbarIdx],
            slot.CurrentDurability,
            isCopiedSpecial,
            copiedInfo,
            slot.CustomName
        );
    }

    // =========================================================================
    // CREATIVE MENU VISIBILITY
    // =========================================================================

    private void ToggleCreativeMenu()
    {
        if (!_creativeMenuOpen)
        {
            // The V catalog is an extension of the inventory. If the player
            // opened it from gameplay, open the inventory underneath it too.
            _creativeMenuOpenedInventory = !_inventoryOpen;
            if (_creativeMenuOpenedInventory)
                ToggleInventory();

            _creativeMenuOpen = true;
            RefreshLevelUpChoiceVisibility();
            _creativeMenu.Visible = true;

            _hotbarLayer.Visible = false;
            if (_statsHudLayer != null)
                _statsHudLayer.Visible = false;

            CallDeferred(nameof(RefreshInventorySidePanelVisibility));
            Input.MouseMode = Input.MouseModeEnum.Visible;
            return;
        }

        _creativeMenuOpen = false;
        RefreshLevelUpChoiceVisibility();
        _creativeMenu.Visible = false;

        // Only close the inventory if the catalog was the thing that opened it.
        if (_creativeMenuOpenedInventory)
        {
            _creativeMenuOpenedInventory = false;
            ToggleInventory();
        }
        else
        {
            // The player already had the inventory open before pressing V.
            CallDeferred(nameof(RefreshInventorySidePanelVisibility));
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
    }

    // =========================================================================
    // SLOT VISUAL REFRESH
    // =========================================================================

    private string GetSlotCounterText(InventorySlot slot, out Color textColor)
    {
        textColor = Colors.White;
        if (slot == null || slot.IsEmpty)
            return "";
        ItemResource item = ItemRegistry.Instance?.GetItem(slot.ItemId);
        if (item != null && item.MagazineSize > 0)
        {
            textColor = new Color(0.62f, 0.62f, 0.62f, 1f);
            return slot.AmmoInMagazine.ToString();
        }
        return slot.Count > 1 ? slot.Count.ToString() : "";
    }

    private int GetVisibleHotbarSlotCount()
    {
        int visible = GameModeManager.Instance?.IsStory == true ? 3 : HotbarSize;
        if (HasPerk("perk_mule_kick"))
            visible++;
        return Mathf.Clamp(visible, 1, HotbarSize);
    }

    private void RefreshHotbarLayout()
    {
        int visible = GetVisibleHotbarSlotCount();
        if (_lastVisibleHotbarCount == visible)
            return;
        _lastVisibleHotbarCount = visible;

        for (int i = 0; i < HotbarSize; i++)
        {
            bool show = i < visible;
            if (_hotbarSlots[i] != null)
                _hotbarSlots[i].Visible = show;
            if (_invHotbarSlots[i] != null)
                _invHotbarSlots[i].Visible = show;
        }

        float width = visible * SlotSize + (visible - 1) * SlotGap;
        if (_hotbarHudContainer != null)
        {
            _hotbarHudContainer.OffsetLeft = -width * 0.5f;
            _hotbarHudContainer.OffsetRight = width * 0.5f;
        }
        _xpHudBarWidth = width;
        if (_xpProgressBar != null)
        {
            _xpProgressBar.OffsetLeft = -width * 0.5f;
            _xpProgressBar.OffsetRight = width * 0.5f;
        }
        if (_xpHudFill != null)
            _xpHudFill.OffsetLeft = -width * 0.5f;
        if (_xpHudHoverArea != null)
        {
            _xpHudHoverArea.OffsetLeft = -width * 0.5f;
            _xpHudHoverArea.OffsetRight = width * 0.5f;
        }
        if (_xpHudLabel != null)
        {
            _xpHudLabel.OffsetLeft = width * 0.5f - 64f;
            _xpHudLabel.OffsetRight = width * 0.5f;
        }

        if (_selectedSlot >= visible)
            _selectedSlot = visible - 1;
        RefreshExperienceBar();
        UpdateHotbarSelectionBorder();
        if (_inventory?.Slots != null && _inventory.Slots.Length > MainInvSize + _selectedSlot)
        {
            InventorySlot selected = _inventory.Slots[MainInvSize + _selectedSlot];
            _selectedBlockId = selected == null || selected.IsEmpty ? "" : selected.ItemId;
            UpdateHeldItemVisual();
        }
    }

    private void RefreshAllSlotVisuals()
    {
        RefreshHotbarLayout();
        for (int i = 0; i < MainInvSize; i++)
        {
            var s =
                _inventory.Slots[i];

            SetPixelIcon(
                _invSlotPanels[i].GetChild<TextureRect>(0),
                s.IsEmpty ? null : GetItemIcon(s.ItemId, s.Count)
            );

            _invSlotLabels[i].Text = GetSlotCounterText(s, out Color slotCountColor);
            _invSlotLabels[i].FontColor = slotCountColor;
        }

        for (int i = 0; i < HotbarSize; i++)
        {
            var s =
                _inventory.Slots[
                    MainInvSize + i
                ];

            var icon =
                s.IsEmpty
                    ? null
                    : GetItemIcon(s.ItemId, s.Count);

            SetPixelIcon(_hotbarSlots[i].GetChild<TextureRect>(0), icon);
            SetPixelIcon(_invHotbarSlots[i].GetChild<TextureRect>(0), icon);

            string t = GetSlotCounterText(s, out Color slotCountColor);
            _hotbarLabels[i].Text = t;
            _invHotbarLabels[i].Text = t;
            _hotbarLabels[i].FontColor = slotCountColor;
            _invHotbarLabels[i].FontColor = slotCountColor;
        }

        var sel =
            _inventory.Slots[
                MainInvSize + _selectedSlot
            ];

        _selectedBlockId =
            sel.IsEmpty
                ? ""
                : sel.ItemId;

        UpdateHotbarSelectionBorder();
        UpdateCursorVisual();
        RefreshContainerSlotVisuals();
        UpdateHeldItemVisual();
    }

    private void UpdateHotbarSelectionBorder()
    {
        for (int i = 0; i < HotbarSize; i++)
        {
            bool selected =
                i == _selectedSlot;

            var border =
                selected
                    ? new Color(1f, 1f, 1f)
                    : new Color(0.3f, 0.3f, 0.3f);

            int bw =
                selected
                    ? 3
                    : 2;

            if (_hotbarSlots[i] == null || _invHotbarSlots[i] == null)
                continue;

            _hotbarSlots[i]
                .AddThemeStyleboxOverride(
                    "panel",
                    MakePanelStyle(
                        new Color(
                            0.15f,
                            0.15f,
                            0.15f,
                            0.85f
                        ),
                        border,
                        bw
                    )
                );

            _invHotbarSlots[i]
                .AddThemeStyleboxOverride(
                    "panel",
                    MakePanelStyle(
                        new Color(
                            0.15f,
                            0.15f,
                            0.15f,
                            0.85f
                        ),
                        border,
                        bw
                    )
                );
        }
    }

    private void UpdateCursorVisual()
    {
        if (_heldSlot.IsEmpty)
        {
            _cursorPanel.Visible = false;
            return;
        }

        SetPixelIcon(
            _cursorTex,
            GetItemIcon(_heldSlot.ItemId, _heldSlot.Count)
        );

        _cursorLabel.Text = GetSlotCounterText(_heldSlot, out Color cursorCountColor);
        _cursorLabel.FontColor = cursorCountColor;

        _cursorPanel.Visible =
            _inventoryOpen;
    }

    private void FireChanged()
{
    _inventory.OnInventoryChanged?.Invoke();

    if (_containerOpen)
    {
        RefreshContainerSlotVisuals();
        ContainerManager.Instance?.SaveContainers();
    }
}
}