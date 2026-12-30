using Godot;
using System;

public partial class DeathMarkerProjectile : Area3D
{
    private Player _owner;
    private Vector3 _velocity;
    private string _markerData;
    private float _life = 5f;
    private bool _landed;
    private Node3D _spinVisual;

    public void Configure(Player owner, Vector3 start, Vector3 direction, string markerData)
    {
        _owner = owner;
        _markerData = markerData ?? "";
        GlobalPosition = start;
        _velocity = direction.Normalized() * 18f + Vector3.Up * 1.2f;
        CollisionLayer = 0;
        CollisionMask = 1;
        Monitoring = true;
        Monitorable = false;

        var collision = new CollisionShape3D
        {
            Shape = new SphereShape3D { Radius = 0.12f }
        };
        AddChild(collision);

        _spinVisual = new Node3D();
        var material = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.76f, 0.82f),
            Metallic = 0.8f,
            Roughness = 0.25f
        };
        var bladeA = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.045f, 0.025f, 0.42f) },
            MaterialOverride = material
        };
        var bladeB = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.045f, 0.025f, 0.42f) },
            MaterialOverride = material,
            Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f)
        };
        _spinVisual.AddChild(bladeA);
        _spinVisual.AddChild(bladeB);
        AddChild(_spinVisual);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_landed)
            return;
        _life -= (float)delta;
        if (_life <= 0f)
        {
            LandMarker();
            return;
        }

        _velocity += Vector3.Down * 9.8f * (float)delta;
        Vector3 next = GlobalPosition + _velocity * (float)delta;
        var query = PhysicsRayQueryParameters3D.Create(GlobalPosition, next, 1);
        if (_owner != null && GodotObject.IsInstanceValid(_owner))
            query.Exclude = new Godot.Collections.Array<Rid> { _owner.GetRid() };
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0)
        {
            Vector3 point = hit["position"].AsVector3();
            GodotObject collider = hit["collider"].AsGodotObject();
            if (collider is Mob mob)
            {
                bool undead = string.Equals(mob.Definition?.id, "undead", StringComparison.OrdinalIgnoreCase);
                mob.TakeDamage(undead ? 99999f : 4f, GlobalPosition, _owner);
            }
            GlobalPosition = point;
            LandMarker();
            return;
        }

        GlobalPosition = next;
        LookAt(GlobalPosition + _velocity, Vector3.Up);
        if (_spinVisual != null)
            _spinVisual.RotateZ((float)delta * 38f);
    }

    private void LandMarker()
    {
        if (_landed)
            return;
        _landed = true;
        ChunkManager chunks = ChunkManager.Instance;
        if (chunks != null)
        {
            Vector3I cell = new(
                Mathf.FloorToInt(GlobalPosition.X),
                Mathf.FloorToInt(GlobalPosition.Y),
                Mathf.FloorToInt(GlobalPosition.Z));

            // Find a safe empty cell resting immediately above the terrain.
            for (int step = 0; step < 24; step++)
            {
                BlockState here = chunks.GetBlockAtWorld(cell);
                BlockState below = chunks.GetBlockAtWorld(cell + Vector3I.Down);
                if (here.IsAir() && !below.IsAir())
                {
                    chunks.SetBlockAtWorld(cell, new BlockState
                    {
                        BlockId = "death_cross",
                        BitMask = 0xFF,
                        Features = DecodeMarkerFeatures(_markerData)
                    });
                    QueueFree();
                    return;
                }
                cell += Vector3I.Down;
            }
        }
        QueueFree();
    }

    private static string[] DecodeMarkerFeatures(string data)
    {
        // Death-cross inventory names are stored as: Cross "name" "cause" "coordinates".
        string[] pieces = data.Split('"');
        string name = pieces.Length > 1 ? pieces[1] : "Unknown";
        string cause = pieces.Length > 3 ? pieces[3] : "Unknown cause";
        string coordinates = pieces.Length > 5 ? pieces[5] : "Unknown coordinates";
        return new[]
        {
            "death:name:" + name,
            "death:cause:" + cause,
            "death:coordinates:" + coordinates
        };
    }
}
