using Godot;
using System;
using System.Collections.Generic;

public partial class BoomerangProjectile : Node3D
{
    private Player _owner;
    private Vector3 _direction = Vector3.Forward;
    private Texture2D _texture;
    private Vector3 _startPosition;
    private MeshInstance3D _visual;
    private readonly HashSet<ulong> _hitMobs = new();
    private bool _returning;
    private float _outboundDistance;
    private float _age;
    private float _spin;
    private float _pickupScanTimer;
    private const float FlightSpeed = 18f;
    private const float MaximumOutboundDistance = 18f;
    private const float ReturnCatchDistance = 0.7f;
    private const float MaximumLifetime = 7f;

    public void Configure(Player owner, Vector3 start, Vector3 direction, Texture2D texture)
    {
        _owner = owner;
        _texture = texture;
        _direction = direction.LengthSquared() > 0.001f ? direction.Normalized() : Vector3.Forward;
        _startPosition = start;
    }

    public override void _Ready()
    {
        GlobalPosition = _startPosition;
        BuildVisual();
        SetPhysicsProcess(true);
    }

    private void BuildVisual()
    {
        _visual = new MeshInstance3D();
        if (_texture != null)
        {
            var material = new StandardMaterial3D
            {
                AlbedoTexture = _texture,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _visual.Mesh = new QuadMesh { Size = new Vector2(0.65f, 0.65f) };
            _visual.MaterialOverride = material;
        }
        else
        {
            // Temporary silhouette until the requested boomerang PNG is added.
            var material = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.55f, 0.32f, 0.14f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
            var armA = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.06f, 0.62f) },
                MaterialOverride = material,
                Rotation = new Vector3(0f, 0f, -0.42f)
            };
            var armB = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.06f, 0.62f) },
                MaterialOverride = material,
                Rotation = new Vector3(0f, 0f, 0.42f)
            };
            _visual.AddChild(armA);
            _visual.AddChild(armB);
        }
        AddChild(_visual);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _age += dt;
        if (_owner == null || !GodotObject.IsInstanceValid(_owner) || _age >= MaximumLifetime)
        {
            QueueFree();
            return;
        }

        _spin += dt * (_returning ? 38f : 48f);
        _pickupScanTimer -= dt;
        if (_visual != null)
            _visual.Rotation = new Vector3(0f, 0f, _spin);

        Vector3 ownerTarget = _owner.GlobalPosition + Vector3.Up * 1.0f;
        if (_returning)
        {
            Vector3 toOwner = ownerTarget - GlobalPosition;
            float distance = toOwner.Length();
            if (distance <= ReturnCatchDistance)
            {
                ReturnToOwner();
                return;
            }
            Vector3 returnStep = toOwner.Normalized() * FlightSpeed * 1.25f * dt;
            CheckReturnMobCollision(GlobalPosition + returnStep);
            GlobalPosition += returnStep;
            CollectNearbyPickups();
            return;
        }

        Vector3 step = _direction * FlightSpeed * dt;
        Vector3 nextPosition = GlobalPosition + step;
        CheckOutboundCollision(nextPosition);
        if (_returning)
            return;

        GlobalPosition = nextPosition;
        CollectNearbyPickups();
        _outboundDistance += step.Length();
        if (_outboundDistance >= MaximumOutboundDistance)
        {
            _returning = true;
            _hitMobs.Clear();
        }
    }

    private void CheckReturnMobCollision(Vector3 nextPosition)
    {
        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return;
        var query = PhysicsRayQueryParameters3D.Create(GlobalPosition, nextPosition);
        query.CollisionMask = uint.MaxValue;
        query.CollideWithBodies = true;
        query.CollideWithAreas = false;
        var exclude = new Godot.Collections.Array<Rid>();
        if (_owner is CollisionObject3D ownerBody)
            exclude.Add(ownerBody.GetRid());
        query.Exclude = exclude;
        Godot.Collections.Dictionary hit = space.IntersectRay(query);
        if (hit.Count == 0)
            return;
        Node collider = hit["collider"].AsGodotObject() as Node;
        Mob mob = collider as Mob ?? collider?.GetParent() as Mob;
        if (mob != null && GodotObject.IsInstanceValid(mob) &&
            _hitMobs.Add(mob.GetInstanceId()))
            mob.TakeDamage(4f, GlobalPosition, _owner);
    }

    private void CheckOutboundCollision(Vector3 nextPosition)
    {
        World3D world = GetWorld3D();
        PhysicsDirectSpaceState3D space = world?.DirectSpaceState;
        if (space == null)
            return;

        var query = PhysicsRayQueryParameters3D.Create(GlobalPosition, nextPosition);
        query.CollisionMask = uint.MaxValue;
        query.CollideWithBodies = true;
        query.CollideWithAreas = false;
        var exclude = new Godot.Collections.Array<Rid>();
        if (_owner is CollisionObject3D ownerBody)
            exclude.Add(ownerBody.GetRid());
        query.Exclude = exclude;

        Godot.Collections.Dictionary hit = space.IntersectRay(query);
        if (hit.Count == 0)
            return;

        Node collider = hit["collider"].AsGodotObject() as Node;
        Mob mob = collider as Mob ?? collider?.GetParent() as Mob;
        if (mob != null && GodotObject.IsInstanceValid(mob))
        {
            if (_hitMobs.Add(mob.GetInstanceId()))
                mob.TakeDamage(4f, GlobalPosition, _owner);
            return;
        }

        // Pickups are non-physics Node3D objects, so they are collected by
        // checking their distance to the swept projectile path instead.
        _returning = true;
        _hitMobs.Clear();
    }

    private void CollectNearbyPickups()
    {
        if (GetTree() == null || _pickupScanTimer > 0f)
            return;
        _pickupScanTimer = 0.08f;
        foreach (Node node in GetTree().GetNodesInGroup("world_item_pickups"))
        {
            if (node is not ItemPickup pickup || !GodotObject.IsInstanceValid(pickup))
                continue;
            if (pickup.GlobalPosition.DistanceTo(GlobalPosition) <= 0.85f)
                pickup.StartBoomerangReturn(_owner);
        }
    }

    private void ReturnToOwner()
    {
        int remaining = _owner.CollectPickup("boomerang", 1);
        if (remaining > 0)
        {
            var pickup = new ItemPickup
            {
                ItemId = "boomerang",
                Count = remaining,
                TossVelocity = Vector3.Up * 1.4f
            };
            Node parent = GetTree().CurrentScene ?? GetTree().Root;
            parent.AddChild(pickup);
            pickup.GlobalPosition = GlobalPosition;
        }
        QueueFree();
    }
}
