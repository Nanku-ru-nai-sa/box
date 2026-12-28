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
    private float _smgFireTimer;
    private const float SmgFireInterval = 0.10f;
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

        _debrisPrompt = CreateDebrisPromptLabel("DebrisPrompt", "Press");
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
        _debrisPrompt.Text = "Press";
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
    private bool IsSmgSelected()
    {
        if (_inventory?.Slots == null)
            return false;

        int selectedIndex = MainInvSize + _selectedSlot;
        return selectedIndex >= 0 &&
               selectedIndex < _inventory.Slots.Length &&
               !_inventory.Slots[selectedIndex].IsEmpty &&
               string.Equals(
                   _inventory.Slots[selectedIndex].ItemId,
                   "smg",
                   StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSmgAutoFire(float delta)
    {
        if (!_isFiringSmg)
            return;

        bool canContinue = Input.IsMouseButtonPressed(MouseButton.Left) &&
            IsSmgSelected() &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true && !IsMounted &&
            !_isRestingByCampfire;

        if (!canContinue)
        {
            _isFiringSmg = false;
            _smgFireTimer = 0f;
            return;
        }

        _smgFireTimer -= delta;
        if (_smgFireTimer <= 0f)
        {
            _smgFireTimer = SmgFireInterval;
            TryFireGameGun();
        }
    }

    private bool TryFireGameGun()
    {
        if (_inventory?.Slots == null)
            return false;

        int selectedIndex = MainInvSize + _selectedSlot;
        if (selectedIndex < 0 || selectedIndex >= _inventory.Slots.Length)
            return false;

        InventorySlot slot = _inventory.Slots[selectedIndex];
        if (slot == null || slot.IsEmpty ||
            (slot.ItemId != "pistol" && slot.ItemId != "smg"))
            return false;

        if (_rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return true;

        Vector3 origin = camera.GlobalPosition;
        Vector3 direction = -camera.GlobalTransform.Basis.Z;
        Vector3 end = origin + direction * 48f;
        var query = PhysicsRayQueryParameters3D.Create(
            origin, end, _rayCast.CollisionMask);
        query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0)
        {
            end = hit["position"].AsVector3();
            if (hit["collider"].AsGodotObject() is Mob mob && mob.Health > 0)
                mob.TakeDamage(slot.ItemId == "pistol" ? 6f : 3f, GlobalPosition, this);
        }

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
        GetTree().CurrentScene.AddChild(tracer);

        Vector3 muzzle = origin +
            direction * 0.7f +
            camera.GlobalTransform.Basis.X * 0.18f -
            Vector3.Up * 0.12f;
        tracer.GlobalPosition = muzzle;
        if (muzzle.DistanceSquaredTo(end) > 0.001f)
            tracer.LookAt(end, Vector3.Up);

        var tween = tracer.CreateTween();
        tween.TweenProperty(
            tracer, "global_position", end,
            Math.Max(0.04, muzzle.DistanceTo(end) / 85.0));
        tween.TweenCallback(Callable.From(() => tracer.QueueFree()));

        if (_heldItemMesh != null)
        {
            var gun = _heldItemMesh;
            Vector3 rest = gun.Position;
            var kick = gun.CreateTween();
            kick.TweenProperty(
                gun, "position",
                rest + new Vector3(0, 0.035f, 0.025f), 0.045f);
            kick.TweenProperty(gun, "position", rest, 0.12f);
        }

        return true;
    }
}
