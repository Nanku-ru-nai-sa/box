using Godot;
using System;

/// <summary>
/// Visual representation of the selected hotbar item in the player's right hand.
/// Blocks use a small cube; normal items use their pixel icon extruded to a
/// one-pixel-thick 3D shape, preserving the source image aspect ratio.
/// </summary>
public partial class Player : CharacterBody3D
{
    private Node3D _heldItemRoot;
    private MeshInstance3D _heldItemMesh;
    private string _heldVisualItemId = "";

    private void EnsureHeldItemRoot()
    {
        if (_heldItemRoot != null && GodotObject.IsInstanceValid(_heldItemRoot))
            return;

        if (_rightHand == null || !GodotObject.IsInstanceValid(_rightHand))
            return;

        _heldItemRoot = new Node3D
        {
            Name = "HeldItemRoot",
            Position = new Vector3(0f, -0.035f, -0.13f),
            RotationDegrees = new Vector3(-8f, 0f, -8f)
        };
        _rightHand.AddChild(_heldItemRoot);
    }

    private void UpdateHeldItemVisual()
    {
        EnsureHeldItemRoot();
        if (_heldItemRoot == null)
            return;

        InventorySlot slot = _inventory?.Slots != null &&
            MainInvSize + _selectedSlot < _inventory.Slots.Length
                ? _inventory.Slots[MainInvSize + _selectedSlot]
                : null;

        string itemId = slot == null || slot.IsEmpty ? "" : slot.ItemId;
        if (itemId == _heldVisualItemId &&
            _heldItemMesh != null &&
            GodotObject.IsInstanceValid(_heldItemMesh))
            return;

        _heldVisualItemId = itemId;

        foreach (Node child in _heldItemRoot.GetChildren())
        {
            _heldItemRoot.RemoveChild(child);
            child.QueueFree();
        }
        _heldItemMesh = null;

        if (string.IsNullOrEmpty(itemId))
            return;

        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        if (item == null)
            return;

        Texture2D texture = null;
        // Bamboo's dedicated stick artwork must stay an item-shaped held
        // object even though the world also has matching bamboo block IDs.
        bool isBambooItem = itemId == "bamboo" ||
                            itemId == "bamboo_stick" ||
                            itemId == "big_bamboo";
        bool isBlock = !isBambooItem &&
                       !string.IsNullOrEmpty(item.PlacesBlockId) &&
                       BlockRegistry.Instance?.BlockExists(item.PlacesBlockId) == true;

        Vector3 meshSize;
        if (isBlock)
        {
            BlockResource block = BlockRegistry.Instance.GetBlock(item.PlacesBlockId);
            texture = block?.TextureSide ?? block?.TextureTop ?? GetItemIcon(itemId);
            meshSize = new Vector3(0.25f, 0.25f, 0.25f);
        }
        else
        {
            texture = GetItemIcon(itemId);
            float width = 0.48f;
            float height = 0.48f;
            if (texture != null && texture.GetHeight() > 0)
            {
                float aspect = (float)texture.GetWidth() / texture.GetHeight();
                if (aspect >= 1f)
                    height = width / Mathf.Max(0.05f, aspect);
                else
                    width = height * aspect;
            }

            // A 16x16 icon becomes a 16x1x16 item prism. Tall/wide art
            // keeps its natural proportions instead of being squashed.
            meshSize = new Vector3(width, height, 0.03f);
        }

        if (texture == null)
            return;

        var material = new StandardMaterial3D
        {
            AlbedoTexture = texture,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.5f,
            Roughness = 1f
        };

        var box = new BoxMesh { Size = meshSize };
        _heldItemMesh = new MeshInstance3D
        {
            Name = isBlock ? "HeldBlockModel" : "HeldItemModel",
            Mesh = box,
            MaterialOverride = material,
            Position = new Vector3(0f, 0f, -0.025f)
        };
        _heldItemRoot.AddChild(_heldItemMesh);
    }
}
