using Godot;
using System;

public partial class Player : CharacterBody3D
{
    private BitmapFontLabel _debrisPrompt;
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

    // Match the working barricade camera ray and occlusion tolerance.
    private bool TryGetAimedInteractionCell(bool perk, out Vector3I cell)
    {
        cell = default;
        ChunkManager cm = ChunkManager.Instance;
        if (cm == null || _rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return false;

        bool IsWantedBlock(BlockState state)
        {
            if (state.IsAir())
                return false;
            return perk
                ? state.BlockId != null && PerkMachineOffers.ContainsKey(state.BlockId)
                : state.HasFeature("debris");
        }

        // First use the same physical chunk hit used by the working
        // campfire interaction. This resolves the exact voxel at the hit
        // point instead of guessing from the camera position.
        if (_rayCast.IsColliding() &&
            _rayCast.GetCollider() is Node collider &&
            collider.HasMeta("chunk") &&
            collider.GetMeta("chunk").AsGodotObject() is Chunk chunk)
        {
            Vector3 inside = _rayCast.GetCollisionPoint() -
                             _rayCast.GetCollisionNormal() * 0.001f;
            Vector3 local = inside - chunk.GlobalPosition;
            Vector3I hitCell = new(
                chunk.ChunkPosition.X * Chunk.SIZE + Mathf.FloorToInt(local.X),
                chunk.ChunkPosition.Y * Chunk.HEIGHT + Mathf.FloorToInt(local.Y),
                chunk.ChunkPosition.Z * Chunk.SIZE + Mathf.FloorToInt(local.Z));

            // Vending machines are two blocks tall but stored in their base
            // voxel. A hit on the upper model half therefore checks down to
            // the base cell. Ordinary debris is checked at the hit voxel.
            int maxDown = perk ? 2 : 0;
            for (int down = 0; down <= maxDown; down++)
            {
                Vector3I candidate = hitCell + new Vector3I(0, -down, 0);
                BlockState state = cm.GetBlockAtWorld(candidate);
                if (!IsWantedBlock(state))
                    continue;

                cell = candidate;
                return true;
            }
        }

        // Fallback for transparent/custom geometry where a physics hit may
        // not land inside the voxel that stores the model or feature.
        float rayLength = _rayCast.TargetPosition.Length();
        if (!BlockTargetResolver.TryGetBlockAlongRay(
                camera, _rayCast, rayLength,
                out Vector3I aimedCell,
                out BlockState aimedBlock,
                out _,
                out _) ||
            !IsWantedBlock(aimedBlock))
            return false;

        cell = aimedCell;
        return true;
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
        {
            if (_barricadePromptLayer == null) return;
            _debrisPrompt = new BitmapFontLabel
            {
                Name = "DebrisPrompt",
                Text = "Press E to clear debris",
                PixelScale = 3,
                OutlineSize = 1,
                OutlineColor = Colors.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Visible = false
            };
            _barricadePromptLayer.AddChild(_debrisPrompt);
            _debrisPrompt.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            _debrisPrompt.Position = new Vector2(-300f, -158f);
            _debrisPrompt.Size = new Vector2(600f, 34f);
        }

        bool show = !_inventoryOpen && !_containerOpen && !_chatOpen &&
            !_creativeMenuOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true && TryGetDebris(out _, out _);
        _debrisPrompt.Visible = show;
        if (show && TryGetDebris(out _, out int amount))
        {
            _debrisPrompt.FontColor = SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
            _debrisPrompt.Text = $"Press E to clear debris  ({amount} XP)";
        }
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
    private bool TryFireGameGun()
    {
        var slot = _inventory?.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty || (slot.ItemId != "pistol" && slot.ItemId != "smg")) return false;
        if (_rayCast == null || _playerCamera?.GetCamera() is not Camera3D camera) return true;
        Vector3 origin = camera.GlobalPosition;
        Vector3 direction = -camera.GlobalTransform.Basis.Z;
        Vector3 end = origin + direction * 48f;
        var query = PhysicsRayQueryParameters3D.Create(origin, end, _rayCast.CollisionMask);
        query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0)
        {
            end = hit["position"].AsVector3();
            if (hit["collider"].AsGodotObject() is Mob mob && mob.Health > 0)
                mob.TakeDamage(slot.ItemId == "pistol" ? 6f : 3f, GlobalPosition, this);
        }
        var tracer = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.035f, 0.035f, 0.18f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        tracer.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.75f, 0.25f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        GetTree().CurrentScene.AddChild(tracer);
        Vector3 muzzle = origin + direction * 0.7f + camera.GlobalTransform.Basis.X * 0.18f - Vector3.Up * 0.12f;
        tracer.GlobalPosition = muzzle;
        if (muzzle.DistanceSquaredTo(end) > 0.001f) tracer.LookAt(end, Vector3.Up);
        var tween = tracer.CreateTween();
        tween.TweenProperty(tracer, "global_position", end, Math.Max(0.04, muzzle.DistanceTo(end) / 85.0));
        tween.TweenCallback(Callable.From(() => tracer.QueueFree()));
        if (_heldItemMesh != null)
        {
            var gun = _heldItemMesh;
            Vector3 rest = gun.Position;
            var kick = gun.CreateTween();
            kick.TweenProperty(gun, "position", rest + new Vector3(0, 0.035f, 0.025f), 0.045f);
            kick.TweenProperty(gun, "position", rest, 0.12f);
        }
        return true;
    }
}
