using Godot;

/// <summary>
/// Button whose caption is rendered by BitmapFontLabel, so the font setting
/// applies to interactive controls as well as ordinary labels.
/// </summary>
public partial class BitmapFontButton : Button
{
    private BitmapFontLabel _caption;
    private string _captionText = "";
    public int PixelScale { get; set; } = 3;
    public Color CaptionColor { get; set; } = Colors.White;
    public HorizontalAlignment CaptionAlignment { get; set; } = HorizontalAlignment.Center;

    // Keep the native Godot Button text empty at all times. Its theme can
    // otherwise draw a second caption on hover/focus behind the pixel label.
    public new string Text
    {
        get => _captionText;
        set
        {
            _captionText = value ?? "";
            base.Text = "";
            if (_caption != null)
                _caption.Text = _captionText;
        }
    }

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

        if (string.IsNullOrEmpty(_captionText))
            _captionText = base.Text;
        base.Text = "";

        _caption = new BitmapFontLabel
        {
            Text = _captionText,
            PixelScale = PixelScale,
            FontColor = CaptionColor,
            HorizontalAlignment = CaptionAlignment,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        _caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _caption.OffsetLeft = 6f;
        _caption.OffsetRight = -6f;
        AddChild(_caption);
    }
}
