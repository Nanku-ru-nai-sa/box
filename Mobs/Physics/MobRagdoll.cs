using Godot;
using System;
using System.Collections.Generic;

public partial class MobRagdoll : RigidBody3D
{
    private Mob _sourceMob;
    private bool _lootReleased;
    private float _lifetime = 300f;
    private Vector3 _lastObservedPosition;
    private MobAnimation _deathAnimation;
    private bool _persistent;
    private readonly List<(int Bone, Quaternion RestRotation, float Phase, float Strength)> _flopBones = new();
    private float _flopTime;
    private float _flopEnvelope = 1f;

    public void SetPersistent(bool persistent) => _persistent = persistent;

    public void AttachDeathAnimation(MobAnimation animation) => _deathAnimation = animation;

    public bool IsSettled => LinearVelocity.LengthSquared() < 0.035f && AngularVelocity.LengthSquared() < 0.035f;

    public void AttachVisualModel(Node3D visual)
    {
        if (visual == null || !GodotObject.IsInstanceValid(visual))
            return;

        foreach (Node node in visual.FindChildren("*", "AnimationPlayer", true, false))
        {
            if (node is AnimationPlayer animation)
                animation.Stop();
        }

        Skeleton3D skeleton = null;
        foreach (Node node in visual.FindChildren("*", "Skeleton3D", true, false))
        {
            skeleton = node as Skeleton3D;
            if (skeleton != null)
                break;
        }
        if (skeleton == null)
            return;

        _flopBones.Clear();
        for (int i = 0; i < skeleton.GetBoneCount(); i++)
        {
            string boneName = skeleton.GetBoneName(i).ToString().ToLowerInvariant();
            if (!(boneName.Contains("arm") || boneName.Contains("hand") || boneName.Contains("leg") ||
                  boneName.Contains("foot") || boneName.Contains("forearm") || boneName.Contains("thigh") ||
                  boneName.Contains("shin") || boneName.Contains("calf")))
                continue;

            float phase = i * 1.713f;
            _flopBones.Add((i, skeleton.GetBonePoseRotation(i), phase, 0.42f + (i % 3) * 0.10f));
        }
    }

    private void UpdateAttachedLimbFlop(float delta)
    {
        _flopTime += delta;
        _flopEnvelope = Mathf.Max(0f, 1f - _flopTime / 3.75f);
        float motion = _flopEnvelope * Mathf.Clamp(
            0.72f + AngularVelocity.Length() * 0.12f +
            LinearVelocity.Length() * 0.025f, 0.65f, 1.5f);

        // This drives the mob's actual named arm/leg pivots. Most voxel mobs
        // are built from separate meshes, not a Skeleton3D, so bone-only
        // animation made those corpses look rigid.
        _deathAnimation?.ApplyDeathFlop(_flopTime, motion);

        if (_flopBones.Count == 0)
            return;
        Skeleton3D skeleton = FindSkeleton();
        if (skeleton == null)
            return;

        for (int i = 0; i < _flopBones.Count; i++)
        {
            var bone = _flopBones[i];
            float wave = Mathf.Sin(_flopTime * (4.1f + i % 3) + bone.Phase) * bone.Strength * motion;
            Vector3 axis = i % 3 == 0 ? Vector3.Right : i % 3 == 1 ? Vector3.Forward : Vector3.Up;
            skeleton.SetBonePoseRotation(bone.Bone, bone.RestRotation * Quaternion.FromEuler(axis * wave));
        }
    }

    private Skeleton3D FindSkeleton()
    {
        foreach (Node child in GetChildren())
        {
            if (child is not Node3D model)
                continue;

            foreach (Node node in model.FindChildren("*", "Skeleton3D", true, false))
                if (node is Skeleton3D skeleton)
                    return skeleton;
        }
        return null;
    }

    public void Configure(Mob sourceMob, Vector3 collisionSize, Vector3 initialVelocity, Vector3 impactDirection)
    {
        _sourceMob = sourceMob;
        _lastObservedPosition = GlobalPosition;
        _lifetime = 300f;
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

    public bool DestroyFromProjectile()
    {
        if (_persistent || _sourceMob == null || !GodotObject.IsInstanceValid(_sourceMob))
            return false;

        if (!_lootReleased)
        {
            _sourceMob.ReleaseCorpseDrops();
            _lootReleased = true;
        }

        _sourceMob.QueueFree();
        _sourceMob = null;
        QueueFree();
        return true;
    }

    public void TakeHit(Vector3 impulse)
    {
        if (!_lootReleased && _sourceMob != null && GodotObject.IsInstanceValid(_sourceMob))
        {
            _sourceMob.ReleaseCorpseDrops();
            _lootReleased = true;

            // The loot is now in the world; remove both the hidden source mob
            // and its visual corpse instead of leaving an empty body behind.
            _sourceMob.QueueFree();
            _sourceMob = null;
            QueueFree();
            return;
        }
        ApplyCentralImpulse(impulse);
        ApplyTorqueImpulse(new Vector3(impulse.Z, impulse.X, -impulse.Y) * 0.18f);
    }

    public override void _PhysicsProcess(double delta)
    {
        UpdateAttachedLimbFlop((float)delta);
        if (_persistent)
            return;

        Vector3 currentPosition = GlobalPosition;
        bool moved = currentPosition.DistanceSquaredTo(_lastObservedPosition) > 0.0004f;
        bool stillMoving = LinearVelocity.LengthSquared() > 0.01f ||
                           AngularVelocity.LengthSquared() > 0.01f;
        if (moved || stillMoving)
            _lifetime = 300f;
        else
            _lifetime -= (float)delta;
        _lastObservedPosition = currentPosition;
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
