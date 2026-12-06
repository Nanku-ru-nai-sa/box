using Godot;
using System;

public partial class SurvivalProgressionPanel : Control
{
    private SurvivalProgression _progression;
    private Action _onBack;
    private Panel _board;
    private Panel _gotWoodNode;
    private Panel _craftieNode;
    private Panel _gotWoodSlot;
    private Panel _craftieSlot;
    private Line2D _connectorLine;
    private TextureRect _gotWoodIcon;
    private TextureRect _craftieIcon;
    private BitmapFontLabel _gotWoodFallback;
    private BitmapFontLabel _craftieFallback;
    private float _time;

    public void Init(SurvivalProgression progression, Action onBack)
    {
        _progression = progression;
        _onBack = onBack;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        AnchorRight = 1f;
        AnchorBottom = 1f;
        MouseFilter = MouseFilterEnum.Stop;
        Build();
        if (_progression != null)
            _progression.ProgressChanged += RefreshProgress;
        CallDeferred(nameof(LayoutNodes));
        RefreshProgress();
    }

    public override void _ExitTree()
    {
        if (_progression != null)
            _progression.ProgressChanged -= RefreshProgress;
    }

    public override void _Process(double delta)
    {
        if (!Visible)
            return;

        _time += (float)delta;
        AnimateNode(_gotWoodNode, 0f);
        AnimateNode(_craftieNode, 1.35f);
        UpdateConnector();
    }

    private void AnimateNode(Control node, float phase)
    {
        if (node == null)
            return;
        float baseY = node == _gotWoodNode ? _gotWoodBaseY : _craftieBaseY;
        node.Position = new Vector2(node.Position.X, baseY + Mathf.Sin(_time * 1.15f + phase) * 4f);
    }

    private float _gotWoodBaseY;
    private float _craftieBaseY;

    private void Build()
    {
        var dim = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.72f),
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Stop
        };
        AddChild(dim);

        _board = new Panel();
        _board.AnchorLeft = 0.055f;
        _board.AnchorRight = 0.945f;
        _board.AnchorTop = 0.055f;
        _board.AnchorBottom = 0.945f;
        var boardStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.075f, 0.085f, 0.09f, 0.98f),
            BorderColor = new Color(0.42f, 0.46f, 0.43f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2
        };
        _board.AddThemeStyleboxOverride("panel", boardStyle);
        AddChild(_board);

        var title = new BitmapFontLabel
        {
            Text = "SURVIVAL PROGRESSION",
            Position = new Vector2(24f, 18f),
            CustomMinimumSize = new Vector2(500f, 30f)
        };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.92f, 0.88f, 0.68f));
        _board.AddChild(title);

        var subtitle = new BitmapFontLabel
        {
            Text = "Unlock milestones to climb through the ages",
            Position = new Vector2(26f, 51f),
            CustomMinimumSize = new Vector2(500f, 22f)
        };
        subtitle.AddThemeFontSizeOverride("font_size", 9);
        subtitle.AddThemeColorOverride("font_color", new Color(0.68f, 0.72f, 0.68f));
        _board.AddChild(subtitle);

        var back = new BitmapFontButton
        {
            Text = "Back",
            PixelScale = 2,
            CustomMinimumSize = new Vector2(104f, 34f),
            AnchorLeft = 1f,
            AnchorRight = 1f,
            OffsetLeft = -128f,
            OffsetRight = -24f,
            OffsetTop = 18f,
            OffsetBottom = 52f
        };
        back.AddThemeFontSizeOverride("font_size", 10);
        back.Pressed += () => _onBack?.Invoke();
        _board.AddChild(back);

        _gotWoodNode = BuildNode("Got Wood", "Collect any wood or log", "oak_log", "W");
        _craftieNode = BuildNode("Craftie", "Craft a Crafter", "crafter", "C");

        _connectorLine = new Line2D
        {
            Width = 2f,
            DefaultColor = new Color(0.66f, 0.62f, 0.47f, 0.9f),
            Antialiased = true
        };
        _board.AddChild(_connectorLine);

        _board.AddChild(_gotWoodNode);
        _board.AddChild(_craftieNode);
    }

    private Panel BuildNode(string title, string description, string iconId, string fallbackText)
    {
        var node = new Panel();
        node.CustomMinimumSize = new Vector2(220f, 132f);
        node.Size = new Vector2(220f, 132f);
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.14f, 0.13f, 0.96f),
            BorderColor = new Color(0.36f, 0.4f, 0.37f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2
        };
        node.AddThemeStyleboxOverride("panel", style);

        var slot = new Panel
        {
            Position = new Vector2(76f, 8f),
            Size = new Vector2(68f, 68f)
        };
        var slotStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.055f, 0.06f, 0.06f, 1f),
            BorderColor = new Color(0.48f, 0.5f, 0.46f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2
        };
        slot.AddThemeStyleboxOverride("panel", slotStyle);
        node.AddChild(slot);

        var icon = new TextureRect
        {
            Position = new Vector2(7f, 7f),
            Size = new Vector2(54f, 54f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        icon.Texture = ItemRegistry.Instance?.GetItem(iconId)?.Icon;
        slot.AddChild(icon);

        var fallback = new BitmapFontLabel
        {
            Text = fallbackText,
            Position = new Vector2(0f, 16f),
            Size = new Vector2(68f, 34f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fallback.AddThemeFontSizeOverride("font_size", 20);
        fallback.AddThemeColorOverride("font_color", new Color(0.78f, 0.8f, 0.72f));
        fallback.Visible = icon.Texture == null;
        slot.AddChild(fallback);

        var name = new BitmapFontLabel
        {
            Text = title,
            Position = new Vector2(8f, 80f),
            Size = new Vector2(204f, 20f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        name.AddThemeFontSizeOverride("font_size", 11);
        name.AddThemeColorOverride("font_color", new Color(0.92f, 0.9f, 0.78f));
        node.AddChild(name);

        var desc = new BitmapFontLabel
        {
            Text = description,
            Position = new Vector2(8f, 103f),
            Size = new Vector2(204f, 18f),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        desc.AddThemeFontSizeOverride("font_size", 8);
        desc.AddThemeColorOverride("font_color", new Color(0.67f, 0.7f, 0.66f));
        node.AddChild(desc);

        node.SetMeta("icon_slot", slot.GetInstanceId());
        return node;
    }

    private void LayoutNodes()
    {
        if (_board == null || _gotWoodNode == null || _craftieNode == null)
            return;

        float centerX = _board.Size.X * 0.5f - 110f;
        _craftieBaseY = Mathf.Max(130f, _board.Size.Y * 0.28f);
        _gotWoodBaseY = Mathf.Max(_craftieBaseY + 230f, _board.Size.Y - 205f);

        _craftieNode.Position = new Vector2(centerX, _craftieBaseY);
        _gotWoodNode.Position = new Vector2(centerX, _gotWoodBaseY);
    }

    private void UpdateConnector()
    {
        if (_connectorLine == null || _gotWoodNode == null || _craftieNode == null)
            return;

        Vector2 craftBottom = _craftieNode.Position + new Vector2(110f, 132f);
        Vector2 woodTop = _gotWoodNode.Position + new Vector2(110f, 0f);
        Vector2[] points = new Vector2[13];
        for (int i = 0; i < points.Length; i++)
        {
            float t = i / (float)(points.Length - 1);
            float sag = Mathf.Sin(t * Mathf.Pi) * 9f;
            points[i] = new Vector2(
                Mathf.Lerp(craftBottom.X, woodTop.X, t) + Mathf.Sin(t * Mathf.Pi * 2f) * 2f,
                Mathf.Lerp(craftBottom.Y, woodTop.Y, t) + sag);
        }
        _connectorLine.Points = points;
    }

    private void RefreshProgress()
    {
        bool wood = _progression?.GotWoodUnlocked ?? false;
        bool craftie = _progression?.CraftieUnlocked ?? false;
        SetNodeUnlocked(_gotWoodNode, wood);
        SetNodeUnlocked(_craftieNode, craftie);
    }

    private void SetNodeUnlocked(Panel node, bool unlocked)
    {
        if (node == null)
            return;
        node.Modulate = unlocked ? Colors.White : new Color(0.48f, 0.5f, 0.49f, 1f);
    }
}
