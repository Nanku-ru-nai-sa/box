using Godot;
using System;

// EquipmentPanel — gear/appearance slot layout, plus a simple text readout of
// the player's core stats (Health / Stamina / Mana) in the panel's reserved
// bottom space. Slots are still placeholder-only (no equip logic yet); the
// stats readout is live and updates whenever PlayerStats changes.

public partial class EquipmentPanel : Control
{
    // Column 1 = actual gear (will affect stats/movement later)
    private static readonly string[] GearLabels = { "Helmet", "Armor", "Belt", "Boots" };
    // Column 2 = cosmetic appearance layer
    private static readonly string[] ApparelLabels = { "Hat", "Shirt", "Pants", "Boots" };

    private const int SlotSz  = 56;
    private const int SlotGap = 5;
    private const int PanelW  = 271;
    private const int PanelH  = 356;

    private Panel _bg;
    private ItemTooltip _itemTooltip;
    public Panel[] GearSlots    { get; private set; } = new Panel[4];
    public Panel[] ApparelSlots { get; private set; } = new Panel[4];

    public event Action<InputEvent, int> GearSlotInput;
    private readonly string[] _gearItemIds = new string[4];
    private readonly BitmapFontLabel[] _gearItemLabels = new BitmapFontLabel[4];
    private readonly TextureRect[] _gearItemIcons = new TextureRect[4];

    public string GetGearSlotItem(int index)
    {
        return index >= 0 && index < _gearItemIds.Length
            ? _gearItemIds[index]
            : "";
    }

    public void SetGearSlotItem(int index, string itemId)
    {
        if (index < 0 || index >= _gearItemIds.Length)
            return;

        _gearItemIds[index] = itemId ?? "";
        bool hasItem = !string.IsNullOrEmpty(itemId);
        ItemResource item = hasItem ? ItemRegistry.Instance?.GetItem(itemId) : null;
        Texture2D icon = GetGearItemIcon(itemId, item);

        if (_gearItemIcons[index] != null)
        {
            PixelIconLayout.Fit(_gearItemIcons[index], icon,
                new Vector2(SlotSz, SlotSz), 6f);
            _gearItemIcons[index].Visible = icon != null;
        }

        if (_gearItemLabels[index] != null)
        {
            string displayName = !hasItem
                ? GearLabels[index]
                : item?.DisplayName ?? itemId;
            _gearItemLabels[index].Text = displayName;
            _gearItemLabels[index].Visible = !hasItem || icon == null;
        }
    }

    private static Texture2D GetGearItemIcon(string itemId, ItemResource item)
    {
        if (item?.Icon != null)
            return item.Icon;

        if (string.IsNullOrEmpty(itemId))
            return null;

        // Match Creative Menu's icon lookup: search nested item texture
        // folders too, then use the shared unknown-item artwork as a fallback.
        string texturePath = FindItemTexturePath(
            "res://Assets/Textures/Items",
            itemId);

        if (!string.IsNullOrEmpty(texturePath) && ResourceLoader.Exists(texturePath))
            return ResourceLoader.Load<Texture2D>(texturePath);

        if (itemId == "sapling")
        {
            const string plantPath = "res://Assets/Textures/Plants/sapling.png";
            if (ResourceLoader.Exists(plantPath))
                return ResourceLoader.Load<Texture2D>(plantPath);
        }

        const string fallbackPath =
            "res://Assets/Textures/Items/tool/chalk/unknown.png";
        return ResourceLoader.Exists(fallbackPath)
            ? ResourceLoader.Load<Texture2D>(fallbackPath)
            : null;
    }

    private static string FindItemTexturePath(string folderPath, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return "";

        using DirAccess dir = DirAccess.Open(folderPath);
        if (dir == null)
            return "";

        foreach (string fileName in dir.GetFiles())
        {
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;

            string baseName = fileName.Substring(0, fileName.Length - 4);
            if (string.Equals(baseName, itemId, StringComparison.OrdinalIgnoreCase))
            {
                string fullPath = $"{folderPath}/{fileName}";
                if (ResourceLoader.Exists(fullPath))
                    return fullPath;
            }
        }

        foreach (string directoryName in dir.GetDirectories())
        {
            string nestedPath = FindItemTexturePath(
                $"{folderPath}/{directoryName}",
                itemId);
            if (!string.IsNullOrEmpty(nestedPath))
                return nestedPath;
        }

        return "";
    }

    public Godot.Collections.Array GetGearSaveData()
    {
        var saved = new Godot.Collections.Array();
        foreach (string itemId in _gearItemIds)
            saved.Add(itemId ?? "");
        return saved;
    }

    public void LoadGearSaveData(Godot.Collections.Array saved)
    {
        if (saved == null) return;
        for (int i = 0; i < _gearItemIds.Length; i++)
        {
            string itemId = i < saved.Count ? (string)saved[i] : "";
            SetGearSlotItem(i, itemId);
        }
    }

    private PlayerStats _stats;
    private BitmapFontLabel _healthLabel;
    private BitmapFontLabel _staminaLabel;
    private BitmapFontLabel _manaLabel;
    private BitmapFontLabel _levelLabel;

    private CanvasLayer _previewLayer;
    private SubViewportContainer _previewContainer;
    private Control _previewClickArea;
    private SubViewport _previewViewport;
    private Camera3D _previewCamera;
    private Node3D _previewPivot;
    private Node3D _previewHeadPivot;
    private float _previewTargetYaw;
    private float _previewTargetHeadYaw;
    private float _previewTargetPitch;
    private bool _previewLookInitialized;
    private Node3D _previewRightShoulderPivot;
    private Node3D _previewRightElbowPivot;
    private float _previewWaveTimer;
    private const float PreviewWaveDuration = 1.5f;

    // Called by Player before this node enters the tree (same pattern as
    // CraftingPanel.Init) — stores the reference; _Ready() reads it once
    // building the stats section, and events keep it live afterward.
    public void Init(PlayerStats stats)
    {
        _stats = stats;
        if (_stats == null) return;

        _stats.LevelChanged += OnLevelChanged;
        UpdateLevelLabel(_stats.Level);
    }

    public override void _ExitTree()
    {
        if (_stats != null)
        {
            _stats.LevelChanged -= OnLevelChanged;
        }

        // The preview uses a separate root CanvasLayer, so explicitly clean
        // it up when the equipment panel leaves the tree.
        if (_previewLayer != null && GodotObject.IsInstanceValid(_previewLayer))
            _previewLayer.QueueFree();
    }

    private void OnLevelChanged(int level) => UpdateLevelLabel(level);

    private void UpdateLevelLabel(int level)
    {
        if (_levelLabel != null)
            _levelLabel.Text = $"Level: {level}";
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(PanelW, PanelH);
        Size = CustomMinimumSize;

        BuildExternalTitle();
        BuildEquipmentSlots();
        BuildAppearanceSlots();
        BuildStatsSection();

        if (_stats != null)
            UpdateLevelLabel(_stats.Level);
    }

    // The equipment panel only displays the character level. Core stat values
    // remain in the HUD and are intentionally not repeated here.
    private void BuildStatsSection()
    {
        _levelLabel = MakeStatLabel();
        _levelLabel.Text = $"Level: {_stats?.Level ?? 1}";
        _levelLabel.Position = new Vector2(8f, PanelH - 27f);
        _levelLabel.Size = new Vector2(PanelW - 16f, 19f);
        _levelLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _levelLabel.VerticalAlignment = VerticalAlignment.Center;
        AddChild(_levelLabel);
    }

    private BitmapFontLabel MakeStatLabel()
    {
        var lbl = new BitmapFontLabel();
        lbl.AddThemeFontSizeOverride("font_size", 12);
        lbl.AddThemeColorOverride("font_color", new Color(0.8f, 0.8f, 0.8f));
        lbl.MouseFilter = MouseFilterEnum.Ignore;
        return lbl;
    }

    private TextureRect MakeTexRect()
    {
        var tex = new TextureRect();
        tex.ExpandMode    = TextureRect.ExpandModeEnum.IgnoreSize;
        tex.StretchMode   = TextureRect.StretchModeEnum.KeepAspectCentered;
        tex.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        tex.AnchorRight   = 1f; tex.AnchorBottom = 1f;
        tex.OffsetLeft    = 6f; tex.OffsetTop    = 6f;
        tex.OffsetRight   = -6f; tex.OffsetBottom = -6f;
        tex.MouseFilter   = MouseFilterEnum.Ignore;
        return tex;
    }

    private void BuildColumn(string[] labels, int columnIndex, Panel[] target)
    {
        bool isGearColumn = ReferenceEquals(target, GearSlots);
        float startX = columnIndex == 0
            ? 8f
            : PanelW - SlotSz - 8f;
        float startY = 14f;

        for (int i = 0; i < labels.Length; i++)
        {
            var slot = new Panel();
            slot.Position           = new Vector2(startX, startY + i * (SlotSz + SlotGap));
            slot.CustomMinimumSize  = new Vector2(SlotSz, SlotSz);
            slot.Size               = new Vector2(SlotSz, SlotSz);
            slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.4f, 0.4f, 0.4f)));
            slot.MouseFilter        = MouseFilterEnum.Stop;
            slot.MouseEntered += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.7f,0.7f,0.7f)));
            slot.MouseExited  += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.4f,0.4f,0.4f)));
            if (isGearColumn)
            {
                int tooltipIndex = i;
                slot.MouseEntered += () =>
                {
                    string itemId = _gearItemIds[tooltipIndex];
                    if (!string.IsNullOrEmpty(itemId))
                        _itemTooltip?.ShowFor(ItemRegistry.Instance?.GetItem(itemId), slot);
                };
                slot.MouseExited += () => _itemTooltip?.HideTooltip();
            }
            AddChild(slot);

            if (isGearColumn)
            {
                var itemIcon = MakeTexRect();
                itemIcon.Visible = false;
                slot.AddChild(itemIcon);
                _gearItemIcons[i] = itemIcon;
            }

            var lbl = new BitmapFontLabel();
            lbl.Text        = labels[i];
            if (isGearColumn)
                _gearItemLabels[i] = lbl;
            lbl.Position    = new Vector2(2f, 2f);
            lbl.AddThemeFontSizeOverride("font_size", 8);
            lbl.AddThemeColorOverride("font_color", new Color(0.55f, 0.55f, 0.55f));
            lbl.MouseFilter = MouseFilterEnum.Ignore;
            slot.AddChild(lbl);

            target[i] = slot;

            if (isGearColumn)
            {
                // Capture this slot's index, not the for-loop variable.
                // Without a local copy every click can report the final loop index.
                int slotIndex = i;
                slot.GuiInput += ev => GearSlotInput?.Invoke(ev, slotIndex);
            }
        }
    }

    private StyleBoxFlat MakeSlotStyle(Color border)
    {
        var s = new StyleBoxFlat();
        s.BgColor         = new Color(0.15f, 0.15f, 0.15f, 0.85f);
        s.BorderColor     = border;
        s.BorderWidthTop  = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft     = 3; s.CornerRadiusTopRight    = 3;
        s.CornerRadiusBottomLeft  = 3; s.CornerRadiusBottomRight = 3;
        return s;
    }
}