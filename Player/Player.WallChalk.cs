using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

public partial class Player
{
    private const string WallChalkFeaturePrefix = "wallchalk:";
    private const string WallBuyFeaturePrefix = "wallbuy:";
    private const float WallBuyHoldSeconds = 0.8f;

    private sealed class WallBuyItemSnapshot
    {
        public WallBuyItemSnapshot() { }

        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public int GridWidth { get; set; } = 1;
        public int GridHeight { get; set; } = 1;
        public bool CanRotate { get; set; } = true;
        public bool IsStackable { get; set; } = true;
        public int MaxStackSize { get; set; } = 100;
        public float FuelBurnSeconds { get; set; }
        public string[] Tags { get; set; } = Array.Empty<string>();
        public float HeldRotationX { get; set; }
        public float HeldRotationY { get; set; }
        public float HeldRotationZ { get; set; }
        public float HeldPositionX { get; set; }
        public float HeldPositionY { get; set; }
        public float HeldPositionZ { get; set; }
        public string IconPath { get; set; } = "";
        public bool IsEquippable { get; set; }
        public string EquipSlot { get; set; } = "";
        public string PlacesBlockId { get; set; } = "";
        public float BonusHealth { get; set; }
        public float BonusStamina { get; set; }
        public float BonusMana { get; set; }
        public float BonusMovementSpeed { get; set; }
        public float BonusSprintSpeed { get; set; }
        public float BonusCrouchSpeed { get; set; }
        public bool GrantsDoubleJump { get; set; }
        public bool GrantsWallClimb { get; set; }
        public bool GrantsSwimming { get; set; }
        public bool GrantsGliding { get; set; }
        public bool GrantsGrapple { get; set; }
        public float AttackDamage { get; set; }
        public float AttackSpeed { get; set; }
        public float AttackRange { get; set; }
        public string AmmoTypeId { get; set; } = "";
        public int MagazineSize { get; set; }
        public float FireDamage { get; set; }
        public float FireIntervalSeconds { get; set; } = 0.2f;
        public float ReloadDurationSeconds { get; set; } = 1.2f;
        public float RecoilKickBack { get; set; } = 0.025f;
        public float RecoilPitchDegrees { get; set; } = 1f;
        public float RecoilRollDegrees { get; set; } = 0.25f;
        public float BlockAmount { get; set; }
        public bool IsChisel { get; set; }
        public string ToolType { get; set; } = "";
        public float ToolSpeed { get; set; } = 1f;
        public int ToolTier { get; set; }
        public int MiningPower { get; set; } = 1;
        public float CooldownSeconds { get; set; } = 1f;
        public string ToolTraitId { get; set; } = "";
        public float ToolTraitMagnitude { get; set; }
        public string[] ToolTraits { get; set; } = Array.Empty<string>();
        public bool HasDurability { get; set; }
        public bool CanIgnite { get; set; }
        public int MaxDurability { get; set; }
        public bool IsConsumable { get; set; }
        public float HealHealth { get; set; }
        public float RestoreStamina { get; set; }
        public float RestoreMana { get; set; }
        public string SoundPickup { get; set; } = "";
        public string SoundDrop { get; set; } = "";
        public string SoundUse { get; set; } = "";
        public string SoundEquip { get; set; } = "";
        public int CurrentDurability { get; set; }
        public string CustomName { get; set; } = "";
    }

    private sealed class WallBuyRecord
    {
        public WallBuyRecord() { }
        public int Price { get; set; }
        public WallBuyItemSnapshot Item { get; set; }
    }

    private CanvasLayer _wallChalkPromptLayer;
    private HBoxContainer _wallBuyPromptRow;
    private BitmapFontLabel _wallBuyPromptLabel;
    private BitmapFontLabel _wallBuyKeyLabel;
    private BitmapFontLabel _wallBuyForLabel;
    private BitmapFontLabel _wallBuyItemLabel;
    private BitmapFontLabel _wallBuyCostsLabel;
    private BitmapFontLabel _wallBuyPriceLabel;
    private BitmapFontLabel _wallBuyCurrencyLabel;
    private ProgressBar _wallBuyProgressBar;
    private bool _wallBuyEHandled;
    private bool _wallBuyHoldPending;
    private float _wallBuyHoldTimer;
    private Vector3I _wallBuyHoldPosition;
    private string _wallBuyHoldItemId = "";
    private int _wallBuyHoldPrice;

    private void BuildWallChalkPromptUi()
    {
        if (_wallChalkPromptLayer != null)
            return;

        _wallChalkPromptLayer = new CanvasLayer
        {
            Name = "WallChalkPromptLayer",
            Layer = 49
        };
        AddChild(_wallChalkPromptLayer);

        // This is a separate layer like the perk-machine prompt. The row uses
        // real BitmapFontLabel minimum widths rather than estimated text lengths.
        _wallBuyPromptRow = new HBoxContainer
        {
            Name = "WallBuyPromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _wallBuyPromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _wallBuyPromptRow.Position = new Vector2(-500f, -158f);
        _wallBuyPromptRow.Size = new Vector2(1000f, 34f);
        _wallBuyPromptRow.AddThemeConstantOverride("separation", 7);
        _wallChalkPromptLayer.AddChild(_wallBuyPromptRow);

        _wallBuyPromptLabel = CreateWallBuyLabel("WallBuyPrompt", "Hold");
        _wallBuyPromptRow.AddChild(_wallBuyPromptLabel);

        _wallBuyKeyLabel = CreateWallBuyLabel("WallBuyKey", "E");
        _wallBuyPromptRow.AddChild(_wallBuyKeyLabel);

        _wallBuyForLabel = CreateWallBuyLabel("WallBuyFor", "for");
        _wallBuyPromptRow.AddChild(_wallBuyForLabel);

        _wallBuyItemLabel = CreateWallBuyLabel("WallBuyItem", "Item");
        _wallBuyPromptRow.AddChild(_wallBuyItemLabel);

        _wallBuyCostsLabel = CreateWallBuyLabel("WallBuyCosts", "[Costs:");
        _wallBuyPromptRow.AddChild(_wallBuyCostsLabel);

        _wallBuyPriceLabel = CreateWallBuyLabel("WallBuyPrice", "100");
        _wallBuyPromptRow.AddChild(_wallBuyPriceLabel);

        _wallBuyCurrencyLabel = CreateWallBuyLabel("WallBuyCurrency", "XP]");
        _wallBuyPromptRow.AddChild(_wallBuyCurrencyLabel);

        _wallBuyProgressBar = new ProgressBar
        {
            Name = "WallBuyPurchaseProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _wallBuyProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _wallBuyProgressBar.Position = new Vector2(-90f, -122f);
        _wallBuyProgressBar.Size = new Vector2(180f, 7f);
        _wallBuyProgressBar.AddThemeStyleboxOverride(
            "background",
            new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.95f) });
        _wallBuyProgressBar.AddThemeStyleboxOverride(
            "fill",
            new StyleBoxFlat { BgColor = new Color(0.58f, 0.78f, 0.34f, 1f) });
        _wallChalkPromptLayer.AddChild(_wallBuyProgressBar);
    }

    private static BitmapFontLabel CreateWallBuyLabel(string name, string initialText)
    {
        var label = new BitmapFontLabel
        {
            Name = name,
            Text = initialText,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeFontSizeOverride("font_size", 18);
        return label;
    }

    private static bool HasFeaturePrefix(BlockState state, string prefix)
    {
        if (state.Features == null)
            return false;

        foreach (string feature in state.Features)
            if (feature != null && feature.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    private static bool TryDecodeWallBuy(BlockState state, out WallBuyRecord record)
    {
        record = null;
        if (state.Features == null)
            return false;

        foreach (string feature in state.Features)
        {
            if (feature == null ||
                !feature.StartsWith(WallBuyFeaturePrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                string encoded = feature.Substring(WallBuyFeaturePrefix.Length);
                string json = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                WallBuyRecord parsed = JsonSerializer.Deserialize<WallBuyRecord>(json);
                if (parsed?.Item == null ||
                    string.IsNullOrWhiteSpace(parsed.Item.ItemId) ||
                    parsed.Price < 0)
                    return false;

                UpgradeLegacyWallBuyFirearm(parsed.Item);
                record = parsed;
                return true;
            }
            catch (Exception e)
            {
                GD.PrintErr($"Wall chalk: invalid wall-buy data: {e.Message}");
                return false;
            }
        }

        return false;
    }

    private static void UpgradeLegacyWallBuyFirearm(WallBuyItemSnapshot saved)
    {
        if (saved == null || saved.MagazineSize > 0 ||
            (!string.Equals(saved.ItemId, "pistol", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(saved.ItemId, "smg", StringComparison.OrdinalIgnoreCase)))
            return;

        // Chalked wall buys saved before magazine support did not contain
        // firearm fields. Rehydrate those from the current registered weapon
        // rather than replacing its real gun definition with a zero-stat copy.
        ItemResource defaults = ItemRegistry.Instance?.GetItem(saved.ItemId);
        if (defaults == null || defaults.MagazineSize <= 0)
            return;

        Vector3 position = defaults.HeldModelPosition;
        Vector3 rotation = defaults.HeldModelRotationDegrees;
        saved.HeldPositionX = position.X;
        saved.HeldPositionY = position.Y;
        saved.HeldPositionZ = position.Z;
        saved.HeldRotationX = rotation.X;
        saved.HeldRotationY = rotation.Y;
        saved.HeldRotationZ = rotation.Z;
        saved.AmmoTypeId = defaults.AmmoTypeId;
        saved.MagazineSize = defaults.MagazineSize;
        saved.FireDamage = defaults.FireDamage;
        saved.FireIntervalSeconds = defaults.FireIntervalSeconds;
        saved.ReloadDurationSeconds = defaults.ReloadDurationSeconds;
        saved.RecoilKickBack = defaults.RecoilKickBack;
        saved.RecoilPitchDegrees = defaults.RecoilPitchDegrees;
        saved.RecoilRollDegrees = defaults.RecoilRollDegrees;
    }

    private static WallBuyItemSnapshot CreateWallBuySnapshot(
        ItemResource item,
        InventorySlot slot)
    {
        if (item == null || slot == null || slot.IsEmpty)
            return null;

        Vector3 rotation = item.HeldModelRotationDegrees;
        Vector3 heldPosition = item.HeldModelPosition;
        return new WallBuyItemSnapshot
        {
            ItemId = item.ItemId,
            DisplayName = item.DisplayName,
            Description = item.Description,
            GridWidth = item.GridWidth,
            GridHeight = item.GridHeight,
            CanRotate = item.CanRotate,
            IsStackable = item.IsStackable,
            MaxStackSize = item.MaxStackSize,
            FuelBurnSeconds = item.FuelBurnSeconds,
            Tags = item.Tags == null ? Array.Empty<string>() : (string[])item.Tags.Clone(),
            HeldRotationX = rotation.X,
            HeldRotationY = rotation.Y,
            HeldRotationZ = rotation.Z,
            HeldPositionX = heldPosition.X,
            HeldPositionY = heldPosition.Y,
            HeldPositionZ = heldPosition.Z,
            IconPath = item.Icon?.ResourcePath ?? "",
            IsEquippable = item.IsEquippable,
            EquipSlot = item.EquipSlot,
            PlacesBlockId = item.PlacesBlockId,
            BonusHealth = item.BonusHealth,
            BonusStamina = item.BonusStamina,
            BonusMana = item.BonusMana,
            BonusMovementSpeed = item.BonusMovementSpeed,
            BonusSprintSpeed = item.BonusSprintSpeed,
            BonusCrouchSpeed = item.BonusCrouchSpeed,
            GrantsDoubleJump = item.GrantsDoubleJump,
            GrantsWallClimb = item.GrantsWallClimb,
            GrantsSwimming = item.GrantsSwimming,
            GrantsGliding = item.GrantsGliding,
            GrantsGrapple = item.GrantsGrapple,
            AttackDamage = item.AttackDamage,
            AttackSpeed = item.AttackSpeed,
            AttackRange = item.AttackRange,
            AmmoTypeId = item.AmmoTypeId,
            MagazineSize = item.MagazineSize,
            FireDamage = item.FireDamage,
            FireIntervalSeconds = item.FireIntervalSeconds,
            ReloadDurationSeconds = item.ReloadDurationSeconds,
            RecoilKickBack = item.RecoilKickBack,
            RecoilPitchDegrees = item.RecoilPitchDegrees,
            RecoilRollDegrees = item.RecoilRollDegrees,
            BlockAmount = item.BlockAmount,
            IsChisel = item.IsChisel,
            ToolType = item.ToolType,
            ToolSpeed = item.ToolSpeed,
            ToolTier = item.ToolTier,
            MiningPower = item.MiningPower,
            CooldownSeconds = item.CooldownSeconds,
            ToolTraitId = item.ToolTraitId,
            ToolTraitMagnitude = item.ToolTraitMagnitude,
            ToolTraits = item.ToolTraits == null ? Array.Empty<string>() : (string[])item.ToolTraits.Clone(),
            HasDurability = item.HasDurability,
            CanIgnite = item.CanIgnite,
            MaxDurability = item.MaxDurability,
            IsConsumable = item.IsConsumable,
            HealHealth = item.HealHealth,
            RestoreStamina = item.RestoreStamina,
            RestoreMana = item.RestoreMana,
            SoundPickup = item.SoundPickup,
            SoundDrop = item.SoundDrop,
            SoundUse = item.SoundUse,
            SoundEquip = item.SoundEquip,
            CurrentDurability = slot.CurrentDurability,
            CustomName = slot.CustomName ?? ""
        };
    }

    private ItemResource RestoreWallBuyItem(WallBuyItemSnapshot saved)
    {
        if (saved == null || string.IsNullOrWhiteSpace(saved.ItemId))
            return null;

        ItemResource previous = ItemRegistry.Instance?.GetItem(saved.ItemId);
        Texture2D icon = previous?.Icon;
        if (!string.IsNullOrWhiteSpace(saved.IconPath) &&
            ResourceLoader.Exists(saved.IconPath))
            icon = ResourceLoader.Load<Texture2D>(saved.IconPath);

        var item = new ItemResource
        {
            ItemId = saved.ItemId,
            DisplayName = saved.DisplayName,
            Description = saved.Description,
            GridWidth = saved.GridWidth,
            GridHeight = saved.GridHeight,
            CanRotate = saved.CanRotate,
            IsStackable = saved.IsStackable,
            MaxStackSize = saved.MaxStackSize,
            FuelBurnSeconds = saved.FuelBurnSeconds,
            Tags = saved.Tags == null ? Array.Empty<string>() : (string[])saved.Tags.Clone(),
            HeldModelRotationDegrees = new Vector3(
                saved.HeldRotationX, saved.HeldRotationY, saved.HeldRotationZ),
            HeldModelPosition = new Vector3(
                saved.HeldPositionX, saved.HeldPositionY, saved.HeldPositionZ),
            Icon = icon,
            IsEquippable = saved.IsEquippable,
            EquipSlot = saved.EquipSlot,
            PlacesBlockId = saved.PlacesBlockId,
            BonusHealth = saved.BonusHealth,
            BonusStamina = saved.BonusStamina,
            BonusMana = saved.BonusMana,
            BonusMovementSpeed = saved.BonusMovementSpeed,
            BonusSprintSpeed = saved.BonusSprintSpeed,
            BonusCrouchSpeed = saved.BonusCrouchSpeed,
            GrantsDoubleJump = saved.GrantsDoubleJump,
            GrantsWallClimb = saved.GrantsWallClimb,
            GrantsSwimming = saved.GrantsSwimming,
            GrantsGliding = saved.GrantsGliding,
            GrantsGrapple = saved.GrantsGrapple,
            AttackDamage = saved.AttackDamage,
            AttackSpeed = saved.AttackSpeed,
            AttackRange = saved.AttackRange,
            AmmoTypeId = saved.AmmoTypeId,
            MagazineSize = saved.MagazineSize,
            FireDamage = saved.FireDamage,
            FireIntervalSeconds = saved.FireIntervalSeconds,
            ReloadDurationSeconds = saved.ReloadDurationSeconds,
            RecoilKickBack = saved.RecoilKickBack,
            RecoilPitchDegrees = saved.RecoilPitchDegrees,
            RecoilRollDegrees = saved.RecoilRollDegrees,
            BlockAmount = saved.BlockAmount,
            IsChisel = saved.IsChisel,
            ToolType = saved.ToolType,
            ToolSpeed = saved.ToolSpeed,
            ToolTier = saved.ToolTier,
            MiningPower = saved.MiningPower,
            CooldownSeconds = saved.CooldownSeconds,
            ToolTraitId = saved.ToolTraitId,
            ToolTraitMagnitude = saved.ToolTraitMagnitude,
            ToolTraits = saved.ToolTraits == null ? Array.Empty<string>() : (string[])saved.ToolTraits.Clone(),
            HasDurability = saved.HasDurability,
            CanIgnite = saved.CanIgnite,
            MaxDurability = saved.MaxDurability,
            IsConsumable = saved.IsConsumable,
            HealHealth = saved.HealHealth,
            RestoreStamina = saved.RestoreStamina,
            RestoreMana = saved.RestoreMana,
            SoundPickup = saved.SoundPickup,
            SoundDrop = saved.SoundDrop,
            SoundUse = saved.SoundUse,
            SoundEquip = saved.SoundEquip
        };

        ItemRegistry.Instance?.RegisterOrReplaceRuntime(item);
        return item;
    }

    private void SetWallChalkBuyFromCommand(string[] parts)
    {
        if (GameModeManager.Instance?.IsCreate != true)
        {
            ShowFeedback("Wall buys require Create mode.");
            return;
        }

        if (parts == null || parts.Length != 2 ||
            !int.TryParse(parts[1], out int price) || price < 0)
        {
            ShowFeedback("Usage: /chalk <XP cost> while looking at a chalk wall.");
            return;
        }

        if (!TryGetCommandTarget(out Vector3I target))
        {
            ShowFeedback("Look directly at a placed wall chalk.");
            return;
        }

        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
        {
            ShowFeedback("World is not ready.");
            return;
        }

        BlockState state = cm.GetBlockAtWorld(target);
        string chalkFeature = state.Features?.FirstOrDefault(feature =>
            feature != null &&
            feature.StartsWith(WallChalkFeaturePrefix, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(chalkFeature) ||
            OverlayRegistry.Instance?.OverlayExists(chalkFeature) != true)
        {
            ShowFeedback("Look directly at a placed wall chalk.");
            return;
        }

        if (_inventory?.Slots == null ||
            MainInvSize + _selectedSlot >= _inventory.Slots.Length)
        {
            ShowFeedback("Hold the item you want to sell in your hand.");
            return;
        }

        InventorySlot heldSlot = _inventory.Slots[MainInvSize + _selectedSlot];
        if (heldSlot == null || heldSlot.IsEmpty)
        {
            ShowFeedback("Hold the item you want to sell in your hand.");
            return;
        }

        ItemResource heldItem = ItemRegistry.Instance?.GetItem(heldSlot.ItemId);
        WallBuyItemSnapshot snapshot = CreateWallBuySnapshot(heldItem, heldSlot);
        if (snapshot == null)
        {
            ShowFeedback("The held item could not be copied.");
            return;
        }

        var record = new WallBuyRecord { Price = price, Item = snapshot };
        string json = JsonSerializer.Serialize(record);
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        var keptFeatures = new List<string>();
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
            {
                if (feature == null ||
                    feature.StartsWith(WallBuyFeaturePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                keptFeatures.Add(feature);
            }
        }
        keptFeatures.Add(WallBuyFeaturePrefix + encoded);
        state.Features = keptFeatures.ToArray();
        cm.SetBlockAtWorld(target, state);

        string displayName = string.IsNullOrWhiteSpace(snapshot.CustomName)
            ? snapshot.DisplayName
            : snapshot.CustomName;
        ShowFeedback($"Wall buy set: {displayName} for {price} XP");
    }

    private bool TryPlaceWallChalkAtCrosshair()
    {
        OverlayRegistry registry = OverlayRegistry.Instance;
        if (registry == null ||
            !registry.TryGetWallChalkOverlayForItem(
                _selectedBlockId, out OverlayResource chalk))
            return false;

        // Chalk is a single click action, not a continuously placeable block.
        // Stop the repeat-placement loop even when the placement is invalid.
        _isPlacing = false;
        _placeTimer = 0f;

        if (GameModeManager.Instance?.IsCreate != true)
        {
            ShowFeedback("Wall chalk can only be placed in Create mode.");
            return true;
        }

        if (_rayCast == null || !_rayCast.IsColliding())
        {
            ShowFeedback("Look at a solid block face to place chalk.");
            return true;
        }

        ChunkManager cm = ChunkManager.Instance;
        Vector3 pointInsideBlock =
            _rayCast.GetCollisionPoint() - _rayCast.GetCollisionNormal() * 0.001f;
        Vector3I cell = new(
            Mathf.FloorToInt(pointInsideBlock.X),
            Mathf.FloorToInt(pointInsideBlock.Y),
            Mathf.FloorToInt(pointInsideBlock.Z));

        BlockState state = cm?.GetBlockAtWorld(cell) ?? BlockState.Air;
        BlockResource resource = BlockRegistry.Instance?.GetBlock(state.BlockId);
        if (cm == null || state.IsAir() || !state.IsFullBlock() ||
            resource == null || !resource.IsSolid || resource.IsTransparent ||
            resource.IsLiquid || resource.IsCustomShape)
        {
            ShowFeedback("Wall chalk needs a solid full block.");
            return true;
        }

        var features = new List<string>();
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
            {
                // Replace only the artwork. Keep the wall-buy snapshot so
                // changing a chalk picture does not silently delete the shop.
                if (feature != null &&
                    feature.StartsWith(WallChalkFeaturePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                features.Add(feature);
            }
        }

        features.Add(chalk.OverlayId);
        state.Features = features.ToArray();
        cm.SetBlockAtWorld(cell, state);
        _worldStats?.RecordBlockPlaced();
        ShowFeedback($"Placed {chalk.DisplayName} chalk.");
        return true;
    }

    private bool TryGetAimedWallBuy(
        out Vector3I position,
        out WallBuyRecord record)
    {
        position = default;
        record = null;

        if (!TryGetAimedVoxelCell(
                (cell, state) => HasFeaturePrefix(state, WallBuyFeaturePrefix),
                out position))
            return false;

        BlockState state = ChunkManager.Instance?.GetBlockAtWorld(position) ?? BlockState.Air;
        return TryDecodeWallBuy(state, out record);
    }

    private bool TryBeginWallBuyHold()
    {
        if (_wallBuyHoldPending ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen ||
            _chatOpen || _pauseMenu?.IsOpen == true ||
            _stats?.IsDead == true)
            return false;

        if (!TryGetAimedWallBuy(out Vector3I position, out WallBuyRecord record))
            return false;

        _wallBuyHoldPending = true;
        _wallBuyHoldTimer = 0f;
        _wallBuyHoldPosition = position;
        _wallBuyHoldItemId = record.Item.ItemId;
        _wallBuyHoldPrice = GetWallBuyPurchasePrice(record);
        if (_wallBuyProgressBar != null)
        {
            _wallBuyProgressBar.Value = 0f;
            _wallBuyProgressBar.Visible = true;
        }
        return true;
    }

    private void UpdateWallChalkInteraction(float delta)
    {
        bool hasTarget = TryGetAimedWallBuy(
            out Vector3I aimedPosition,
            out WallBuyRecord record);

        bool canInteract = hasTarget &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        if (_wallBuyPromptRow != null)
        {
            Color hoverTextColor =
                SettingsManager.Instance?.HoverTextColor ?? Colors.Black;

            if (canInteract && !_wallBuyHoldPending && record?.Item != null)
            {
                string displayName = string.IsNullOrWhiteSpace(record.Item.CustomName)
                    ? record.Item.DisplayName
                    : record.Item.CustomName;
                if (string.IsNullOrWhiteSpace(displayName))
                    displayName = record.Item.ItemId;

                Color keyColor = new Color(1f, 0.8f, 0.3f);
                _wallBuyPromptLabel.Text = "Hold";
                _wallBuyKeyLabel.Text =
                    KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
                _wallBuyForLabel.Text = "for";
                _wallBuyItemLabel.Text = displayName;
                _wallBuyCostsLabel.Text = "[Costs:";
                int displayedPrice = GetWallBuyPurchasePrice(record);
                _wallBuyPriceLabel.Text = displayedPrice.ToString();
                _wallBuyCurrencyLabel.Text = "XP]";

                _wallBuyPromptLabel.FontColor = hoverTextColor;
                _wallBuyKeyLabel.FontColor = keyColor;
                _wallBuyForLabel.FontColor = hoverTextColor;
                _wallBuyItemLabel.FontColor = hoverTextColor;
                _wallBuyCostsLabel.FontColor = hoverTextColor;
                _wallBuyPriceLabel.FontColor =
                    _survivalProgression != null &&
                    _survivalProgression.ExperienceProgress >= displayedPrice
                        ? hoverTextColor
                        : new Color(1f, 0.16f, 0.16f);
                _wallBuyCurrencyLabel.FontColor = hoverTextColor;
                _wallBuyPromptRow.Visible = true;
            }
            else
            {
                _wallBuyPromptRow.Visible = false;
            }
        }

        if (!_wallBuyHoldPending)
            return;

        if (!canInteract ||
            aimedPosition != _wallBuyHoldPosition ||
            record?.Item == null ||
            !string.Equals(record.Item.ItemId, _wallBuyHoldItemId, StringComparison.OrdinalIgnoreCase) ||
            GetWallBuyPurchasePrice(record) != _wallBuyHoldPrice ||
            !Input.IsActionPressed("interact"))
        {
            CancelWallBuyHold();
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Velocity.LengthSquared() > 0.15f)
        {
            CancelWallBuyHold();
            return;
        }

        if (_survivalProgression == null ||
            _survivalProgression.ExperienceProgress < GetWallBuyPurchasePrice(record) ||
            !CanReceiveWallBuyItem(record.Item))
        {
            _wallBuyHoldTimer = 0f;
            if (_wallBuyProgressBar != null)
                _wallBuyProgressBar.Value = 0f;
            return;
        }

        _wallBuyHoldTimer += delta;
        if (_wallBuyProgressBar != null)
            _wallBuyProgressBar.Value =
                Mathf.Clamp(_wallBuyHoldTimer / WallBuyHoldSeconds, 0f, 1f);

        if (_wallBuyHoldTimer >= WallBuyHoldSeconds)
        {
            CompleteWallBuyPurchase(record);
            CancelWallBuyHold();
        }
    }

    private bool HasInventoryItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || _inventory?.Slots == null)
            return false;
        foreach (InventorySlot slot in _inventory.Slots)
            if (slot != null && !slot.IsEmpty &&
                string.Equals(slot.ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private int GetWallBuyPurchasePrice(WallBuyRecord record)
    {
        if (record?.Item == null) return 0;
        return record.Item.MagazineSize > 0 && HasInventoryItem(record.Item.ItemId)
            ? Mathf.CeilToInt(record.Price * 0.5f)
            : record.Price;
    }

    private bool CanAddInventoryCount(string itemId, int count, int reservedEmptySlots = 0)
    {
        if (string.IsNullOrWhiteSpace(itemId) || count <= 0 || _inventory?.Slots == null)
            return false;
        ItemResource definition = ItemRegistry.Instance?.GetItem(itemId);
        bool stackable = definition == null || definition.IsStackable;
        int stackLimit = stackable
            ? Mathf.Max(1, Mathf.Min(_inventory.MaxStackSize,
                definition?.MaxStackSize ?? _inventory.MaxStackSize))
            : 1;
        int remaining = count;
        if (stackable)
        {
            foreach (InventorySlot slot in _inventory.Slots)
            {
                if (slot == null || slot.IsEmpty ||
                    !string.Equals(slot.ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                    continue;
                remaining -= Mathf.Max(0, stackLimit - slot.Count);
                if (remaining <= 0) break;
            }
        }
        int emptySlots = 0;
        foreach (InventorySlot slot in _inventory.Slots)
            if (slot == null || slot.IsEmpty) emptySlots++;
        int neededSlots = remaining <= 0 ? 0 :
            (stackable ? Mathf.CeilToInt((float)remaining / stackLimit) : remaining);
        return neededSlots + reservedEmptySlots <= emptySlots;
    }

    private bool CanReceiveWallBuyItem(WallBuyItemSnapshot item)
    {
        if (item == null || _inventory?.Slots == null)
            return false;

        if (item.MagazineSize > 0 && !string.IsNullOrWhiteSpace(item.AmmoTypeId))
        {
            bool ownsGun = HasInventoryItem(item.ItemId);
            int ammoAward = item.MagazineSize * (ownsGun ? 1 : 2);
            int gunSlotReservation = ownsGun ? 0 : 1;
            return (ownsGun || CanAddInventoryCount(item.ItemId, 1)) &&
                   CanAddInventoryCount(item.AmmoTypeId, ammoAward, gunSlotReservation);
        }

        return CanAddInventoryCount(item.ItemId, 1);
    }

    private void CompleteWallBuyPurchase(WallBuyRecord record)
    {
        if (record?.Item == null || _survivalProgression == null)
            return;

        WallBuyItemSnapshot snapshot = record.Item;
        bool isFirearm = snapshot.MagazineSize > 0 &&
                         !string.IsNullOrWhiteSpace(snapshot.AmmoTypeId);
        bool alreadyOwnsGun = isFirearm && HasInventoryItem(snapshot.ItemId);
        int purchasePrice = GetWallBuyPurchasePrice(record);
        int ammoAward = isFirearm
            ? snapshot.MagazineSize * (alreadyOwnsGun ? 1 : 2)
            : 0;

        if (!CanReceiveWallBuyItem(snapshot))
        {
            ShowFeedback("Inventory Full");
            return;
        }

        ItemResource restored = RestoreWallBuyItem(snapshot);
        if (restored == null)
        {
            ShowFeedback("Wall-buy item could not be restored.");
            return;
        }
        if (!_survivalProgression.TrySpendExperience(purchasePrice))
        {
            ShowFeedback($"Need {purchasePrice} XP");
            return;
        }

        if (isFirearm)
        {
            // First purchase adds an empty gun and two magazines of reserve
            // rounds. Repeat purchases are discounted reserve-ammo refills.
            if (!alreadyOwnsGun)
            {
                int gunRemaining = AddItemToInventory(snapshot.ItemId, 1);
                if (gunRemaining > 0)
                {
                    _survivalProgression.AddExperience(purchasePrice);
                    RefreshExperienceBar();
                    ShowFeedback("Could not add firearm — XP refunded");
                    return;
                }

                // A chalk-wall firearm is delivered ready to use, with a full
                // magazine loaded and the awarded rounds kept as reserve ammo.
                foreach (InventorySlot ownedSlot in _inventory.Slots)
                {
                    if (ownedSlot != null &&
                        !ownedSlot.IsEmpty &&
                        ownedSlot.ItemId == snapshot.ItemId)
                    {
                        ownedSlot.AmmoInMagazine = snapshot.MagazineSize;
                        break;
                    }
                }
            }

            int ammoRemaining = AddItemToInventory(snapshot.AmmoTypeId, ammoAward);
            if (ammoRemaining > 0)
            {
                if (!alreadyOwnsGun) _inventory.RemoveItem(snapshot.ItemId, 1);
                _survivalProgression.AddExperience(purchasePrice);
                RefreshExperienceBar();
                ShowFeedback("Could not add ammunition — purchase refunded");
                return;
            }

            FireChanged();
            ShowFeedback(alreadyOwnsGun
                ? $"Purchased {ammoAward} {snapshot.AmmoTypeId.Replace('_', ' ')}."
                : $"Purchased {snapshot.DisplayName} and {ammoAward} {snapshot.AmmoTypeId.Replace('_', ' ')}.");
            return;
        }

        int remaining = AddItemToInventory(
            snapshot.ItemId, 1, snapshot.CurrentDurability, snapshot.CustomName);
        if (remaining > 0)
        {
            _survivalProgression.AddExperience(purchasePrice);
            RefreshExperienceBar();
            ShowFeedback("Could not add wall-buy item — XP refunded");
            return;
        }

        FireChanged();
        string displayName = string.IsNullOrWhiteSpace(snapshot.CustomName)
            ? snapshot.DisplayName
            : snapshot.CustomName;
        ShowFeedback($"Purchased {displayName}");
    }

    private void CancelWallBuyHold()
    {
        _wallBuyHoldPending = false;
        _wallBuyHoldTimer = 0f;
        _wallBuyHoldItemId = "";
        _wallBuyHoldPrice = 0;
        if (_wallBuyProgressBar != null)
        {
            _wallBuyProgressBar.Value = 0f;
            _wallBuyProgressBar.Visible = false;
        }
    }
}
