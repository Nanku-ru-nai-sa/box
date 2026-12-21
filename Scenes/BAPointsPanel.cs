using Godot;

public partial class BAPointsPanel : Panel
{
    public CheckBox DisplayOption { get; private set; }

    public BAPointsPanel()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Build();
    }

    private void Build()
    {
        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0.5f;
        AnchorBottom = 0.5f;
        OffsetLeft = 405.5f;
        OffsetRight = 676.5f;
        OffsetTop = -133.5f;
        OffsetBottom = 205.5f;

        AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.16f, 0.115f, 0.045f, 0.98f),
            new Color(0.72f, 0.59f, 0.29f), 2));

        var title = new BitmapFontLabel
        {
            Text = "BA POINTS",
            Position = new Vector2(16f, 14f),
            Size = new Vector2(200f, 24f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 14);
        title.AddThemeColorOverride("font_color", new Color(0.92f, 0.77f, 0.40f));
        AddChild(title);

        DisplayOption = new CheckBox
        {
            Position = new Vector2(226f, 14f),
            CustomMinimumSize = new Vector2(23f, 23f),
            Size = new Vector2(23f, 23f),
            TooltipText = "BA Points display option (function coming later)",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        UiAtlasTextures.ApplyCheckBox(DisplayOption, 4);
        DisplayOption.AddThemeConstantOverride("icon_max_width", 20);
        AddChild(DisplayOption);
    }

    private static StyleBoxFlat MakeStyle(Color background, Color border, int width)
    {
        return new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
            BorderWidthTop = width,
            BorderWidthBottom = width,
            BorderWidthLeft = width,
            BorderWidthRight = width,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3
        };
    }
}
