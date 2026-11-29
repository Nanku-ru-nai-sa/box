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
    private const int CellSize = 6;
    private const int GlyphSize = 5;
    private const int AtlasMargin = 1;

    private Texture2D _atlas;
    private string _text = "";
    private int _pixelScale = 3;
    private Color _fontColor = Colors.White;
    private HorizontalAlignment _horizontalAlignment = HorizontalAlignment.Center;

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

    public HorizontalAlignment HorizontalAlignment
    {
        get => _horizontalAlignment;
        set
        {
            _horizontalAlignment = value;
            QueueRedraw();
        }
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        _atlas = GD.Load<Texture2D>(AtlasPath);

        if (_atlas == null)
            GD.PrintErr($"[BitmapFontLabel] Could not load font atlas: {AtlasPath}");

        UpdateMinimumSize();
        QueueRedraw();
    }

    public override Vector2 _GetMinimumSize()
    {
        if (string.IsNullOrEmpty(_text))
            return Vector2.Zero;

        float advance = CellSize * _pixelScale;
        float width = (_text.Length * advance) - _pixelScale;
        float height = GlyphSize * _pixelScale;
        return new Vector2(width, height);
    }

    public override void _Draw()
    {
        if (_atlas == null)
            return;

        if (string.IsNullOrEmpty(_text))
            return;

        float advance = CellSize * _pixelScale;
        float glyphWidth = GlyphSize * _pixelScale;
        float glyphHeight = GlyphSize * _pixelScale;
        float totalWidth = (_text.Length * advance) - _pixelScale;

        float startX = 0f;
        if (_horizontalAlignment == HorizontalAlignment.Center)
            startX = (Size.X - totalWidth) * 0.5f;
        else if (_horizontalAlignment == HorizontalAlignment.Right)
            startX = Size.X - totalWidth;

        float startY = (Size.Y - glyphHeight) * 0.5f;

        for (int i = 0; i < _text.Length; i++)
        {
            int character = _text[i];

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

            DrawTextureRectRegion(
                _atlas,
                destination,
                source,
                _fontColor
            );
        }
    }
}
