using Godot;

// A placed bomb after right-click activation. It stays block-sized and in
// place, flashes red for a short fuse, then uses the normal world explosion.
public partial class PrimedBomb : Node3D
{
    private const float FuseDuration = 1.5f;
    private const float ExplosionRadius = 3f;
    private const float ExplosionDamage = 12f;

    private float _fuse = FuseDuration;
    private float _flashTimer;
    private MeshInstance3D _mesh;
    private StandardMaterial3D _redOverlay;

    public override void _Ready()
    {
        var texture = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bomb.png");
        var material = new StandardMaterial3D
        {
            AlbedoTexture = texture,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest
        };

        _mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One },
            MaterialOverride = material
        };
        AddChild(_mesh);

        _redOverlay = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.02f, 0.02f, 0.85f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _fuse -= dt;
        _flashTimer -= dt;

        if (_flashTimer <= 0f)
        {
            _flashTimer = 0.12f;
            bool red = ((int)Mathf.Ceil(_fuse / 0.12f) & 1) == 0;
            if (_mesh != null)
                _mesh.MaterialOverlay = red ? _redOverlay : null;
        }

        if (_fuse <= 0f)
        {
            Vector3I cell = new Vector3I(
                Mathf.FloorToInt(GlobalPosition.X),
                Mathf.FloorToInt(GlobalPosition.Y),
                Mathf.FloorToInt(GlobalPosition.Z));
            ChunkManager.Instance?.ExplodeAtWorld(cell, ExplosionRadius, ExplosionDamage);
            QueueFree();
        }
    }
}
