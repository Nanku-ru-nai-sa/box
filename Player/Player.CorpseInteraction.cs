using Godot;

public partial class Player
{
    private MobRagdoll _grabbedCorpse;

    private bool TryHandleCorpseLeftClick(bool pressed)
    {
        if (!pressed)
        {
            _grabbedCorpse = null;
            return false;
        }
        if (_rayCast == null || !_rayCast.IsColliding() ||
            _rayCast.GetCollider() is not MobRagdoll corpse ||
            !GodotObject.IsInstanceValid(corpse))
            return false;

        InventorySlot selected = _inventory?.Slots != null
            ? _inventory.Slots[MainInvSize + _selectedSlot]
            : null;
        if (selected == null || selected.IsEmpty)
        {
            _grabbedCorpse = corpse;
            return true;
        }

        Vector3 forward = _playerCamera?.GetCamera() is Camera3D camera
            ? -camera.GlobalTransform.Basis.Z
            : -GlobalTransform.Basis.Z;
        corpse.TakeHit(forward * 4.0f + Vector3.Up * 0.7f);
        return true;
    }

    private bool TryThrowDeathCross()
    {
        if (_inventory?.Slots == null || _playerCamera?.GetCamera() is not Camera3D camera)
            return false;

        InventorySlot slot = _inventory.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty || slot.ItemId != "death_cross")
            return false;

        string markerData = slot.CustomName ?? "";
        slot.Count--;
        if (slot.Count <= 0)
            slot.Clear();
        FireChanged();

        Vector3 direction = -camera.GlobalTransform.Basis.Z;
        var projectile = new DeathMarkerProjectile();
        Node parent = GetTree().CurrentScene ?? (Node)GetTree().Root;
        parent.AddChild(projectile);
        projectile.Configure(this, camera.GlobalPosition + direction * 0.55f, direction, markerData);
        _heldItemThrowTimer = HeldItemThrowDuration;
        return true;
    }

    private void UpdateCorpseGrab(float delta)
    {
        if (_grabbedCorpse == null)
            return;
        if (!GodotObject.IsInstanceValid(_grabbedCorpse) ||
            !Input.IsMouseButtonPressed(MouseButton.Left) ||
            _inventoryOpen || _containerOpen || _creativeMenuOpen ||
            _chatOpen || _stats?.IsDead == true)
        {
            _grabbedCorpse = null;
            return;
        }
        if (_playerCamera?.GetCamera() is not Camera3D camera)
            return;

        Vector3 forward = -camera.GlobalTransform.Basis.Z;
        Vector3 target = camera.GlobalPosition + forward * 2.1f;
        Vector3 offset = target - _grabbedCorpse.GlobalPosition;
        Vector3 force = offset * 42f - _grabbedCorpse.LinearVelocity * 8f;
        _grabbedCorpse.ApplyCentralForce(force * _grabbedCorpse.Mass);
    }
}
