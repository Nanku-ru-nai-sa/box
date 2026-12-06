using Godot;
using System;

public partial class SurvivalProgressionPanel : Control
{
    private SurvivalProgression _progression;
    private Action _onBack;
    private Panel _board;
    private Panel _woodSlot;
    private Panel _craftieSlot;
    private Line2D _connector;
    private ItemTooltip _tooltip;
    private bool _detailShown = false;
    private Control _detailSlot;
    private const int SlotSize = 56;
    private const int SlotGap = 56;

    public void Init(SurvivalProgression progression, Action onBack)
    {
        _progression = progression;
        _onBack = onBack;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        AnchorRight = 1f; AnchorBottom = 1f;
        MouseFilter = MouseFilterEnum.Stop;
        Build();
        if (_progression != null) _progression.ProgressChanged += RefreshProgress;
        CallDeferred(nameof(LayoutSlots));
        RefreshProgress();
    }

    public override void _ExitTree()
    {
        if (_progression != null) _progression.ProgressChanged -= RefreshProgress;
    }

    private void Build()
    {
        AddChild(new ColorRect { Color = new Color(0,0,0,0.72f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Stop });
        _board = new Panel { AnchorLeft = 0.055f, AnchorRight = 0.945f, AnchorTop = 0.055f, AnchorBottom = 0.945f };
        var style = new StyleBoxFlat { BgColor = new Color(0.075f,0.085f,0.09f,0.98f), BorderColor = new Color(0.42f,0.46f,0.43f), BorderWidthTop = 2, BorderWidthBottom = 2, BorderWidthLeft = 2, BorderWidthRight = 2 };
        _board.AddThemeStyleboxOverride("panel", style);
        AddChild(_board);

        var title = new BitmapFontLabel { Text = "SURVIVAL PROGRESSION", Position = new Vector2(24,18), CustomMinimumSize = new Vector2(500,30) };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.92f,0.88f,0.68f));
        _board.AddChild(title);

        var subtitle = new BitmapFontLabel { Text = "Unlock milestones to climb through the ages", Position = new Vector2(26,51), CustomMinimumSize = new Vector2(500,22) };
        subtitle.AddThemeFontSizeOverride("font_size", 9);
        subtitle.AddThemeColorOverride("font_color", new Color(0.68f,0.72f,0.68f));
        _board.AddChild(subtitle);

        var back = new BitmapFontButton { Text = "Back", PixelScale = 2, CustomMinimumSize = new Vector2(104,34), AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -128, OffsetRight = -24, OffsetTop = 18, OffsetBottom = 52 };
        back.AddThemeFontSizeOverride("font_size", 10);
        back.Pressed += () => _onBack?.Invoke();
        _board.AddChild(back);

        _connector = new Line2D { Width = 2, DefaultColor = new Color(0.66f,0.62f,0.47f,0.9f), Antialiased = true };
        _board.AddChild(_connector);
        _woodSlot = BuildSlot("oak_log", "Got Wood", "Collect any wood or log");
        _craftieSlot = BuildSlot("crafter", "Craftie", "Craft a Crafter");
        _board.AddChild(_woodSlot);
        _board.AddChild(_craftieSlot);
        _tooltip = new ItemTooltip();
        _board.AddChild(_tooltip);
    }

    private Panel BuildSlot(string itemId, string title, string objective)
    {
        var slot = new Panel { Size = new Vector2(SlotSize,SlotSize), MouseFilter = MouseFilterEnum.Stop };
        slot.AddThemeStyleboxOverride(
            "panel",
            MakeSlotStyle(
                new Color(0.15f, 0.15f, 0.15f, 0.85f),
                new Color(0.4f, 0.4f, 0.4f)
            )
        );
        var icon = new TextureRect
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 6f,
            OffsetTop = 6f,
            OffsetRight = -6f,
            OffsetBottom = -6f,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
            Texture = ItemRegistry.Instance?.GetItem(itemId)?.Icon
        };
        slot.AddChild(icon);
        var fallback = new BitmapFontLabel
        {
            Text = title == "Got Wood" ? "W" : "C",
            AnchorRight = 1, AnchorBottom = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fallback.AddThemeFontSizeOverride("font_size", 20);
        fallback.Visible = icon.Texture == null;
        slot.AddChild(fallback);
        slot.MouseEntered += () =>
        {
            _tooltip.ShowText(title, "", slot);
        };
        slot.MouseExited += () =>
        {
            _detailShown = false;
            _detailSlot = null;
            _tooltip.HideTooltip();
        };
        slot.GuiInput += (@event) =>
        {
            if (@event is InputEventMouseButton mouse &&
                mouse.Pressed &&
                mouse.ButtonIndex == MouseButton.Left)
            {
                if (_detailShown && _detailSlot == slot)
                {
                    _detailShown = false;
                    _detailSlot = null;
                    _tooltip.HideTooltip();
                }
                else
                {
                    _detailShown = true;
                    _detailSlot = slot;
                    _tooltip.ShowText(title, objective, slot);
                }
                AcceptEvent();
            }
        };
        return slot;
    }

    private StyleBoxFlat MakeSlotStyle(Color bg, Color border)
    {
        return new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3
        };
    }

    private void LayoutSlots()
    {
        if (_board == null || _woodSlot == null || _craftieSlot == null) return;
        float x = _board.Size.X * 0.5f - SlotSize * 0.5f;
        float bottomY = _board.Size.Y - 100f - SlotSize;
        _woodSlot.Position = new Vector2(x,bottomY);
        _craftieSlot.Position = new Vector2(x,bottomY-SlotSize-SlotGap);
        Vector2 top = new Vector2(x + SlotSize * 0.5f, _craftieSlot.Position.Y + SlotSize);
        Vector2 bottom = new Vector2(x + SlotSize * 0.5f, _woodSlot.Position.Y);
        Vector2[] stringPoints = new Vector2[9];
        for (int i = 0; i < stringPoints.Length; i++)
        {
            float t = i / (float)(stringPoints.Length - 1);
            stringPoints[i] = new Vector2(
                Mathf.Lerp(top.X, bottom.X, t) + Mathf.Sin(t * Mathf.Pi) * 3f,
                Mathf.Lerp(top.Y, bottom.Y, t) + Mathf.Sin(t * Mathf.Pi) * 4f);
        }
        _connector.Points = stringPoints;
    }

    private void RefreshProgress()
    {
        SetUnlocked(_woodSlot,_progression?.GotWoodUnlocked ?? false);
        SetUnlocked(_craftieSlot,_progression?.CraftieUnlocked ?? false);
    }

    private void SetUnlocked(Control slot, bool unlocked)
    {
        if (slot != null) slot.Modulate = unlocked ? Colors.White : new Color(0.48f,0.5f,0.49f,1);
    }
}
