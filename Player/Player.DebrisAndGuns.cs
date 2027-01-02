using Godot;
using System;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _debrisPromptLayer;
    private HBoxContainer _debrisPromptRow;
    private BitmapFontLabel _debrisPrompt;
    private BitmapFontLabel _debrisKeyLabel;
    private BitmapFontLabel _debrisActionLabel;
    private BitmapFontLabel _debrisCostsLabel;
    private BitmapFontLabel _debrisPriceLabel;
    private BitmapFontLabel _debrisCurrencyLabel;
    private bool _isFiringSmg;
    private readonly RandomNumberGenerator _gunTraceRng = new();
    private bool _gunTraceRngInitialized;
    private float _smgFireTimer;
    private const float SmgFireInterval = 0.10f;
    private bool _isReloadingGun;
    private string _gunReloadItemId = "";
    private float _gunReloadElapsed;
    private float _gunReloadDuration;
    private float _gunReloadArmBlend;
    private Vector3 _gunRecoilPositionKick = Vector3.Zero;
    private Vector3 _gunRecoilRotationKick = Vector3.Zero;
    private Vector3 _gunRecoilPositionOffset = Vector3.Zero;
    private Vector3 _gunRecoilRotationOffset = Vector3.Zero;
    private float _gunRecoilElapsed;
    private float _gunRecoilDuration;
    private bool _gunRecoilActive;
    private float _gunEmptyShakeElapsed;
    private bool _gunEmptyShakeActive;
    // Search along the same camera-centre ray used by barricades, but look
    // specifically for the requested block instead of stopping at the first
    // solid voxel. This is important for tall/custom meshes and for debris
    // blocks whose visible hit area does not fill their base voxel.
    private bool TryGetAimedVoxelCell(
        Func<Vector3I, BlockState, bool> matches,
        out Vector3I cell)
    {
        cell = default;
        ChunkManager cm = ChunkManager.Instance;
        if (matches == null || cm == null || _rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return false;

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

        const float sampleStep = 0.04f;
        const float hitTolerance = 0.08f;
        Vector3I previous = new(int.MinValue, int.MinValue, int.MinValue);
        for (float distance = sampleStep; distance <= rayLength; distance += sampleStep)
        {
            if (distance > blockingHitDistance + hitTolerance)
                break;

            Vector3 sample = origin + direction * distance;
            Vector3I candidate = new(
                Mathf.FloorToInt(sample.X),
                Mathf.FloorToInt(sample.Y),
                Mathf.FloorToInt(sample.Z));
            if (candidate == previous)
                continue;
            previous = candidate;

            BlockState state = cm.GetBlockAtWorld(candidate);
            if (!matches(candidate, state))
                continue;

            cell = candidate;
            return true;
        }

        return false;
    }

    // Use the same camera-centre voxel scan and physics occlusion limit as
    // barricades. A filtered scan keeps looking through ordinary voxels until
    // it finds the requested interaction block, without selecting through a wall.
    private bool TryGetAimedInteractionCell(bool perk, out Vector3I cell)
    {
        cell = default;
        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
            return false;

        Vector3I matchedCell = default;
        bool found = TryGetAimedVoxelCell((sampleCell, sampleState) =>
        {
            int maxDown = perk ? 2 : 0;
            for (int down = 0; down <= maxDown; down++)
            {
                Vector3I candidate = sampleCell + new Vector3I(0, -down, 0);
                BlockState candidateState = down == 0
                    ? sampleState
                    : cm.GetBlockAtWorld(candidate);

                if (candidateState.IsAir())
                    continue;

                bool matches = perk
                    ? candidateState.BlockId != null &&
                      PerkMachineOffers.ContainsKey(candidateState.BlockId)
                    : candidateState.HasFeature("debris");

                if (!matches)
                    continue;

                matchedCell = candidate;
                return true;
            }

            return false;
        }, out _);

        if (!found)
            return false;

        cell = matchedCell;
        return true;
    }

    private void BuildDebrisPromptUi()
    {
        if (_debrisPromptLayer != null)
            return;

        _debrisPromptLayer = new CanvasLayer
        {
            Name = "DebrisPromptLayer",
            Layer = 47
        };
        AddChild(_debrisPromptLayer);

        _debrisPromptRow = new HBoxContainer
        {
            Name = "DebrisPromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _debrisPromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _debrisPromptRow.Position = new Vector2(-420f, -158f);
        _debrisPromptRow.Size = new Vector2(840f, 34f);
        _debrisPromptRow.AddThemeConstantOverride("separation", 7);
        _debrisPromptLayer.AddChild(_debrisPromptRow);

        _debrisPrompt = CreateDebrisPromptLabel("DebrisPrompt", "Hold");
        _debrisPromptRow.AddChild(_debrisPrompt);

        _debrisKeyLabel = CreateDebrisPromptLabel("DebrisPromptKey", "E");
        _debrisPromptRow.AddChild(_debrisKeyLabel);

        _debrisActionLabel = CreateDebrisPromptLabel("DebrisPromptAction", "to clear debris");
        _debrisPromptRow.AddChild(_debrisActionLabel);

        _debrisCostsLabel = CreateDebrisPromptLabel("DebrisPromptCosts", "[Costs:");
        _debrisPromptRow.AddChild(_debrisCostsLabel);

        _debrisPriceLabel = CreateDebrisPromptLabel("DebrisPromptPrice", "0");
        _debrisPromptRow.AddChild(_debrisPriceLabel);

        _debrisCurrencyLabel = CreateDebrisPromptLabel("DebrisPromptCurrency", "XP]");
        _debrisPromptRow.AddChild(_debrisCurrencyLabel);
    }

    private static BitmapFontLabel CreateDebrisPromptLabel(string name, string text)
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

    private bool TryGetDebris(out Vector3I pos, out int cost)
    {
        cost = 0;
        if (!TryGetAimedInteractionCell(false, out pos)) return false;
        BlockState state = ChunkManager.Instance.GetBlockAtWorld(pos);
        if (state.Features != null)
            foreach (string feature in state.Features)
                if (feature != null && feature.StartsWith("debris_cost:") &&
                    int.TryParse(feature.Substring(12), out int parsedCost))
                    cost = Math.Max(0, parsedCost);
        return true;
    }

    private void UpdateDebrisPrompt()
    {
        if (_debrisPrompt == null)
            return;

        bool uiAllowed =
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true && !_isRestingByCampfire;

        int cost = 0;
        bool hasDebris = uiAllowed && TryGetDebris(out _, out cost);
        Color hoverTextColor =
            SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        _debrisPrompt.Text = "Hold";
        _debrisKeyLabel.Text =
            KeybindsManager.Instance?.GetCombinedKeyLabel("interact") ?? "E";
        _debrisActionLabel.Text = "to clear debris";
        _debrisCostsLabel.Text = "[Costs:";
        _debrisPriceLabel.Text = cost.ToString();
        _debrisCurrencyLabel.Text = "XP]";

        _debrisPrompt.FontColor = hoverTextColor;
        _debrisKeyLabel.FontColor = new Color(1f, 0.8f, 0.3f);
        _debrisActionLabel.FontColor = hoverTextColor;
        _debrisCostsLabel.FontColor = hoverTextColor;
        _debrisPriceLabel.FontColor =
            _survivalProgression != null &&
            _survivalProgression.ExperienceProgress >= cost
                ? hoverTextColor
                : new Color(1f, 0.16f, 0.16f);
        _debrisCurrencyLabel.FontColor = hoverTextColor;

        _debrisPromptRow.Visible =
            hasDebris && !_barricadeHoldPending &&
            !_perkMachineHoldPending && !_wallBuyHoldPending;
    }

    private bool TryClearDebris()
    {
        if (!TryGetDebris(out var pos, out int cost)) return false;
        var cm = ChunkManager.Instance;
        var queue = new System.Collections.Generic.Queue<Vector3I>();
        var seen = new System.Collections.Generic.HashSet<Vector3I>();
        var cells = new System.Collections.Generic.List<Vector3I>();
        Vector3I[] dirs = { Vector3I.Up, Vector3I.Down, Vector3I.Left, Vector3I.Right, Vector3I.Forward, Vector3I.Back };
        queue.Enqueue(pos); seen.Add(pos);
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            if (!cm.GetBlockAtWorld(p).HasFeature("debris")) continue;
            cells.Add(p);
            if (cells.Count > 32768) { ShowFeedback("Debris group too large."); return true; }
            foreach (var d in dirs) { var n = p + d; if (seen.Add(n)) queue.Enqueue(n); }
        }
        if (_survivalProgression == null || !_survivalProgression.TrySpendExperience(cost))
        { ShowFeedback("Not enough XP."); return true; }
        foreach (var p in cells) cm.SetBlockAtWorld(p, BlockState.Air);
        ShowFeedback($"Debris cleared (-{cost} XP).");
        return true;
    }
    private bool TryGetSelectedFirearm(out InventorySlot slot, out ItemResource weapon)
    {
        slot = null; weapon = null;
        if (_inventory?.Slots == null) return false;
        int index = MainInvSize + _selectedSlot;
        if (index < 0 || index >= _inventory.Slots.Length) return false;
        slot = _inventory.Slots[index];
        if (slot == null || slot.IsEmpty) return false;
        weapon = ItemRegistry.Instance?.GetItem(slot.ItemId);
        return weapon != null && weapon.MagazineSize > 0 &&
               !string.IsNullOrWhiteSpace(weapon.AmmoTypeId);
    }

    private bool IsSmgSelected()
    {
        return TryGetSelectedFirearm(out _, out ItemResource weapon) &&
               string.Equals(weapon.ItemId, "smg", StringComparison.OrdinalIgnoreCase);
    }

    private bool HasSelectedGunAmmoForFire()
    {
        if (GameModeManager.Instance?.IsCreate == true) return true;
        return TryGetSelectedFirearm(out InventorySlot slot, out _) &&
               slot.AmmoInMagazine > 0 && !_isReloadingGun;
    }

    private int GetAmmoReserveCount(string ammoTypeId)
    {
        if (string.IsNullOrWhiteSpace(ammoTypeId) || _inventory?.Slots == null) return 0;
        int total = 0;
        foreach (InventorySlot slot in _inventory.Slots)
            if (slot != null && !slot.IsEmpty &&
                string.Equals(slot.ItemId, ammoTypeId, StringComparison.OrdinalIgnoreCase))
                total += slot.Count;
        return total;
    }

    private void UpdateSmgAutoFire(float delta)
    {
        if (!_isFiringSmg) return;
        bool canContinue = Input.IsMouseButtonPressed(MouseButton.Left) &&
            (IsSmgSelected() || HasPerk("perk_double_tap")) &&
            TryGetSelectedFirearm(out _, out _) && HasSelectedGunAmmoForFire() &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true && !IsMounted &&
            !_isRestingByCampfire && !_isReloadingGun;
        if (!canContinue)
        {
            _isFiringSmg = false; _smgFireTimer = 0f; return;
        }

        float interval = TryGetSelectedFirearm(out _, out ItemResource weapon)
            ? GetPerkFireInterval(Mathf.Max(0.04f, weapon.FireIntervalSeconds))
            : SmgFireInterval;
        _smgFireTimer -= delta;
        if (_smgFireTimer <= 0f)
        {
            _smgFireTimer = interval;
            TryFireGameGun();
            if (!HasSelectedGunAmmoForFire())
            {
                _isFiringSmg = false; _smgFireTimer = 0f;
            }
        }
    }

    private bool TryFireGameGun()
    {
        if (!TryGetSelectedFirearm(out InventorySlot slot, out ItemResource weapon))
            return false;
        if (_isReloadingGun) return true;

        bool unlimitedAmmo = GameModeManager.Instance?.IsCreate == true;
        if (!unlimitedAmmo)
        {
            if (slot.AmmoInMagazine <= 0)
            {
                TriggerGunEmptyShake();
                _isFiringSmg = false; _smgFireTimer = 0f;
                return true;
            }
            slot.AmmoInMagazine = Mathf.Max(0, slot.AmmoInMagazine - 1);
            FireChanged();
        }

        TriggerGunRecoil(weapon);
        if (_rayCast == null || _playerCamera?.GetCamera() is not Camera3D camera)
            return true;
        if (!_gunTraceRngInitialized)
        {
            _gunTraceRng.Randomize();
            _gunTraceRngInitialized = true;
        }

        Vector3 origin = camera.GlobalPosition;
        int projectileCount = HasPerk("perk_double_tap") ? 2 : 1;
        Node scene = GetTree().CurrentScene;
        for (int projectile = 0; projectile < projectileCount; projectile++)
        {
            float pairSide = projectileCount == 2
                ? (projectile == 0 ? -1f : 1f)
                : 0f;
            Vector3 direction = (
                -camera.GlobalTransform.Basis.Z +
                camera.GlobalTransform.Basis.X *
                    (pairSide * 0.0045f + _gunTraceRng.RandfRange(-0.0008f, 0.0008f)) +
                camera.GlobalTransform.Basis.Y * _gunTraceRng.RandfRange(-0.0008f, 0.0008f)
            ).Normalized();
            Vector3 end = origin + direction * 48f;
            var query = PhysicsRayQueryParameters3D.Create(origin, end, _rayCast.CollisionMask);
            query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (hit.Count > 0)
            {
                end = hit["position"].AsVector3();
                GodotObject collider = hit["collider"].AsGodotObject();
                if (collider is Mob mob && mob.Health > 0f)
                    mob.TakeDamage(weapon.FireDamage, GlobalPosition, this);
                else if (collider is MobRagdoll corpse && GodotObject.IsInstanceValid(corpse))
                {
                    if (!corpse.DestroyFromProjectile())
                        corpse.TakeHit(direction * 2f + Vector3.Up * 0.25f);
                }
            }

            if (scene == null)
                continue;
            var tracer = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.035f, 0.035f, 0.18f) },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            tracer.MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Colors.Black,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
            scene.AddChild(tracer);
            Vector3 muzzle = origin + direction * 0.7f +
                camera.GlobalTransform.Basis.X * (0.18f + pairSide * 0.008f) -
                Vector3.Up * 0.12f;
            tracer.GlobalPosition = muzzle;
            if (muzzle.DistanceSquaredTo(end) > 0.001f)
                tracer.LookAt(end, Vector3.Up);
            var tween = tracer.CreateTween();
            tween.TweenProperty(tracer, "global_position", end,
                Math.Max(0.04, muzzle.DistanceTo(end) / 85.0));
            tween.TweenCallback(Callable.From(() => tracer.QueueFree()));
        }
        return true;
    }

    private void TriggerGunRecoil(ItemResource weapon)
    {
        if (weapon == null) return;
        _gunRecoilElapsed = 0f;
        _gunRecoilDuration = Mathf.Max(0.075f, weapon.FireIntervalSeconds * 1.45f);
        _gunRecoilActive = true; _gunEmptyShakeActive = false;
        float recoilScale = HasPerk("perk_deadshot_daiquiri") ? 0.1f : 1f;
        _gunRecoilPositionKick = new Vector3(
            0f, weapon.RecoilKickBack * 0.35f, weapon.RecoilKickBack) * recoilScale;
        _gunRecoilRotationKick = new Vector3(
            -weapon.RecoilPitchDegrees, 0f, weapon.RecoilRollDegrees) * recoilScale;
        _playerCamera?.PlayGunRecoil(
            Mathf.DegToRad(weapon.RecoilPitchDegrees * 0.65f * recoilScale),
            Mathf.DegToRad(weapon.RecoilRollDegrees * 0.45f * recoilScale));
    }

    private void TriggerGunEmptyShake()
    {
        _gunEmptyShakeElapsed = 0f; _gunEmptyShakeActive = true;
        _gunRecoilActive = false;
        _gunRecoilPositionOffset = new Vector3(0.009f, 0.002f, 0f);
        _gunRecoilRotationOffset = new Vector3(0f, 0f, 2.2f);
    }

    private void UpdateGunRecoil(float delta)
    {
        if (_gunRecoilActive)
        {
            _gunRecoilElapsed += delta;
            float progress = _gunRecoilDuration <= 0f ? 1f :
                Mathf.Clamp(_gunRecoilElapsed / _gunRecoilDuration, 0f, 1f);
            float decay = 1f - progress; decay *= decay;
            _gunRecoilPositionOffset = _gunRecoilPositionKick * decay;
            _gunRecoilRotationOffset = _gunRecoilRotationKick * decay;
            if (progress >= 1f)
            {
                _gunRecoilActive = false;
                _gunRecoilPositionOffset = Vector3.Zero;
                _gunRecoilRotationOffset = Vector3.Zero;
            }
        }
        if (_gunEmptyShakeActive)
        {
            _gunEmptyShakeElapsed += delta;
            float progress = Mathf.Clamp(_gunEmptyShakeElapsed / 0.13f, 0f, 1f);
            float shake = Mathf.Sin(progress * Mathf.Pi * 4f) * (1f - progress);
            _gunRecoilPositionOffset = new Vector3(
                shake * 0.009f, 0.002f * (1f - progress), 0f);
            _gunRecoilRotationOffset = new Vector3(0f, 0f, shake * 2.2f);
            if (progress >= 1f)
            {
                _gunEmptyShakeActive = false;
                _gunRecoilPositionOffset = Vector3.Zero;
                _gunRecoilRotationOffset = Vector3.Zero;
            }
        }
    }

    private bool StartGunReload()
    {
        if (!TryGetSelectedFirearm(out InventorySlot slot, out ItemResource weapon)) return false;
        if (GameModeManager.Instance?.IsCreate == true) return true;
        if (_isReloadingGun) return true;
        if (slot.AmmoInMagazine >= weapon.MagazineSize)
        {
            ShowFeedback("Magazine is full."); return true;
        }
        if (GetAmmoReserveCount(weapon.AmmoTypeId) <= 0)
        {
            TriggerGunEmptyShake();
            ShowFeedback("No " + weapon.AmmoTypeId.Replace('_', ' ') + ".");
            return true;
        }
        _isReloadingGun = true; _gunReloadItemId = weapon.ItemId;
        _gunReloadElapsed = 0f;
        _gunReloadDuration = Mathf.Max(
            0.25f,
            weapon.ReloadDurationSeconds * (HasPerk("perk_speed_cola") ? 0.5f : 1f));
        _gunReloadArmBlend = 0f;
        _isFiringSmg = false; _smgFireTimer = 0f;
        return true;
    }

    private void CancelGunReload()
    {
        _isReloadingGun = false; _gunReloadItemId = "";
        _gunReloadElapsed = 0f; _gunReloadDuration = 0f; _gunReloadArmBlend = 0f;
    }

    private void UpdateGunReload(float delta)
    {
        if (!_isReloadingGun) return;
        if (!TryGetSelectedFirearm(out InventorySlot slot, out ItemResource weapon) ||
            !string.Equals(weapon.ItemId, _gunReloadItemId, StringComparison.OrdinalIgnoreCase) ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen || _chatOpen ||
            _pauseMenu?.IsOpen == true || _stats?.IsDead == true)
        {
            CancelGunReload(); return;
        }
        _gunReloadElapsed += delta;
        float progress = Mathf.Clamp(_gunReloadElapsed / _gunReloadDuration, 0f, 1f);
        _gunReloadArmBlend = Mathf.Sin(progress * Mathf.Pi);
        if (progress < 1f) return;
        int missing = Mathf.Max(0, weapon.MagazineSize - slot.AmmoInMagazine);
        int requested = Mathf.Min(missing, GetAmmoReserveCount(weapon.AmmoTypeId));
        int loaded = requested > 0 ? _inventory.RemoveItem(weapon.AmmoTypeId, requested) : 0;
        float completedReloadDuration = _gunReloadDuration;
        slot.AmmoInMagazine = Mathf.Clamp(slot.AmmoInMagazine + loaded, 0, weapon.MagazineSize);
        CancelGunReload(); FireChanged();
        if (loaded > 0)
        {
            if (HasPerk("perk_electric_cherry"))
                TriggerElectricCherry(missing, completedReloadDuration);
            ShowFeedback("Reloaded " + loaded + ".");
        }
    }

    private CanvasLayer _gunReloadPromptLayer;
    private HBoxContainer _gunReloadPromptRow;
    private BitmapFontLabel _gunReloadPromptText;
    private BitmapFontLabel _gunReloadPromptKey;
    private BitmapFontLabel _gunReloadPromptAction;
    private float _emptyGunHoldTimer;
    private bool _gunReloadKeyHeld;
    private float _gunReloadInputTimer;

    private void BuildGunReloadPrompt()
    {
        if (_gunReloadPromptLayer != null) return;
        _gunReloadPromptLayer = new CanvasLayer { Name = "GunReloadPromptLayer", Layer = 48 };
        AddChild(_gunReloadPromptLayer);
        _gunReloadPromptRow = new HBoxContainer
        {
            Name = "GunReloadPromptRow",
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _gunReloadPromptRow.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _gunReloadPromptRow.Position = new Vector2(-220f, -132f);
        _gunReloadPromptRow.Size = new Vector2(440f, 30f);
        _gunReloadPromptRow.AddThemeConstantOverride("separation", 7);
        _gunReloadPromptLayer.AddChild(_gunReloadPromptRow);
        _gunReloadPromptText = CreateDebrisPromptLabel("GunReloadPromptText", "Hold");
        _gunReloadPromptRow.AddChild(_gunReloadPromptText);
        _gunReloadPromptKey = CreateDebrisPromptLabel("GunReloadPromptKey", "R");
        _gunReloadPromptKey.FontColor = new Color(1f, 0.8f, 0.3f);
        _gunReloadPromptRow.AddChild(_gunReloadPromptKey);
        _gunReloadPromptAction = CreateDebrisPromptLabel("GunReloadPromptAction", "to reload");
        _gunReloadPromptRow.AddChild(_gunReloadPromptAction);
    }

    private void UpdateGunAmmoPrompt(float delta)
    {
        if (_gunReloadPromptLayer == null) BuildGunReloadPrompt();
        bool uiAllowed = !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true && _stats?.IsDead != true &&
            !IsMounted && !_isRestingByCampfire;
        bool hasGun = TryGetSelectedFirearm(out InventorySlot slot, out ItemResource weapon);
        bool survival = GameModeManager.Instance?.IsCreate != true;
        int reserve = hasGun ? GetAmmoReserveCount(weapon.AmmoTypeId) : 0;
        bool empty = hasGun && slot.AmmoInMagazine <= 0;
        bool canReload = hasGun && survival && slot.AmmoInMagazine < weapon.MagazineSize &&
            reserve > 0 && uiAllowed && !_isReloadingGun;
        if (uiAllowed && survival && empty && reserve > 0 && !_isReloadingGun)
            _emptyGunHoldTimer += delta;
        else
            _emptyGunHoldTimer = 0f;
        _gunReloadPromptRow.Visible = canReload && empty && _emptyGunHoldTimer >= 5f;
        Color hoverColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        _gunReloadPromptText.FontColor = hoverColor;
        _gunReloadPromptKey.FontColor = new Color(1f, 0.8f, 0.3f);
        _gunReloadPromptAction.FontColor = hoverColor;
        if (_gunReloadKeyHeld)
        {
            if (!canReload)
            {
                _gunReloadKeyHeld = false; _gunReloadInputTimer = 0f;
            }
            else
            {
                _gunReloadInputTimer += delta;
                if (_gunReloadInputTimer >= 0.22f)
                {
                    StartGunReload();
                    _gunReloadKeyHeld = false; _gunReloadInputTimer = 0f;
                }
            }
        }
    }

}
