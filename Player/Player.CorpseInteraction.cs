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


    private uint _deathSavedCollisionLayer;
    private uint _deathSavedCollisionMask;
    private bool _deathCollisionSaved;

    private void DisablePlayerCollisionForDeath()
    {
        if (!_deathCollisionSaved)
        {
            _deathSavedCollisionLayer = CollisionLayer;
            _deathSavedCollisionMask = CollisionMask;
            _deathCollisionSaved = true;
        }
        if (_playerCollision != null)
            _playerCollision.Disabled = true;
        CollisionLayer = 0;
        CollisionMask = 0;
    }

    private void RestorePlayerCollisionAfterDeath()
    {
        if (_deathCollisionSaved)
        {
            CollisionLayer = _deathSavedCollisionLayer;
            CollisionMask = _deathSavedCollisionMask;
            _deathCollisionSaved = false;
        }
        if (_playerCollision != null)
            _playerCollision.Disabled = false;
    }

    private MobRagdoll _playerDeathRagdoll;
    private Transform3D _playerDeathModelTransform;

    private void CreatePlayerDeathRagdoll()
    {
        if (_playerModelRoot == null || !GodotObject.IsInstanceValid(_playerModelRoot) ||
            _playerModelRoot.GetParent() != this)
            return;

        _playerDeathModelTransform = _playerModelRoot.Transform;
        var ragdoll = new MobRagdoll { Name = "PlayerDeathRagdoll" };
        GetParent()?.AddChild(ragdoll);
        ragdoll.GlobalTransform = GlobalTransform;
        ragdoll.Configure(null, new Vector3(0.62f, 1.8f, 0.62f), Velocity, -GlobalTransform.Basis.Z);
        ragdoll.SetPersistent(true);
        RemoveChild(_playerModelRoot);
        ragdoll.AddChild(_playerModelRoot);
        _playerModelRoot.Transform = _playerDeathModelTransform;
        ragdoll.AttachVisualModel(_playerModelRoot);
        _playerDeathRagdoll = ragdoll;
    }

    private void RestorePlayerDeathModel()
    {
        if (_playerModelRoot == null || !GodotObject.IsInstanceValid(_playerModelRoot))
            return;

        if (_playerDeathRagdoll != null && GodotObject.IsInstanceValid(_playerDeathRagdoll) &&
            _playerModelRoot.GetParent() == _playerDeathRagdoll)
        {
            _playerDeathRagdoll.RemoveChild(_playerModelRoot);
            AddChild(_playerModelRoot);
            _playerModelRoot.Transform = _playerDeathModelTransform;
            _playerDeathRagdoll.QueueFree();
        }
        _playerDeathRagdoll = null;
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
