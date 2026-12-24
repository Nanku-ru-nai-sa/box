using Godot;

/// <summary>
/// Draws text from Box's 16x16 pixel-font atlas.
/// The atlas is 97x97: 5x5 glyphs, one-pixel gaps, and a one-pixel outer margin.
/// Characters use standard 8-bit ASCII atlas positions.
/// </summary>
public partial class BitmapFontLabel : Control
{
    private const string AtlasPath = "res://Assets/Textures/UI/abc.png";
    private const int AtlasColumns = 16;
    private const int GlyphSize = 5;
    private const int GlyphSpacing = 1;
    private const int CellSize = GlyphSize + GlyphSpacing;
    private const int AtlasMargin = GlyphSpacing;

    private Texture2D _atlas;
    private string _text = "";
    private int _pixelScale = 3;
    private Color _fontColor = Colors.White;
    private Color _outlineColor = Colors.Black;
    private int _outlineSize;
    private HorizontalAlignment _horizontalAlignment = HorizontalAlignment.Center;
    private VerticalAlignment _verticalAlignment = VerticalAlignment.Center;

    public BitmapFontLabel()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public static bool UseBitmapFont => SettingsManager.Instance?.UseBitmapFont ?? true;

    private string DisplayText =>
        SettingsManager.Instance?.UseCapitalLetters == false
            ? _text
            : _text.ToUpperInvariant();

    private int GetEffectivePixelScale(string displayText)
    {
        if (string.IsNullOrEmpty(displayText) || Size.X <= 0f || Size.Y <= 0f)
            return _pixelScale;

        // Shrink text to fit its actual control bounds without stretching pixels.
        float widthPerScale = displayText.Length * GlyphSize +
                              Mathf.Max(0, displayText.Length - 1) * GlyphSpacing;
        int widthScale = Mathf.FloorToInt(Size.X / widthPerScale);
        int heightScale = Mathf.FloorToInt(Size.Y / GlyphSize);
        return Mathf.Max(1, Mathf.Min(_pixelScale, Mathf.Min(widthScale, heightScale)));
    }

    private void OnSettingsChanged()
    {
        QueueRedraw();
        UpdateMinimumSize();
    }

    public string Text
    {
        get => _text;
        set
        {
            _text = value ?? "";
            UpdateMinimumSize();
            QueueRedraw();
        }
    }

    public int PixelScale
    {
        get => _pixelScale;
        set
        {
            _pixelScale = Mathf.Max(1, value);
            UpdateMinimumSize();
            QueueRedraw();
        }
    }

    public Color FontColor
    {
        get => _fontColor;
        set
        {
            _fontColor = value;
            QueueRedraw();
        }
    }

    public Color OutlineColor
    {
        get => _outlineColor;
        set
        {
            _outlineColor = value;
            QueueRedraw();
        }
    }

    // Width is measured in source-font pixels and scales with PixelScale.
    public int OutlineSize
    {
        get => _outlineSize;
        set
        {
            _outlineSize = Mathf.Clamp(value, 0, 4);
            QueueRedraw();
        }
    }

    public HorizontalAlignment TextAlignment
    {
        get => _horizontalAlignment;
        set
        {
            _horizontalAlignment = value;
            QueueRedraw();
        }
    }

    // Label-compatible alignment properties so existing menu layout code can use this control.
    public HorizontalAlignment HorizontalAlignment
    {
        get => _horizontalAlignment;
        set
        {
            _horizontalAlignment = value;
            QueueRedraw();
        }
    }

    public VerticalAlignment VerticalAlignment
    {
        get => _verticalAlignment;
        set
        {
            _verticalAlignment = value;
            QueueRedraw();
        }
    }

    public new void AddThemeFontSizeOverride(StringName name, int fontSize)
    {
        PixelScale = fontSize >= 56 ? 11 : fontSize >= 40 ? 8 : fontSize >= 28 ? 6 : fontSize >= 20 ? 4 : fontSize >= 12 ? 3 : fontSize >= 9 ? 2 : 1;
    }

    public new void AddThemeColorOverride(StringName name, Color color)
    {
        if (name == "font_color")
            FontColor = color;
    }

    public override void _Ready()
    {
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        _atlas = GD.Load<Texture2D>(AtlasPath);

        if (_atlas == null)
            GD.PrintErr($"[BitmapFontLabel] Could not load font atlas: {AtlasPath}");

        if (SettingsManager.Instance != null)
            SettingsManager.Instance.OnSettingsChanged += OnSettingsChanged;

        UpdateMinimumSize();
        QueueRedraw();
    }

    public override void _ExitTree()
    {
        if (SettingsManager.Instance != null)
            SettingsManager.Instance.OnSettingsChanged -= OnSettingsChanged;
    }

    public override Vector2 _GetMinimumSize()
    {
        string displayText = DisplayText;
        if (string.IsNullOrEmpty(displayText))
            return Vector2.Zero;

        if (!UseBitmapFont && ThemeDB.FallbackFont != null)
        {
            int fontSize = Mathf.Max(10, GlyphSize * _pixelScale);
            return ThemeDB.FallbackFont.GetStringSize(displayText, HorizontalAlignment.Left, -1, fontSize);
        }

        float advance = CellSize * _pixelScale;
        float width = (displayText.Length * advance) - _pixelScale;
        float height = GlyphSize * _pixelScale;
        return new Vector2(width, height);
    }

    public override void _Draw()
    {
        string displayText = DisplayText;
        if (string.IsNullOrEmpty(displayText))
            return;

        int drawScale = GetEffectivePixelScale(displayText);

        if (!UseBitmapFont)
        {
            DrawStandardText(displayText, drawScale);
            return;
        }

        if (_atlas == null)
            return;

        float advance = CellSize * drawScale;
        float glyphWidth = GlyphSize * drawScale;
        float glyphHeight = GlyphSize * drawScale;
        float totalWidth = (displayText.Length * advance) - drawScale;

        float startX = 0f;
        if (_horizontalAlignment == HorizontalAlignment.Center)
            startX = Mathf.Round((Size.X - totalWidth) * 0.5f);
        else if (_horizontalAlignment == HorizontalAlignment.Right)
            startX = Mathf.Round(Size.X - totalWidth);

        float startY = Mathf.Round(_verticalAlignment == VerticalAlignment.Top ? 0f : _verticalAlignment == VerticalAlignment.Bottom ? Size.Y - glyphHeight : (Size.Y - glyphHeight) * 0.5f);

        for (int i = 0; i < displayText.Length; i++)
        {
            int character = displayText[i];

            // The printable ASCII range is present in the atlas.
            // Unsupported characters are displayed as a question mark.
            if (character < 32 || character > 127)
                character = '?';

            int column = character % AtlasColumns;
            int row = character / AtlasColumns;

            Rect2 source = new Rect2(
                column * CellSize + AtlasMargin,
                row * CellSize + AtlasMargin,
                GlyphSize,
                GlyphSize
            );

            Rect2 destination = new Rect2(
                startX + i * advance,
                startY,
                glyphWidth,
                glyphHeight
            );

            if (_outlineSize > 0 && _outlineColor.A > 0f)
            {
                for (int outlineY = -_outlineSize; outlineY <= _outlineSize; outlineY++)
                {
                    for (int outlineX = -_outlineSize; outlineX <= _outlineSize; outlineX++)
                    {
                        if (outlineX == 0 && outlineY == 0)
                            continue;

                        Rect2 outlineDestination = new Rect2(
                            destination.Position + new Vector2(
                                outlineX * drawScale,
                                outlineY * drawScale),
                            destination.Size);

                        DrawTextureRectRegion(
                            _atlas,
                            outlineDestination,
                            source,
                            _outlineColor);
                    }
                }
            }

            DrawTextureRectRegion(
                _atlas,
                destination,
                source,
                _fontColor
            );
        }
    }

    private void DrawStandardText(string displayText, int drawScale)
    {
        Font font = ThemeDB.FallbackFont;
        if (font == null)
            return;

        int fontSize = Mathf.Max(10, GlyphSize * drawScale);
        float width = font.GetStringSize(displayText, HorizontalAlignment.Left, -1, fontSize).X;

        float startX = 0f;
        if (_horizontalAlignment == HorizontalAlignment.Center)
            startX = Mathf.Round((Size.X - width) * 0.5f);
        else if (_horizontalAlignment == HorizontalAlignment.Right)
            startX = Mathf.Round(Size.X - width);

        float baseline = Mathf.Round((Size.Y - font.GetHeight(fontSize)) * 0.5f + font.GetAscent(fontSize));
        if (_outlineSize > 0 && _outlineColor.A > 0f)
        {
            for (int outlineY = -_outlineSize; outlineY <= _outlineSize; outlineY++)
            {
                for (int outlineX = -_outlineSize; outlineX <= _outlineSize; outlineX++)
                {
                    if (outlineX == 0 && outlineY == 0)
                        continue;

                    DrawString(
                        font,
                        new Vector2(startX + outlineX * drawScale, baseline + outlineY * drawScale),
                        displayText,
                        HorizontalAlignment.Left,
                        -1,
                        fontSize,
                        _outlineColor);
                }
            }
        }

        DrawString(font, new Vector2(startX, baseline), displayText, HorizontalAlignment.Left, -1, fontSize, _fontColor);
    }

}
