// UPDATED FILE - replaces ItemTooltip.cs
//
// Fixes two bugs:
// 1. The background box was anchor-stretched to a fixed tiny CustomMinimumSize
//    (150x10) instead of sizing to fit its actual text content, so it showed
//    as a thin bar with the real text overflowing outside it.
// 2. ShowFor() only ever displayed the item's static MaxDurability template
//    value - it never had a way to show a specific tool INSTANCE's current
//    wear, so the durability line could never actually change/update.
//    ShowFor() now takes an optional currentDurability parameter for that.

using Godot;
using System;
using System.Collections.Generic;

public partial class ItemTooltip : Control
{
    private static readonly Dictionary<string, Color> ItemTitleColorCache = new();
    private static readonly Color SpecialTitleColor = new Color(0.72f, 0.38f, 1.0f);
    private CanvasLayer     _tooltipLayer;
    private Panel           _bg;
    private StyleBoxFlat    _tooltipStyle;
    private VBoxContainer   _vbox;
    private BitmapFontLabel _titleLabel;
    private BitmapFontLabel _miningRow;
    private BitmapFontLabel _cooldownRow;
    private BitmapFontLabel _damageRow;
    private BitmapFontLabel _durabilityRow;
    private BitmapFontLabel _reloadRow;
    private BitmapFontLabel _descriptionRow;
    private readonly List<BitmapFontLabel> _extraDescriptionRows = new();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore; // never blocks input - it's just a readout
        Visible = false;
        ZIndex = 100;

        // Tooltips live on their own high canvas layer. A high ZIndex alone
        // cannot beat a different CanvasLayer (for example EquipmentPanel).
        _tooltipLayer = new CanvasLayer { Layer = 100 };
        GetTree().Root.AddChild(_tooltipLayer);

        _bg = new Panel();
        _bg.Visible = false;
        _bg.ZIndex = 1000;
        // No CustomMinimumSize here - size is set explicitly after content
        // updates, in ResizeBackground(), based on what the text actually needs.
        var s = new StyleBoxFlat();
        _tooltipStyle = s;
        s.BgColor         = new Color(0.05f, 0.08f, 0.10f, 0.96f);
        s.BorderColor     = new Color(0.25f, 0.65f, 0.75f); // cyan-ish, matches the reference image
        s.BorderWidthTop  = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft     = 4; s.CornerRadiusTopRight    = 4;
        s.CornerRadiusBottomLeft  = 4; s.CornerRadiusBottomRight = 4;
        _bg.AddThemeStyleboxOverride("panel", s);
        _tooltipLayer.AddChild(_bg);

        // NOT anchor-stretched - sized naturally by its children's content,
        // which is what lets us read its real size back out afterward.
        _vbox = new VBoxContainer();
        _vbox.Position = new Vector2(8f, 6f);
        _vbox.AddThemeConstantOverride("separation", 3);
        _bg.AddChild(_vbox);

        _titleLabel = new BitmapFontLabel();
        _titleLabel.AddThemeFontSizeOverride("font_size", 10);
        _titleLabel.HorizontalAlignment = HorizontalAlignment.Left;
        _titleLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.85f, 0.95f));
        _vbox.AddChild(_titleLabel);

        _miningRow     = MakeRow(_vbox);
        _cooldownRow   = MakeRow(_vbox);
        _damageRow     = MakeRow(_vbox);
        _durabilityRow = MakeRow(_vbox);
        _reloadRow = MakeRow(_vbox);
        _descriptionRow = MakeRow(_vbox);
        _descriptionRow.Visible = false;
    }

    private BitmapFontLabel MakeRow(VBoxContainer parent)
    {
        var lbl = new BitmapFontLabel();
        lbl.HorizontalAlignment = HorizontalAlignment.Left;
        lbl.AddThemeFontSizeOverride("font_size", 10);
        lbl.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));
        parent.AddChild(lbl);
        return lbl;
    }

    private Control _anchor;

    public override void _Process(double delta)
    {
        // The tooltip panel is hosted on a global canvas layer so it can
        // outdraw every inventory side panel. Hide it if its owning UI panel
        // becomes hidden or leaves the visible tree.
        if (_bg != null && _bg.Visible && !IsVisibleInTree())
            _bg.Visible = false;
    }

    // Call on hover, passing the slot/socket Control itself (not a mouse
    // position) - the tooltip anchors to that control and appears just
    // below it, flipping to appear above if there isn't room below (e.g.
    // the hotbar sits right at the bottom of the screen). currentDurability
    // is the specific tool INSTANCE's remaining durability (e.g. from an
    // InventorySlot) - pass null (or omit) when there isn't a specific
    // instance yet (like a fresh Tool Bench craft preview), which shows
    // max/max.
    public void ShowFor(ItemResource item, Control anchor, int? currentDurability = null, bool specialOverride = false, string specialInfo = null, string customName = null)
    {
        if (item == null) { HideTooltip(); return; }
        _anchor = anchor;

        _titleLabel.Text = string.IsNullOrWhiteSpace(customName) ? item.DisplayName : customName;
        bool isSpecial = specialOverride || IsSpecialItem(item);
        _titleLabel.FontColor = isSpecial ? SpecialTitleColor : GetItemTitleColor(item);
        Color itemTextColor = _titleLabel.FontColor;
        bool useColorText = SettingsManager.Instance?.UseColorText ?? true;
        // Creative state copies always retain their purple identity, even when
        // ordinary item color text is disabled.
        Color displayTitleColor = (useColorText || isSpecial) ? itemTextColor : new Color(0.4f, 0.85f, 0.95f);
        Color displayInfoColor = useColorText ? itemTextColor : new Color(0.85f, 0.85f, 0.85f);
        _titleLabel.FontColor = displayTitleColor;
        if (_tooltipStyle != null)
            _tooltipStyle.BorderColor = displayTitleColor;
        _miningRow.FontColor = displayInfoColor;
        _cooldownRow.FontColor = displayInfoColor;
        _damageRow.FontColor = displayInfoColor;
        _durabilityRow.FontColor = displayInfoColor;
        _reloadRow.FontColor = displayInfoColor;
        _descriptionRow.FontColor = displayInfoColor;
        // Tools show ability names only beneath their title, not descriptions.
        bool isTool = ToolDefinition.IsTool(item.ItemId);
        bool isGun = item.MagazineSize > 0;
        string descriptionText = isSpecial
            ? (!string.IsNullOrWhiteSpace(specialInfo) ? specialInfo : item.Description)
            : "";
        if (isTool)
        {
            var abilityNames = new List<string>();
            foreach (string traitId in item.GetToolTraitIds())
            {
                string abilityName = traitId.ToLowerInvariant() switch
                {
                    "looter" or "looting" => "Looter",
                    "sharp" => "Sharp",
                    "unbreaking" => "Unbreaking",
                    "silk" => "Silk",
                    "speed" => "Speed",
                    _ => ""
                };
                if (!string.IsNullOrEmpty(abilityName) && !abilityNames.Contains(abilityName))
                    abilityNames.Add(abilityName);
            }
            descriptionText = string.Join(", ", abilityNames);
        }
        SetDescriptionText(descriptionText);

        // Only tools show mining/cooldown/damage rows - a raw material
        // (like flint sitting in a socket) just shows its name.

        _miningRow.Visible   = isTool || isGun;
        _cooldownRow.Visible = isTool || isGun;
        _damageRow.Visible   = isTool || isGun;
        _reloadRow.Visible   = isGun;
        if (isGun)
        {
            _miningRow.Text = $\"{ \"Magazine\".PadRight(8)}: {item.MagazineSize}\";
            _cooldownRow.Text = $\"{ \"Fire rate\".PadRight(8)}: {Mathf.Max(0.01f, item.FireIntervalSeconds):0.00}s\";
            _damageRow.Text = $\"{ \"Damage\".PadRight(8)}: {item.FireDamage:0.0}\";
            _reloadRow.Text = $\"{ \"Reload\".PadRight(8)}: {Mathf.Max(0.01f, item.ReloadDurationSeconds):0.00}s\";
            string ammoName = string.IsNullOrWhiteSpace(item.AmmoTypeId)
                ? \"Unknown\"
                : item.AmmoTypeId.Replace(\"_\", \" \");
            descriptionText = \"Ammo: \" + ammoName;
            SetDescriptionText(descriptionText);
        }
        else if (isTool)
        {
            // Show the same values the gameplay systems actually use.
            // MiningPower is pixels advanced per swing with the correct tool;
            // mining cooldown is the shared continuous-mining interval;
            // combat damage includes the tool family's base damage and the
            // crafted material's damage modifier.
            float effectiveCooldown = ToolDefinition.MiningSwingInterval;
            effectiveCooldown /= 1f + item.GetToolTraitMagnitude("speed");

            _miningRow.Text   = $"{ "Pixels".PadRight(8)}: {Mathf.Max(1, item.MiningPower)}";
            _cooldownRow.Text = $"{ "Cooldown".PadRight(8)}: {effectiveCooldown:0.00}s";
            _damageRow.Text   = $"{ "Damage".PadRight(8)}: {ToolDefinition.GetCombatDamage(item.ItemId):0.0}";
        }

        _durabilityRow.Visible = item.HasDurability;
        if (item.HasDurability)
        {
            int current = currentDurability ?? item.MaxDurability;
            _durabilityRow.Text = $"{ "Dura".PadRight(8)}: {current}/{item.MaxDurability}";
        }

        Visible = true;
        _bg.Visible = true;

        // Deferred so the labels' text (set just above) has already been
        // through a layout pass and GetCombinedMinimumSize() is accurate -
        // ResizeBackground both sizes the box AND positions it relative to
        // the anchor, since it needs the real size to decide above-vs-below.
        CallDeferred(nameof(ResizeBackground));
    }

    private static bool IsSpecialItem(ItemResource item)
    {
        if (item?.Tags == null)
            return false;

        foreach (string tag in item.Tags)
        {
            if (string.Equals(tag, "special", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tag, "rarity:special", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tag, "type:special", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static Color GetItemTitleColor(ItemResource item)
    {
        if (item == null)
            return new Color(0.4f, 0.85f, 0.95f);

        // Tomato is deliberately vivid red even if its resource has no icon
        // assigned during runtime registration.
        if (string.Equals(item.ItemId, "tomato", StringComparison.OrdinalIgnoreCase))
        {
            Color tomatoRed = new Color(0.95f, 0.20f, 0.17f);
            ItemTitleColorCache[item.ItemId] = tomatoRed;
            return tomatoRed;
        }

        if (ItemTitleColorCache.TryGetValue(item.ItemId ?? "", out Color cached))
            return cached;

        if (item.Icon == null)
        {
            // A few virtual/system items have no dedicated PNG. Give them
            // a stable per-item tint rather than making every one cyan.
            unchecked
            {
                uint hash = 2166136261u;
                string id = item.ItemId ?? item.DisplayName ?? "item";
                foreach (char ch in id)
                {
                    hash ^= char.ToLowerInvariant(ch);
                    hash *= 16777619u;
                }

                float r = 0.58f + ((hash & 0xFF) / 255f) * 0.30f;
                float g = 0.58f + (((hash >> 8) & 0xFF) / 255f) * 0.30f;
                float b = 0.58f + (((hash >> 16) & 0xFF) / 255f) * 0.30f;
                Color fallback = new Color(r, g, b);
                ItemTitleColorCache[item.ItemId ?? ""] = fallback;
                return fallback;
            }
        }

        Color result = new Color(0.4f, 0.85f, 0.95f);
        Image image = item.Icon.GetImage();
        if (image != null && !image.IsEmpty())
        {
            double red = 0, green = 0, blue = 0, weightTotal = 0;
            int stepX = Math.Max(1, image.GetWidth() / 32);
            int stepY = Math.Max(1, image.GetHeight() / 32);

            for (int y = 0; y < image.GetHeight(); y += stepY)
            {
                for (int x = 0; x < image.GetWidth(); x += stepX)
                {
                    Color pixel = image.GetPixel(x, y);
                    if (pixel.A < 0.35f)
                        continue;

                    float max = Mathf.Max(pixel.R, Mathf.Max(pixel.G, pixel.B));
                    float min = Mathf.Min(pixel.R, Mathf.Min(pixel.G, pixel.B));
                    float saturation = max <= 0.001f ? 0f : (max - min) / max;
                    if (saturation < 0.22f || max < 0.22f)
                        continue;

                    double weight = pixel.A * saturation * max;
                    red += pixel.R * weight;
                    green += pixel.G * weight;
                    blue += pixel.B * weight;
                    weightTotal += weight;
                }
            }

            if (weightTotal > 0)
            {
                result = new Color(
                    (float)(red / weightTotal),
                    (float)(green / weightTotal),
                    (float)(blue / weightTotal)
                );
                result = result.Lerp(Colors.White, 0.16f);
            }
            else
            {
                // Neutral icons (stone, paper, bone, etc.) still get a
                // matching grey/white tint instead of falling back to cyan.
                double neutralR = 0, neutralG = 0, neutralB = 0, neutralWeight = 0;
                for (int y = 0; y < image.GetHeight(); y += stepY)
                {
                    for (int x = 0; x < image.GetWidth(); x += stepX)
                    {
                        Color pixel = image.GetPixel(x, y);
                        if (pixel.A < 0.35f)
                            continue;

                        neutralR += pixel.R * pixel.A;
                        neutralG += pixel.G * pixel.A;
                        neutralB += pixel.B * pixel.A;
                        neutralWeight += pixel.A;
                    }
                }

                if (neutralWeight > 0)
                {
                    result = new Color(
                        (float)(neutralR / neutralWeight),
                        (float)(neutralG / neutralWeight),
                        (float)(neutralB / neutralWeight)
                    );
                    result = result.Lerp(Colors.White, 0.2f);
                }
            }
        }

        ItemTitleColorCache[item.ItemId ?? ""] = result;
        return result;
    }

    private void ResizeBackground()
    {
        Vector2 contentSize = _vbox.GetCombinedMinimumSize();
        Vector2 boxSize     = contentSize + new Vector2(16f, 12f); // 8px left/right + 6px top/bottom margins
        _bg.Size = boxSize;

        if (_anchor == null || !IsInstanceValid(_anchor)) return;

        Vector2 anchorPos  = _anchor.GlobalPosition;
        Vector2 anchorSize = _anchor.Size;
        Vector2 viewport   = GetViewport().GetVisibleRect().Size;
        const float gap = 4f;

        // Centered below the slot by default; flip above it if that would
        // run past the bottom of the screen.
        float x      = anchorPos.X; // left edge flush with the icon's left edge - tooltip grows right/down from there, not centered
        float yBelow = anchorPos.Y + anchorSize.Y + gap;
        float y      = (yBelow + boxSize.Y <= viewport.Y) ? yBelow : (anchorPos.Y - boxSize.Y - gap);

        x = Mathf.Clamp(x, 4f, Mathf.Max(4f, viewport.X - boxSize.X - 4f)); // keep it on-screen horizontally too

        _bg.Position = new Vector2(x, y);
    }

    public void ShowText(string title, string description, Control anchor, Color? preferredColor = null)
    {
        _anchor = anchor;
        _titleLabel.Text = title ?? "";
        bool useColorText = SettingsManager.Instance?.UseColorText ?? true;
        Color itemTextColor = preferredColor ?? new Color(0.4f, 0.85f, 0.95f);
        Color textColor = useColorText ? itemTextColor : new Color(0.4f, 0.85f, 0.95f);
        _titleLabel.FontColor = textColor;
        if (_tooltipStyle != null)
            _tooltipStyle.BorderColor = textColor;
        _descriptionRow.FontColor = useColorText ? itemTextColor : new Color(0.85f, 0.85f, 0.85f);
        _miningRow.FontColor = _descriptionRow.FontColor;
        _cooldownRow.FontColor = _descriptionRow.FontColor;
        _damageRow.FontColor = _descriptionRow.FontColor;
        _durabilityRow.FontColor = _descriptionRow.FontColor;
        _miningRow.Visible = false;
        _cooldownRow.Visible = false;
        _damageRow.Visible = false;
        _durabilityRow.Visible = false;
        _reloadRow.Visible = false;
        SetDescriptionText(description);
        Visible = true;
        _bg.Visible = true;
        CallDeferred(nameof(ResizeBackground));
    }

    private void SetDescriptionText(string text)
    {
        foreach (var row in _extraDescriptionRows)
        {
            if (GodotObject.IsInstanceValid(row))
            {
                _vbox.RemoveChild(row);
                row.QueueFree();
            }
        }
        _extraDescriptionRows.Clear();

        string[] lines = (text ?? "").Replace("\r", "").Split('\n');
        _descriptionRow.Text = lines.Length > 0 ? lines[0] : "";
        _descriptionRow.Visible = !string.IsNullOrWhiteSpace(_descriptionRow.Text);

        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
                continue;

            var row = MakeRow(_vbox);
            row.FontColor = _descriptionRow.FontColor;
            row.Text = lines[i];
            _extraDescriptionRows.Add(row);
        }
    }

    public void HideTooltip()
    {
        Visible = false;
        if (_bg != null && GodotObject.IsInstanceValid(_bg))
            _bg.Visible = false;
    }

    public override void _ExitTree()
    {
        if (_tooltipLayer != null && GodotObject.IsInstanceValid(_tooltipLayer))
            _tooltipLayer.QueueFree();
    }
}