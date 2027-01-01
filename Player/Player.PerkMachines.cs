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
            ["juggernog"] = new() { DisplayName = "Juggernaut", ItemId = "perk_juggernog", Price = 250, FallbackTint = new Color(0.88f, 0.16f, 0.12f) },
            ["quick_revive_machine"] = new() { DisplayName = "Quick Revive", ItemId = "perk_quick_revive", Price = 150, FallbackTint = new Color(0.18f, 0.48f, 0.95f) },
            ["speed_cola_machine"] = new() { DisplayName = "Speed Cola", ItemId = "perk_speed_cola", Price = 300, FallbackTint = new Color(0.2f, 0.8f, 0.35f) },
            ["double_tap_machine"] = new() { DisplayName = "Double Tap", ItemId = "perk_double_tap", Price = 200, FallbackTint = new Color(0.95f, 0.75f, 0.12f) },
            ["staminup_machine"] = new() { DisplayName = "Stamina Up", ItemId = "perk_stamin-up", Price = 200, FallbackTint = new Color(0.95f, 0.48f, 0.12f) },
            ["phd_flopper_machine"] = new() { DisplayName = "Flopper", ItemId = "perk_phd_flopper", Price = 200, FallbackTint = new Color(0.58f, 0.2f, 0.88f) },
            ["deadshot_machine"] = new() { DisplayName = "Deadshot", ItemId = "perk_deadshot_daiquiri", Price = 150, FallbackTint = new Color(0.82f, 0.16f, 0.2f) },
            ["mule_kick_machine"] = new() { DisplayName = "Mule Kick", ItemId = "perk_mule_kick", Price = 400, FallbackTint = new Color(0.95f, 0.52f, 0.12f) },
            ["electric_cherry_machine"] = new() { DisplayName = "Electric Cherry", ItemId = "perk_electric_cherry", Price = 200, FallbackTint = new Color(0.72f, 0.18f, 0.82f) },
            ["tombstone_machine"] = new() { DisplayName = "Tombstone", ItemId = "perk_tombstone", Price = 200, FallbackTint = new Color(0.16f, 0.28f, 0.72f) },
            ["widows_wine_machine"] = new() { DisplayName = "Widow's Wine", ItemId = "perk_widows_wine", Price = 400, FallbackTint = new Color(0.42f, 0.16f, 0.72f) },
            ["der_wunderfizz_machine"] = new() { DisplayName = "Wonderfix", ItemId = "perk_wonderfix_random", Price = 250, FallbackTint = new Color(0.42f, 0.46f, 0.82f) }
        };

    private const float PerkMachineHoldSeconds = 0.8f;
    private CanvasLayer _perkMachinePromptLayer;
    private HBoxContainer _perkMachinePromptRow;
    private BitmapFontLabel _perkMachinePromptLabel;
    private BitmapFontLabel _perkMachineKeyLabel;
    private BitmapFontLabel _perkMachineForLabel;
    private BitmapFontLabel _perkMachineItemLabel;
    private BitmapFontLabel _perkMachineCostsLabel;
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
            Layer = 48
        };
        AddChild(_perkMachinePromptLayer);

        // Use the same centre-bottom layout as the working campfire, barricade
        // and debris prompts. A container measures the three text parts using
        // BitmapFontLabel's real minimum sizes instead of estimated glyph widths.
        _perkMachinePromptRow = new HBoxContainer
        {
            Name = "PerkMachinePromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkMachinePromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkMachinePromptRow.Position = new Vector2(-420f, -158f);
        _perkMachinePromptRow.Size = new Vector2(840f, 34f);
        _perkMachinePromptRow.AddThemeConstantOverride("separation", 8);
        _perkMachinePromptLayer.AddChild(_perkMachinePromptRow);

        _perkMachinePromptLabel = CreatePerkPromptLabel(
            "PerkMachinePrompt", "Hold");
        _perkMachinePromptRow.AddChild(_perkMachinePromptLabel);

        _perkMachineKeyLabel = CreatePerkPromptLabel("PerkMachineKey", "E");
        _perkMachinePromptRow.AddChild(_perkMachineKeyLabel);

        _perkMachineForLabel = CreatePerkPromptLabel("PerkMachineFor", "for");
        _perkMachinePromptRow.AddChild(_perkMachineForLabel);

        _perkMachineItemLabel = CreatePerkPromptLabel("PerkMachineItem", "Juggernog");
        _perkMachinePromptRow.AddChild(_perkMachineItemLabel);

        _perkMachineCostsLabel = CreatePerkPromptLabel("PerkMachineCosts", "[Costs:");
        _perkMachinePromptRow.AddChild(_perkMachineCostsLabel);

        _perkMachinePriceLabel = CreatePerkPromptLabel("PerkMachinePrice", "250");
        _perkMachinePromptRow.AddChild(_perkMachinePriceLabel);

        _perkMachineCurrencyLabel = CreatePerkPromptLabel("PerkMachineCurrency", "XP]");
        _perkMachinePromptRow.AddChild(_perkMachineCurrencyLabel);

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

    private static BitmapFontLabel CreatePerkPromptLabel(
        string name,
        string text)
    {
        var label = new BitmapFontLabel
        {
            Name = name,
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeFontSizeOverride("font_size", 18);
        return label;
    }

    private bool TryGetAimedPerkMachine(
        out Vector3I position,
        out string blockId,
        out PerkMachineOffer offer)
    {
        position = default;
        blockId = "";
        offer = null;
        if (!TryGetAimedInteractionCell(true, out position))
            return false;
        BlockState state = ChunkManager.Instance.GetBlockAtWorld(position);
        blockId = state.BlockId;
        return blockId != null && PerkMachineOffers.TryGetValue(blockId, out offer);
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

        // Keep the machine prompt independent from barricades and debris.
        // The row is laid out by Godot's container using each bitmap label's
        // actual minimum width, so long perk names cannot collapse or clip it.
        if (_perkMachinePromptRow != null)
        {
            Color hoverTextColor =
                SettingsManager.Instance?.HoverTextColor ?? Colors.Black;

            if (canInteract && !_perkMachineHoldPending && offer != null)
            {
                Color keyColor = new Color(1f, 0.8f, 0.3f);
                _perkMachinePromptLabel.Text = "Hold";
                _perkMachineKeyLabel.Text =
                    KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
                _perkMachineForLabel.Text = "for";
                _perkMachineItemLabel.Text = offer.DisplayName;
                _perkMachineCostsLabel.Text = "[Costs:";
                _perkMachinePriceLabel.Text = offer.Price.ToString();
                _perkMachineCurrencyLabel.Text = "XP]";

                _perkMachinePromptLabel.FontColor = hoverTextColor;
                _perkMachineKeyLabel.FontColor = keyColor;
                _perkMachineForLabel.FontColor = hoverTextColor;
                _perkMachineItemLabel.FontColor = hoverTextColor;
                _perkMachineCostsLabel.FontColor = hoverTextColor;
                _perkMachinePriceLabel.FontColor =
                    _survivalProgression != null &&
                    _survivalProgression.ExperienceProgress >= offer.Price
                        ? hoverTextColor
                        : new Color(1f, 0.16f, 0.16f);
                _perkMachineCurrencyLabel.FontColor = hoverTextColor;
                _perkMachinePromptRow.Visible = true;
            }
            else
            {
                _perkMachinePromptRow.Visible = false;
            }
        }

        if (!_perkMachineHoldPending)
            return;

        if (!canInteract ||
            aimedPosition != _perkMachineHoldPosition ||
            !string.Equals(aimedBlockId, _perkMachineHoldBlockId, StringComparison.OrdinalIgnoreCase) ||
            !Input.IsActionPressed("interact"))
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

        string purchasedItemId = string.Equals(
            offer.ItemId, "perk_wonderfix_random", StringComparison.OrdinalIgnoreCase)
            ? PickWonderfixPerkItem()
            : offer.ItemId;
        EnsurePerkItem(purchasedItemId);
        if (!CanReceivePerkItem(purchasedItemId))
        {
            ShowFeedback("Inventory Full");
            return;
        }

        if (!_survivalProgression.TrySpendExperience(offer.Price))
        {
            ShowFeedback($"Need {offer.Price} XP");
            return;
        }

        int remaining = AddItemToInventory(purchasedItemId, 1);
        if (remaining > 0)
        {
            // Defensive rollback: the capacity check above should make this
            // unreachable, but never charge XP if the item could not be added.
            _survivalProgression.AddExperience(offer.Price);
            ShowFeedback("Could not add perk — XP refunded");
            return;
        }

        FireChanged();
        string prizeName = ItemRegistry.Instance?.GetItem(purchasedItemId)?.DisplayName ?? offer.DisplayName;
        ShowFeedback(string.Equals(offer.ItemId, "perk_wonderfix_random", StringComparison.OrdinalIgnoreCase)
            ? $"Wonderfix: {prizeName}"
            : $"Purchased {offer.DisplayName}");
        if (string.Equals(offer.ItemId, "perk_wonderfix_random", StringComparison.OrdinalIgnoreCase))
            RegisterWonderfixMachinePurchase(_perkMachineHoldPosition);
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
