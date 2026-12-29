using Godot;
using System;

/// <summary>
/// WeatherManager
///
/// Autoload this script as:
///     WeatherManager
///
/// Handles:
///     - Clear weather
///     - Rain
///     - Snow
///     - Sandstorms
///     - Random thunderstorms during rain
///     - Lightning flashes
///
/// Weather only runs while an actual world/player is active.
/// The weather effects follow the player but are positioned well
/// above them so rain falls from the sky instead of appearing
/// around the player's head.
/// </summary>
public partial class WeatherManager : Node
{
    // ============================================================
    // WEATHER TYPES
    // ============================================================

    public enum WeatherType
    {
        Clear,
        Rain,
        Snow,
        Sandstorm
    }

    // ============================================================
    // PUBLIC STATE
    // ============================================================

    public static WeatherManager Instance { get; private set; }

    public WeatherType CurrentWeather { get; private set; }
        = WeatherType.Clear;

    public bool IsRaining =>
        CurrentWeather == WeatherType.Rain;

    public bool IsSnowing =>
        CurrentWeather == WeatherType.Snow;

    public bool IsSandstorm =>
        CurrentWeather == WeatherType.Sandstorm;

    public bool IsThunderstorm =>
        CurrentWeather == WeatherType.Rain &&
        _thunderstorm;

    public event Action<WeatherType, WeatherType> WeatherChanged;

    public event Action LightningStrike;

    // ============================================================
    // WEATHER DURATION
    // ============================================================

    [ExportGroup("Weather Duration")]

    [Export]
    public float MinimumWeatherHours { get; set; } = 2.0f;

    [Export]
    public float MaximumWeatherHours { get; set; } = 6.0f;

    // How long clear weather must last after bad weather.
    [Export]
    public float MinimumClearHours { get; set; } = 24.0f;

    [Export]
    public float MaximumClearHours { get; set; } = 72.0f;

    // ============================================================
    // WEATHER CHANCES
    // ============================================================

    [ExportGroup("Weather Chances")]

    [Export]
    public float SpringRainChance { get; set; } = 0.45f;

    [Export]
    public float SummerRainChance { get; set; } = 0.15f;

    [Export]
    public float SummerSandstormChance { get; set; } = 0.10f;

    [Export]
    public float AutumnRainChance { get; set; } = 0.40f;

    [Export]
    public float AutumnSandstormChance { get; set; } = 0.05f;

    [Export]
    public float WinterSnowChance { get; set; } = 0.35f;

    // ============================================================
    // THUNDER
    // ============================================================

    [ExportGroup("Thunder")]

    [Export]
    public float ThunderstormChance { get; set; } = 0.15f;

    [Export]
    public float MinimumLightningSeconds { get; set; } = 12.0f;

    [Export]
    public float MaximumLightningSeconds { get; set; } = 35.0f;

    // ============================================================
    // RAIN
    // ============================================================

    [ExportGroup("Rain")]

    [Export]
    public int RainParticleAmount { get; set; } = 1400;

    [Export]
    public float RainParticleLifetime { get; set; } = 1.2f;

    [Export]
    public float RainSpeed { get; set; } = 32f;

    // How far above the player the rain emitter sits.
    [Export]
    public float RainHeightAbovePlayer { get; set; } = 30f;

    // ============================================================
    // SNOW
    // ============================================================

    [ExportGroup("Snow")]

    [Export]
    public int SnowParticleAmount { get; set; } = 700;

    [Export]
    public float SnowParticleLifetime { get; set; } = 5.0f;

    [Export]
    public float SnowSpeed { get; set; } = 3.0f;

    [Export]
    public float SnowHeightAbovePlayer { get; set; } = 20f;

    // ============================================================
    // SANDSTORM
    // ============================================================

    [ExportGroup("Sandstorm")]

    [Export]
    public int SandstormParticleAmount { get; set; } = 1200;

    [Export]
    public float SandstormParticleLifetime { get; set; } = 2.5f;

    [Export]
    public float SandstormSpeed { get; set; } = 12f;

    [Export]
    public float SandstormHeightAbovePlayer { get; set; } = 8f;

    // ============================================================
    // INTERNAL STATE
    // ============================================================

    private RandomNumberGenerator _rng;

    private SeasonManager _seasonManager;
    private DayNightCycle _dayNightCycle;

    private Node3D _player;

    private Node3D _weatherRoot;

    // Three translucent cloud bands share one sparse world-wide cloud population.
    // Each cloud is assigned to exactly one band so the added layers do not
    // triple the overall amount of cloud coverage.
    private readonly MultiMeshInstance3D[] _cloudLayers = new MultiMeshInstance3D[3];
    private Vector2I _lastCloudCenterCell = new Vector2I(int.MinValue, int.MinValue);
    private Vector2I _lastCloudDriftCell = new Vector2I(int.MinValue, int.MinValue);
    private const float CloudCellSize = 16f;
    private const int CloudWorldSize = 1024;
    private const int CloudGridWidth = 64;
    private const int CloudGridRadius = CloudGridWidth / 2;
    private static readonly float[] CloudHeights = { 145f, 192f, 230f };
    private const float CloudDriftSpeedX = 0.55f;
    private const float CloudDriftSpeedZ = 0.1625f;
    private Vector2 _cloudDriftOffset = Vector2.Zero;

    private GpuParticles3D _rainParticles;
    private GpuParticles3D _snowParticles;
    private GpuParticles3D _sandParticles;

    private OmniLight3D _lightningLight;

    private float _weatherRemainingSeconds = 0f;

    private bool _thunderstorm = false;

    private float _nextLightningSeconds = -1f;

    private bool _lightningActive = false;

    private float _lightningRemainingSeconds = 0f;

    private bool _worldActive = false;

    // ============================================================
    // READY
    // ============================================================

    public override void _Ready()
    {
        Instance = this;

        _rng = new RandomNumberGenerator();
        _rng.Randomize();

        AddToGroup("weather_manager");

        GD.Print(
            "[WeatherManager] Weather system ready. " +
            "Waiting for world..."
        );

        FindManagers();

        BuildWeatherRoot();
        BuildCloudLayers();
        BuildRain();
        BuildSnow();
        BuildSandstorm();
        BuildLightning();

        DisableAllWeather();

        CurrentWeather =
            WeatherType.Clear;

        _weatherRemainingSeconds = 0f;
    }

    // ============================================================
    // PHYSICS
    // ============================================================

    public override void _PhysicsProcess(double delta)
    {
        if (!IsInstanceValid(_rainParticles))
            return;

        if (!_worldActive ||
            CurrentWeather != WeatherType.Rain ||
            !IsInstanceValid(_player) ||
            !_player.IsInsideTree())
        {
            if (_rainParticles.Emitting && CurrentWeather != WeatherType.Rain)
                _rainParticles.Emitting = false;
            return;
        }

        // Check straight up from the player. Any voxel-world collision
        // between the player and the rain source means they are sheltered.
        PhysicsDirectSpaceState3D space = _player.GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return;

        Vector3 rayStart = _player.GlobalPosition + new Vector3(0f, 0.15f, 0f);
        Vector3 rayEnd = rayStart + Vector3.Up * (RainHeightAbovePlayer + 10f);
        var exclude = new Godot.Collections.Array<Rid>();
        if (_player is CollisionObject3D playerBody)
            exclude.Add(playerBody.GetRid());

        var query = new PhysicsRayQueryParameters3D
        {
            From = rayStart,
            To = rayEnd,
            CollisionMask = 1, // voxel world collision
            CollideWithBodies = true,
            CollideWithAreas = false,
            Exclude = exclude
        };

        bool sheltered = space.IntersectRay(query).Count > 0;
        bool shouldEmitRain = !sheltered;
        if (_rainParticles.Emitting != shouldEmitRain)
            _rainParticles.Emitting = shouldEmitRain;
    }

    // ============================================================
    // PROCESS
    // ============================================================

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        FindPlayer();

        // --------------------------------------------------------
        // NO WORLD / NO PLAYER
        // --------------------------------------------------------

        if (!IsWorldActive())
        {
            if (_worldActive)
            {
                LeaveWorld();
            }

            return;
        }

        // --------------------------------------------------------
        // WORLD JUST STARTED
        // --------------------------------------------------------

        if (!_worldActive)
        {
            EnterWorld();
        }

        // --------------------------------------------------------
        // FOLLOW PLAYER
        // --------------------------------------------------------

        FollowPlayer();
        UpdateCloudLayers(_player.GlobalPosition, dt);

        // --------------------------------------------------------
        // WEATHER TIMER
        // --------------------------------------------------------

        if (_weatherRemainingSeconds > 0f)
        {
            _weatherRemainingSeconds -= dt;
        }
        else
        {
            ChooseNextWeather();
        }

        // --------------------------------------------------------
        // LIGHTNING
        // --------------------------------------------------------

        if (_thunderstorm &&
            CurrentWeather == WeatherType.Rain)
        {
            UpdateLightning(dt);
        }

        // --------------------------------------------------------
        // LIGHTNING FLASH
        // --------------------------------------------------------

        if (_lightningActive)
        {
            _lightningRemainingSeconds -= dt;

            if (_lightningRemainingSeconds <= 0f)
            {
                EndLightning();
            }
        }
    }

    // ============================================================
    // WORLD DETECTION
    // ============================================================

    private bool IsWorldActive()
    {
        FindPlayer();

        if (!IsInstanceValid(_player))
            return false;

        if (!_player.IsInsideTree())
            return false;

        return true;
    }

    private void EnterWorld()
    {
        _worldActive = true;

        foreach (MultiMeshInstance3D layer in _cloudLayers)
        {
            if (IsInstanceValid(layer))
                layer.Visible = true;
        }

        FindManagers();

        CurrentWeather =
            WeatherType.Clear;

        DisableAllWeather();

        // Start with a guaranteed clear period.
        float clearHours =
            _rng.RandfRange(
                0.5f,
                1.5f
            );

        _weatherRemainingSeconds =
            GameHoursToRealSeconds(
                clearHours
            );

        GD.Print(
            $"[WeatherManager] World entered. " +
            $"Initial clear period: " +
            $"{clearHours:0.0} in-game hours."
        );
    }

    private void LeaveWorld()
    {
        _worldActive = false;

        foreach (MultiMeshInstance3D layer in _cloudLayers)
        {
            if (IsInstanceValid(layer))
                layer.Visible = false;
        }

        DisableAllWeather();

        _thunderstorm = false;

        _nextLightningSeconds = -1f;

        _lightningActive = false;

        _weatherRemainingSeconds = 0f;

        CurrentWeather =
            WeatherType.Clear;

        GD.Print(
            "[WeatherManager] World left. " +
            "Weather disabled."
        );
    }

    // ============================================================
    // FIND MANAGERS
    // ============================================================

    private void FindManagers()
    {
        if (!IsInstanceValid(_seasonManager))
        {
            _seasonManager =
                GetNodeOrNull<SeasonManager>(
                    "/root/SeasonManager"
                );
        }

        if (!IsInstanceValid(_dayNightCycle))
        {
            _dayNightCycle =
                GetTree()
                    .GetFirstNodeInGroup(
                        "day_night_cycle"
                    ) as DayNightCycle;
        }
    }

    // ============================================================
    // FIND PLAYER
    // ============================================================

    private void FindPlayer()
    {
        if (IsInstanceValid(_player) &&
            _player.IsInsideTree())
        {
            return;
        }

        _player = null;

        Node found =
            GetTree()
                .GetFirstNodeInGroup(
                    "player"
                );

        if (found is Node3D node &&
            IsInstanceValid(node) &&
            node.IsInsideTree())
        {
            _player = node;

            GD.Print(
                "[WeatherManager] Player found."
            );
        }
    }

    // ============================================================
    // WEATHER ROOT
    // ============================================================

    private void BuildWeatherRoot()
    {
        _weatherRoot =
            new Node3D();

        _weatherRoot.Name =
            "WeatherEffects";

        AddChild(
            _weatherRoot
        );
    }

    // ============================================================
    // CLOUDS
    // ============================================================

    private void BuildCloudLayers()
    {
        // Each cloud band uses one MultiMesh for efficient world-wide coverage.
        for (int layerIndex = 0; layerIndex < _cloudLayers.Length; layerIndex++)
        {
            var cloudMesh = new BoxMesh
            {
                Size = new Vector3(CloudCellSize * 1.55f, 3f, CloudCellSize * 1.55f)
            };

            var cloudMaterial = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.5f, 0.5f, 0.5f, 0.24f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            cloudMesh.Material = cloudMaterial;

            var multiMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = cloudMesh,
                InstanceCount = CloudGridWidth * CloudGridWidth
            };

            _cloudLayers[layerIndex] = new MultiMeshInstance3D
            {
                Name = $"CloudLayer{layerIndex + 1}",
                Multimesh = multiMesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            AddChild(_cloudLayers[layerIndex]);
            _cloudLayers[layerIndex].Visible = false;
        }
    }

    private void UpdateCloudLayers(Vector3 playerPosition, float delta)
    {
        // Drift the cloud pattern through a player-centered 1024-block field.
        // The offset is split into whole cells and a fractional cell so the
        // cloud instances recycle seamlessly instead of the whole field
        // slowly drifting away from the player.
        _cloudDriftOffset += new Vector2(CloudDriftSpeedX, CloudDriftSpeedZ) * delta;
        _cloudDriftOffset.X = PositiveCloudModulo(_cloudDriftOffset.X, CloudWorldSize);
        _cloudDriftOffset.Y = PositiveCloudModulo(_cloudDriftOffset.Y, CloudWorldSize);

        int driftCellX = Mathf.FloorToInt(_cloudDriftOffset.X / CloudCellSize);
        int driftCellZ = Mathf.FloorToInt(_cloudDriftOffset.Y / CloudCellSize);
        float driftFractionX = _cloudDriftOffset.X - driftCellX * CloudCellSize;
        float driftFractionZ = _cloudDriftOffset.Y - driftCellZ * CloudCellSize;
        var driftCell = new Vector2I(driftCellX, driftCellZ);

        int centerX = Mathf.FloorToInt(playerPosition.X / CloudCellSize);
        int centerZ = Mathf.FloorToInt(playerPosition.Z / CloudCellSize);
        var centerCell = new Vector2I(centerX, centerZ);

        Color cloudTint = _dayNightCycle != null && IsInstanceValid(_dayNightCycle)
            ? _dayNightCycle.GetCloudTint()
            : Colors.White;

        for (int layerIndex = 0; layerIndex < _cloudLayers.Length; layerIndex++)
        {
            MultiMeshInstance3D layer = _cloudLayers[layerIndex];
            if (!IsInstanceValid(layer) || layer.Multimesh == null)
                return;

            if (layer.Multimesh.Mesh is BoxMesh cloudMesh &&
                cloudMesh.Material is StandardMaterial3D cloudMaterial)
            {
                // Day/night tint is already calculated by DayNightCycle.
                // Clear daytime clouds stay white; rain adds gray overcast.
                Color adjustedCloudTint = IsRaining
                    ? cloudTint * new Color(0.62f, 0.62f, 0.64f)
                    : cloudTint;
                cloudMaterial.AlbedoColor = new Color(
                    adjustedCloudTint.R,
                    adjustedCloudTint.G,
                    adjustedCloudTint.B,
                    0.24f);
            }

            // Keep the field centered on the player at all times.
            layer.GlobalPosition = new Vector3(
                centerX * CloudCellSize + driftFractionX,
                CloudHeights[layerIndex],
                centerZ * CloudCellSize + driftFractionZ);
        }

        if (_lastCloudCenterCell == centerCell &&
            _lastCloudDriftCell == driftCell)
            return;

        _lastCloudCenterCell = centerCell;
        _lastCloudDriftCell = driftCell;
        int periodCells = Mathf.RoundToInt(CloudWorldSize / CloudCellSize);

        // Preserve total density: each occupied cell belongs to one altitude band.
        for (int layerIndex = 0; layerIndex < _cloudLayers.Length; layerIndex++)
        {
            int instance = 0;
            MultiMesh multiMesh = _cloudLayers[layerIndex].Multimesh;

            for (int dz = -CloudGridRadius; dz < CloudGridRadius; dz++)
            {
                for (int dx = -CloudGridRadius; dx < CloudGridRadius; dx++)
                {
                    int worldCellX = PositiveCloudModulo(centerX + dx - driftCellX, periodCells);
                    int worldCellZ = PositiveCloudModulo(centerZ + dz - driftCellZ, periodCells);

                    float bank = CloudHash(worldCellX / 4, worldCellZ / 4, 3);
                    float detail = CloudHash(worldCellX, worldCellZ, 1);
                    float sizeRoll = CloudHash(worldCellX + 173, worldCellZ - 91, 7);
                    float alphaRoll = CloudHash(worldCellX - 47, worldCellZ + 211, 13);
                    float sparseRoll = CloudHash(worldCellX + 419, worldCellZ - 263, 19);
                    float layerRoll = CloudHash(worldCellX + 631, worldCellZ - 487, 29);
                    int assignedLayer = Mathf.Min(2, Mathf.FloorToInt(layerRoll * 3f));
                    bool occupied = bank > 0.27f && detail > 0.34f &&
                                    sparseRoll > 0.7875f && assignedLayer == layerIndex;

                    float scale = occupied ? Mathf.Lerp(0.72f, 1.35f, sizeRoll) : 0.001f;
                    var basis = Basis.Identity.Scaled(
                        new Vector3(scale, occupied ? 1f : 0.001f, scale));
                    var localPosition = new Vector3(
                        dx * CloudCellSize,
                        0f,
                        dz * CloudCellSize);

                    multiMesh.SetInstanceTransform(
                        instance,
                        new Transform3D(basis, localPosition));
                    multiMesh.SetInstanceColor(
                        instance,
                        new Color(1f, 1f, 1f, occupied ? Mathf.Lerp(0.58f, 0.82f, alphaRoll) : 0f));
                    instance++;
                }
            }
        }
    }

    private static int PositiveCloudModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private static float PositiveCloudModulo(float value, float modulus)
    {
        float result = value % modulus;
        return result < 0f ? result + modulus : result;
    }

    private static float CloudHash(int x, int z, int layer)
    {
        unchecked
        {
            uint hash = (uint)(x * 374761393 + z * 668265263 + layer * 1442695041);
            hash = (hash ^ (hash >> 13)) * 1274126177;
            hash ^= hash >> 16;
            return (hash & 0x00FFFFFFu) / 16777215f;
        }
    }

    // ============================================================
    // RAIN
    // ============================================================

    private void BuildRain()
    {
        _rainParticles =
            new GpuParticles3D();

        _rainParticles.Name =
            "RainParticles";

        _rainParticles.Amount =
            RainParticleAmount;

        _rainParticles.Lifetime =
            RainParticleLifetime;

        _rainParticles.Emitting =
            false;

        _rainParticles.LocalCoords =
            false;

        _rainParticles.VisibilityAabb =
            new Aabb(
                new Vector3(
                    -45f,
                    -40f,
                    -45f
                ),
                new Vector3(
                    90f,
                    80f,
                    90f
                )
            );

        // --------------------------------------------------------
        // Rain mesh
        // --------------------------------------------------------

        var rainMesh =
            new QuadMesh();

        rainMesh.Size =
            new Vector2(
                0.045f,
                1.15f
            );

        var rainMaterial =
            new StandardMaterial3D();

        rainMaterial.AlbedoColor =
            new Color(
                0.55f,
                0.72f,
                1.0f,
                0.72f
            );

        // IMPORTANT:
        // Rain is now affected by the world's lighting.
        // It will no longer glow brightly at night.
        rainMaterial.ShadingMode =
            BaseMaterial3D.ShadingModeEnum.PerPixel;

        rainMaterial.Transparency =
            BaseMaterial3D.TransparencyEnum.Alpha;

        rainMaterial.CullMode =
            BaseMaterial3D.CullModeEnum.Disabled;

        // No emission.
        rainMaterial.EmissionEnabled = false;

        rainMesh.Material =
            rainMaterial;

        _rainParticles.DrawPass1 =
            rainMesh;

        // --------------------------------------------------------
        // Rain behavior
        // --------------------------------------------------------

        var material =
            new ParticleProcessMaterial();

        material.EmissionShape =
            ParticleProcessMaterial.EmissionShapeEnum.Box;

        material.EmissionBoxExtents =
            new Vector3(
                38f,
                3f,
                38f
            );

        material.Direction =
            new Vector3(
                0f,
                -1f,
                0f
            );

        material.Spread =
            4f;

        material.InitialVelocityMin =
            RainSpeed * 0.85f;

        material.InitialVelocityMax =
            RainSpeed * 1.15f;

        material.Gravity =
            new Vector3(
                0f,
                -8f,
                0f
            );

        material.Color =
            new Color(
                0.65f,
                0.78f,
                1.0f,
                0.75f
            );

        _rainParticles.ProcessMaterial =
            material;

        _weatherRoot.AddChild(
            _rainParticles
        );
    }

    // ============================================================
    // SNOW
    // ============================================================

    private void BuildSnow()
    {
        _snowParticles =
            new GpuParticles3D();

        _snowParticles.Name =
            "SnowParticles";

        _snowParticles.Amount =
            SnowParticleAmount;

        _snowParticles.Lifetime =
            SnowParticleLifetime;

        _snowParticles.Emitting =
            false;

        _snowParticles.LocalCoords =
            false;

        _snowParticles.VisibilityAabb =
            new Aabb(
                new Vector3(
                    -45f,
                    -30f,
                    -45f
                ),
                new Vector3(
                    90f,
                    60f,
                    90f
                )
            );

        var snowMesh =
            new QuadMesh();

        snowMesh.Size =
            new Vector2(
                0.16f,
                0.16f
            );

        var snowMaterial =
            new StandardMaterial3D();

        snowMaterial.AlbedoColor =
            new Color(
                0.95f,
                0.97f,
                1.0f,
                0.9f
            );

        snowMaterial.ShadingMode =
            BaseMaterial3D.ShadingModeEnum.PerPixel;

        snowMaterial.Transparency =
            BaseMaterial3D.TransparencyEnum.Alpha;

        snowMaterial.CullMode =
            BaseMaterial3D.CullModeEnum.Disabled;

        snowMaterial.EmissionEnabled =
            false;

        snowMesh.Material =
            snowMaterial;

        _snowParticles.DrawPass1 =
            snowMesh;

        var material =
            new ParticleProcessMaterial();

        material.EmissionShape =
            ParticleProcessMaterial.EmissionShapeEnum.Box;

        material.EmissionBoxExtents =
            new Vector3(
                38f,
                4f,
                38f
            );

        material.Direction =
            new Vector3(
                0f,
                -1f,
                0f
            );

        material.Spread =
            20f;

        material.InitialVelocityMin =
            SnowSpeed * 0.7f;

        material.InitialVelocityMax =
            SnowSpeed * 1.3f;

        material.Gravity =
            new Vector3(
                0f,
                -1.2f,
                0f
            );

        material.LinearAccelMin =
            -0.8f;

        material.LinearAccelMax =
            0.8f;

        material.Color =
            new Color(
                1f,
                1f,
                1f,
                0.9f
            );

        _snowParticles.ProcessMaterial =
            material;

        _weatherRoot.AddChild(
            _snowParticles
        );
    }

    // ============================================================
    // SANDSTORM
    // ============================================================

    private void BuildSandstorm()
    {
        _sandParticles =
            new GpuParticles3D();

        _sandParticles.Name =
            "SandstormParticles";

        _sandParticles.Amount =
            SandstormParticleAmount;

        _sandParticles.Lifetime =
            SandstormParticleLifetime;

        _sandParticles.Emitting =
            false;

        _sandParticles.LocalCoords =
            false;

        _sandParticles.VisibilityAabb =
            new Aabb(
                new Vector3(
                    -45f,
                    -20f,
                    -45f
                ),
                new Vector3(
                    90f,
                    40f,
                    90f
                )
            );

        var sandMesh =
            new QuadMesh();

        sandMesh.Size =
            new Vector2(
                0.12f,
                0.045f
            );

        var sandMaterial =
            new StandardMaterial3D();

        sandMaterial.AlbedoColor =
            new Color(
                0.72f,
                0.57f,
                0.32f,
                0.55f
            );

        sandMaterial.ShadingMode =
            BaseMaterial3D.ShadingModeEnum.PerPixel;

        sandMaterial.Transparency =
            BaseMaterial3D.TransparencyEnum.Alpha;

        sandMaterial.CullMode =
            BaseMaterial3D.CullModeEnum.Disabled;

        sandMaterial.EmissionEnabled =
            false;

        sandMesh.Material =
            sandMaterial;

        _sandParticles.DrawPass1 =
            sandMesh;

        var material =
            new ParticleProcessMaterial();

        material.EmissionShape =
            ParticleProcessMaterial.EmissionShapeEnum.Box;

        material.EmissionBoxExtents =
            new Vector3(
                35f,
                12f,
                35f
            );

        material.Direction =
            new Vector3(
                1f,
                0.05f,
                0.25f
            );

        material.Spread =
            20f;

        material.InitialVelocityMin =
            SandstormSpeed * 0.6f;

        material.InitialVelocityMax =
            SandstormSpeed * 1.4f;

        material.Gravity =
            new Vector3(
                0f,
                -0.2f,
                0f
            );

        material.Color =
            new Color(
                0.75f,
                0.6f,
                0.35f,
                0.55f
            );

        _sandParticles.ProcessMaterial =
            material;

        _weatherRoot.AddChild(
            _sandParticles
        );
    }

    // ============================================================
    // LIGHTNING
    // ============================================================

    private void BuildLightning()
    {
        _lightningLight =
            new OmniLight3D();

        _lightningLight.Name =
            "LightningFlash";

        _lightningLight.LightColor =
            new Color(
                0.85f,
                0.92f,
                1.0f
            );

        _lightningLight.OmniRange =
            120f;

        _lightningLight.LightEnergy =
            0f;

        _lightningLight.ShadowEnabled =
            false;

        _weatherRoot.AddChild(
            _lightningLight
        );
    }

    // ============================================================
    // FOLLOW PLAYER
    // ============================================================

    private void FollowPlayer()
    {
        if (!IsInstanceValid(_player) ||
            !_player.IsInsideTree())
        {
            return;
        }

        if (!IsInstanceValid(_weatherRoot) ||
            !_weatherRoot.IsInsideTree())
        {
            return;
        }

        Vector3 playerPosition =
            _player.GlobalPosition;

        // ========================================================
        // IMPORTANT
        //
        // Weather is intentionally positioned ABOVE the player.
        //
        // Rain:
        //     ~30 blocks above player
        //
        // This allows the drops to fall through the scene
        // naturally instead of appearing around the player's head.
        // ========================================================

        _weatherRoot.GlobalPosition =
            playerPosition +
            new Vector3(
                0f,
                RainHeightAbovePlayer,
                0f
            );

        if (IsInstanceValid(_lightningLight))
        {
            _lightningLight.GlobalPosition =
                playerPosition +
                new Vector3(
                    0f,
                    8f,
                    0f
                );
        }
    }

    // ============================================================
    // CHOOSE WEATHER
    // ============================================================

    private void ChooseNextWeather()
    {
        if (!_worldActive)
            return;

        SeasonManager.Season season =
            GetCurrentSeason();

        WeatherType newWeather =
            WeatherType.Clear;

        float roll =
            _rng.Randf();

        switch (season)
        {
            case SeasonManager.Season.Spring:

                if (roll < SpringRainChance)
                {
                    newWeather =
                        WeatherType.Rain;
                }

                break;

            case SeasonManager.Season.Summer:

                if (roll < SummerRainChance)
                {
                    newWeather =
                        WeatherType.Rain;
                }
                else if (
                    roll <
                    SummerRainChance +
                    SummerSandstormChance
                )
                {
                    newWeather =
                        WeatherType.Sandstorm;
                }

                break;

            case SeasonManager.Season.Autumn:

                if (roll < AutumnRainChance)
                {
                    newWeather =
                        WeatherType.Rain;
                }
                else if (
                    roll <
                    AutumnRainChance +
                    AutumnSandstormChance
                )
                {
                    newWeather =
                        WeatherType.Sandstorm;
                }

                break;

            case SeasonManager.Season.Winter:

                if (roll < WinterSnowChance)
                {
                    newWeather =
                        WeatherType.Snow;
                }

                break;
        }

        SetWeather(
            newWeather
        );
    }

    // ============================================================
    // GET CURRENT SEASON
    // ============================================================

    private SeasonManager.Season GetCurrentSeason()
    {
        if (!IsInstanceValid(_seasonManager))
        {
            _seasonManager =
                GetNodeOrNull<SeasonManager>(
                    "/root/SeasonManager"
                );
        }

        if (!IsInstanceValid(_seasonManager))
        {
            return SeasonManager.Season.Spring;
        }

        return _seasonManager.CurrentSeason;
    }

    // ============================================================
    // SET WEATHER
    // ============================================================

    public void SetWeather(
        WeatherType newWeather
    )
    {
        if (!_worldActive)
            return;

        WeatherType oldWeather =
            CurrentWeather;

        CurrentWeather =
            newWeather;

        _thunderstorm =
            false;

        _nextLightningSeconds =
            -1f;

        // --------------------------------------------------------
        // Thunderstorm
        // --------------------------------------------------------

        if (newWeather ==
            WeatherType.Rain)
        {
            _thunderstorm =
                _rng.Randf() <
                ThunderstormChance;

            if (_thunderstorm)
            {
                ScheduleNextLightning();

                GD.Print(
                    "[WeatherManager] " +
                    "Thunderstorm started."
                );
            }
        }

        // --------------------------------------------------------
        // Particles
        // --------------------------------------------------------

        DisableAllWeather();

        switch (newWeather)
        {
            case WeatherType.Rain:

                if (IsInstanceValid(_rainParticles))
                {
                    _rainParticles.Emitting =
                        true;
                }

                break;

            case WeatherType.Snow:

                if (IsInstanceValid(_snowParticles))
                {
                    _snowParticles.Emitting =
                        true;
                }

                break;

            case WeatherType.Sandstorm:

                if (IsInstanceValid(_sandParticles))
                {
                    _sandParticles.Emitting =
                        true;
                }

                break;

            case WeatherType.Clear:
                break;
        }

        // --------------------------------------------------------
        // Duration
        // --------------------------------------------------------

        float hours;

        if (newWeather ==
            WeatherType.Clear)
        {
            // After rain/snow/sandstorm, guarantee a longer
            // stretch of clear weather.
            hours =
                _rng.RandfRange(
                    MinimumClearHours,
                    MaximumClearHours
                );
        }
        else
        {
            hours =
                _rng.RandfRange(
                    MinimumWeatherHours,
                    MaximumWeatherHours
                );
        }

        _weatherRemainingSeconds =
            GameHoursToRealSeconds(
                hours
            );

        GD.Print(
            $"[WeatherManager] Weather changed: " +
            $"{oldWeather} -> {newWeather} " +
            $"({hours:0.0} in-game hours)"
        );

        WeatherChanged?.Invoke(
            newWeather,
            oldWeather
        );
    }

    // ============================================================
    // DISABLE WEATHER
    // ============================================================

    private void DisableAllWeather()
    {
        if (IsInstanceValid(_rainParticles))
        {
            _rainParticles.Emitting =
                false;
        }

        if (IsInstanceValid(_snowParticles))
        {
            _snowParticles.Emitting =
                false;
        }

        if (IsInstanceValid(_sandParticles))
        {
            _sandParticles.Emitting =
                false;
        }

        if (IsInstanceValid(_lightningLight))
        {
            _lightningLight.LightEnergy =
                0f;
        }
    }

    // ============================================================
    // GAME TIME CONVERSION
    // ============================================================

    private float GameHoursToRealSeconds(
        float gameHours
    )
    {
        if (!IsInstanceValid(_dayNightCycle))
        {
            _dayNightCycle =
                GetTree()
                    .GetFirstNodeInGroup(
                        "day_night_cycle"
                    ) as DayNightCycle;
        }

        if (!IsInstanceValid(_dayNightCycle))
        {
            return gameHours * 37.5f;
        }

        float fullDaySeconds =
            _dayNightCycle.DayDurationSeconds;

        if (fullDaySeconds <= 0f)
            return gameHours * 37.5f;

        return
            (gameHours / 24f) *
            fullDaySeconds;
    }

    // ============================================================
    // LIGHTNING
    // ============================================================

    private void ScheduleNextLightning()
    {
        _nextLightningSeconds =
            _rng.RandfRange(
                MinimumLightningSeconds,
                MaximumLightningSeconds
            );
    }

    private void UpdateLightning(
        float delta
    )
    {
        if (!_worldActive)
            return;

        if (_nextLightningSeconds < 0f)
        {
            ScheduleNextLightning();
            return;
        }

        _nextLightningSeconds -= delta;

        if (_nextLightningSeconds <= 0f)
        {
            StartLightning();

            ScheduleNextLightning();
        }
    }

    // ============================================================
    // START LIGHTNING
    // ============================================================

    private void StartLightning()
    {
        if (!IsInstanceValid(_lightningLight))
            return;

        _lightningActive =
            true;

        _lightningRemainingSeconds =
            _rng.RandfRange(
                0.05f,
                0.12f
            );

        _lightningLight.LightEnergy =
            _rng.RandfRange(
                8f,
                14f
            );

        if (_rng.Randf() < 0.30f)
        {
            _lightningRemainingSeconds =
                0.18f;
        }

        GD.Print(
            "[WeatherManager] LIGHTNING!"
        );

        LightningStrike?.Invoke();
    }

    // ============================================================
    // END LIGHTNING
    // ============================================================

    private void EndLightning()
    {
        _lightningActive =
            false;

        if (IsInstanceValid(_lightningLight))
        {
            _lightningLight.LightEnergy =
                0f;
        }
    }

    // ============================================================
    // PUBLIC WEATHER API
    // ============================================================

    public WeatherType GetWeather()
    {
        return CurrentWeather;
    }

    public string GetWeatherName()
    {
        switch (CurrentWeather)
        {
            case WeatherType.Rain:

                return _thunderstorm
                    ? "Thunderstorm"
                    : "Rain";

            case WeatherType.Snow:
                return "Snow";

            case WeatherType.Sandstorm:
                return "Sandstorm";

            default:
                return "Clear";
        }
    }

    public bool IsClear()
    {
        return CurrentWeather ==
            WeatherType.Clear;
    }

    // ============================================================
    // DEBUG COMMANDS
    // ============================================================

    public void DebugClear()
    {
        if (!_worldActive)
            return;

        SetWeather(
            WeatherType.Clear
        );
    }

    public void DebugRain()
    {
        if (!_worldActive)
            return;

        SetWeather(
            WeatherType.Rain
        );
    }

    public void DebugSnow()
    {
        if (!_worldActive)
            return;

        SetWeather(
            WeatherType.Snow
        );
    }

    public void DebugSandstorm()
    {
        if (!_worldActive)
            return;

        SetWeather(
            WeatherType.Sandstorm
        );
    }

    public void DebugThunderstorm()
    {
        if (!_worldActive)
            return;

        SetWeather(
            WeatherType.Rain
        );

        _thunderstorm =
            true;

        ScheduleNextLightning();
    }
}
