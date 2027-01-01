using Godot;
using System.Collections.Generic;

public partial class Player
{
    // =========================================================
    // CONTAINER STATE
    // =========================================================

    private bool _containerOpen = false;

   private Vector3I _openedCratePosition;
private string _openedContainerBlockId = "";
private Chunk _openedMysteryBoxChunk;
private Vector3I _openedMysteryBoxLocalPosition;

    // These are live references to the slots owned by ContainerManager.
    private List<InventorySlot> _activeContainerSlots = new();

    // Container UI.
    private Panel _containerPanel;
    private GridContainer _containerGrid;
    private BitmapFontLabel _containerTitle;

    private readonly List<Panel> _containerSlotPanels = new();
    private readonly List<BitmapFontLabel> _containerSlotLabels = new();
    private const float CrateCloseRange = 7f;

    // =========================================================
    // SHARED SLOT ACCESS
    // Player slots: 0-59
    // Container slots: 60+
    // =========================================================
private void CloseCrateOnly()
{
    if (!_containerOpen)
        return;

    // Leaving the container's interaction range closes the complete container
    // session. This also hides the station-tab strip instead of leaving its
    // floating ST button behind after the storage window disappears.
    CloseContainerWindow();
    ContainerManager.Instance?.SaveContainers();

    GD.Print("Closed container: moved out of range.");
}

    private int GetUiSlotCount()
    {
        return TotalSlots +
            (HasPerk("perk_mule_kick") ? 1 : 0) +
            (_containerOpen ? _activeContainerSlots.Count : 0);
    }

    private InventorySlot GetUiSlot(int index)
    {
        if (index < 0)
            return null;

        if (index < TotalSlots)
            return _inventory.Slots[index];

        if (index == TotalSlots && HasPerk("perk_mule_kick") &&
            _inventory?.Slots != null && _inventory.Slots.Length > TotalSlots)
            return _inventory.Slots[TotalSlots];

        int containerIndex = index - TotalSlots - (HasPerk("perk_mule_kick") ? 1 : 0);

        if (!_containerOpen ||
            containerIndex < 0 ||
            containerIndex >= _activeContainerSlots.Count)
        {
            return null;
        }

        return _activeContainerSlots[containerIndex];
    }

    private bool IsContainerSlot(int index)
    {
        int firstContainerSlot = TotalSlots + (HasPerk("perk_mule_kick") ? 1 : 0);
        return _containerOpen &&
            index >= firstContainerSlot &&
            index < GetUiSlotCount();
    }

    // =========================================================
    // FIND THE BLOCK UNDER THE CROSSHAIR
    // =========================================================

    private bool TryGetTargetBlock(
        out Vector3I blockPosition,
        out string blockId)
    {
        blockPosition = Vector3I.Zero;
        blockId = "";

        if (_rayCast == null ||
            !_rayCast.IsColliding())
        {
            return false;
        }

        Node collider = _rayCast.GetCollider() as Node;

        if (collider == null ||
            !collider.HasMeta("chunk"))
        {
            return false;
        }

        Chunk chunk =
            collider.GetMeta("chunk").AsGodotObject() as Chunk;

        if (chunk == null)
            return false;

        Vector3 target =
            _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.5f;

        Vector3 local =
            target - chunk.GlobalPosition;

        int x = Mathf.FloorToInt(local.X);
        int y = Mathf.FloorToInt(local.Y);
        int z = Mathf.FloorToInt(local.Z);

        var block = chunk.GetBlock(x, y, z);

        blockPosition = new Vector3I(
            Mathf.FloorToInt(target.X),
            Mathf.FloorToInt(target.Y),
            Mathf.FloorToInt(target.Z)
        );

        blockId = block.BlockId;

        // The Mystery Box model spans several voxel widths. When the ray hits
        // one of its overhanging faces, the hit point can floor into a
        // neighboring cell; resolve it back to the owning Mystery Box block.
        if (blockId != ContainerManager.MysteryBoxBlockId &&
            TryFindMysteryBoxTargetAtHit(
                chunk,
                _rayCast.GetCollisionPoint(),
                out Vector3I mysteryBoxLocal))
        {
            blockPosition = new Vector3I(
                Mathf.FloorToInt(chunk.GlobalPosition.X) + mysteryBoxLocal.X,
                Mathf.FloorToInt(chunk.GlobalPosition.Y) + mysteryBoxLocal.Y,
                Mathf.FloorToInt(chunk.GlobalPosition.Z) + mysteryBoxLocal.Z);
            blockId = ContainerManager.MysteryBoxBlockId;
        }

        return true;
    }

    // =========================================================
    // TRY OPEN CRATE
    // =========================================================

    private bool TryOpenCrate()
{
    if (!TryGetTargetBlock(
            out Vector3I position,
            out string blockId))
    {
        return false;
    }

    var manager = ContainerManager.Instance;

    if (manager == null)
        return false;

    if (blockId == ContainerManager.MysteryBoxBlockId &&
        GameModeManager.Instance?.IsStory == true)
    {
        // Story-mode Mystery Boxes are purchased with E, not opened by
        // right-clicking like ordinary containers.
        return true;
    }

    List<InventorySlot> slots;

    if (blockId == ContainerManager.CrateBlockId)
    {
        manager.RegisterCrate(position);
        slots = manager.GetConnectedSlots(position);
    }
    else if (blockId == ContainerManager.BarrelBlockId)
    {
        manager.RegisterBarrel(position);
        slots = manager.GetBarrelSlots(position);
    }
    else if (blockId == ContainerManager.MysteryBoxBlockId)
    {
        slots = manager.GetMysteryBoxSlots(position);
    }
    else
    {
        return false;
    }

    if (slots == null || slots.Count == 0)
    {
        GD.PrintErr("Could not retrieve container inventory.");
        return true;
    }

    _openedCratePosition = position;
    _openedContainerBlockId = blockId;
    _activeContainerSlots = slots;

    if (blockId == ContainerManager.MysteryBoxBlockId &&
        TryGetMysteryBoxChunk(position, out Chunk mysteryChunk, out Vector3I mysteryLocal))
    {
        _openedMysteryBoxChunk = mysteryChunk;
        _openedMysteryBoxLocalPosition = mysteryLocal;
        mysteryChunk.SetMysteryBoxVisualState(mysteryLocal, true, "", false, false);
    }

    OpenContainerWindow();

    return true;
}

    // =========================================================
    // OPEN WINDOW
    // =========================================================

    private void OpenContainerWindow()
{
    _containerOpen = true;
    _inventoryOpen = true;

    _inventoryScreen.Visible = true;

    // Re-enable the CanvasLayers as well as their child controls. This keeps
    // the crafting/equipment side panels visible while storage is open.
    CallDeferred(nameof(RefreshInventorySidePanelVisibility));
    _equipmentPanel?.ResetPreviewLook();

    if (_hotbarLayer != null)
        _hotbarLayer.Visible = false;

    if (_statsHudLayer != null)
        _statsHudLayer.Visible = false;

    // Show crafting panel.
    if (_craftingPanel != null)
    {
        _craftingPanel.Visible = true;
        UpdateCraftingProximity();
    }

    // Show equipment / armor panel.
    if (_equipmentPanel != null)
        _equipmentPanel.Visible = true;

    EndDrag();

    Input.MouseMode = Input.MouseModeEnum.Visible;

    BuildContainerWindow();
    RefreshAllSlotVisuals();
}

    // =========================================================
    // CLOSE WINDOW
    // =========================================================

    private void CloseContainerWindow()
{
    if (!_containerOpen)
        return;

    ReturnHeldItemSafely();

    if (_openedContainerBlockId == ContainerManager.MysteryBoxBlockId &&
        _openedMysteryBoxChunk != null &&
        GodotObject.IsInstanceValid(_openedMysteryBoxChunk))
    {
        _openedMysteryBoxChunk.SetMysteryBoxVisualState(
            _openedMysteryBoxLocalPosition, false, "", false, false);
    }
    _openedMysteryBoxChunk = null;

    // Remove the crate section and restore the normal inventory layout.
    RemoveContainerWindowFromInventory();

    _containerOpen = false;
    _inventoryOpen = false;

    // The ST/IN skill-tree toggle lives on the equipment CanvasLayer, outside
    // the container panel. Hide it explicitly and reset any in-flight mode
    // transition so it cannot survive closing a chest or barrel.
    if (_skillTreeTransitionTween != null && _skillTreeTransitionTween.IsRunning())
        _skillTreeTransitionTween.Kill();
    _skillTreeTransitioning = false;
    _skillTreeMode = false;
    if (_skillTreeModeButton != null)
        _skillTreeModeButton.Visible = false;

    _activeContainerSlots = new List<InventorySlot>();

    if (_inventoryScreen != null)
        _inventoryScreen.Visible = false;

    if (_craftingPanel != null)
        _craftingPanel.Visible = false;

    if (_equipmentPanel != null)
        _equipmentPanel.Visible = false;

    if (_toolBenchPanel != null)
        _toolBenchPanel.Visible = false;

    if (_kilnPanel != null)
        _kilnPanel.Visible = false;

    if (_stationTabBar != null)
        _stationTabBar.Visible = false;

    EndDrag();

    if (_hotbarLayer != null)
        _hotbarLayer.Visible = _hudVisible;

    if (_statsHudLayer != null)
        _statsHudLayer.Visible = _hudVisible;

    Input.MouseMode = Input.MouseModeEnum.Captured;

    RefreshAllSlotVisuals();
}

    // =========================================================
    // RETURN HELD ITEM WITHOUT LOSING ITEM DATA
    // =========================================================

    private void ReturnHeldItemSafely()
    {
        if (_heldSlot == null ||
            _heldSlot.IsEmpty)
        {
            return;
        }

        bool returned = false;

        // Try the original slot first.
        InventorySlot original = GetUiSlot(_heldFromSlot);

        if (original != null)
        {
            if (original.IsEmpty)
            {
                CopySlot(_heldSlot, original);
                returned = true;
            }
            else if (
                original.ItemId == _heldSlot.ItemId &&
                original.Count < _inventory.MaxStackSize)
            {
                int amount = Mathf.Min(
                    _inventory.MaxStackSize - original.Count,
                    _heldSlot.Count
                );

                original.Count += amount;
                _heldSlot.Count -= amount;

                returned = _heldSlot.Count <= 0;
            }
        }

        // Try the player's inventory if the original slot cannot take it.
        if (!returned && !_heldSlot.IsEmpty)
        {
            int remaining = AddItemToInventory(
                _heldSlot.ItemId,
                _heldSlot.Count
            );

            returned = remaining <= 0;

            if (!returned)
            {
                SpawnItemDrop(_heldSlot.ItemId, remaining, GlobalPosition + Vector3.Up);
            }
        }

        _heldSlot.Clear();
        _heldFromSlot = -1;

        UpdateCursorVisual();

        ContainerManager.Instance?.SaveContainers();
    }
    private void RemoveContainerWindowFromInventory()
{
    if (_containerPanel != null &&
        GodotObject.IsInstanceValid(_containerPanel))
    {
        _containerPanel.QueueFree();
    }

    if (_containerTitle != null &&
        GodotObject.IsInstanceValid(_containerTitle))
    {
        _containerTitle.QueueFree();
    }

    _containerPanel = null;
    _containerGrid = null;
    _containerTitle = null;

    _containerSlotPanels.Clear();
    _containerSlotLabels.Clear();
}

private void DropKilnContents(Vector3I worldPosition)
{
    if (_kilnPanel != null && _kilnPanel.Visible &&
        _kilnPanel.GetKilnPosition() == worldPosition)
    {
        _kilnPanel.Visible = false;
        _kilnPanelHasPosition = false;
    }

    List<InventorySlot> contents = KilnManager.Instance?.RemoveKiln(worldPosition);
    if (contents == null) return;

    Vector3 dropPosition = new Vector3(
        worldPosition.X + 0.5f,
        worldPosition.Y + 0.5f,
        worldPosition.Z + 0.5f);

    foreach (InventorySlot slot in contents)
    {
        if (slot == null || slot.IsEmpty) continue;
        SpawnItemDrop(slot.ItemId, slot.Count, dropPosition);
    }
}

private void DropContainerContents(
    Vector3I worldPosition,
    string blockId)
{
    var manager = ContainerManager.Instance;

    if (manager == null)
        return;

    // Close the container first if it is currently open.
    if (_containerOpen &&
        _openedCratePosition == worldPosition)
    {
        CloseContainerWindow();
    }

    List<InventorySlot> contents;

    if (blockId == ContainerManager.CrateBlockId)
    {
        contents = manager.RemoveCrate(worldPosition);
    }
    else if (blockId == ContainerManager.BarrelBlockId)
    {
        contents = manager.RemoveBarrel(worldPosition);
    }
    else if (blockId == ContainerManager.MysteryBoxBlockId)
    {
        CancelMysteryBoxSpin(worldPosition);
        contents = manager.RemoveMysteryBox(worldPosition);
    }
    else
    {
        return;
    }

    Vector3 dropPosition = new Vector3(
        worldPosition.X + 0.5f,
        worldPosition.Y + 0.5f,
        worldPosition.Z + 0.5f
    );

    foreach (InventorySlot slot in contents)
    {
        if (slot == null || slot.IsEmpty)
            continue;

        SpawnItemDrop(
            slot.ItemId,
            slot.Count,
            dropPosition
        );
    }

    GD.Print(
        $"{blockId} broken at {worldPosition}. " +
        $"Dropped {contents.Count} stored stacks."
    );
}

}