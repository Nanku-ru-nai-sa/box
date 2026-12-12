using Godot;
using System;

public partial class SkillTreePanel : Panel
{
    private const float SlotSize = 56f;
    private const float SlotGap = 5f;
    private const float TreeWidth = SlotSize * 3f + SlotGap * 2f;
    private const float TreeHeight = 339f;
    private static readonly Color RaceColor = new Color(0.38f, 0.78f, 0.43f);
    private static readonly Color ClassColor = new Color(0.30f, 0.57f, 0.92f);
    private static readonly Color BorderlandsGold = new Color(0.82f, 0.62f, 0.25f);

    private static readonly string[][] ClassBranches =
    {
        new[] { "Saber", "Paladin", "Knight" },
        new[] { "Ranger", "Beastling", "Sniper" },
        new[] { "Weaver", "Cleric", "Aged" }
    };

    public SkillTreePanel()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Build();
    }

    private void Build()
    {
        CharacterMeta character = SaveManager.Instance == null
            ? null
            : SaveManager.Instance.LoadCharacterMeta(SaveManager.Instance.ActiveCharacterId);

        string race = string.IsNullOrWhiteSpace(character?.Race) ? "Human" : character.Race;
        string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase) ? "???" : race.ToUpperInvariant();
        string selectedClass = string.IsNullOrWhiteSpace(character?.Class) ? "SABER" : character.Class.ToUpperInvariant();
        if (selectedClass == "ARCHER")
            selectedClass = "RANGER";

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
            BorderlandsGold, 2));

        for (int i = 0; i < 4; i++)
        {
            bool isRace = i == 0;
            string className = i > 0 ? new[] { "SABER", "RANGER", "WEAVER" }[i - 1] : "";
            Color accent = isRace ? RaceColor : ClassColor;
            bool isSelectedClass = !isRace && selectedClass == className;
            string title = isRace ? $"RACE: {raceDisplay}" : className;

            var tree = new Panel
            {
                Position = new Vector2(16f + i * (TreeWidth + SlotGap), 0f),
                Size = new Vector2(TreeWidth, TreeHeight),
                MouseFilter = MouseFilterEnum.Ignore
            };
            tree.AddThemeStyleboxOverride("panel", MakeStyle(
                new Color(0.075f, 0.085f, 0.095f, 0.98f),
                isSelectedClass ? BorderlandsGold : accent, isSelectedClass ? 3 : 2));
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
            titleLabel.AddThemeFontSizeOverride("font_size", 9);
            titleLabel.AddThemeColorOverride("font_color", accent);
            header.AddChild(titleLabel);

            var connectors = new Node2D { Position = new Vector2(0f, 28f) };
            tree.AddChild(connectors);
            float[] xs =
            {
                SlotSize * 0.5f,
                SlotSize + SlotGap + SlotSize * 0.5f,
                (SlotSize + SlotGap) * 2f + SlotSize * 0.5f
            };
            float[] ys = new float[5];
            for (int row = 0; row < 5; row++)
                ys[row] = row * (SlotSize + SlotGap) + SlotSize * 0.5f;

            AddConnector(connectors, new Vector2(xs[1], ys[0]),
                new Vector2(xs[1], ys[1] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1]),
                new Vector2(xs[0], ys[2] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1]),
                new Vector2(xs[2], ys[2] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[0], ys[2]),
                new Vector2(xs[1], ys[3] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[2], ys[2]),
                new Vector2(xs[1], ys[3] - 28f), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[3]),
                new Vector2(xs[1], ys[4] - 28f), accent);

            var grid = new GridContainer
            {
                Columns = 3,
                Position = new Vector2(0f, 28f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            grid.AddThemeConstantOverride("h_separation", (int)SlotGap);
            grid.AddThemeConstantOverride("v_separation", (int)SlotGap);

            for (int slotIndex = 0; slotIndex < 15; slotIndex++)
            {
                string nodeText = "";
                if (isRace && slotIndex == 7)
                    nodeText = raceDisplay;
                else if (!isRace && slotIndex < 3)
                    nodeText = ClassBranches[i - 1][slotIndex];

                var node = new Panel
                {
                    CustomMinimumSize = new Vector2(SlotSize, SlotSize),
                    Size = new Vector2(SlotSize, SlotSize),
                    MouseFilter = MouseFilterEnum.Ignore
                };
                // Match the 56x56 inventory slot footprint and framed pixel-slot look.
                node.AddThemeStyleboxOverride("panel", MakeStyle(
                    new Color(0.15f, 0.15f, 0.15f, 0.85f),
                    new Color(0.4f, 0.4f, 0.4f), 2));

                if (!string.IsNullOrEmpty(nodeText))
                {
                    var label = new BitmapFontLabel
                    {
                        Text = nodeText,
                        AnchorRight = 1f,
                        AnchorBottom = 1f,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        MouseFilter = MouseFilterEnum.Ignore
                    };
                    label.AddThemeFontSizeOverride("font_size", 8);
                    label.AddThemeColorOverride("font_color", new Color(0.82f, 0.84f, 0.86f));
                    node.AddChild(label);
                }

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
            Antialiased = false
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
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3
        };
    }
}
