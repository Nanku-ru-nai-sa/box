using Godot;
using System;

public partial class MobRagdoll : RigidBody3D
{
    private Mob _sourceMob;
    private bool _lootReleased;
    private float _lifetime = 120f;
    private bool _persistent;

    public void SetPersistent(bool persistent) => _persistent = persistent;

    public void Configure(Mob sourceMob, Vector3 collisionSize, Vector3 initialVelocity, Vector3 impactDirection)
    {
        _sourceMob = sourceMob;
        Mass = 35f;
        GravityScale = 1f;
        LinearDamp = 0.15f;
        AngularDamp = 0.35f;
        CollisionLayer = 1;
        CollisionMask = 1;

        var shape = new CollisionShape3D();
        var box = new BoxShape3D
        {
            Size = new Vector3(
                Mathf.Clamp(collisionSize.X, 0.25f, 1.2f),
                Mathf.Clamp(collisionSize.Y, 0.45f, 2.2f),
                Mathf.Clamp(collisionSize.Z, 0.25f, 1.2f))
        };
        shape.Shape = box;
        shape.Position = new Vector3(0f, box.Size.Y * 0.5f, 0f);
        AddChild(shape);

        LinearVelocity = initialVelocity;
        Vector3 push = impactDirection.LengthSquared() > 0.001f
            ? impactDirection.Normalized()
            : Vector3.Back;
        ApplyCentralImpulse(push * 2.2f + Vector3.Up * 1.0f);
        ApplyTorqueImpulse(new Vector3(0.8f, 1.2f, 0.6f));
        SetMeta("mob_corpse", true);
    }

    public void TakeHit(Vector3 impulse)
    {
        if (!_lootReleased && _sourceMob != null && GodotObject.IsInstanceValid(_sourceMob))
        {
            _sourceMob.ReleaseCorpseDrops();
            _lootReleased = true;
        }
        ApplyCentralImpulse(impulse);
        ApplyTorqueImpulse(new Vector3(impulse.Z, impulse.X, -impulse.Y) * 0.18f);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_persistent)
            return;
        _lifetime -= (float)delta;
        if (_lifetime <= 0f)
        {
            if (!_lootReleased && _sourceMob != null && GodotObject.IsInstanceValid(_sourceMob))
                _sourceMob.ReleaseCorpseDrops();
            if (_sourceMob != null && GodotObject.IsInstanceValid(_sourceMob))
                _sourceMob.QueueFree();
            QueueFree();
        }
    }
}
