using Godot;

public partial class BAPointsPanel : Panel
{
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
        OffsetLeft = 395.5f;
        OffsetRight = 666.5f;
        OffsetTop = -133.5f;
        OffsetBottom = 205.5f;

        AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.075f, 0.07f, 0.055f, 0.97f),
            new Color(0.72f, 0.59f, 0.29f), 2));

        var title = new BitmapFontLabel
        {
            Text = "BA POINTS",
            Position = new Vector2(16f, 14f),
            Size = new Vector2(239f, 24f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 14);
        title.AddThemeColorOverride("font_color", new Color(0.92f, 0.77f, 0.40f));
        AddChild(title);

        var divider = new ColorRect
        {
            Position = new Vector2(16f, 46f),
            Size = new Vector2(239f, 2f),
            Color = new Color(0.55f, 0.45f, 0.25f, 0.8f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(divider);

        var counter = new Panel
        {
            Position = new Vector2(16f, 62f),
            Size = new Vector2(239f, 112f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        counter.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.12f, 0.105f, 0.075f, 0.98f),
            new Color(0.62f, 0.51f, 0.28f), 2));
        AddChild(counter);

        var available = new BitmapFontLabel
        {
            Text = "AVAILABLE POINTS",
            Position = new Vector2(8f, 10f),
            Size = new Vector2(223f, 20f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        available.AddThemeFontSizeOverride("font_size", 9);
        available.AddThemeColorOverride("font_color", new Color(0.78f, 0.72f, 0.57f));
        counter.AddChild(available);

        var count = new BitmapFontLabel
        {
            Text = "0",
            Position = new Vector2(8f, 30f),
            Size = new Vector2(223f, 65f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        count.AddThemeFontSizeOverride("font_size", 30);
        count.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.48f));
        counter.AddChild(count);

        var spentTitle = new BitmapFontLabel
        {
            Text = "SPENT",
            Position = new Vector2(16f, 192f),
            Size = new Vector2(239f, 18f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        spentTitle.AddThemeFontSizeOverride("font_size", 9);
        spentTitle.AddThemeColorOverride("font_color", new Color(0.70f, 0.69f, 0.62f));
        AddChild(spentTitle);

        var spentValue = new BitmapFontLabel
        {
            Text = "0",
            Position = new Vector2(16f, 214f),
            Size = new Vector2(239f, 26f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        spentValue.AddThemeFontSizeOverride("font_size", 14);
        spentValue.AddThemeColorOverride("font_color", new Color(0.88f, 0.84f, 0.72f));
        AddChild(spentValue);

        var note = new BitmapFontLabel
        {
            Text = "POINTS EARNED THROUGH\nBADASS CHALLENGES",
            Position = new Vector2(16f, 276f),
            Size = new Vector2(239f, 42f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        note.AddThemeFontSizeOverride("font_size", 8);
        note.AddThemeColorOverride("font_color", new Color(0.58f, 0.57f, 0.50f));
        AddChild(note);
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
