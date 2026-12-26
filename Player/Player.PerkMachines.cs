using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class Player
{
    private sealed class PerkMachineOffer
    {
        public string DisplayName { get; init; }
        public string ItemId { get; init; }
        public int Price { get; init; }
        public Color FallbackTint { get; init; }
    }

    private static readonly Dictionary<string, PerkMachineOffer> PerkMachineOffers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["juggernog"] = new() { DisplayName = "Juggernog", ItemId = "perk_juggernog", Price = 250, FallbackTint = new Color(0.88f, 0.16f, 0.12f) },
            ["quick_revive_machine"] = new() { DisplayName = "Quick Revive", ItemId = "perk_quick_revive", Price = 150, FallbackTint = new Color(0.18f, 0.48f, 0.95f) },
            ["speed_cola_machine"] = new() { DisplayName = "Speed Cola", ItemId = "perk_speed_cola", Price = 300, FallbackTint = new Color(0.2f, 0.8f, 0.35f) },
            ["double_tap_machine"] = new() { DisplayName = "Double Tap", ItemId = "perk_double_tap", Price = 200, FallbackTint = new Color(0.95f, 0.75f, 0.12f) },
            ["staminup_machine"] = new() { DisplayName = "Stamin-Up", ItemId = "perk_stamin-up", Price = 200, FallbackTint = new Color(0.95f, 0.48f, 0.12f) },
            ["phd_flopper_machine"] = new() { DisplayName = "PHD Flopper", ItemId = "perk_phd_flopper", Price = 200, FallbackTint = new Color(0.58f, 0.2f, 0.88f) },
            ["deadshot_machine"] = new() { DisplayName = "Deadshot Daiquiri", ItemId = "perk_deadshot_daiquiri", Price = 150, FallbackTint = new Color(0.82f, 0.16f, 0.2f) },
            ["mule_kick_machine"] = new() { DisplayName = "Mule Kick", ItemId = "perk_mule_kick", Price = 400, FallbackTint = new Color(0.95f, 0.52f, 0.12f) },
            ["electric_cherry_machine"] = new() { DisplayName = "Electric Cherry", ItemId = "perk_electric_cherry", Price = 200, FallbackTint = new Color(0.72f, 0.18f, 0.82f) },
            ["tombstone_machine"] = new() { DisplayName = "Tombstone", ItemId = "perk_tombstone", Price = 200, FallbackTint = new Color(0.16f, 0.28f, 0.72f) },
            ["vulture_aid_machine"] = new() { DisplayName = "Vulture Aid", ItemId = "perk_vulture_aid", Price = 300, FallbackTint = new Color(0.25f, 0.62f, 0.2f) },
            ["widows_wine_machine"] = new() { DisplayName = "Widow's Wine", ItemId = "perk_widows_wine", Price = 400, FallbackTint = new Color(0.42f, 0.16f, 0.72f) }
        };

    private const float PerkMachineHoldSeconds = 0.8f;
    private CanvasLayer _perkMachinePromptLayer;
    private BitmapFontLabel _perkMachinePromptLabel;
    private BitmapFontLabel _perkMachinePriceLabel;
    private BitmapFontLabel _perkMachineCurrencyLabel;
    private ProgressBar _perkMachineProgressBar;
    private bool _perkMachineEHandled;
    private bool _perkMachineHoldPending;
    private float _perkMachineHoldTimer;
    private Vector3I _perkMachineHoldPosition;
    private string _perkMachineHoldBlockId = "";

    private void BuildPerkMachinePromptUi()
    {
        if (_perkMachinePromptLayer != null)
            return;

        _perkMachinePromptLayer = new CanvasLayer
        {
            Name = "PerkMachinePromptLayer",
            Layer = 47
        };
        AddChild(_perkMachinePromptLayer);

        _perkMachinePromptLabel = new BitmapFontLabel
        {
            Name = "PerkMachinePrompt",
            Text = "Hold E to buy Juggernog",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkMachinePromptLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkMachinePromptLabel.Position = new Vector2(-280f, -158f);
        _perkMachinePromptLabel.Size = new Vector2(560f, 34f);
        _perkMachinePromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _perkMachinePromptLayer.AddChild(_perkMachinePromptLabel);

        _perkMachinePriceLabel = new BitmapFontLabel
        {
            Name = "PerkMachinePrice",
            Text = "250",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            FontColor = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkMachinePriceLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkMachinePriceLabel.Position = new Vector2(0f, -158f);
        _perkMachinePriceLabel.Size = new Vector2(90f, 34f);
        _perkMachinePriceLabel.AddThemeFontSizeOverride("font_size", 18);
        _perkMachinePromptLayer.AddChild(_perkMachinePriceLabel);

        _perkMachineCurrencyLabel = new BitmapFontLabel
        {
            Name = "PerkMachineCurrency",
            Text = "XP",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            FontColor = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkMachineCurrencyLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkMachineCurrencyLabel.Position = new Vector2(0f, -158f);
        _perkMachineCurrencyLabel.Size = new Vector2(45f, 34f);
        _perkMachineCurrencyLabel.AddThemeFontSizeOverride("font_size", 18);
        _perkMachinePromptLayer.AddChild(_perkMachineCurrencyLabel);

        _perkMachineProgressBar = new ProgressBar
        {
            Name = "PerkMachinePurchaseProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkMachineProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkMachineProgressBar.Position = new Vector2(-90f, -122f);
        _perkMachineProgressBar.Size = new Vector2(180f, 7f);
        _perkMachineProgressBar.AddThemeStyleboxOverride(
            "background",
            new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.95f) });
        _perkMachineProgressBar.AddThemeStyleboxOverride(
            "fill",
            new StyleBoxFlat { BgColor = new Color(0.58f, 0.78f, 0.34f, 1f) });
        _perkMachinePromptLayer.AddChild(_perkMachineProgressBar);
    }

    private bool TryGetAimedPerkMachine(
        out Vector3I position,
        out string blockId,
        out PerkMachineOffer offer)
    {
        position = Vector3I.Zero;
        blockId = "";
        offer = null;

        ChunkManager chunks = ChunkManager.Instance;
        if (chunks == null || _rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return false;

        // Perk machines are custom Blockbench meshes. Their rendered model is
        // two blocks tall and narrower than a voxel, and its collision mesh is
        // not guaranteed to produce a RayCast hit. Trace the camera ray and
        // test the actual machine footprint rather than relying on the first
        // solid voxel encountered by the generic block selector.
        Vector3 origin = camera.GlobalPosition;
        Vector3 direction = -camera.GlobalTransform.Basis.Z.Normalized();
        float rayLength = _rayCast.TargetPosition.Length();
        if (rayLength <= 0.01f || direction.LengthSquared() <= 0.001f)
            return false;

        float blockingHitDistance = float.PositiveInfinity;
        if (_rayCast.IsColliding())
        {
            blockingHitDistance =
                (_rayCast.GetCollisionPoint() - origin).Dot(direction);
            if (blockingHitDistance < 0f)
                blockingHitDistance = 0f;
        }

        const float sampleStep = 0.025f;
        const float modelInset = 0.02f;
        Vector3I previousSampleCell = new(int.MinValue, int.MinValue, int.MinValue);

        for (float distance = sampleStep; distance <= rayLength; distance += sampleStep)
        {
            // A real collider still blocks selection. A custom machine with no
            // collider is found before the wall/floor behind it.
            if (distance > blockingHitDistance + 0.08f)
                break;

            Vector3 sample = origin + direction * distance;
            Vector3I sampleCell = new(
                Mathf.FloorToInt(sample.X),
                Mathf.FloorToInt(sample.Y),
                Mathf.FloorToInt(sample.Z));
            if (sampleCell == previousSampleCell)
                continue;
            previousSampleCell = sampleCell;

            // Check nearby base cells because the model is narrower than its
            // voxel and the upper half of the model is stored as air.
            for (int yOffset = -1; yOffset <= 1; yOffset++)
            for (int xOffset = -1; xOffset <= 1; xOffset++)
            for (int zOffset = -1; zOffset <= 1; zOffset++)
            {
                Vector3I candidatePosition = sampleCell +
                    new Vector3I(xOffset, yOffset, zOffset);
                string candidateId =
                    chunks.GetBlockAtWorld(candidatePosition).BlockId ?? "";
                if (!PerkMachineOffers.TryGetValue(candidateId, out PerkMachineOffer candidateOffer))
                    continue;

                float localX = sample.X - candidatePosition.X;
                float localY = sample.Y - candidatePosition.Y;
                float localZ = sample.Z - candidatePosition.Z;

                // Match the registered 14x32x14 model footprint (with a tiny
                // tolerance for floating-point sampling at the mesh boundary).
                if (localX < modelInset || localX > 1f - modelInset ||
                    localY < -modelInset || localY > 2f + modelInset ||
                    localZ < modelInset || localZ > 1f - modelInset)
                    continue;

                position = candidatePosition;
                blockId = candidateId;
                offer = candidateOffer;
                return true;
            }
        }

        return false;
    }

    private bool TryBeginPerkMachineHold()
    {
        if (_perkMachineHoldPending ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen ||
            _chatOpen || _pauseMenu?.IsOpen == true ||
            _stats?.IsDead == true)
            return false;

        if (!TryGetAimedPerkMachine(
                out Vector3I position,
                out string blockId,
                out _))
            return false;

        _perkMachineHoldPending = true;
        _perkMachineHoldTimer = 0f;
        _perkMachineHoldPosition = position;
        _perkMachineHoldBlockId = blockId;
        if (_perkMachineProgressBar != null)
        {
            _perkMachineProgressBar.Value = 0;
            _perkMachineProgressBar.Visible = true;
        }
        return true;
    }

    private void UpdatePerkMachineInteraction(float delta)
    {
        bool hasMachine = TryGetAimedPerkMachine(
            out Vector3I aimedPosition,
            out string aimedBlockId,
            out PerkMachineOffer offer);

        bool canInteract = hasMachine &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        if (_perkMachinePromptLabel != null)
        {
            _perkMachinePromptLabel.Visible = canInteract;
            if (_perkMachinePriceLabel != null)
                _perkMachinePriceLabel.Visible = canInteract;
            if (_perkMachineCurrencyLabel != null)
                _perkMachineCurrencyLabel.Visible = canInteract;

            if (canInteract && offer != null)
            {
                string promptText = $"Hold E to buy {offer.DisplayName}";
                string priceText = offer.Price.ToString();
                _perkMachinePromptLabel.Text = promptText;
                Color hoverTextColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
                _perkMachinePromptLabel.FontColor = hoverTextColor;
                _perkMachineCurrencyLabel.FontColor = hoverTextColor;
                _perkMachinePriceLabel.Text = priceText;
                _perkMachineCurrencyLabel.Text = "XP";

                // BitmapFontLabel uses a 6-pixel glyph advance at the
                // configured 3x scale (18 screen pixels per character).
                float promptWidth = promptText.Length * 18f;
                float priceWidth = priceText.Length * 18f;
                float currencyWidth = 2 * 18f;
                float totalWidth = promptWidth + priceWidth + currencyWidth;
                float left = -totalWidth * 0.5f;

                _perkMachinePromptLabel.Position = new Vector2(left, -158f);
                _perkMachinePromptLabel.Size = new Vector2(promptWidth, 34f);
                _perkMachinePriceLabel.Position = new Vector2(left + promptWidth, -158f);
                _perkMachinePriceLabel.Size = new Vector2(priceWidth, 34f);
                _perkMachineCurrencyLabel.Position = new Vector2(left + promptWidth + priceWidth, -158f);
                _perkMachineCurrencyLabel.Size = new Vector2(currencyWidth, 34f);

                bool canAfford = _survivalProgression != null &&
                    _survivalProgression.ExperienceProgress >= offer.Price;
                _perkMachinePriceLabel.FontColor = canAfford
                    ? hoverTextColor
                    : new Color(1f, 0.16f, 0.16f);
            }
        }

        if (!_perkMachineHoldPending)
            return;

        if (!canInteract ||
            aimedPosition != _perkMachineHoldPosition ||
            !string.Equals(aimedBlockId, _perkMachineHoldBlockId, StringComparison.OrdinalIgnoreCase) ||
            !Input.IsKeyPressed(Key.E))
        {
            CancelPerkMachineHold();
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Velocity.LengthSquared() > 0.15f)
        {
            CancelPerkMachineHold();
            return;
        }

        if (!PerkMachineOffers.TryGetValue(aimedBlockId, out offer))
        {
            CancelPerkMachineHold();
            return;
        }

        if (_survivalProgression == null ||
            _survivalProgression.ExperienceProgress < offer.Price ||
            !CanReceivePerkItem(offer.ItemId))
        {
            _perkMachineHoldTimer = 0f;
            if (_perkMachineProgressBar != null)
                _perkMachineProgressBar.Value = 0f;
            return;
        }

        _perkMachineHoldTimer += delta;
        if (_perkMachineProgressBar != null)
            _perkMachineProgressBar.Value =
                Mathf.Clamp(_perkMachineHoldTimer / PerkMachineHoldSeconds, 0f, 1f);

        if (_perkMachineHoldTimer >= PerkMachineHoldSeconds)
        {
            CompletePerkMachinePurchase(offer);
            CancelPerkMachineHold();
        }
    }

    private bool CanReceivePerkItem(string itemId)
    {
        if (_inventory?.Slots == null)
            return false;

        ItemResource item = EnsurePerkItem(itemId);
        int maxStack = Mathf.Max(1, item?.MaxStackSize ?? _inventory.MaxStackSize);

        foreach (InventorySlot slot in _inventory.Slots)
        {
            if (slot == null)
                continue;
            if (slot.IsEmpty)
                return true;
            if (slot.ItemId == itemId && slot.Count < maxStack)
                return true;
        }
        return false;
    }

    private ItemResource EnsurePerkItem(string itemId)
    {
        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        if (item == null)
        {
            item = new ItemResource
            {
                ItemId = itemId,
                DisplayName = PerkMachineOffers.Values.FirstOrDefault(x => x.ItemId == itemId)?.DisplayName ?? itemId,
                Description = "A bottled perk purchased from a vending machine.",
                IsStackable = true,
                MaxStackSize = 100
            };
            ItemRegistry.Instance?.RegisterRuntime(item);
        }

        if (item != null)
        {
            item.DisplayName = PerkMachineOffers.Values.FirstOrDefault(x =>
                string.Equals(x.ItemId, itemId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? item.DisplayName;
            item.IsStackable = true;
            item.MaxStackSize = 100;
            item.Description = "A bottled perk purchased from a vending machine.";

            string iconPath = $"res://Assets/Textures/Items/vending/{itemId}.png";
            if (itemId == "perk_electric_cherry")
                iconPath = "res://Assets/Textures/Items/vending/perk_electic_cherry.png";

            if (ResourceLoader.Exists(iconPath))
                item.Icon = ResourceLoader.Load<Texture2D>(iconPath);
            else
                item.Icon = CreateTintedPerkFallback(
                    "res://Assets/Textures/Items/vending/perk.png",
                    PerkMachineOffers.Values.FirstOrDefault(x => x.ItemId == itemId)?.FallbackTint ?? Colors.White);
        }

        return item;
    }

    private static Texture2D CreateTintedPerkFallback(string path, Color tint)
    {
        Texture2D source = ResourceLoader.Load<Texture2D>(path);
        Image image = source?.GetImage();
        if (image == null)
            return source;

        image.Convert(Image.Format.Rgba8);
        for (int y = 0; y < image.GetHeight(); y++)
        {
            for (int x = 0; x < image.GetWidth(); x++)
            {
                Color pixel = image.GetPixel(x, y);
                if (pixel.A <= 0f)
                    continue;

                pixel.R *= tint.R;
                pixel.G *= tint.G;
                pixel.B *= tint.B;
                image.SetPixel(x, y, pixel);
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    private void CompletePerkMachinePurchase(PerkMachineOffer offer)
    {
        if (offer == null || _survivalProgression == null)
            return;

        EnsurePerkItem(offer.ItemId);
        if (!CanReceivePerkItem(offer.ItemId))
        {
            ShowFeedback("Inventory Full");
            return;
        }

        if (!_survivalProgression.TrySpendExperience(offer.Price))
        {
            ShowFeedback($"Need {offer.Price} XP");
            return;
        }

        int remaining = AddItemToInventory(offer.ItemId, 1);
        if (remaining > 0)
        {
            // Defensive rollback: the capacity check above should make this
            // unreachable, but never charge XP if the item could not be added.
            _survivalProgression.AddExperience(offer.Price);
            ShowFeedback("Could not add perk — XP refunded");
            return;
        }

        FireChanged();
        ShowFeedback($"Purchased {offer.DisplayName}");
    }

    private void CancelPerkMachineHold()
    {
        _perkMachineHoldPending = false;
        _perkMachineHoldTimer = 0f;
        _perkMachineHoldBlockId = "";
        if (_perkMachineProgressBar != null)
        {
            _perkMachineProgressBar.Value = 0;
            _perkMachineProgressBar.Visible = false;
        }
    }
}
