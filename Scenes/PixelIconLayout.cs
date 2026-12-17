using Godot;

public static class PixelIconLayout
{
    // Centers pixel-art icons in a square slot without fractional scaling.
    // The same rule is used by inventory slots: choose the largest integer
    // scale that fits inside the requested inset, then center the exact pixels.
    public static void Fit(TextureRect rect, Texture2D texture, Vector2 slotSize, float inset = 6f)
    {
        if (rect == null)
            return;

        rect.Texture = texture;
        rect.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        rect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        rect.StretchMode = TextureRect.StretchModeEnum.Scale;

        if (texture == null)
            return;

        Vector2 available = slotSize - new Vector2(inset * 2f, inset * 2f);
        if (available.X < 1f || available.Y < 1f)
            return;

        float scaleX = available.X / Mathf.Max(1, texture.GetWidth());
        float scaleY = available.Y / Mathf.Max(1, texture.GetHeight());
        // The target icon areas in these panels are 44px wide. Round 44/16
        // to 3x (48px) so these match the inventory's 48px icons instead of
        // shrinking to 32px or blurring at a fractional 2.75x scale.
        int scale = Mathf.Max(1, Mathf.RoundToInt(Mathf.Min(scaleX, scaleY)));

        Vector2 drawSize = new Vector2(texture.GetWidth(), texture.GetHeight()) * scale;
        rect.AnchorLeft = 0.5f;
        rect.AnchorRight = 0.5f;
        rect.AnchorTop = 0.5f;
        rect.AnchorBottom = 0.5f;
        rect.OffsetLeft = -drawSize.X * 0.5f;
        rect.OffsetRight = drawSize.X * 0.5f;
        rect.OffsetTop = -drawSize.Y * 0.5f;
        rect.OffsetBottom = drawSize.Y * 0.5f;
        rect.PivotOffset = drawSize * 0.5f;
    }
}
