using Godot;
using System;

public partial class SkillTreePanel : Panel
{
    private const float SlotSize = 56f;
    private const float SlotGap = 5f;
    private const float TreeWidth = SlotSize * 3f + SlotGap * 2f;
    // The frame border is 2px thick, so add it to the desired 5px visible inset.
    private const float FrameOutset = SlotGap + 2f;
    private const float FrameGap = SlotGap;
    private const float TreeHeight = 339f;

    private static readonly Color RaceAccent = new Color(0.38f, 0.78f, 0.43f);
    private static readonly Color ClassAccent = new Color(0.30f, 0.57f, 0.92f);
    private static readonly Color RaceFill = new Color(0.075f, 0.19f, 0.095f, 0.98f);
    private static readonly Color ClassFill = new Color(0.065f, 0.13f, 0.24f, 0.98f);
    private static readonly Color SlotFill = new Color(0.12f, 0.14f, 0.17f, 0.98f);

    private static readonly string[] SaberOptions = { "Saber", "Paladin", "Knight" };
    private static readonly string[] RangerOptions = { "Ranger", "Beastling", "Sniper" };
    private static readonly string[] WeaverOptions = { "Weaver", "Cleric", "Aged" };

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
        string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase)
            ? "???"
            : race.ToUpperInvariant();

        string selectedClass = string.IsNullOrWhiteSpace(character?.Class)
            ? "SABER"
            : character.Class.ToUpperInvariant();
        if (selectedClass == "ARCHER")
            selectedClass = "RANGER";

        string[] activeOptions = selectedClass switch
        {
            "RANGER" => RangerOptions,
            "WEAVER" => WeaverOptions,
            _ => SaberOptions
        };

        // The four framed trees fill the exact horizontal space between the
        // equipment panel (when switched to Skill Trees) and the BA Points panel.
        // Each frame keeps a five-pixel visible gap between the slot edges and the inside edge of its 2px border.
        float contentWidth = (TreeWidth + FrameOutset * 2f) * 4f + FrameGap * 3f;

        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0.5f;
        AnchorBottom = 0.5f;
        OffsetLeft = -383.5f;
        OffsetRight = 399.5f;
        OffsetTop = -180f + 46.5f;
        OffsetBottom = 159f + 46.5f;

        // Keep only the four colored tree frames; remove the large dark backing panel.
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        for (int treeIndex = 0; treeIndex < 4; treeIndex++)
        {
            bool isRace = treeIndex == 0;
            string treeTitle = isRace ? $"RACE: {raceDisplay}" : activeOptions[treeIndex - 1];
            Color accent = isRace ? RaceAccent : ClassAccent;
            Color fill = isRace ? RaceFill : ClassFill;

            var tree = new Panel
            {
                Position = new Vector2(treeIndex * (TreeWidth + FrameOutset * 2f + FrameGap), 0f),
                Size = new Vector2(TreeWidth + FrameOutset * 2f, TreeHeight),
                MouseFilter = MouseFilterEnum.Ignore
            };
            tree.AddThemeStyleboxOverride("panel", MakeStyle(
                fill, accent, 2));
            AddChild(tree);

            // Match EquipmentPanel's external title: text sits above the slot column.
            var titleLabel = new BitmapFontLabel
            {
                Text = treeTitle,
                Position = new Vector2(FrameOutset, -14f),
                Size = new Vector2(TreeWidth, 14f),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            titleLabel.AddThemeFontSizeOverride("font_size", 10);
            titleLabel.AddThemeColorOverride("font_color", accent);
            tree.AddChild(titleLabel);

            var connectors = new Node2D { Position = new Vector2(FrameOutset, 14f) };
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
                new Vector2(xs[1], ys[1]), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1]),
                new Vector2(xs[0], ys[2]), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[1]),
                new Vector2(xs[2], ys[2]), accent);
            AddConnector(connectors, new Vector2(xs[0], ys[2]),
                new Vector2(xs[1], ys[3]), accent);
            AddConnector(connectors, new Vector2(xs[2], ys[2]),
                new Vector2(xs[1], ys[3]), accent);
            AddConnector(connectors, new Vector2(xs[1], ys[3]),
                new Vector2(xs[1], ys[4]), accent);

            var grid = new GridContainer
            {
                Columns = 3,
                Position = new Vector2(FrameOutset, 14f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            grid.AddThemeConstantOverride("h_separation", (int)SlotGap);
            grid.AddThemeConstantOverride("v_separation", (int)SlotGap);

            for (int slotIndex = 0; slotIndex < 15; slotIndex++)
            {
                string nodeText = isRace && slotIndex == 7 ? raceDisplay : "";

                var node = new Panel
                {
                    CustomMinimumSize = new Vector2(SlotSize, SlotSize),
                    Size = new Vector2(SlotSize, SlotSize),
                    MouseFilter = MouseFilterEnum.Ignore
                };
                node.AddThemeStyleboxOverride("panel", MakeStyle(
                    SlotFill, new Color(accent.R, accent.G, accent.B, 0.68f), 2));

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
                    label.AddThemeColorOverride("font_color", new Color(0.86f, 0.9f, 0.88f));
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
