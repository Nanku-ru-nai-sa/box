using Godot;
using System;

public partial class SkillTreePanel : Panel
{
    private const float SlotSize = 56f;
    private const float SlotGap = 5f;
    private const float TreeWidth = SlotSize * 3f + SlotGap * 2f;
    private const float TreeHeight = 339f;
    private static readonly Color RaceColor = new Color(0.28f, 0.62f, 0.92f);
    private static readonly Color ClassColor = new Color(0.38f, 0.78f, 0.43f);

    public SkillTreePanel()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Build();
    }

    private void Build()
    {
        float contentWidth = TreeWidth * 4f + SlotGap * 3f;
        float panelWidth = contentWidth + 32f;

        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0.5f;
        AnchorBottom = 0.5f;
        OffsetLeft = -panelWidth / 2f;
        OffsetRight = panelWidth / 2f;
        OffsetTop = -180f + 46.5f;
        OffsetBottom = 159f + 46.5f;

        AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.055f, 0.065f, 0.075f, 0.97f),
            new Color(0.42f, 0.46f, 0.5f), 2));

        for (int i = 0; i < 4; i++)
        {
            bool isRace = i == 0;
            Color accent = isRace ? RaceColor : ClassColor;
            string title = i switch
            {
                0 => "RACE",
                1 => "CLASS I",
                2 => "CLASS II",
                _ => "CLASS III"
            };

            var tree = new Panel
            {
                Position = new Vector2(16f + i * (TreeWidth + SlotGap), 0f),
                Size = new Vector2(TreeWidth, TreeHeight),
                MouseFilter = MouseFilterEnum.Ignore
            };
            tree.AddThemeStyleboxOverride("panel", MakeStyle(
                new Color(0.075f, 0.085f, 0.095f, 0.98f), accent, 2));
            AddChild(tree);

            var header = new Panel
            {
                Position = new Vector2(2f, 2f),
                Size = new Vector2(TreeWidth - 4f, 23f),
                MouseFilter = MouseFilterEnum.Ignore
            };
            header.AddThemeStyleboxOverride("panel", MakeStyle(
                new Color(accent.R, accent.G, accent.B, 0.16f), accent, 1));
            tree.AddChild(header);

            var titleLabel = new BitmapFontLabel
            {
                Text = title,
                AnchorRight = 1f,
                AnchorBottom = 1f,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            titleLabel.AddThemeFontSizeOverride("font_size", 10);
            titleLabel.AddThemeColorOverride("font_color", accent);
            header.AddChild(titleLabel);

            // Fine connector paths sit behind the blank skill nodes, giving
            // the trees the linked, tiered look of a Borderlands-style layout.
            var connectors = new Node2D
            {
                Position = new Vector2(0f, 28f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            tree.AddChild(connectors);
            float[] xs = { SlotSize * 0.5f, SlotSize + SlotGap + SlotSize * 0.5f,
                           (SlotSize + SlotGap) * 2f + SlotSize * 0.5f };
            float[] ys = new float[5];
            for (int row = 0; row < 5; row++)
                ys[row] = row * (SlotSize + SlotGap) + SlotSize * 0.5f;

            AddConnector(connectors, new Vector2(xs[1], ys[0] + 28f),
                new Vector2(xs[1], ys[1] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1] + 28f),
                new Vector2(xs[0], ys[2] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1] + 28f),
                new Vector2(xs[2], ys[2] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[0], ys[2] + 28f),
                new Vector2(xs[1], ys[3] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[2], ys[2] + 28f),
                new Vector2(xs[1], ys[3] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[3] + 28f),
                new Vector2(xs[1], ys[4] - 28f), accent);

            var grid = new GridContainer
            {
                Columns = 3,
                Position = new Vector2(0f, 28f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            grid.AddThemeConstantOverride("h_separation", (int)SlotGap);
            grid.AddThemeConstantOverride("v_separation", (int)SlotGap);
            for (int slot = 0; slot < 15; slot++)
            {
                var node = new Panel
                {
                    CustomMinimumSize = new Vector2(SlotSize, SlotSize),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                node.AddThemeStyleboxOverride("panel", MakeStyle(
                    new Color(0.035f, 0.045f, 0.055f, 0.98f),
                    new Color(accent.R * 0.55f, accent.G * 0.55f, accent.B * 0.55f, 0.9f), 2));

                // Small inset gives each empty node a framed, icon-ready face.
                var inset = new Panel
                {
                    AnchorLeft = 0.12f,
                    AnchorRight = 0.88f,
                    AnchorTop = 0.12f,
                    AnchorBottom = 0.88f,
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                inset.AddThemeStyleboxOverride("panel", MakeStyle(
                    new Color(0.10f, 0.12f, 0.14f, 0.9f),
                    new Color(accent.R * 0.32f, accent.G * 0.32f, accent.B * 0.32f, 0.65f), 1));
                node.AddChild(inset);
                grid.AddChild(node);
            }
            tree.AddChild(grid);
        }
    }

    private static void AddConnector(Node2D parent, Vector2 from, Vector2 to, Color accent)
    {
        var line = new Line2D
        {
            Points = new Vector2[] { from, to },
            Width = 2f,
            DefaultColor = new Color(accent.R, accent.G, accent.B, 0.62f),
            Antialiased = false,
            ZIndex = -1
        };
        parent.AddChild(line);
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
            CornerRadiusTopLeft = 2,
            CornerRadiusTopRight = 2,
            CornerRadiusBottomLeft = 2,
            CornerRadiusBottomRight = 2
        };
    }
}
