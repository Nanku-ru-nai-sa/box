using Godot;
using System.Collections.Generic;

public enum UiArrowDirection
{
    Up = 0,
    Down = 1,
    Left = 2,
    Right = 3
}

/// <summary>
/// Loads the tiny pixel-art UI sprite strips. All three sheets use the same
/// layout as abc.png: a one-pixel outer margin, six-pixel cells, and five-pixel
/// glyphs. Each returned icon is enlarged with nearest-neighbour sampling so
/// it stays crisp at normal UI scale.
/// </summary>
public static class UiAtlasTextures
{
    private const string ArrowAtlasPath = "res://Assets/Textures/UI/arrows.png";
    private const string CheckAtlasPath = "res://Assets/Textures/UI/check.png";
    private const string SwitchAtlasPath = "res://Assets/Textures/UI/switch.png";

    private static readonly Dictionary<string, Texture2D> Cache = new();

    public static TextureRect CreateArrow(UiArrowDirection direction, int pixelScale = 2)
    {
        int frame = (int)direction;
        var arrow = new TextureRect
        {
            Texture = GetCell(ArrowAtlasPath, frame, pixelScale),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        float size = 5f * Mathf.Max(1, pixelScale);
        arrow.Size = new Vector2(size, size);
        return arrow;
    }

    public static void ApplyCheckBox(CheckBox control, int pixelScale = 2)
    {
        if (control == null) return;
        ApplyToggleIcons(control, CheckAtlasPath, pixelScale);
    }

    public static void ApplySwitch(CheckButton control, int pixelScale = 2)
    {
        if (control == null) return;
        ApplyToggleIcons(control, SwitchAtlasPath, pixelScale);
    }

    private static void ApplyToggleIcons(Control control, string atlasPath, int pixelScale)
    {
        // Frame 0 is the empty/off state; frame 1 is checked/on.
        Texture2D off = GetCell(atlasPath, 0, pixelScale);
        Texture2D on = GetCell(atlasPath, 1, pixelScale);

        control.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        control.AddThemeIconOverride("unchecked", off);
        control.AddThemeIconOverride("checked", on);
        control.AddThemeIconOverride("unchecked_disabled", off);
        control.AddThemeIconOverride("checked_disabled", on);
        control.AddThemeConstantOverride("h_separation", 3);
    }

    private static Texture2D GetCell(string atlasPath, int frame, int pixelScale)
    {
        int scale = Mathf.Max(1, pixelScale);
        string key = $"{atlasPath}:{frame}:{scale}";
        if (Cache.TryGetValue(key, out Texture2D cached))
            return cached;

        Texture2D atlas = ResourceLoader.Load<Texture2D>(atlasPath);
        if (atlas == null)
        {
            GD.PrintErr($"UiAtlasTextures: could not load {atlasPath}");
            return null;
        }

        // Same 6x6-cell layout as the 16x16 bitmap-font atlas.
        var image = atlas.GetImage();
        var glyph = image.GetRegion(new Rect2I(1 + frame * 6, 1, 5, 5));
        glyph.Resize(5 * scale, 5 * scale, Image.Interpolation.Nearest);

        Texture2D icon = ImageTexture.CreateFromImage(glyph);
        Cache[key] = icon;
        return icon;
    }
}
