using Godot;
using System;
using System.Collections.Generic;

// Browsable panel listing every item in the game (via ItemRegistry), with
// category tabs (still sourced from ItemCatalog's categories.json, which
// is purely display-grouping metadata - ItemRegistry has no concept of
// categories) and a live search box. Doesn't touch inventory logic
// itself — it just fires OnItemChosen and lets Player.cs decide what to
// do with that (give it to the player). Opened with the V key while in
// Create mode; see Player.cs's ToggleCreativeMenu().
public partial class CreativeMenu : Panel
{
    // itemId, count. Click picks up one item for dragging; Shift-click grants a full stack.
    public event Action<string, int> OnItemChosen;

    // Match the main inventory exactly: 12 columns by 4 visible rows.
    public const int Columns      = 12;
    public const int VisibleRows  = 4;
    private const int SlotSize    = 56;
    private const int SlotGap     = 5;
    private const float Pad       = 16f;
    private const float TabH      = 28f;
    private const float SearchH   = 28f;
    private const float SectionGap = 6f;

    // Player.cs reads these to center the panel before Init() builds the
    // actual contents, so the on-screen size is known up front.
    public static float TotalWidth =>
        Columns * SlotSize + (Columns - 1) * SlotGap + Pad * 2f;

    public static float TotalHeight =>
        Pad + TabH + SectionGap + SearchH + SectionGap
        + (VisibleRows * SlotSize + (VisibleRows - 1) * SlotGap) + Pad;

    private HFlowContainer _tabBar;
    private LineEdit       _searchBox;
    private ScrollContainer _scroll;
    private GridContainer  _grid;

    private string _activeCategory = ItemCatalog.AllCategory;
    private string _searchText     = "";

    private readonly Dictionary<string, Texture2D> _iconCache = new();
    private ItemTooltip _itemTooltip;

    public void Init()
    {
        BuildLayout();
        RefreshTabs();
        RefreshGrid();
    }

    private void BuildLayout()
    {
        float gridW = Columns * SlotSize + (Columns - 1) * SlotGap;
        float gridH = VisibleRows * SlotSize + (VisibleRows - 1) * SlotGap;

        AddThemeStyleboxOverride("panel",
            MakePanelStyle(new Color(0.08f, 0.08f, 0.08f, 0.95f), new Color(0.5f, 0.5f, 0.5f)));

        _tabBar = new HFlowContainer();
        _tabBar.Position = new Vector2(Pad, Pad);
        _tabBar.Size     = new Vector2(gridW, TabH);
        AddChild(_tabBar);

        _searchBox = new LineEdit();
        _searchBox.PlaceholderText = "Search items...";
        _searchBox.Position = new Vector2(Pad, Pad + TabH + SectionGap);
        _searchBox.Size     = new Vector2(gridW, SearchH);
        _searchBox.TextChanged += OnSearchChanged;
        AddChild(_searchBox);

        _scroll = new ScrollContainer();
        _scroll.Position = new Vector2(Pad, Pad + TabH + SectionGap + SearchH + SectionGap);
        _scroll.Size     = new Vector2(gridW, gridH);
        _scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        AddChild(_scroll);

        _grid = new GridContainer();
        _grid.Columns = Columns;
        _grid.AddThemeConstantOverride("h_separation", SlotGap);
        _grid.AddThemeConstantOverride("v_separation", SlotGap);
        _scroll.AddChild(_grid);

        
        // Reuse the exact same styled hover tooltip as inventory and hotbar.
        _itemTooltip = new ItemTooltip();
        AddChild(_itemTooltip);
    }

    private void RefreshTabs()
    {
        foreach (Node child in _tabBar.GetChildren()) child.QueueFree();

        var categories = new List<string> { ItemCatalog.AllCategory };
        categories.AddRange(ItemCatalog.GetAllCategoryNames());

        foreach (var cat in categories)
        {
            var btn = new BitmapFontButton();
            btn.Text           = cat;
            btn.ToggleMode     = true;
            btn.ButtonPressed  = cat == _activeCategory;
            string capturedCat = cat;
            btn.Pressed += () =>
            {
                _activeCategory = capturedCat;
                RefreshTabs();
                RefreshGrid();
            };
            _tabBar.AddChild(btn);
        }
    }

    private void OnSearchChanged(string text)
    {
        _searchText = text.Trim().ToLowerInvariant();
        RefreshGrid();
    }

    private void RefreshGrid()
    {
        _itemTooltip?.HideTooltip();
        foreach (Node child in _grid.GetChildren()) child.QueueFree();

        foreach (var item in ItemRegistry.Instance.GetAllItems())
        {
            string id = item.ItemId;

            if (_activeCategory != ItemCatalog.AllCategory &&
                ItemCatalog.GetCategory(id) != _activeCategory)
                continue;

            if (_searchText.Length > 0 &&
                !id.ToLowerInvariant().Contains(_searchText) &&
                !item.DisplayName.ToLowerInvariant().Contains(_searchText))
                continue;

            _grid.AddChild(MakeItemSlot(item));
        }
    }

    private Panel MakeItemSlot(ItemResource item)
    {
        string itemId = item.ItemId;
        var slot = new Panel();
        slot.CustomMinimumSize = new Vector2(SlotSize, SlotSize);
        slot.TooltipText       = "";
        slot.MouseFilter       = Control.MouseFilterEnum.Stop;
        slot.AddThemeStyleboxOverride("panel",
            MakePanelStyle(new Color(0.15f, 0.15f, 0.15f, 0.85f), new Color(0.4f, 0.4f, 0.4f)));
        slot.MouseEntered += () =>
        {
            slot.AddThemeStyleboxOverride("panel",
                MakePanelStyle(new Color(0.2f, 0.2f, 0.2f, 0.85f), new Color(0.75f, 0.75f, 0.75f)));
            _itemTooltip?.ShowFor(item, slot);
        };
        slot.MouseExited += () =>
        {
            slot.AddThemeStyleboxOverride("panel",
                MakePanelStyle(new Color(0.15f, 0.15f, 0.15f, 0.85f), new Color(0.4f, 0.4f, 0.4f)));
            _itemTooltip?.HideTooltip();
        };

        var tex = new TextureRect();
        tex.Texture       = GetIcon(item);
        tex.ExpandMode    = TextureRect.ExpandModeEnum.IgnoreSize;
        tex.StretchMode   = TextureRect.StretchModeEnum.Scale;
        tex.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        tex.MouseFilter   = Control.MouseFilterEnum.Ignore;

        // Keep source pixels on whole-number boundaries. Stretching a 16px
        // icon to the available 44px area scales each source pixel by 2.75,
        // which makes the art look uneven/warped. Use the largest integer
        // scale that fits and center the result in the slot instead.
        int sourceWidth = tex.Texture == null ? 16 : Mathf.Max(1, tex.Texture.GetWidth());
        int sourceHeight = tex.Texture == null ? 16 : Mathf.Max(1, tex.Texture.GetHeight());
        int pixelScale = Mathf.Max(1,
            Mathf.FloorToInt(44f / Mathf.Max(sourceWidth, sourceHeight)));
        tex.Size = new Vector2(sourceWidth * pixelScale, sourceHeight * pixelScale);
        tex.Position = (new Vector2(SlotSize, SlotSize) - tex.Size) * 0.5f;
        slot.AddChild(tex);

        string capturedId = itemId;
        slot.GuiInput += (InputEvent ev) => OnSlotInput(ev, capturedId);
        return slot;
    }

    private void OnSlotInput(InputEvent ev, string itemId)
    {
        if (ev is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                // A normal click picks up one item for cursor dragging.
                // Shift-click grants a full stack, as requested.
                OnItemChosen?.Invoke(itemId, Input.IsKeyPressed(Key.Shift) ? 100 : 1);
            }
            else if (mb.ButtonIndex == MouseButton.Right)
            {
                OnItemChosen?.Invoke(itemId, 1);
            }
        }
    }

    // Same fallback chain as GetItemIcon in Player.cs: prefer an Icon
    // already set on the ItemResource (crafted tools), then a matching
    // file in Assets/Textures/Items/, then the "unknown item" placeholder
    // rather than showing a blank slot.
    private Texture2D GetIcon(ItemResource item)
    {
        if (_iconCache.TryGetValue(item.ItemId, out var cached))
            return cached;

        string stickPath = $"res://Assets/Textures/Items/stick/{item.ItemId}.png";
        Texture2D tex = ResourceLoader.Exists(stickPath)
            ? ResourceLoader.Load<Texture2D>(stickPath)
            : null;

        string textureId = item.ItemId switch
        {
            "wheat_seed" => "wheat_seeds",
            "corn_seed" => "corn_seeds",
            "tomato_seed" => "tomato_seeds",
            _ => item.ItemId
        };

        if (tex == null)
        {
            string itemPath = FindItemTexturePath("res://Assets/Textures/Items", textureId);
            if (!string.IsNullOrEmpty(itemPath) && ResourceLoader.Exists(itemPath))
                tex = ResourceLoader.Load<Texture2D>(itemPath);
        }

        if (tex == null && item.ItemId == "sapling")
        {
            const string plantPath = "res://Assets/Textures/Plants/sapling.png";
            if (ResourceLoader.Exists(plantPath))
                tex = ResourceLoader.Load<Texture2D>(plantPath);
        }

        if (tex == null)
            tex = item.Icon;

        if (tex == null)
            tex = ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Items/tool/chalk/unknown.png"
            );

        _iconCache[item.ItemId] = tex;
        return tex;
    }

    private string FindItemTexturePath(string folderPath, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return "";

        DirAccess dir = DirAccess.Open(folderPath);
        if (dir == null)
            return "";

        foreach (string fileName in dir.GetFiles())
        {
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;

            string baseName = System.IO.Path.GetFileNameWithoutExtension(fileName);
            if (string.Equals(baseName, itemId, StringComparison.OrdinalIgnoreCase))
            {
                string fullPath = $"{folderPath}/{fileName}";
                if (ResourceLoader.Exists(fullPath))
                    return fullPath;
            }
        }

        foreach (string directoryName in dir.GetDirectories())
        {
            string nestedPath = FindItemTexturePath($"{folderPath}/{directoryName}", itemId);
            if (!string.IsNullOrEmpty(nestedPath))
                return nestedPath;
        }

        return "";
    }

    private StyleBoxFlat MakePanelStyle(Color bg, Color border, int bw = 2)
    {
        var s = new StyleBoxFlat();
        s.BgColor         = bg;    s.BorderColor       = border;
        s.BorderWidthTop  = bw;    s.BorderWidthBottom = bw;
        s.BorderWidthLeft = bw;    s.BorderWidthRight  = bw;
        s.CornerRadiusTopLeft = 3; s.CornerRadiusTopRight    = 3;
        s.CornerRadiusBottomLeft = 3; s.CornerRadiusBottomRight = 3;
        return s;
    }
}