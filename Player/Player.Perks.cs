using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class Player
{
    private const float PerkDrinkSeconds = 1.6f;
    private const float DownedBleedoutSeconds = 45f;
    private const float BaseReviveSeconds = 3f;
    private const float ReviveRange = 2.6f;

    private readonly HashSet<string> _activePerks = new(StringComparer.OrdinalIgnoreCase);
    private CanvasLayer _perkHudLayer;
    private HBoxContainer _perkHudRow;
    private ProgressBar _perkDrinkProgress;
    private ProgressBar _reviveProgressBar;
    private bool _perkDrinkPending;
    private float _perkDrinkTimer;
    private int _perkDrinkSlotIndex = -1;
    private string _perkDrinkItemId = "";
    private Transform3D _perkDrinkHeldBaseTransform = Transform3D.Identity;
    private bool _hasPerkDrinkHeldBaseTransform;
    private bool _isDowned;
    private float _downedTimer;
    private Player _reviveTarget;
    private float _reviveTimer;
    private readonly RandomNumberGenerator _wonderfixRandom = new();
    private readonly Dictionary<Vector3I, int> _wonderfixUseCounts = new();
    private List<InventorySlot> _tombstoneInventorySnapshot;
    private List<string> _tombstonePerkSnapshot;
    private bool _tombstoneSnapshotValid;

    public bool IsDowned => _isDowned;
    public IReadOnlyCollection<string> ActivePerks => _activePerks;

    private bool HasPerk(string itemId) =>
        !string.IsNullOrWhiteSpace(itemId) && _activePerks.Contains(itemId);

    private void BuildPerkHud()
    {
        _perkHudLayer = new CanvasLayer { Name = "PerkHudLayer", Layer = 6 };
        GetTree().Root.CallDeferred("add_child", _perkHudLayer);

        _perkHudRow = new HBoxContainer
        {
            Name = "ActivePerkBar",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _perkHudRow.AnchorLeft = 0.5f;
        _perkHudRow.AnchorRight = 0.5f;
        _perkHudRow.AnchorTop = 0f;
        _perkHudRow.AnchorBottom = 0f;
        _perkHudRow.OffsetLeft = -180f;
        _perkHudRow.OffsetRight = 180f;
        _perkHudRow.OffsetTop = 12f;
        _perkHudRow.OffsetBottom = 52f;
        _perkHudRow.AddThemeConstantOverride("separation", 5);
        _perkHudLayer.AddChild(_perkHudRow);

        _perkDrinkProgress = new ProgressBar
        {
            Name = "PerkDrinkProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _perkDrinkProgress.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _perkDrinkProgress.Position = new Vector2(-80f, -112f);
        _perkDrinkProgress.Size = new Vector2(160f, 6f);
        _perkDrinkProgress.AddThemeStyleboxOverride(
            "background", new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.9f) });
        _perkDrinkProgress.AddThemeStyleboxOverride(
            "fill", new StyleBoxFlat { BgColor = new Color(0.55f, 0.82f, 0.95f, 1f) });
        _perkHudLayer.AddChild(_perkDrinkProgress);

        _reviveProgressBar = new ProgressBar
        {
            Name = "ReviveProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _reviveProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _reviveProgressBar.Position = new Vector2(-90f, -128f);
        _reviveProgressBar.Size = new Vector2(180f, 7f);
        _reviveProgressBar.AddThemeStyleboxOverride(
            "background", new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.9f) });
        _reviveProgressBar.AddThemeStyleboxOverride(
            "fill", new StyleBoxFlat { BgColor = new Color(0.25f, 0.85f, 0.45f, 1f) });
        _perkHudLayer.AddChild(_reviveProgressBar);
    }

    private void RefreshPerkHud()
    {
        if (_perkHudRow == null)
            return;

        foreach (Node child in _perkHudRow.GetChildren())
        {
            _perkHudRow.RemoveChild(child);
            child.QueueFree();
        }

        foreach (string perkId in _activePerks)
        {
            ItemResource item = EnsurePerkItem(perkId);
            Texture2D machineIcon = GetPerkMachineHudTexture(perkId);
            if (machineIcon == null)
                machineIcon = item?.Icon;
            if (machineIcon == null)
                continue;

            _perkHudRow.AddChild(new TextureRect
            {
                Name = perkId,
                Texture = machineIcon,
                CustomMinimumSize = new Vector2(34f, 34f),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                TooltipText = item.DisplayName
            });
        }

        _perkHudRow.Visible = _activePerks.Count > 0 && _hudVisible;
    }

    private Texture2D GetPerkMachineHudTexture(string perkId)
    {
        string textureName = perkId?.ToLowerInvariant() switch
        {
            "perk_juggernog" => "juggernog",
            "perk_speed_cola" => "speed_cola",
            "perk_quick_revive" => "quick_revive",
            "perk_stamin-up" => "staminup",
            "perk_double_tap" => "double_tap",
            "perk_phd_flopper" => "phd_flopper",
            "perk_deadshot_daiquiri" => "deadshot_daiquiri",
            "perk_mule_kick" => "mule_kick",
            "perk_tombstone" => "tombstone",
            "perk_electric_cherry" => "electric_cherry",
            "perk_widows_wine" => "widows_wine",
            _ => ""
        };
        if (string.IsNullOrEmpty(textureName))
            return null;
        string path = $"res://Assets/Textures/Items/vending/{textureName}.png";
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
    }

    private bool TryStartPerkDrink()
    {
        if (_isDowned || _stats?.IsDead == true || _inventoryOpen ||
            _containerOpen || _creativeMenuOpen || _chatOpen ||
            _pauseMenu?.IsOpen == true || _perkDrinkPending || _inventory?.Slots == null)
            return false;

        int slotIndex = MainInvSize + _selectedSlot;
        if (slotIndex < 0 || slotIndex >= _inventory.Slots.Length)
            return false;

        InventorySlot slot = _inventory.Slots[slotIndex];
        if (slot == null || slot.IsEmpty ||
            !slot.ItemId.StartsWith("perk_", StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.Equals(slot.ItemId, "perk_vulture_aid", StringComparison.OrdinalIgnoreCase))
        {
            ShowFeedback("Vulture Aid effects are coming later.");
            return true;
        }

        if (HasPerk(slot.ItemId))
        {
            ShowFeedback("You already have that perk.");
            return true;
        }

        if (GameModeManager.Instance?.IsStory == true && _activePerks.Count >= 4)
        {
            ShowFeedback("Story mode allows 4 active perks.");
            return true;
        }

        _perkDrinkPending = true;
        _perkDrinkTimer = 0f;
        _perkDrinkSlotIndex = slotIndex;
        _perkDrinkItemId = slot.ItemId;
        _hasPerkDrinkHeldBaseTransform = false;
        EnsureHeldItemRoot();
        if (_heldItemRoot != null && GodotObject.IsInstanceValid(_heldItemRoot))
        {
            _perkDrinkHeldBaseTransform = _heldItemRoot.Transform;
            _hasPerkDrinkHeldBaseTransform = true;
        }
        if (_perkDrinkProgress != null)
        {
            _perkDrinkProgress.Value = 0f;
            _perkDrinkProgress.Visible = true;
        }
        return true;
    }

    private void UpdatePerkDrink(float delta)
    {
        if (!_perkDrinkPending)
            return;

        bool valid = !_isDowned && _stats?.IsDead != true &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            Input.IsMouseButtonPressed(MouseButton.Right) &&
            _inventory?.Slots != null &&
            _perkDrinkSlotIndex >= 0 &&
            _perkDrinkSlotIndex < _inventory.Slots.Length;

        if (valid)
        {
            InventorySlot slot = _inventory.Slots[_perkDrinkSlotIndex];
            valid = slot != null && !slot.IsEmpty &&
                string.Equals(slot.ItemId, _perkDrinkItemId, StringComparison.OrdinalIgnoreCase) &&
                _perkDrinkSlotIndex == MainInvSize + _selectedSlot;
        }

        if (!valid)
        {
            CancelPerkDrink();
            return;
        }

        _perkDrinkTimer += delta;
        if (_perkDrinkProgress != null)
            _perkDrinkProgress.Value = Mathf.Clamp(_perkDrinkTimer / PerkDrinkSeconds, 0f, 1f);
        UpdatePerkDrinkBottleWiggle();
        if (_perkDrinkTimer < PerkDrinkSeconds)
            return;

        InventorySlot consumed = _inventory.Slots[_perkDrinkSlotIndex];
        consumed.Count--;
        if (consumed.Count <= 0)
            consumed.Clear();

        string perkId = _perkDrinkItemId;
        CancelPerkDrink();
        ActivatePerk(perkId);
        FireChanged();

        string displayName = ItemRegistry.Instance?.GetItem(perkId)?.DisplayName ??
            perkId.Replace("perk_", "").Replace('_', ' ');
        ShowFeedback($"Drank {displayName}");
    }

    private void UpdatePerkDrinkBottleWiggle()
    {
        if (!_hasPerkDrinkHeldBaseTransform ||
            _heldItemRoot == null ||
            !GodotObject.IsInstanceValid(_heldItemRoot))
            return;

        // Small repeating wrist roll and lift, applied only to the item pivot.
        float t = _perkDrinkTimer;
        Transform3D pose = _perkDrinkHeldBaseTransform;
        pose.Origin = pose.Origin + new Vector3(
            Mathf.Sin(t * 15f) * 0.008f,
            Mathf.Abs(Mathf.Sin(t * 7.5f)) * 0.012f,
            0f);
        pose.Basis = _perkDrinkHeldBaseTransform.Basis *
            new Basis(Vector3.Forward, Mathf.Sin(t * 15f) * 0.085f) *
            new Basis(Vector3.Right, Mathf.Sin(t * 7.5f) * 0.04f);
        _heldItemRoot.Transform = pose;
    }

    private void CancelPerkDrink()
    {
        if (_hasPerkDrinkHeldBaseTransform &&
            _heldItemRoot != null &&
            GodotObject.IsInstanceValid(_heldItemRoot))
            _heldItemRoot.Transform = _perkDrinkHeldBaseTransform;
        _hasPerkDrinkHeldBaseTransform = false;
        _perkDrinkPending = false;
        _perkDrinkTimer = 0f;
        _perkDrinkSlotIndex = -1;
        _perkDrinkItemId = "";
        if (_perkDrinkProgress != null)
        {
            _perkDrinkProgress.Value = 0f;
            _perkDrinkProgress.Visible = false;
        }
    }

    private void ActivatePerk(string perkId)
    {
        if (string.IsNullOrWhiteSpace(perkId) || !_activePerks.Add(perkId))
            return;

        EnsurePerkItem(perkId);
        switch (perkId.ToLowerInvariant())
        {
            case "perk_juggernog":
                if (_stats != null)
                {
                    _stats.MaxHealth += 8f;
                    _stats.Heal(8f);
                }
                break;
            case "perk_stamin-up":
                if (_stats != null)
                {
                    _stats.MaxStamina += 8f;
                    _stats.RestoreStamina(8f);
                }
                SprintSpeed *= 1.07f;
                break;
            case "perk_mule_kick":
                RefreshHotbarLayout();
                break;
        }

        RefreshPerkHud();
    }

    private void RemovePerkEffect(string perkId)
    {
        switch (perkId.ToLowerInvariant())
        {
            case "perk_juggernog":
                if (_stats != null)
                {
                    _stats.MaxHealth = Mathf.Max(4f, _stats.MaxHealth - 8f);
                    _stats.SetHealth(_stats.Health);
                }
                break;
            case "perk_stamin-up":
                if (_stats != null)
                {
                    _stats.MaxStamina = Mathf.Max(4f, _stats.MaxStamina - 8f);
                    _stats.SetStamina(_stats.Stamina);
                }
                SprintSpeed /= 1.07f;
                break;
            case "perk_mule_kick":
                // The extra Story hotbar slot is a regular saved slot; hiding it
                // must not move or delete its contents.
                RefreshHotbarLayout();
                break;
        }
    }

    private void ClearAllPerks()
    {
        foreach (string perkId in _activePerks.ToArray())
            RemovePerkEffect(perkId);
        _activePerks.Clear();
        CancelPerkDrink();
        RefreshHotbarLayout();
        RefreshPerkHud();
        if (_inventory != null)
            FireChanged();
    }

    private void UpdateMuleKickSlotUI()
    {
        RefreshHotbarLayout();
    }

    private void MoveMuleKickSlotBackIntoInventory()
    {
        if (_inventory?.Slots == null || _inventory.Slots.Length <= TotalSlots)
            return;

        InventorySlot extra = _inventory.Slots[TotalSlots];
        if (extra == null || extra.IsEmpty)
            return;

        for (int i = 0; i < TotalSlots; i++)
        {
            if (_inventory.Slots[i] == null || !_inventory.Slots[i].IsEmpty)
                continue;
            CopySlot(extra, _inventory.Slots[i]);
            extra.Clear();
            return;
        }

        SpawnItemDrop(extra.ItemId, extra.Count, GlobalPosition + Vector3.Up);
        extra.Clear();
    }

    private string PickWonderfixPerkItem()
    {
        string[] choices =
        {
            "perk_juggernog", "perk_speed_cola", "perk_quick_revive",
            "perk_stamin-up", "perk_double_tap", "perk_phd_flopper",
            "perk_deadshot_daiquiri", "perk_mule_kick", "perk_tombstone",
            "perk_electric_cherry", "perk_widows_wine"
        };
        return choices[(int)_wonderfixRandom.RandiRange(0, choices.Length - 1)];
    }

    private float GetPerkFireInterval(float baseInterval) =>
        HasPerk("perk_double_tap")
            ? Mathf.Max(0.035f, baseInterval / 1.33f)
            : baseInterval;

    private bool IsFlopperProtectedDamage(string cause)
    {
        if (!HasPerk("perk_phd_flopper") || string.IsNullOrWhiteSpace(cause))
            return false;
        string value = cause.ToLowerInvariant();
        return value.Contains("explosion") || value.Contains("explosive") ||
               value.Contains("splash") || value.Contains("bomb");
    }

    private void TriggerFlopperBlast(float fallDamage)
    {
        float radius = Mathf.Clamp(1.5f + Mathf.Sqrt(Mathf.Max(0f, fallDamage)) * 0.7f, 1.5f, 7f);
        float damage = Mathf.Max(1f, fallDamage);
        foreach (Node node in GetTree().GetNodesInGroup("mobs"))
        {
            if (node is Mob mob && mob.Health > 0f &&
                GlobalPosition.DistanceTo(mob.GlobalPosition) <= radius)
                mob.TakeDamage(damage, GlobalPosition, this);
        }
        SpawnPerkBurst(new Color(1f, 0.72f, 0.22f, 0.62f), radius);
    }

    private void TriggerElectricCherry(int ammoLoaded, float reloadDuration)
    {
        float radius = Mathf.Clamp(1.4f + ammoLoaded * 0.075f + reloadDuration * 0.35f, 1.4f, 6f);
        float damage = Mathf.Clamp(1f + ammoLoaded * 0.18f + reloadDuration * 0.4f, 1f, 12f);
        foreach (Node node in GetTree().GetNodesInGroup("mobs"))
        {
            if (node is Mob mob && mob.Health > 0f &&
                GlobalPosition.DistanceTo(mob.GlobalPosition) <= radius)
                mob.TakeDamage(damage, GlobalPosition, this);
        }
        SpawnPerkBurst(new Color(0.3f, 0.78f, 1f, 0.58f), radius);
    }

    private void TriggerWidowsWineWave()
    {
        const float radius = 3.25f;
        foreach (Node node in GetTree().GetNodesInGroup("mobs"))
        {
            if (node is not Mob mob || mob.Health <= 0f ||
                GlobalPosition.DistanceTo(mob.GlobalPosition) > radius)
                continue;
            mob.ApplyPerkWebSlow(3f, 0.75f);
            SpawnWidowsWineWeb(mob);
        }
    }

    private void SpawnWidowsWineWeb(Mob mob)
    {
        if (mob == null || !GodotObject.IsInstanceValid(mob))
            return;
        Node scene = GetTree().CurrentScene;
        const string texturePath = "res://Assets/Textures/Blocks/web.png";
        Texture2D texture = ResourceLoader.Exists(texturePath)
            ? ResourceLoader.Load<Texture2D>(texturePath)
            : null;
        if (scene == null || texture == null)
            return;

        var web = new MeshInstance3D
        {
            Name = "WidowsWineWeb",
            Mesh = new PlaneMesh { Size = new Vector2(1.4f, 1.4f) },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        web.MaterialOverride = new StandardMaterial3D
        {
            AlbedoTexture = texture,
            AlbedoColor = new Color(0.9f, 0.9f, 1f, 0.95f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.08f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
        scene.AddChild(web);
        web.GlobalPosition = mob.GlobalPosition + Vector3.Up * 0.025f;
        GetTree().CreateTimer(3f).Timeout += () =>
        {
            if (GodotObject.IsInstanceValid(web))
                web.QueueFree();
        };
    }

    private void SpawnPerkBurst(Color color, float radius)
    {
        Node scene = GetTree().CurrentScene;
        if (scene == null)
            return;

        var burst = new MeshInstance3D
        {
            Name = "PerkEffectBurst",
            Mesh = new SphereMesh { Radius = 0.25f, Height = 0.5f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        burst.MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = color,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        };
        scene.AddChild(burst);
        burst.GlobalPosition = GlobalPosition + Vector3.Up * 0.5f;
        burst.Scale = new Vector3(0.15f, 0.15f, 0.15f);
        Tween tween = burst.CreateTween();
        tween.TweenProperty(burst, "scale",
            new Vector3(radius * 2f, radius * 2f, radius * 2f), 0.24);
        tween.TweenCallback(Callable.From(() => burst.QueueFree()));
    }

    private int CountOtherPlayers()
    {
        int count = 0;
        foreach (Node node in GetTree().GetNodesInGroup("player"))
        {
            if (node is Player other && other != this &&
                GodotObject.IsInstanceValid(other) && other._stats?.IsDead != true)
                count++;
        }
        return count;
    }

    private bool CanEnterDownedState()
    {
        bool allowedMode = GameModeManager.Instance?.IsStory == true ||
            GameModeManager.Instance?.IsSurvival == true;
        return allowedMode && CountOtherPlayers() > 0;
    }

    private bool TryGetNearbyDownedPlayer(out Player target)
    {
        target = null;
        float bestDistance = ReviveRange;
        foreach (Node node in GetTree().GetNodesInGroup("player"))
        {
            if (node is not Player other || other == this ||
                !GodotObject.IsInstanceValid(other) || !other._isDowned)
                continue;
            float distance = GlobalPosition.DistanceTo(other.GlobalPosition);
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                target = other;
            }
        }
        return target != null;
    }

    private void UpdateDownedReviveInteraction(float delta)
    {
        if (_isDowned || _stats?.IsDead == true ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen ||
            _chatOpen || _pauseMenu?.IsOpen == true ||
            !Input.IsActionPressed("interact") ||
            !TryGetNearbyDownedPlayer(out Player target))
        {
            _reviveTarget = null;
            _reviveTimer = 0f;
            if (_reviveProgressBar != null)
            {
                _reviveProgressBar.Value = 0f;
                _reviveProgressBar.Visible = false;
            }
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f || Velocity.LengthSquared() > 0.15f)
        {
            _reviveTarget = null;
            _reviveTimer = 0f;
            if (_reviveProgressBar != null)
                _reviveProgressBar.Visible = false;
            return;
        }

        if (_reviveTarget != target)
        {
            _reviveTarget = target;
            _reviveTimer = 0f;
        }

        float reviveDuration = HasPerk("perk_quick_revive")
            ? BaseReviveSeconds * 0.25f
            : BaseReviveSeconds;
        _reviveTimer += delta;
        if (_reviveProgressBar != null)
        {
            _reviveProgressBar.Visible = true;
            _reviveProgressBar.Value = Mathf.Clamp(_reviveTimer / reviveDuration, 0f, 1f);
        }

        if (_reviveTimer >= reviveDuration)
        {
            target.ReviveFromPlayer(this);
            _reviveTarget = null;
            _reviveTimer = 0f;
            if (_reviveProgressBar != null)
            {
                _reviveProgressBar.Value = 0f;
                _reviveProgressBar.Visible = false;
            }
            ShowFeedback("Player revived.");
        }
    }

    private void BeginDownedState()
    {
        if (_isDowned || _stats == null || _stats.IsDead)
            return;

        CaptureTombstoneSnapshot();
        ClearAllPerks();
        _isDowned = true;
        _downedTimer = DownedBleedoutSeconds;
        _isSprinting = false;
        _isSliding = false;
        _isCrawling = true;
        _isCrouching = true;
        _crawlExitRequested = false;
        _isPlacing = false;
        _isBreaking = false;
        _isFiringSmg = false;
        _smgFireTimer = 0f;
        CancelGunReload();
        UpdateCrouchCollision();
        CloseDeathRelatedMenus();
        ShowFeedback("DOWNED — wait for a revive!");
        Velocity = new Vector3(0f, -0.5f, 0f);
    }

    private void UpdateDownedState(float delta)
    {
        if (_stats == null || _stats.IsDead)
            return;

        _downedTimer -= delta;
        if (_downedTimer <= 0f)
        {
            _isDowned = false;
            _stats.ForceDeath();
            return;
        }

        _isCrawling = true;
        _isCrouching = true;
        _isSliding = false;
        UpdateCrouchCollision();

        Vector2 input = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        Vector3 forward = -GlobalTransform.Basis.Z;
        Vector3 right = GlobalTransform.Basis.X;
        forward.Y = 0f;
        right.Y = 0f;
        if (forward.LengthSquared() > 0.0001f) forward = forward.Normalized();
        if (right.LengthSquared() > 0.0001f) right = right.Normalized();

        Vector3 direction = right * input.X + forward * -input.Y;
        if (direction.LengthSquared() > 1f)
            direction = direction.Normalized();

        Vector3 velocity = Velocity;
        velocity.X = direction.X * 1.1f;
        velocity.Z = direction.Z * 1.1f;
        if (!IsOnFloor())
            velocity.Y -= _gravity * delta;
        else
            velocity.Y = -0.25f;

        Velocity = velocity;
        MoveAndSlide();
    }

    private void ReviveFromPlayer(Player helper)
    {
        if (!_isDowned || _stats == null || _stats.IsDead)
            return;

        _isDowned = false;
        _downedTimer = 0f;
        _isCrawling = false;
        _isCrouching = false;
        _isSliding = false;
        _crawlExitRequested = false;
        _stats.SetHealth(_stats.MaxHealth * 0.5f);
        UpdateCrouchCollision();
        if (!HasStandingClearance())
        {
            _isCrouching = true;
            UpdateCrouchCollision();
        }
        // The player was revived instead of bleeding out; discard any
        // Tombstone backup and return the hidden Mule Kick pouch contents.
        if (_tombstoneSnapshotValid)
        {
            _tombstoneSnapshotValid = false;
            _tombstoneInventorySnapshot = null;
            _tombstonePerkSnapshot = null;
            MoveMuleKickSlotBackIntoInventory();
        }
        Velocity = Vector3.Zero;
        ShowFeedback("Revived!");
    }

    private bool TryConsumeSoloQuickRevive()
    {
        if (!HasPerk("perk_quick_revive") || CountOtherPlayers() > 0)
            return false;
        ClearAllPerks();
        _stats?.SetHealth(Mathf.Max(1f, (_stats?.MaxHealth ?? 4f) * 0.5f));
        ShowFeedback("Quick Revive!");
        return true;
    }

    private void CaptureTombstoneSnapshot()
    {
        if (!HasPerk("perk_tombstone") || _inventory?.Slots == null ||
            _tombstoneSnapshotValid)
            return;

        _tombstoneInventorySnapshot = new List<InventorySlot>(_inventory.Slots.Length);
        foreach (InventorySlot source in _inventory.Slots)
        {
            var copy = new InventorySlot();
            if (source != null)
            {
                copy.ItemId = source.ItemId;
                copy.Count = source.Count;
                copy.AmmoInMagazine = source.AmmoInMagazine;
                copy.CurrentDurability = source.CurrentDurability;
                copy.CustomName = source.CustomName;
            }
            _tombstoneInventorySnapshot.Add(copy);
        }

        _tombstonePerkSnapshot = _activePerks
            .Where(id => !string.Equals(id, "perk_tombstone", StringComparison.OrdinalIgnoreCase))
            .ToList();
        _tombstoneSnapshotValid = true;
    }

    private void HandlePerkDeath()
    {
        _isDowned = false;
        ClearAllPerks();
    }

    private void RestoreTombstoneAfterDeath()
    {
        if (!_tombstoneSnapshotValid)
            return;

        if (_inventory != null && _tombstoneInventorySnapshot != null)
        {
            _inventory.ExpandSlots(Math.Max(TotalSlots, _tombstoneInventorySnapshot.Count));
            for (int i = 0; i < _inventory.Slots.Length; i++)
            {
                if (i < _tombstoneInventorySnapshot.Count)
                    CopySlot(_tombstoneInventorySnapshot[i], _inventory.Slots[i]);
                else
                    _inventory.Slots[i].Clear();
            }
        }

        if (_tombstonePerkSnapshot != null)
        {
            foreach (string perkId in _tombstonePerkSnapshot)
                ActivatePerk(perkId);
        }

        _tombstoneInventorySnapshot = null;
        _tombstonePerkSnapshot = null;
        _tombstoneSnapshotValid = false;
        RefreshPerkHud();
        FireChanged();
    }

    private void RegisterWonderfixMachinePurchase(Vector3I machinePosition)
    {
        _wonderfixUseCounts.TryGetValue(machinePosition, out int uses);
        uses++;
        if (uses < 5)
        {
            _wonderfixUseCounts[machinePosition] = uses;
            return;
        }

        if (TryRelocateWonderfixMachine(machinePosition))
        {
            _wonderfixUseCounts.Remove(machinePosition);
            ShowFeedback("TEDDY BEAR! Wonderfix has moved.");
            SpawnPerkBurst(new Color(0.62f, 0.68f, 1f, 0.55f), 2.5f);
        }
        else
        {
            // Keep this machine one purchase away from its move so a full
            // chunk cache does not permanently strand the Wonderfix.
            _wonderfixUseCounts[machinePosition] = 4;
            ShowFeedback("Wonderfix cannot find a new spot yet.");
        }
    }

    private bool TryRelocateWonderfixMachine(Vector3I origin)
    {
        ChunkManager manager = ChunkManager.Instance;
        if (manager == null)
            return false;

        BlockState machineState = manager.GetBlockAtWorld(origin);
        if (!string.Equals(machineState.BlockId, "der_wunderfizz_machine",
            StringComparison.OrdinalIgnoreCase))
            return false;

        for (int attempt = 0; attempt < 100; attempt++)
        {
            int xOffset = _wonderfixRandom.RandiRange(-24, 24);
            int zOffset = _wonderfixRandom.RandiRange(-24, 24);
            if (Math.Abs(xOffset) + Math.Abs(zOffset) < 10)
                continue;

            int yOffset = _wonderfixRandom.RandiRange(-8, 8);
            Vector3I candidate = new(origin.X + xOffset, origin.Y + yOffset, origin.Z + zOffset);
            if (!manager.IsWorldPositionLoaded(candidate))
                continue;
            BlockState atCandidate = manager.GetBlockAtWorld(candidate);
            BlockState above = manager.GetBlockAtWorld(candidate + Vector3I.Up);
            BlockState aboveTwo = manager.GetBlockAtWorld(candidate + Vector3I.Up * 2);
            BlockState support = manager.GetBlockAtWorld(candidate + Vector3I.Down);

            if (!atCandidate.IsAir() || !above.IsAir() || !aboveTwo.IsAir() ||
                support.IsAir() || string.Equals(support.BlockId, "water", StringComparison.OrdinalIgnoreCase))
                continue;

            manager.SetBlockAtWorld(origin, BlockState.Air);
            manager.SetBlockAtWorld(candidate, machineState);
            return true;
        }

        return false;
    }

}
