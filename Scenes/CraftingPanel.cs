using Godot;
using System;
using System.Collections.Generic;

// CraftingPanel — integrated crafting UI.
// 2x2 is always available in inventory.
// 3x3 overlays when near/right-clicking a crafting table.
// Grid cells are real InventorySlot objects (item + count), so they behave
// like normal inventory slots: stacking, splitting, shift-click, etc.
// On close: 3x3 items return to inventory, 2x2 items stay for next open.
//
// NOTE: Clicks are NOT handled locally. Player owns the cursor/held-item
// state, so clicks are routed to Player via OnSlotClicked, and Player
// manipulates the slot directly via GetSlot(idx).

public partial class CraftingPanel : Control
{
    private Inventory _inventory;

    // Grid storage — items stay here between opens (2x2), cleared on 3x3 close
    private InventorySlot[] _grid2 = new InventorySlot[4];  // 2x2 = 4 slots
    private InventorySlot[] _grid3 = new InventorySlot[9];  // 3x3 = 9 slots

    public int GridSize { get; private set; } = 2;
    private bool _atTable = false;

    private RecipeManager.Recipe _currentMatch = null;

    // Fired when a crafting grid cell is clicked. Player subscribes and
    // handles the actual cursor/held-item interaction.
    // Params: slot index, mouse button, shift held
    public Action<int, MouseButton, bool> OnSlotClicked;
    // Fired after a learned-recipe click successfully consumes ingredients.
    // Params: resultId, resultCount
    public Action<string, int> OnLearnedCraftClicked;
    // Fired when the output slot is clicked. Params: button, shift held
    public Action<MouseButton, bool> OnOutputClicked;

    // ── UI ────────────────────────────────────────────────────────────────────
    private Panel   _bg;

    // Grid view
    private Control       _gridView;
    private Panel[]       _gridSlotPanels  = new Panel[9];
    private TextureRect[] _gridSlotTex     = new TextureRect[9];
    private BitmapFontLabel[]       _gridSlotCount   = new BitmapFontLabel[9];
    private Panel         _outputSlot;
    private TextureRect   _outputTex;
    private BitmapFontLabel         _outputCount;

    // Learned view
    private Control       _learnedView;
    private GridContainer _learnedGrid;

    public bool IsShowingLearnedRecipes => _learnedView != null && _learnedView.Visible;

    // Tooltip
    private CanvasLayer _recipeTooltipLayer;
    private Panel _tooltip;
    private BitmapFontLabel _tooltipTitle;
    private BitmapFontLabel _externalTitle;
    private VBoxContainer _tooltipIngredients;
    private VBoxContainer _tooltipContent;
    private Control _recipeTooltipAnchor;
    private ItemTooltip _itemTooltip;

    private const int SlotSz  = 56;
    private const int SlotGap = 5;
    private const int PanelW  = 271;

    // =========================================================================
    // INIT
    // =========================================================================

    public void Init(Inventory inventory)
    {
        _inventory = inventory;
        for (int i = 0; i < 4; i++) _grid2[i] = new InventorySlot();
        for (int i = 0; i < 9; i++) _grid3[i] = new InventorySlot();
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(PanelW, 339f);
        MouseFilter       = MouseFilterEnum.Stop;

        BuildBackground();
        BuildExternalTitle();
        BuildGridView();
        BuildLearnedView();
        BuildTooltip();
        _itemTooltip = new ItemTooltip();
        AddChild(_itemTooltip);
        ShowTab(true);

        if (RecipeManager.Instance != null)
            RecipeManager.Instance.OnLearnedChanged += RefreshLearnedTab;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() && _tooltip != null)
            _tooltip.Visible = false;
    }

    public override void _ExitTree()
    {
        if (RecipeManager.Instance != null)
            RecipeManager.Instance.OnLearnedChanged -= RefreshLearnedTab;
        if (_recipeTooltipLayer != null && GodotObject.IsInstanceValid(_recipeTooltipLayer))
            _recipeTooltipLayer.QueueFree();
    }

    // =========================================================================
    // GRID SIZE — called by Player on proximity/table right-click
    // =========================================================================

    public void SetGridSize(int size, bool atTable)
    {
        if (GridSize == size && _atTable == atTable) return;

        // Switching from 3x3 back to 2x2 → return 3x3 items to inventory
        if (GridSize == 3 && size == 2)
            Return3x3ToInventory();

        GridSize  = size;
        _atTable  = atTable;
        if (_externalTitle != null)
            _externalTitle.Text = atTable ? "Crafter" : "Craft";
        _currentMatch = null;

        RebuildGridSlots();
        UpdateOutput();

    }

    // Called when inventory closes while 3x3 is active — return items
    public void OnInventoryClose()
    {
        if (GridSize == 3)
        {
            Return3x3ToInventory();
            GridSize = 2;
            _atTable = false;
            RebuildGridSlots();
            UpdateOutput();
        }
        // 2x2 items stay in grid intentionally
    }

    private void Return3x3ToInventory()
    {
        for (int i = 0; i < 9; i++)
        {
            if (!_grid3[i].IsEmpty)
            {
                _inventory.AddItem(_grid3[i].ItemId, _grid3[i].Count);
                _grid3[i].Clear();
            }
        }
        _inventory.OnInventoryChanged?.Invoke();
    }

    // =========================================================================
    // BUILD UI
    // =========================================================================

    private void BuildBackground()
    {
        _bg = new Panel();
        _bg.AnchorRight  = 1f;
        _bg.AnchorBottom = 1f;
        var s = new StyleBoxFlat();
        s.BgColor              = new Color(0.08f, 0.08f, 0.10f, 0.97f);
        s.BorderColor          = new Color(0.35f, 0.35f, 0.40f);
        s.BorderWidthTop       = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft      = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft  = 4; s.CornerRadiusTopRight    = 4;
        s.CornerRadiusBottomLeft = 4; s.CornerRadiusBottomRight = 4;
        _bg.AddThemeStyleboxOverride("panel", s);
        AddChild(_bg);
    }

    private void BuildExternalTitle()
    {
        _externalTitle = new BitmapFontLabel();
        _externalTitle.Text = _atTable ? "Crafter" : "Craft";
        _externalTitle.Position = new Vector2(0f, -14f);
        _externalTitle.AddThemeFontSizeOverride("font_size", 10);
        _externalTitle.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.75f));
        _externalTitle.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_externalTitle);
    }

    private void BuildGridView()
    {
        _gridView           = new Control();
        _gridView.AnchorRight  = 1f;
        _gridView.AnchorBottom = 1f;
        _gridView.OffsetTop    = 14f;
        AddChild(_gridView);

        RebuildGridSlots();
    }

    private void RebuildGridSlots()
    {
        if (_gridView == null) return;
        foreach (Node child in _gridView.GetChildren()) child.QueueFree();

        int   size   = GridSize;
        int   count  = size * size;
        float gridPx = size * SlotSz + (size - 1) * SlotGap;
        // Keep the grid's right edge a fixed 8px inside the panel so
        // its outermost slot can sit directly beside the inventory.
        float gridX  = (PanelW - gridPx) / 2f;
        float rowH   = SlotSz + SlotGap; // 61 — one inventory row's height

        // 2x2 top row lines up with Armor/Belt (inventory row 1).
        // 3x3 takes the top 3 rows (inventory rows 0-2), so its top row is row 0.
        float startY = (size == 3) ? 0f : rowH;

        var gridContainer = new GridContainer();
        gridContainer.Columns  = size;
        gridContainer.Position = new Vector2(gridX, startY);
        gridContainer.AddThemeConstantOverride("h_separation", SlotGap);
        gridContainer.AddThemeConstantOverride("v_separation", SlotGap);
        _gridView.AddChild(gridContainer);

        for (int i = 0; i < count; i++)
        {
            var slot = MakeCraftSlot(SlotSz);
            var tex  = MakeTexRect();
            var lbl  = MakeCountLbl();
            slot.AddChild(tex); slot.AddChild(lbl);
            _gridSlotPanels[i] = slot;
            _gridSlotTex[i]    = tex;
            _gridSlotCount[i]  = lbl;
            int idx = i;
            slot.GuiInput   += (InputEvent ev) => OnGridSlotInput(ev, idx);
            slot.MouseFilter  = MouseFilterEnum.Stop;
            slot.MouseEntered += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.7f,0.7f,0.75f)));
            slot.MouseExited  += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.3f,0.3f,0.35f)));
            slot.MouseEntered += () =>
            {
                var itemSlot = GetSlot(idx);
                if (itemSlot != null && !itemSlot.IsEmpty)
                    _itemTooltip?.ShowFor(ItemRegistry.Instance?.GetItem(itemSlot.ItemId), slot, itemSlot.CurrentDurability);
            };
            slot.MouseExited += () => _itemTooltip?.HideTooltip();
            gridContainer.AddChild(slot);
        }

        for (int i = count; i < 9; i++)
        {
            _gridSlotPanels[i] = null;
            _gridSlotTex[i]    = null;
            _gridSlotCount[i]  = null;
        }

        float gridH       = size * SlotSz + (size - 1) * SlotGap;
        float gridBottom  = startY + gridH;
        int   outSz       = SlotSz;
        float outputRowY  = 253f; // hotbar row, relative to _gridView's own offset
        float outX        = (PanelW - outSz) / 2f;

        var arrow = UiAtlasTextures.CreateArrow(UiArrowDirection.Down, 2);
        arrow.Position = new Vector2(
            gridX + (gridPx - arrow.Size.X) * 0.5f,
            gridBottom + (outputRowY - gridBottom - arrow.Size.Y) * 0.5f);
        _gridView.AddChild(arrow);

        _outputSlot           = MakeCraftSlot(outSz);
        _outputSlot.Position  = new Vector2(outX, outputRowY);
        _outputTex            = MakeTexRect();
        _outputCount          = MakeCountLbl();
        _outputSlot.AddChild(_outputTex);
        _outputSlot.AddChild(_outputCount);
        _outputSlot.GuiInput   += OnOutputInput;
        _outputSlot.MouseFilter  = MouseFilterEnum.Stop;
        _outputSlot.MouseEntered += () =>
        {
            if (_currentMatch != null)
                _itemTooltip?.ShowFor(ItemRegistry.Instance?.GetItem(_currentMatch.ResultId), _outputSlot);
        };
        _outputSlot.MouseExited += () => _itemTooltip?.HideTooltip();
        _gridView.AddChild(_outputSlot);

        // Clear button — bottom-right corner of the panel.
        float clearW = 70f, clearH = 22f;
        float panelBottomLocal = 339f - 14f; // panel height minus _gridView's own top offset
        var clearBtn = new BitmapFontButton();
        clearBtn.Text              = "Clear";
        clearBtn.Position          = new Vector2(271f - clearW - 4f, panelBottomLocal - clearH - 4f);
        clearBtn.CustomMinimumSize = new Vector2(clearW, clearH);
        clearBtn.PixelScale = 2;
        clearBtn.AddThemeFontSizeOverride("font_size", 10);
        clearBtn.CaptionColor = new Color(0.62f, 0.62f, 0.62f);
        clearBtn.Pressed          += ClearGrid;
        _gridView.AddChild(clearBtn);

        RefreshGridVisuals();
        UpdateOutput();
    }

    private void BuildLearnedView()
    {
        _learnedView              = new Control();
        _learnedView.AnchorRight  = 1f;
        _learnedView.AnchorBottom = 1f;
        _learnedView.OffsetTop    = 14f;
        _learnedView.Visible      = false;

        var scroll               = new ScrollContainer();
        scroll.AnchorRight       = 1f; scroll.AnchorBottom = 1f;
        // Four 56px recipe slots with 5px gaps: exactly the same width
        // and horizontal alignment as the four workstation selector slots.
        scroll.OffsetLeft        = 16f; scroll.OffsetRight  = -16f;
        scroll.OffsetTop         = 0f; scroll.OffsetBottom = -4f;
        _learnedView.AddChild(scroll);

        _learnedGrid         = new GridContainer();
        _learnedGrid.Columns = 4;
        _learnedGrid.AddThemeConstantOverride("h_separation", SlotGap);
        _learnedGrid.AddThemeConstantOverride("v_separation", SlotGap);
        scroll.AddChild(_learnedGrid);

        AddChild(_learnedView);
        RefreshLearnedTab();
    }

    private void BuildTooltip()
    {
        _recipeTooltipLayer = new CanvasLayer { Layer = 102 };
        GetTree().Root.AddChild(_recipeTooltipLayer);
        _tooltip = new Panel();
        var ts = new StyleBoxFlat();
        ts.BgColor         = new Color(0.08f, 0.08f, 0.12f, 0.97f);
        ts.BorderColor     = new Color(0.45f, 0.45f, 0.55f);
        ts.BorderWidthTop  = 1; ts.BorderWidthBottom = 1;
        ts.BorderWidthLeft = 1; ts.BorderWidthRight  = 1;
        _tooltip.AddThemeStyleboxOverride("panel", ts);
        _tooltip.Visible     = false;
        _tooltip.MouseFilter = MouseFilterEnum.Ignore;
        _tooltip.ZIndex      = 100;

        _tooltipContent = new VBoxContainer();
        _tooltipContent.Position = new Vector2(6f, 4f);
        _tooltipContent.AddThemeConstantOverride("separation", 2);
        _tooltip.AddChild(_tooltipContent);

        _tooltipTitle = new BitmapFontLabel();
        _tooltipTitle.AddThemeFontSizeOverride("font_size", 10);
        _tooltipTitle.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.5f));
        _tooltipContent.AddChild(_tooltipTitle);

        // Ingredient icons are displayed as small slots instead of a text list.
        _tooltipIngredients = new VBoxContainer();
        _tooltipIngredients.AddThemeConstantOverride("separation", 3);
        _tooltipContent.AddChild(_tooltipIngredients);

        _recipeTooltipLayer.AddChild(_tooltip);
    }

    // =========================================================================
    // RECIPE MEMORY VIEW
    // =========================================================================

    public void ShowCraftingGrid()
    {
        ShowTab(true);
    }

    public void ShowLearnedRecipes()
    {
        RefreshLearnedTab();
        ShowTab(false);
    }

    public void ToggleRecipeMemory()
    {
        ShowTab(_learnedView.Visible);
    }

    private void ShowTab(bool grid)
    {
        _gridView.Visible = grid;
        _learnedView.Visible = !grid;
    }

    // =========================================================================
    // GRID ACCESS — used by Player for click/drag placement
    // =========================================================================

    // Direct reference to a grid cell's slot. Player mutates it in place,
    // same as it does with _inventory.Slots[i].
    public InventorySlot GetSlot(int idx)
    {
        var grid = GridSize == 3 ? _grid3 : _grid2;
        if (idx < 0 || idx >= grid.Length) return null;
        return grid[idx];
    }

    public string GetGridItem(int slotIndex)
    {
        var s = GetSlot(slotIndex);
        return (s == null || s.IsEmpty) ? "" : s.ItemId;
    }

    // Save both the hand-crafting grid and the workbench grid. Keeping both
    // arrays means changing station range or leaving the world cannot discard
    // ingredients that were already placed into either grid.
    public Godot.Collections.Dictionary GetSaveData()
    {
        return new Godot.Collections.Dictionary
        {
            ["grid2"] = SaveSlotArray(_grid2),
            ["grid3"] = SaveSlotArray(_grid3)
        };
    }

    public void LoadSaveData(Godot.Collections.Dictionary data)
    {
        if (data == null) return;
        if (data.ContainsKey("grid2") && data["grid2"].VariantType == Variant.Type.Array)
            LoadSlotArray(_grid2, data["grid2"].AsGodotArray());
        if (data.ContainsKey("grid3") && data["grid3"].VariantType == Variant.Type.Array)
            LoadSlotArray(_grid3, data["grid3"].AsGodotArray());
        RefreshGridVisuals();
        UpdateOutput();
    }

    private static Godot.Collections.Array SaveSlotArray(InventorySlot[] slots)
    {
        var saved = new Godot.Collections.Array();
        foreach (var slot in slots)
        {
            saved.Add(new Godot.Collections.Dictionary
            {
                ["id"] = slot.IsEmpty ? "" : slot.ItemId,
                ["count"] = slot.IsEmpty ? 0 : slot.Count,
                ["durability"] = slot.IsEmpty ? 0 : slot.CurrentDurability,
                ["custom_name"] = slot.IsEmpty ? "" : slot.CustomName
            });
        }
        return saved;
    }

    private static void LoadSlotArray(InventorySlot[] target, Godot.Collections.Array saved)
    {
        if (saved == null) return;
        for (int i = 0; i < target.Length; i++)
        {
            target[i].Clear();
            if (i >= saved.Count) continue;
            var entry = saved[i].AsGodotDictionary();
            string id = entry.ContainsKey("id") ? (string)entry["id"] : "";
            int count = entry.ContainsKey("count") ? (int)entry["count"] : 0;
            if (string.IsNullOrEmpty(id) || count <= 0) continue;
            target[i].ItemId = id;
            target[i].Count = count;
            target[i].CurrentDurability = entry.ContainsKey("durability") ? (int)entry["durability"] : 0;
            target[i].CustomName = entry.ContainsKey("custom_name") ? (string)entry["custom_name"] : "";
        }
    }

    public int GetActiveSlotCount() => GridSize * GridSize;

    public Panel GetSlotPanel(int i) => i < GetActiveSlotCount() ? _gridSlotPanels[i] : null;

    // Places 1 unit of itemId into slotIdx — works whether the cell is empty
    // or already holds a matching stack with room. Used for drag-across placement.
    public bool TryPlaceHeldItem(int slotIdx, string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return false;
        var slot = GetSlot(slotIdx);
        if (slot == null) return false;
        if (!slot.IsEmpty && slot.ItemId != itemId) return false;
        if (!slot.IsEmpty && slot.Count >= _inventory.MaxStackSize) return false;
        if (slot.IsEmpty) slot.ItemId = itemId;
        slot.Count++;
        RefreshGridVisuals();
        UpdateOutput();
        return true;
    }

    // Called after Player directly mutates a slot (e.g. via GetSlot) so the
    // visuals/recipe match refresh.
    public void NotifyGridChanged()
    {
        RefreshGridVisuals();
        UpdateOutput();
    }

    // =========================================================================
    // GRID INPUT — just forwards the click to Player, which owns cursor state
    // =========================================================================

    private void OnGridSlotInput(InputEvent ev, int idx)
    {
        if (!(ev is InputEventMouseButton mb && mb.Pressed)) return;
        if (mb.ButtonIndex == MouseButton.Left || mb.ButtonIndex == MouseButton.Right)
            OnSlotClicked?.Invoke(idx, mb.ButtonIndex, Input.IsKeyPressed(Key.Shift));
    }

    private void OnOutputInput(InputEvent ev)
    {
        if (!(ev is InputEventMouseButton mb && mb.Pressed)) return;
        if (mb.ButtonIndex == MouseButton.Left)
            OnOutputClicked?.Invoke(mb.ButtonIndex, Input.IsKeyPressed(Key.Shift));
    }

    // =========================================================================
    // CRAFTING LOGIC
    // =========================================================================

    // Peek at the current match's result without consuming anything.
    public bool PeekResult(out string resultId, out int resultCount)
    {
        if (_currentMatch == null) { resultId = ""; resultCount = 0; return false; }
        resultId    = _currentMatch.ResultId;
        resultCount = _currentMatch.ResultCount;
        return true;
    }

    // Consumes one craft's worth of ingredients from the grid and learns the
    // recipe. Does NOT touch the inventory or cursor — caller (Player) decides
    // where the result goes.
    public bool TryConsumeOneCraft(out string resultId, out int resultCount)
    {
        if (_currentMatch == null) { resultId = ""; resultCount = 0; return false; }
        resultId    = _currentMatch.ResultId;
        resultCount = _currentMatch.ResultCount;
        string learnId = _currentMatch.Id;

        ConsumeGrid();
        RecipeManager.Instance?.LearnRecipe(learnId);

        return true;
    }

    // Consumes exactly 1 from each occupied cell (not the whole stack) —
    // matches Minecraft: a stack of ingredients in a cell lasts multiple crafts.
    private void ConsumeGrid()
    {
        var grid = GridSize == 3 ? _grid3 : _grid2;
        foreach (var s in grid)
        {
            if (s.IsEmpty) continue;
            s.Count--;
            if (s.Count <= 0) s.Clear();
        }
        RefreshGridVisuals();
        UpdateOutput();
    }

    private void ClearGrid()
    {
        var grid = GridSize == 3 ? _grid3 : _grid2;
        foreach (var s in grid)
        {
            if (!s.IsEmpty)
            {
                _inventory.AddItem(s.ItemId, s.Count);
                s.Clear();
            }
        }
        _inventory.OnInventoryChanged?.Invoke();
        RefreshGridVisuals();
        UpdateOutput();
    }

    // =========================================================================
    // LEARNED TAB
    // =========================================================================

    private void RefreshLearnedTab()
    {
        if (_learnedGrid == null) return;
        foreach (Node child in _learnedGrid.GetChildren()) child.QueueFree();
        if (RecipeManager.Instance == null) return;

        foreach (var recipe in RecipeManager.Instance.GetLearnedRecipes())
        {
            var btn = MakeCraftSlot(SlotSz);
            btn.MouseFilter = MouseFilterEnum.Stop;

            var tex = MakeTexRect();
            PixelIconLayout.Fit(tex, GetIcon(recipe.ResultId, recipe.ResultCount),
                new Vector2(SlotSz, SlotSz), 6f);
            btn.AddChild(tex);

            var lbl = MakeCountLbl();
            lbl.Text = recipe.ResultCount > 1 ? recipe.ResultCount.ToString() : "";
            btn.AddChild(lbl);

            var cap = recipe;
            btn.GuiInput     += (InputEvent ev) => { if (IsLClick(ev)) OnLearnedSlotClicked(cap); };
            btn.MouseEntered += () => ShowRecipeTooltip(cap, btn);
            btn.MouseExited  += HideTooltip;
            _learnedGrid.AddChild(btn);
        }
    }

    private void OnLearnedSlotClicked(RecipeManager.Recipe recipe)
    {
        if (!TryConsumeIngredientsFromInventory(recipe)) return;
        OnLearnedCraftClicked?.Invoke(recipe.ResultId, recipe.ResultCount);
    }

    private bool TryConsumeIngredientsFromInventory(RecipeManager.Recipe recipe)
    {
        var needed = new Dictionary<string, int>();
        if (recipe.Shaped)
        {
            for (int r = 0; r < recipe.Pattern.GetLength(0); r++)
                for (int c = 0; c < recipe.Pattern.GetLength(1); c++)
                {
                    string item = recipe.Pattern[r, c];
                    if (!string.IsNullOrEmpty(item) && item != " ")
                        needed[item] = needed.TryGetValue(item, out int n) ? n + 1 : 1;
                }
        }
        else
        {
            foreach (var item in recipe.Ingredients)
                needed[item] = needed.TryGetValue(item, out int n) ? n + 1 : 1;
        }

        if (_inventory?.Slots == null)
            return false;

        // Reserve matching stacks before mutating anything. Category ingredients
        // such as "any_bamboo" can be fulfilled by a mixture of bamboo item IDs,
        // and one stack cannot be counted twice for two different ingredients.
        var plannedConsumption = new Dictionary<int, int>();
        foreach (var requirement in needed)
        {
            int remaining = requirement.Value;
            int slotIndex = 0;

            foreach (InventorySlot slot in _inventory.Slots)
            {
                if (slot != null && !slot.IsEmpty &&
                    RecipeManager.MatchesIngredient(requirement.Key, slot.ItemId))
                {
                    int alreadyReserved = plannedConsumption.TryGetValue(slotIndex, out int reserved)
                        ? reserved
                        : 0;
                    int available = slot.Count - alreadyReserved;
                    int take = Mathf.Min(remaining, available);

                    if (take > 0)
                    {
                        plannedConsumption[slotIndex] = alreadyReserved + take;
                        remaining -= take;
                        if (remaining == 0)
                            break;
                    }
                }

                slotIndex++;
            }

            if (remaining > 0)
                return false;
        }

        // Every requirement has been satisfied. Apply the reserved removals.
        foreach (var consumption in plannedConsumption)
        {
            InventorySlot slot = _inventory.Slots[consumption.Key];
            slot.Count -= consumption.Value;
            if (slot.Count <= 0)
                slot.Clear();
        }

        _inventory.OnInventoryChanged?.Invoke();
        return true;
    }

    // =========================================================================
    // VISUALS
    // =========================================================================

    private void RefreshGridVisuals()
    {
        if (_gridSlotPanels == null) return;
        var grid  = GridSize == 3 ? _grid3 : _grid2;
        int count = GridSize * GridSize;
        for (int i = 0; i < count; i++)
        {
            if (_gridSlotTex[i] == null) continue;
            var s = grid[i];
            PixelIconLayout.Fit(_gridSlotTex[i],
                s.IsEmpty ? null : GetIcon(s.ItemId, s.Count),
                new Vector2(SlotSz, SlotSz), 6f);
            _gridSlotCount[i].Text   = (!s.IsEmpty && s.Count > 1) ? s.Count.ToString() : "";
        }
    }

    private string[,] BuildGridArray()
    {
        var grid = GridSize == 3 ? _grid3 : _grid2;
        var arr = new string[GridSize, GridSize];
        for (int r = 0; r < GridSize; r++)
            for (int c = 0; c < GridSize; c++)
            {
                var s = grid[r * GridSize + c];
                arr[r, c] = s.IsEmpty ? "" : s.ItemId;
            }
        return arr;
    }

    private void UpdateOutput()
    {
        if (_outputSlot == null) return;
        _currentMatch = RecipeManager.Instance?.FindMatch(BuildGridArray(), GridSize);

        if (_currentMatch != null)
        {
            PixelIconLayout.Fit(_outputTex, GetIcon(_currentMatch.ResultId, _currentMatch.ResultCount),
                new Vector2(SlotSz, SlotSz), 6f);
            _outputCount.Text    = _currentMatch.ResultCount > 1 ? _currentMatch.ResultCount.ToString() : "";
            var hs = new StyleBoxFlat();
            hs.BgColor         = new Color(0.15f, 0.22f, 0.15f, 0.95f);
            hs.BorderColor     = new Color(0.35f, 0.7f, 0.35f);
            hs.BorderWidthTop  = 2; hs.BorderWidthBottom = 2;
            hs.BorderWidthLeft = 2; hs.BorderWidthRight  = 2;
            _outputSlot.AddThemeStyleboxOverride("panel", hs);
        }
        else
        {
            PixelIconLayout.Fit(_outputTex, null, new Vector2(SlotSz, SlotSz), 6f);
            _outputCount.Text  = "";
            _outputSlot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.3f, 0.3f, 0.35f)));
        }
    }

    // =========================================================================
    // TOOLTIP
    // =========================================================================

    private void ShowRecipeTooltip(RecipeManager.Recipe recipe, Control anchor)
    {
        string resultName = ItemRegistry.Instance?.GetItem(recipe.ResultId)?.DisplayName ?? recipe.ResultId;

        foreach (Node child in _tooltipIngredients.GetChildren())
            child.QueueFree();

        var needed = new Dictionary<string, int>();
        if (recipe.Shaped)
        {
            for (int r = 0; r < recipe.Pattern.GetLength(0); r++)
                for (int col = 0; col < recipe.Pattern.GetLength(1); col++)
                {
                    string itemId = recipe.Pattern[r, col];
                    if (!string.IsNullOrEmpty(itemId) && itemId != " ")
                        needed[itemId] = needed.TryGetValue(itemId, out int count) ? count + 1 : 1;
                }
        }
        else
        {
            foreach (string itemId in recipe.Ingredients)
                needed[itemId] = needed.TryGetValue(itemId, out int count) ? count + 1 : 1;
        }

        bool canCraft = true;
        foreach (var ingredient in needed)
            if (GetInventoryIngredientCount(ingredient.Key) < ingredient.Value)
                canCraft = false;

        _tooltipTitle.Text = resultName;
        _tooltipTitle.AddThemeColorOverride("font_color",
            canCraft ? new Color(0.35f, 0.95f, 0.45f) : new Color(1f, 0.35f, 0.35f));

        foreach (var ingredient in needed)
        {
            bool hasEnough = GetInventoryIngredientCount(ingredient.Key) >= ingredient.Value;

            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 5);

            var iconTile = new Panel();
            iconTile.CustomMinimumSize = new Vector2(32f, 32f);
            iconTile.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.35f, 0.35f, 0.42f)));

            var icon = new TextureRect();
            string iconId = ingredient.Key == "wood_log" ? "oak_log" :
                            ingredient.Key == "wood_planks" ? "oak_planks" : ingredient.Key;
            PixelIconLayout.Fit(icon, GetIcon(iconId), new Vector2(SlotSz, SlotSz), 6f);
            icon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            icon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            icon.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            icon.MouseFilter = MouseFilterEnum.Ignore;
            iconTile.AddChild(icon);
            FitPixelIcon(icon, icon.Texture, new Vector2(32f, 32f), new Vector2(32f, 32f));
            line.AddChild(iconTile);

            var ingredientLabel = new BitmapFontLabel();
            string ingredientName = RecipeManager.GetIngredientDisplayName(ingredient.Key);
            ingredientLabel.Text = ingredientName + (ingredient.Value > 1 ? " x" + ingredient.Value : "");
            ingredientLabel.PixelScale = 2;
            ingredientLabel.HorizontalAlignment = HorizontalAlignment.Left;
            ingredientLabel.AddThemeColorOverride("font_color",
                hasEnough ? new Color(0.35f, 0.95f, 0.45f) : new Color(1f, 0.35f, 0.35f));
            ingredientLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            ingredientLabel.CustomMinimumSize = new Vector2(0f, 32f);
            ingredientLabel.MouseFilter = MouseFilterEnum.Ignore;
            line.AddChild(ingredientLabel);

            _tooltipIngredients.AddChild(line);
        }

        _recipeTooltipAnchor = anchor;
        _tooltip.Visible = true;
        CallDeferred(nameof(ResizeRecipeTooltip));
    }

    private int GetInventoryIngredientCount(string ingredient)
    {
        if (_inventory == null || _inventory.Slots == null)
            return 0;

        int total = 0;
        foreach (var slot in _inventory.Slots)
        {
            if (slot != null && !slot.IsEmpty && RecipeManager.MatchesIngredient(ingredient, slot.ItemId))
                total += slot.Count;
        }
        return total;
    }

    private void ResizeRecipeTooltip()
    {
        if (_recipeTooltipAnchor == null || !GodotObject.IsInstanceValid(_recipeTooltipAnchor))
            return;

        Vector2 contentSize = _tooltipContent.GetCombinedMinimumSize();
        _tooltipContent.Size = contentSize;
        _tooltip.Size = contentSize + new Vector2(12f, 8f);

        Vector2 anchorPos = _recipeTooltipAnchor.GlobalPosition;
        Vector2 anchorSize = _recipeTooltipAnchor.Size;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;

        float x = anchorPos.X + (anchorSize.X - _tooltip.Size.X) * 0.5f;
        float y = anchorPos.Y + anchorSize.Y + 4f;
        if (y + _tooltip.Size.Y > viewport.Y - 4f)
            y = anchorPos.Y - _tooltip.Size.Y - 4f;

        x = Mathf.Clamp(x, 4f, Mathf.Max(4f, viewport.X - _tooltip.Size.X - 4f));
        y = Mathf.Clamp(y, 4f, Mathf.Max(4f, viewport.Y - _tooltip.Size.Y - 4f));

        _tooltip.GlobalPosition = new Vector2(x, y);
    }

    public void ShowItemTooltip(string itemId, Vector2 screenPos)
    {
        if (string.IsNullOrEmpty(itemId)) { HideTooltip(); return; }
        _tooltipTitle.Text      = ItemRegistry.Instance?.GetItem(itemId)?.DisplayName ?? itemId;
        _tooltipTitle.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.5f));
        foreach (Node child in _tooltipIngredients.GetChildren())
            child.QueueFree();
        _tooltip.Size           = new Vector2(120f, 38f);
        _tooltip.Visible        = true;
        _tooltip.GlobalPosition = screenPos + new Vector2(10f, -30f);
    }

    public void HideTooltip()
    {
        _recipeTooltipAnchor = null;
        _tooltip.Visible = false;
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private Panel MakeCraftSlot(int size)
    {
        var slot = new Panel();
        slot.CustomMinimumSize = new Vector2(size, size);
        slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.3f, 0.3f, 0.35f)));
        return slot;
    }

    private StyleBoxFlat MakeSlotStyle(Color border)
    {
        var s = new StyleBoxFlat();
        s.BgColor         = new Color(0.12f, 0.12f, 0.15f, 0.95f);
        s.BorderColor     = border;
        s.BorderWidthTop  = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft     = 3; s.CornerRadiusTopRight    = 3;
        s.CornerRadiusBottomLeft  = 3; s.CornerRadiusBottomRight = 3;
        return s;
    }

   private void FitPixelIcon(TextureRect icon, Texture2D texture, Vector2 containerSize, Vector2 maxSize)
    {
        if (icon == null || texture == null) return;
        Vector2 textureSize = texture.GetSize();
        if (textureSize.X <= 0f || textureSize.Y <= 0f) return;
        int scaleX = Mathf.Max(1, Mathf.FloorToInt(maxSize.X / textureSize.X));
        int scaleY = Mathf.Max(1, Mathf.FloorToInt(maxSize.Y / textureSize.Y));
        int scale = Mathf.Max(1, Mathf.Min(scaleX, scaleY));
        Vector2 drawSize = textureSize * scale;
        icon.AnchorLeft = 0f;
        icon.AnchorTop = 0f;
        icon.AnchorRight = 0f;
        icon.AnchorBottom = 0f;
        icon.Position = (containerSize - drawSize) * 0.5f;
        icon.Size = drawSize;
    }

    private TextureRect MakeTexRect()
    {
        var tex = new TextureRect();
        tex.ExpandMode    = TextureRect.ExpandModeEnum.IgnoreSize;
        tex.StretchMode   = TextureRect.StretchModeEnum.KeepAspectCentered;
        tex.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        tex.AnchorRight   = 1f; tex.AnchorBottom = 1f;
        tex.OffsetLeft    = 6f; tex.OffsetTop    = 6f;
        tex.OffsetRight   = -6f; tex.OffsetBottom = -6f;
        tex.MouseFilter   = MouseFilterEnum.Ignore;
        return tex;
    }

    private BitmapFontLabel MakeCountLbl()
    {
        var lbl = new BitmapFontLabel();
        lbl.HorizontalAlignment = HorizontalAlignment.Right;
        lbl.VerticalAlignment   = VerticalAlignment.Bottom;
        lbl.AnchorRight         = 1f; lbl.AnchorBottom = 1f;
        lbl.OffsetRight         = -3f; lbl.OffsetBottom = -3f;
        lbl.AddThemeFontSizeOverride("font_size", 10);
        lbl.MouseFilter         = MouseFilterEnum.Ignore;
        return lbl;
    }

    private bool IsLClick(InputEvent ev) =>
        ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left;

    private Dictionary<string, Texture2D> _iconCache = new();

    private Texture2D GetIcon(string itemId, int stackCount = 1)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        stackCount = Mathf.Max(1, stackCount);
        string cacheKey = stackCount > 1 ? $"{itemId}#stack:{stackCount}" : itemId;
        if (_iconCache.TryGetValue(cacheKey, out var cached)) return cached;

        Texture2D tex = null;

        // Prefer dedicated stick/bamboo art, then icons generated for
        // dynamically-crafted tools by ItemRegistry.
        string[] preferredPaths =
        {
            $"res://Assets/Textures/Items/stick/{itemId}.png",
            $"res://Assets/Textures/Items/{itemId}.png",
            $"res://Assets/Textures/Items/block item/{itemId}.png"
        };

        foreach (string path in preferredPaths)
        {
            if (!ResourceLoader.Exists(path)) continue;
            tex = StackIconResolver.Load(path, stackCount);
            if (tex != null) break;
        }

        if (tex == null)
            tex = ItemRegistry.Instance?.GetItem(itemId)?.Icon;

        // Older basic recipes use names such as "stone_axe", while the
        // shared chalk tool icons are stored by tool family.
        if (tex == null)
        {
            string family = itemId;
            if (family.StartsWith("stone_", StringComparison.OrdinalIgnoreCase))
                family = family.Substring("stone_".Length);

            if (family is "axe" or "pickaxe" or "shovel" or "sword" or "scythe" or "hammer" or "hoe")
            {
                string familyPath = $"res://Assets/Textures/Items/tool/chalk/{family}.png";
                if (ResourceLoader.Exists(familyPath))
                    tex = ResourceLoader.Load<Texture2D>(familyPath);
            }
        }

        // Catch future item art stored in category subfolders without
        // requiring every new folder to be hard-coded here.
        if (tex == null)
        {
            string recursivePath = FindItemIconPath("res://Assets/Textures/Items/", itemId + ".png");
            if (!string.IsNullOrEmpty(recursivePath))
                tex = StackIconResolver.Load(recursivePath, stackCount);
        }

        if (tex == null && itemId == "sapling")
        {
            const string saplingPath = "res://Assets/Textures/Plants/sapling.png";
            if (ResourceLoader.Exists(saplingPath))
                tex = ResourceLoader.Load<Texture2D>(saplingPath);
        }

        _iconCache[cacheKey] = tex;
        return tex;
    }

    private static string FindItemIconPath(string folderPath, string targetFileName)
    {
        using var dir = DirAccess.Open(folderPath);
        if (dir == null) return "";

        dir.ListDirBegin();
        string fileName = dir.GetNext();

        while (!string.IsNullOrEmpty(fileName))
        {
            if (dir.CurrentIsDir())
            {
                if (!fileName.StartsWith("."))
                {
                    string found = FindItemIconPath(folderPath + fileName + "/", targetFileName);
                    if (!string.IsNullOrEmpty(found))
                    {
                        dir.ListDirEnd();
                        return found;
                    }
                }
            }
            else if (string.Equals(fileName, targetFileName, StringComparison.OrdinalIgnoreCase))
            {
                dir.ListDirEnd();
                return folderPath + fileName;
            }

            fileName = dir.GetNext();
        }

        dir.ListDirEnd();
        return "";
    }
}