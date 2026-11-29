using Godot;

/// <summary>
/// Button whose caption is rendered by BitmapFontLabel, so the font setting
/// applies to interactive controls as well as ordinary labels.
/// </summary>
public partial class BitmapFontButton : Button
{
    private BitmapFontLabel _caption;
    private string _lastCaption = "";
    public int PixelScale { get; set; } = 3;
    public Color CaptionColor { get; set; } = Colors.White;

    public override void _Ready()
    {
        // Keep Godot's normal button background, hover, and click behavior,
        // but hide its built-in caption behind our font-rendered caption.
        var hiddenText = new Color(0f, 0f, 0f, 0f);
        AddThemeColorOverride("font_color", hiddenText);
        AddThemeColorOverride("font_hover_color", hiddenText);
        AddThemeColorOverride("font_pressed_color", hiddenText);
        AddThemeColorOverride("font_disabled_color", hiddenText);
        AddThemeColorOverride("font_focus_color", hiddenText);
        AddThemeFontSizeOverride("font_size", 1);

        _caption = new BitmapFontLabel
        {
            Text = Text,
            PixelScale = PixelScale,
            FontColor = CaptionColor,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        _caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _caption.OffsetLeft = 6f;
        _caption.OffsetRight = -6f;
        AddChild(_caption);
        _lastCaption = Text;
    }

    public override void _Process(double delta)
    {
        if (_caption == null || _lastCaption == Text)
            return;

        _lastCaption = Text;
        _caption.Text = Text;
    }
}
