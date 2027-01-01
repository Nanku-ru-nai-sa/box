using Godot;
using System;
using System.Collections.Generic;

// =============================================================
// MOB
// =============================================================
//
// Generic mob framework.
//
// MOVEMENT MODEL
// -------------------------------------------------------------
// Mobs use X/Z destinations, collision-aware step-up, and voxel A* routing.
//
// - AI chooses an X/Z destination.
// - Mob follows the next waypoint on its active path.
// - A one-block obstacle can still be stepped over directly.
// - Tall walls and narrow obstacles trigger a bounded A* route search.
// - Stuck checks discard stale paths and retry without wall-pushing.
// - Drop-offs are allowed and gravity handles falling naturally.
//
// =============================================================

public enum MobBehaviorType
{
    Passive,
    Neutral,
    Hostile
}

public partial class Mob : CharacterBody3D
{
    // Shared mob registry avoids allocating GetNodesInGroup arrays during
    // repeated herd/target searches as the population grows.
    private static readonly List<Mob> ActiveMobInstances = new();
    private static readonly List<Mob> ActiveSimulationMobs = new();
    private static readonly List<Node3D> LodPlayers = new();
    private static readonly List<(Mob Mob, float DistanceSquared, bool NeedsSimulation, bool Essential)> LodCandidates = new();
    private static Timer _mobLodScheduler;

    private const int HighCrowdSimulationBudget = 96;
    private const int MediumCrowdSimulationBudget = 128;
    private const int LowCrowdSimulationBudget = 192;
    private const int HighCrowdRenderBudget = 320;
    private const int MediumCrowdRenderBudget = 512;
    private const float MobRenderWakeDistanceSquared = 96f * 96f;

    public static int ActiveMobCount => ActiveMobInstances.Count;

    public static int CrowdPhysicsRate
    {
        get
        {
            int count = ActiveSimulationMobs.Count;
            if (count > 128) return 15;
            if (count > 64) return 24;
            if (count > 24) return 30;
            if (count > 8) return 45;
            return 60;
        }
    }

    public override void _EnterTree()
    {
        if (!ActiveMobInstances.Contains(this))
            ActiveMobInstances.Add(this);
        EnsureMobLodScheduler(GetTree());
    }

    public override void _ExitTree()
    {
        ActiveMobInstances.Remove(this);
        ActiveSimulationMobs.Remove(this);
        if (ActiveMobInstances.Count == 0)
        {
            if (_mobLodScheduler != null && GodotObject.IsInstanceValid(_mobLodScheduler))
            {
                _mobLodScheduler.Stop();
                _mobLodScheduler.QueueFree();
            }
            _mobLodScheduler = null;
            ActiveSimulationMobs.Clear();
            LodPlayers.Clear();
            LodCandidates.Clear();
        }
    }

    private static void EnsureMobLodScheduler(SceneTree tree)
    {
        if (_mobLodScheduler != null && GodotObject.IsInstanceValid(_mobLodScheduler))
            return;

        _mobLodScheduler = new Timer
        {
            Name = "MobLodScheduler",
            WaitTime = 0.35,
            OneShot = false
        };
        tree.Root.AddChild(_mobLodScheduler);
        _mobLodScheduler.Timeout += UpdateMobLodBudget;
        _mobLodScheduler.Start();
    }

    private static void UpdateMobLodBudget()
    {
        if (ActiveMobInstances.Count == 0 ||
            _mobLodScheduler == null ||
            !GodotObject.IsInstanceValid(_mobLodScheduler))
            return;

        SceneTree tree = _mobLodScheduler.GetTree();
        LodPlayers.Clear();
        foreach (Node node in tree.GetNodesInGroup("player"))
        {
            if (node is not Node3D player || !GodotObject.IsInstanceValid(player))
                continue;
            if (player is Player playerCharacter &&
                playerCharacter.GetStats()?.IsDead == true)
                continue;
            LodPlayers.Add(player);
        }

        ChunkManager chunkManager = ChunkManager.Instance;
        LodCandidates.Clear();
        foreach (Mob mob in ActiveMobInstances)
        {
            if (mob == null || !GodotObject.IsInstanceValid(mob) || mob._health <= 0f)
                continue;

            Vector3I blockPosition = new(
                Mathf.FloorToInt(mob.GlobalPosition.X),
                Mathf.FloorToInt(mob.GlobalPosition.Y),
                Mathf.FloorToInt(mob.GlobalPosition.Z));
            if (chunkManager != null && mob.GlobalPosition.Y >= 0f &&
                !chunkManager.IsWorldPositionLoaded(blockPosition))
            {
                mob.ApplyScheduledLod(false, false);
                continue;
            }

            float distanceSquared = 0f;
            if (LodPlayers.Count > 0)
            {
                distanceSquared = float.MaxValue;
                foreach (Node3D player in LodPlayers)
                    distanceSquared = Mathf.Min(distanceSquared,
                        mob.GlobalPosition.DistanceSquaredTo(player.GlobalPosition));
            }

            bool essential = mob.IsMounted || !mob._hasLanded ||
                mob._isDayDespawning || mob._isBreeding || mob._knockbackTimer > 0f ||
                mob.GlobalPosition.Y < 0f;
            bool needsSimulation = essential ||
                distanceSquared <= MobSimulationSleepDistanceSquared;
            if (!essential && distanceSquared > MobRenderWakeDistanceSquared)
            {
                mob.ApplyScheduledLod(false, false);
                continue;
            }

            LodCandidates.Add((mob, distanceSquared, needsSimulation, essential));
        }

        LodCandidates.Sort(static (a, b) =>
        {
            int essentialOrder = b.Essential.CompareTo(a.Essential);
            return essentialOrder != 0
                ? essentialOrder
                : a.DistanceSquared.CompareTo(b.DistanceSquared);
        });

        int livingCount = LodCandidates.Count;
        int simulationBudget = livingCount > 1024
            ? HighCrowdSimulationBudget
            : livingCount > 512
                ? MediumCrowdSimulationBudget
                : livingCount > 256
                    ? LowCrowdSimulationBudget
                    : livingCount;
        int renderBudget = livingCount > 1024
            ? HighCrowdRenderBudget
            : livingCount > 512
                ? MediumCrowdRenderBudget
                : livingCount;

        ActiveSimulationMobs.Clear();
        int simulated = 0;
        for (int i = 0; i < LodCandidates.Count; i++)
        {
            var candidate = LodCandidates[i];
            bool render = i < renderBudget || candidate.Essential;
            // Essential movement/state transitions bypass the crowd budget;
            // ordinary nearby mobs share the capped simulation slots.
            bool simulate = candidate.Essential ||
                (candidate.NeedsSimulation && simulated < simulationBudget);
            if (simulate)
            {
                if (!candidate.Essential)
                    simulated++;
                ActiveSimulationMobs.Add(candidate.Mob);
            }
            candidate.Mob.ApplyScheduledLod(simulate, render || simulate);
        }
    }

    private uint _lodOriginalCollisionLayer;
    private uint _lodOriginalCollisionMask;
    private bool _lodOriginalVisible = true;
    private bool _lodStateCaptured;
    private bool _lodSimulating = true;
    private bool _lodRendering = true;

    private void ApplyScheduledLod(bool simulate, bool render)
    {
        if (!_lodStateCaptured || _health <= 0f)
            return;

        if (_lodSimulating != simulate)
        {
            if (!simulate)
                Velocity = Vector3.Zero;
            CollisionLayer = simulate ? _lodOriginalCollisionLayer : 0;
            CollisionMask = simulate ? _lodOriginalCollisionMask : 0;
            SetPhysicsProcess(simulate);
            _lodSimulating = simulate;
        }

        if (_lodRendering != render)
        {
            Visible = _lodOriginalVisible && render;
            _lodRendering = render;
        }
    }
    // =========================================================
    // MOB DEFINITION
    // =========================================================

    [ExportGroup("Mob Definition")]

    [Export]
    public string DefinitionPath { get; set; } =
        "res://Mobs/Definitions/Animals/pig.json";

    private MobDefinition _definition;

    private float _barricadeAttackTimer;
    private Vector3I _lastBarricadeAttackPosition = new(int.MinValue, 0, 0);

    private Vector3 _mountedMoveDirection = Vector3.Zero;
    private bool _mountedSprinting = false;
    private bool _mountedJumpRequested = false;
    private float _mountedJumpVelocity = 6f;
    private ChunkManager _liquidWorld;


    // =========================================================
    // GLOBAL SETTINGS
    // =========================================================

    public static bool ShowHealthBars = false;


    // =========================================================
    // BASIC MOB SETTINGS
    // =========================================================

    [Export]
    public MobBehaviorType BehaviorType { get; set; } =
        MobBehaviorType.Passive;

    [Export]
    public float MaxHealth { get; set; } = 10f;

    [Export]
    public float MoveSpeed { get; set; } = 2.5f;

    [Export]
    public float TurnSpeed { get; set; } = 8f;

    [Export]
    public float WanderRadius { get; set; } = 6f;

    [Export]
    public float MinIdleTime { get; set; } = 2f;

    [Export]
    public float MaxIdleTime { get; set; } = 6f;

    [Export]
    public float DetectionRange { get; set; } = 8f;

    [Export]
    public float AttackRange { get; set; } = 1.3f;

    [Export]
    public float AttackDamage { get; set; } = 2f;

    [Export]
    public float AttackInterval { get; set; } = 1.2f;

    [Export]
    public float FleeDistance { get; set; } = 6f;

    [Export]
    public float FleeSpeedMultiplier { get; set; } = 1.8f;

    private bool _fleeEnabled = true;
    private bool _isShiny = false;
private bool _isBig = false;
private float _mobScaleMultiplier = 1f;
public bool? SavedShinyOverride { get; set; }
public bool? SavedBigOverride { get; set; }

// Reuse the same deterministic damage roll when this undead is restored from
// a world save, so missing limbs and exposed bones remain exactly as generated.
private long _undeadDamageSeed;
public long? SavedUndeadDamageSeedOverride { get; set; }
public long? UndeadDamageSeed =>
    _definition?.randomUndeadDamage == true
        ? (_undeadDamageSeed != 0 ? _undeadDamageSeed : SavedUndeadDamageSeedOverride)
        : null;

public bool IsShiny =>
    _isShiny;

public bool IsBig =>
    _isBig;
    // =========================================================
    // FUR / SHEARING
    // =========================================================

    public bool HasFur { get; private set; }

    public bool CanBeSheared { get; private set; }

    public string FurItem { get; private set; } = "";

    public int FurShearAmount { get; private set; } = 1;

    public int FurDeathAmount { get; private set; } = 1;

    public bool AngerWhenShearedAwake { get; private set; }


    // =========================================================
    // BREEDING
    // =========================================================

    private bool _breedingReady = false;

    private bool _isBreeding = false;

    private float _breedCooldownTimer = 0f;

    private const float BreedSearchRadius = 8f;


    // =========================================================
    // BABY
    // =========================================================

    private bool _isBaby = false;

    private float _babyGrowthTimer = 0f;

    private Vector3 _adultModelScale = Vector3.One;

    private bool _usingCustomBabyModel = false;


    // =========================================================
    // HIT FEEDBACK
    // =========================================================

    [ExportGroup("Hit Feedback")]

    [Export]
    public float KnockbackForce = 6f;

    [Export]
    public float KnockbackDuration = 0.25f;

    [Export]
    public float FlashDuration = 0.15f;

    [Export]
    public float KnockbackVerticalMultiplier = 0.2f;


    // =========================================================
    // MOVEMENT
    // =========================================================

    private const float Gravity = 20f;

    private const float StuckCheckInterval = 0.75f;

    private const float StuckDistanceThreshold = 0.10f;

    private const int StuckChecksBeforeGivingUp = 3;

    [ExportGroup("Movement")]

    // Maximum automatic step height.
    // One normal voxel block.
    [Export]
    public float StepHeight = 1.05f;

    // How far ahead we test for an obstacle.
    [Export]
    public float StepCheckDistance = 0.45f;

    // Prevents repeated stepping every physics frame.
    [Export]
    public float StepCooldown = 0.12f;

    // How strongly a mob turns away when it encounters
    // a wall it cannot step over.
    [Export]
    public float WallAvoidanceStrength = 1.5f;

    private float _stepCooldownTimer = 0f;
    private readonly HashSet<Vector3I> _bambooOverlapCells = new();

    [Export]
public float StepDuration = 0.3f;

private float _stepTimer = 0f;
private float _stepStartY = 0f;
private float _stepTargetY = 0f;

    // =========================================================
    // MOB STATE
    // =========================================================

    private float _health;
    private float _lastLootingBonus;

    private Vector3 _homePosition;

    private bool _hasLanded = false;
    private bool _fallDamageTracking = false;
    private float _fireDamageTimer = 0f;
    private float _burningTimer = 0f;
    private float _fireContactCheckTimer = 0f;
    private bool _cachedFireContact = false;
    private float _webContactCheckTimer = 0f;
    private bool _cachedWebContact = false;
    private float _liquidFlowRefreshTimer = 0f;
    private Vector3 _cachedLiquidFlow = Vector3.Zero;
    private BurningEffect _burningEffect;
    private float _fallStartY = 0f;
    private const float FallSafeDistance = 3f;
    private const float VoidDamagePerSecond = 4f;


    private Node3D _player;

    // Mob distance, chunk residency, and crowd simulation are managed by
    // the shared scheduler above; individual mobs do not run wake checks.

    // Scale mob work as crowds grow. Nearby mobs retain frequent movement,
    // while larger populations share fewer physics, AI and rig-update steps.
    private float _physicsLodTimer;
    private float _physicsAccumulatedDelta;
    private bool _crowdPhysicsPhaseInitialized;
    private float _aiThinkTimer;
    private float _aiAccumulatedDelta;
    private float _visualUpdateTimer;
    private float _visualAccumulatedDelta;

    private float GetMobPhysicsInterval()
    {
        if (IsMounted || _health <= 0f || !_hasLanded || _knockbackTimer > 0f ||
            CrowdPhysicsRate >= 60)
            return 0f;

        return 1f / CrowdPhysicsRate;
    }

    private static float GetMobAiThinkInterval()
    {
        int count = ActiveSimulationMobs.Count;
        if (count > 128) return 0.60f;
        if (count > 64) return 0.40f;
        if (count > 24) return 0.30f;
        if (count > 8) return 0.24f;
        return 0.22f;
    }

    private static float GetMobVisualUpdateInterval()
    {
        int count = ActiveSimulationMobs.Count;
        if (count > 128) return 0.14f;
        if (count > 64) return 0.10f;
        if (count > 24) return 0.0833f;
        return 0.0833f;
    }

    private const float MobSimulationSleepDistanceSquared = 64f * 64f;

    private Node3D _threat;

    private Node3D _hostileTarget;

    private readonly RandomNumberGenerator _rng =
        new RandomNumberGenerator();

    private enum State
    {
        Idle,
        Wander,
        Chase,
        Attack,
        Flee,
        Sleep
    }

    private State _state = State.Idle;

    private float _idleTimer;

    private float _attackTimer;

    private bool _fleeSpeedApplied = false;


    // =========================================================
    // SLEEP
    // =========================================================

    private bool _sleepEnabled = false;

    private float _sleepStartHour = 20f;

    private float _sleepEndHour = 6f;

    private bool _isSleeping = false;

    // A mob woken by an attack stays awake briefly before its night schedule resumes.
    private float _sleepWakeTimer = 0f;

    // Hostile mobs sink completely below ground during daylight.
    private bool _isDayDespawning = false;
    private float _dayDespawnElapsed = 0f;
    private Vector3 _dayDespawnStartPosition;
    private const float DayDespawnDuration = 2.25f;
    private const float DayDespawnSinkDistance = 2.5f;

    // Beefalo anger is temporary; this timer never despawns the animal.
    private float _beefaloAngerTimer = 0f;
    private const float BeefaloAngerDuration = 300f;

    private DayNightCycle _dayNightCycle;


    // =========================================================
    // MOVEMENT TARGET
    // =========================================================

    // This is intentionally X/Z based.
    //
    // The Y value is ignored for AI movement.
    // Gravity is responsible for vertical movement.
    private Vector3 _movementTarget;

    private bool _hasMovementTarget = false;
    private List<Vector3> _navigationPath;
    private int _navigationPathIndex;
    private float _navigationRetryTimer;


    // =========================================================
    // STUCK DETECTION
    // =========================================================

    private float _stuckCheckTimer;

    private Vector3 _stuckCheckLastPosition;

    private int _stuckCheckFailCount;


    // =========================================================
    // HIT FEEDBACK STATE
    // =========================================================

    private Vector3 _knockbackVelocity;

    private float _knockbackTimer;

    private float _flashTimer;

    // Bomb Bomb fuse state.
    private float _bombFuseTimer = -1f;
    private float _bombFlashTimer = 0f;
    private bool _bombExploded = false;
    private const float BombTriggerDistance = 2.5f;
    private const float BombFuseDuration = 1.5f;
    private const float BombExplosionRadius = 3f;
    private const float BombExplosionDamage = 12f;
    private readonly StandardMaterial3D _bombFlashMaterial = new()
    {
        AlbedoColor = new Color(1f, 0.05f, 0.05f, 0.85f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
    };


    // =========================================================
    // HEALTH BAR
    // =========================================================

    private MeshInstance3D _healthBarFill;

    private MeshInstance3D _healthBarBackground;

    private const float HealthBarWidth = 0.8f;

    private const float HealthBarHeight = 0.1f;

    private const float HealthBarYOffset = 2.05f;


    // =========================================================
    // MOUNT / RIDING
    // =========================================================

    public bool MountEnabled { get; private set; } = false;

    public bool SaddleAllowed { get; private set; } = false;

    public float MountSpeedMultiplier { get; private set; } = 1f;

    public float MountSprintMultiplier { get; private set; } = 1.5f;

    public float MountJumpMultiplier { get; private set; } = 1f;

    public bool MountCanSprint { get; private set; } = true;

    public bool HasSaddle { get; private set; } = false;

    private Player _mountedPlayer = null;

    public bool IsMounted =>
        _mountedPlayer != null &&
        IsInstanceValid(_mountedPlayer);

    public Player MountedPlayer =>
        _mountedPlayer;


    // =========================================================
    // MODEL / ANIMATION
    // =========================================================

    private Node3D _mobModel;
    private bool _corpseDropsReleased;
    private Vector3? _lastDamageSourcePosition;

    private MobAnimation _animation;


    // =========================================================
    // AUTOMATIC COLLISION
    // =========================================================

    private CollisionShape3D _modelCollision;

    private Vector3 _adultCollisionSize;

    private Vector3 _adultCollisionPosition;

    private bool _collisionBuilt = false;


    // =========================================================
    // GENDER
    // =========================================================

    private MobGender _gender;

    public MobGender Gender => _gender;

    public MobGender? ForcedGender { get; set; }


    // =========================================================
    // PUBLIC INFORMATION
    // =========================================================

    public MobDefinition Definition => _definition;

    // Prefer an explicitly assigned instance name, but ignore the generic
    // names Godot gives newly spawned CharacterBody3D/Mob nodes.
    public string GetDeathDisplayName()
    {
        string instanceName = Name.ToString();
        if (!string.IsNullOrWhiteSpace(instanceName) &&
            !IsGeneratedMobNodeName(instanceName))
        {
            return instanceName;
        }

        if (!string.IsNullOrWhiteSpace(_definition?.displayName))
            return _definition.displayName;

        if (!string.IsNullOrWhiteSpace(_definition?.id))
            return _definition.id;

        return "Mob";
    }

    private static bool IsGeneratedMobNodeName(string candidate)
    {
        string[] generatedPrefixes =
        {
            "CharacterBody3D",
            "Character",
            "Mob",
            "Node3D"
        };

        foreach (string prefix in generatedPrefixes)
        {
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            string suffix = candidate.Substring(prefix.Length).TrimStart('_');
            if (suffix.Length == 0)
                return true;

            bool allDigits = true;
            for (int i = 0; i < suffix.Length; i++)
            {
                if (!char.IsDigit(suffix[i]))
                {
                    allDigits = false;
                    break;
                }
            }

            if (allDigits)
                return true;
        }

        return false;
    }

    private string LogPrefix =>
        $"[{(!string.IsNullOrWhiteSpace(_definition?.displayName)
            ? _definition.displayName
            : (!string.IsNullOrWhiteSpace(_definition?.id)
                ? _definition.id
                : "Mob"))}]";


    public float Health => _health;

    public bool IsHappy =>
        _health >= MaxHealth;

    public bool IsHappyEnoughToBreed =>
        IsHappy;

    public bool CanBreed
    {
        get
        {
            return _definition != null &&
                   _definition.breeding != null &&
                   _definition.breeding.enabled &&
                   IsHappy &&
                   !_isBaby &&
                   IsCurrentSeasonAllowedForBreeding();
        }
    }

    public bool IsBaby => _isBaby;


    public Vector3 GetMountPosition()
    {
        if (!_collisionBuilt)
            return GlobalPosition + new Vector3(0f, 1.5f, 0f);

        float topOfMob =
            _adultCollisionPosition.Y +
            (_adultCollisionSize.Y * 0.5f);

        const float riderCushion = 0.15f;

        return GlobalPosition +
               new Vector3(
                   0f,
                   topOfMob + riderCushion,
                   0f
               );
    }


    public bool IsSleeping =>
        _isSleeping;


    // =========================================================
    // READY
    // =========================================================

    public override void _Ready()
    {
        AddToGroup("mobs");
        // Crowd distance/visibility checks run once in the shared scheduler.
        SetProcess(false);

        _rng.Randomize();

        // Desynchronize periodic work so a whole herd does not think,
        // animate, or run distance checks on the same frame.
        _aiThinkTimer = _rng.RandfRange(0f, GetMobAiThinkInterval());
        _visualUpdateTimer = _rng.RandfRange(0f, GetMobVisualUpdateInterval());

        LoadDefinition();
        RollAppearance();

        _dayNightCycle =
            GetTree()
                .GetFirstNodeInGroup(
                    "day_night_cycle"
                ) as DayNightCycle;

        AssignGender();

        BuildMobModel();

        BuildHealthBar();

        CreateCollision();
        _lodOriginalCollisionLayer = CollisionLayer;
        _lodOriginalCollisionMask = CollisionMask;
        _lodOriginalVisible = Visible;
        _lodStateCaptured = true;
        UpdateHealthBarPosition();

        _burningEffect = new BurningEffect { Name = "BurningEffect" };
        AddChild(_burningEffect);
        if (_collisionBuilt)
        {
            _burningEffect.Scale = new Vector3(
                Mathf.Max(0.75f, _adultCollisionSize.X),
                Mathf.Max(1f, _adultCollisionSize.Y) / 1.8f,
                Mathf.Max(0.75f, _adultCollisionSize.Z));
        }

        _health = MaxHealth;

        _state = State.Idle;

        _hasMovementTarget = false;

        _hostileTarget = null;

        _idleTimer =
            _rng.RandfRange(
                MinIdleTime,
                MaxIdleTime
            );

        GD.Print(
            $"{LogPrefix} {Name} initialized. " +
            $"Definition={DefinitionPath} " +
            $"Behavior={BehaviorType} " +
            $"Gender={_gender}"
        );
    }

private void RollAppearance()
{
    _isShiny = false;
    _isBig = false;
    _mobScaleMultiplier = 1f;

    // ---------------------------------------------------------
    // RESTORE SAVED SHINY STATE
    // ---------------------------------------------------------

    if (SavedShinyOverride.HasValue)
    {
        _isShiny =
            SavedShinyOverride.Value;
    }

    // ---------------------------------------------------------
    // RESTORE SAVED BIG STATE
    // ---------------------------------------------------------

    if (SavedBigOverride.HasValue)
    {
        _isBig =
            SavedBigOverride.Value;

        if (_isBig &&
            _definition?.appearance != null)
        {
            _mobScaleMultiplier =
                Mathf.Max(
                    1f,
                    _definition.appearance.bigScale
                );
        }
    }

    // ---------------------------------------------------------
    // IF BOTH STATES WERE PROVIDED, WE ARE DONE.
    // ---------------------------------------------------------

    if (SavedShinyOverride.HasValue &&
        SavedBigOverride.HasValue)
    {
        GD.Print(
            $"{LogPrefix} {Name}: Restored Appearance " +
            $"Shiny={_isShiny} " +
            $"Big={_isBig} " +
            $"Scale={_mobScaleMultiplier}"
        );

        return;
    }

    // ---------------------------------------------------------
    // NORMAL RANDOM ROLL
    // ---------------------------------------------------------

    if (_definition?.appearance == null)
        return;

    if (!SavedShinyOverride.HasValue &&
        _definition.appearance.shinyEnabled &&
        _definition.appearance.shinyChance > 0f)
    {
        _isShiny =
            _rng.Randf() <
            _definition.appearance.shinyChance;
    }

    if (!SavedBigOverride.HasValue &&
        _definition.appearance.bigEnabled &&
        _definition.appearance.bigChance > 0f)
    {
        if (_rng.Randf() <
            _definition.appearance.bigChance)
        {
            _isBig = true;

            _mobScaleMultiplier =
                Mathf.Max(
                    1f,
                    _definition.appearance.bigScale
                );
        }
    }

    GD.Print(
        $"{LogPrefix} {Name}: Appearance " +
        $"Shiny={_isShiny} " +
        $"Big={_isBig} " +
        $"Scale={_mobScaleMultiplier}"
    );
}
    // =========================================================
    // COLLISION
    // =========================================================

    private void CreateCollision()
    {
        if (_mobModel == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Cannot build mesh-based collision because model is null."
            );
            return;
        }

        bool foundMesh = false;

        Aabb combinedBounds =
            new Aabb(
                Vector3.Zero,
                Vector3.Zero
            );

        foreach (Node node in
                 _mobModel.FindChildren(
                     "*",
                     "MeshInstance3D",
                     true,
                     false
                 ))
        {
            if (node is not MeshInstance3D meshInstance)
                continue;

            if (meshInstance.Mesh == null)
                continue;

            Aabb localAabb =
                meshInstance.Mesh.GetAabb();

            Transform3D meshToMob =
                meshInstance.GlobalTransform *
                GlobalTransform.AffineInverse();

            Vector3 min =
                localAabb.Position;

            Vector3 max =
                localAabb.Position +
                localAabb.Size;

            Vector3[] corners =
            {
                new Vector3(min.X, min.Y, min.Z),
                new Vector3(max.X, min.Y, min.Z),
                new Vector3(min.X, max.Y, min.Z),
                new Vector3(max.X, max.Y, min.Z),

                new Vector3(min.X, min.Y, max.Z),
                new Vector3(max.X, min.Y, max.Z),
                new Vector3(min.X, max.Y, max.Z),
                new Vector3(max.X, max.Y, max.Z)
            };

            foreach (Vector3 corner in corners)
            {
                Vector3 point =
                    meshToMob * corner;

                if (!foundMesh)
                {
                    combinedBounds =
                        new Aabb(
                            point,
                            Vector3.Zero
                        );

                    foundMesh = true;
                }
                else
                {
                    combinedBounds =
                        combinedBounds.Expand(
                            point
                        );
                }
            }
        }

        if (!foundMesh)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: No mesh found for automatic collision."
            );
            return;
        }

        Vector3 size =
            combinedBounds.Size;

        size.X = Mathf.Max(size.X, 0.1f);
        size.Y = Mathf.Max(size.Y, 0.1f);
        size.Z = Mathf.Max(size.Z, 0.1f);

        // The undead use the same human-sized doorway clearance as the player.
        // Their imported model can include outstretched limbs and a slightly
        // oversized vertical AABB, so keep the physical body inside a one-block
        // wide, two-block tall opening. Crawler damage variants remain shorter
        // because these are maximums, not forced dimensions.
        bool isUndead = string.Equals(
            _definition?.id,
            "undead",
            StringComparison.OrdinalIgnoreCase);

        if (isUndead)
        {
            const float UndeadDoorwayWidth = 0.70f;
            const float UndeadDoorwayHeight = 1.90f;

            size.X = Mathf.Min(size.X, UndeadDoorwayWidth);
            size.Y = Mathf.Min(size.Y, UndeadDoorwayHeight);
            size.Z = Mathf.Min(size.Z, UndeadDoorwayWidth);
        }

        Vector3 collisionCenter =
            combinedBounds.Position + combinedBounds.Size * 0.5f;

        if (isUndead)
        {
            // Keep the shortened collider's feet at the model's original
            // lowest point instead of shrinking equally toward the head.
            collisionCenter.Y =
                combinedBounds.Position.Y + size.Y * 0.5f;
        }

        var box = new BoxShape3D
        {
            Size = size
        };

        _modelCollision = new CollisionShape3D
        {
            Shape = box,
            Position = collisionCenter
        };

        AddChild(_modelCollision);

        _adultCollisionSize = box.Size;
        _adultCollisionPosition = _modelCollision.Position;
        _collisionBuilt = true;

        GD.Print(
            $"{LogPrefix} {Name}: Automatic collision created. " +
            $"Size={_adultCollisionSize} " +
            $"Position={_adultCollisionPosition}"
        );
    }


    // =========================================================
    // REMOVE COLLISION
    // =========================================================

    private void RemoveModelCollision()
    {
        if (_modelCollision != null &&
            IsInstanceValid(_modelCollision))
        {
            _modelCollision.QueueFree();
        }

        _modelCollision = null;

        _collisionBuilt = false;
    }


    // =========================================================
    // UPDATE COLLISION SCALE
    // =========================================================

    private void UpdateCollisionScale(
        float scale)
    {
        if (!_collisionBuilt ||
            _modelCollision == null)
        {
            return;
        }

        if (_modelCollision.Shape
            is not BoxShape3D box)
        {
            return;
        }

        box.Size =
            _adultCollisionSize *
            scale;

        _modelCollision.Position =
            _adultCollisionPosition *
            scale;
    }


    // =========================================================
    // LOAD JSON DEFINITION
    // =========================================================

    private void LoadDefinition()
    {
        _definition =
            MobDefinitionLoader.Load(
                DefinitionPath
            );

        if (_definition == null)
        {
            GD.PrintErr(
                $"{LogPrefix} Could not load definition: {DefinitionPath}"
            );

            return;
        }

        if (_definition.stats != null)
        {
            MaxHealth =
                _definition.stats.maxHealth;

            MoveSpeed =
                _definition.stats.moveSpeed;

            TurnSpeed =
                _definition.stats.turnSpeed;
        }

        if (_definition.behavior != null)
        {
            string behavior =
                _definition.behavior.type ?? "passive";

            switch (behavior.ToLowerInvariant())
{
    case "hostile":
        BehaviorType =
            MobBehaviorType.Hostile;
        break;

    case "neutral":
        BehaviorType =
            MobBehaviorType.Neutral;
        break;

    default:
        BehaviorType =
            MobBehaviorType.Passive;
        break;
}

            WanderRadius =
                _definition.behavior.wanderRadius;

            MinIdleTime =
                _definition.behavior.minIdleTime;

            MaxIdleTime =
                _definition.behavior.maxIdleTime;

            DetectionRange =
                _definition.behavior.detectionRange;

            AttackRange =
                _definition.behavior.attackRange;

            AttackDamage =
                _definition.behavior.attackDamage;

            AttackInterval =
                _definition.behavior.attackInterval;
        }

        if (_definition.flee != null)
        {
            _fleeEnabled =
                _definition.flee.enabled;

            FleeDistance =
                _definition.flee.distance;

            FleeSpeedMultiplier =
                _definition.flee.speedMultiplier;
        }

        // -----------------------------------------------------
        // FUR
        // -----------------------------------------------------

        if (_definition.fur != null)
        {
            HasFur =
                _definition.fur.enabled;

            FurItem =
                _definition.fur.item ?? "";

            FurShearAmount =
                Mathf.Max(
                    1,
                    _definition.fur.shearAmount
                );

            FurDeathAmount =
                Mathf.Max(
                    1,
                    _definition.fur.deathAmount
                );
        }

        if (_definition.shearing != null)
        {
            CanBeSheared =
                _definition.shearing.enabled;

            AngerWhenShearedAwake =
                _definition.shearing.angerWhenAwake;
        }
        else
        {
            CanBeSheared = false;
            AngerWhenShearedAwake = false;
        }

        // -----------------------------------------------------
        // MOUNT
        // -----------------------------------------------------

        if (_definition.mount != null)
        {
            MountEnabled =
                _definition.mount.enabled;

            SaddleAllowed =
                _definition.mount.saddleAllowed;

            MountSpeedMultiplier =
                Mathf.Max(
                    0f,
                    _definition.mount.speedMultiplier
                );

            MountSprintMultiplier =
                Mathf.Max(
                    1f,
                    _definition.mount.sprintMultiplier
                );

            MountJumpMultiplier =
                Mathf.Max(
                    0f,
                    _definition.mount.jumpMultiplier
                );

            MountCanSprint =
                _definition.mount.canSprint;
        }
        else
        {
            MountEnabled = false;
            SaddleAllowed = false;
            MountSpeedMultiplier = 1f;
            MountSprintMultiplier = 1.5f;
            MountJumpMultiplier = 1f;
            MountCanSprint = true;
        }

        // -----------------------------------------------------
        // SLEEP
        // -----------------------------------------------------

        if (_definition.sleep != null)
        {
            _sleepEnabled =
                _definition.sleep.enabled;

            _sleepStartHour =
                _definition.sleep.startHour;

            _sleepEndHour =
                _definition.sleep.endHour;
        }
        else
        {
            _sleepEnabled = false;
            _sleepStartHour = 20f;
            _sleepEndHour = 6f;
        }

        GD.Print(
            $"{LogPrefix} Loaded definition: {_definition.displayName}"
        );
    }


    // =========================================================
    // SET SLEEPING
    // =========================================================

    public void SetSleeping(
        bool sleeping)
    {
        if (!_sleepEnabled)
            return;

        if (_health <= 0f)
            return;

        if (_isSleeping == sleeping)
            return;

        _isSleeping =
            sleeping;

        if (_isSleeping)
        {
            _state =
                State.Sleep;

            _hasMovementTarget =
                false;

            _hostileTarget = null;

            Velocity =
                new Vector3(
                    0f,
                    Velocity.Y,
                    0f
                );

            if (_animation != null)
            {
                _animation.SetSleeping(true);
            }

            GD.Print(
                $"{LogPrefix} {Name} is going to sleep."
            );
        }
        else
        {
            _state =
                State.Idle;

            _hasMovementTarget =
                false;

            _idleTimer =
                _rng.RandfRange(
                    MinIdleTime,
                    MaxIdleTime
                );

            if (_animation != null)
            {
                _animation.SetSleeping(false);
            }

            GD.Print(
                $"{LogPrefix} {Name} woke up."
            );
        }
    }


    private bool IsNaturallyHostile()
    {
        // Bomb Bombs are active during daylight; their hostile behavior is
        // used only for target acquisition and chase steering.
        return _definition != null &&
               _definition.behavior != null &&
               !string.Equals(_definition.id, "bomb_bomb", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(
                   _definition.behavior.type,
                   "hostile",
                   StringComparison.OrdinalIgnoreCase
               );
    }

    private bool IsDaytime()
    {
        if (_dayNightCycle == null || !IsInstanceValid(_dayNightCycle))
            return false;

        float hour = Mathf.PosMod(_dayNightCycle.GetGameHour(), 24f);
        return hour >= 6f && hour < 18f;
    }

    private void BeginDayDespawn()
    {
        if (_isDayDespawning)
            return;

        _isDayDespawning = true;
        _dayDespawnElapsed = 0f;
        _dayDespawnStartPosition = GlobalPosition;
        _isSleeping = false;
        _state = State.Idle;
        _hasMovementTarget = false;
        Velocity = Vector3.Zero;

        // Stop colliding with the world/player while sinking away.
        CollisionLayer = 0;
        CollisionMask = 0;
    }

    private bool UpdateDayDespawn(float delta)
    {
        if (!_isDayDespawning)
            return false;

        _dayDespawnElapsed += delta;

        float progress = Mathf.Clamp(
            _dayDespawnElapsed / DayDespawnDuration,
            0f,
            1f
        );

        float easedProgress = progress * progress;
        Vector3 position = _dayDespawnStartPosition;
        position.Y -= DayDespawnSinkDistance * easedProgress;
        GlobalPosition = position;

        if (progress >= 1f)
            QueueFree();

        return true;
    }

    private void UpdateBeefaloAnger(float delta)
    {
        if (!IsBeefalo() || _beefaloAngerTimer <= 0f)
            return;

        _beefaloAngerTimer = Mathf.Max(0f, _beefaloAngerTimer - delta);
        if (_beefaloAngerTimer > 0f || _health <= 0f)
            return;

        // Calm down without removing the Beefalo from the world.
        BehaviorType = MobBehaviorType.Passive;
        _hostileTarget = null;
        _hasMovementTarget = false;
        _attackTimer = 0f;
        _state = State.Idle;
        _idleTimer = _rng.RandfRange(MinIdleTime, MaxIdleTime);
    }

    private void UpdateSleepSchedule()
    {
        if (!_sleepEnabled ||
            _dayNightCycle == null ||
            _health <= 0f ||
            IsMounted ||
            _sleepWakeTimer > 0f)
        {
            return;
        }

        // Normalize the game clock to 0-24 for overnight comparisons.
        float hour = Mathf.PosMod(_dayNightCycle.GetGameHour(), 24f);
        bool shouldSleep;

        if (_sleepStartHour <= _sleepEndHour)
        {
            shouldSleep = hour >= _sleepStartHour && hour < _sleepEndHour;
        }
        else
        {
            shouldSleep = hour >= _sleepStartHour || hour < _sleepEndHour;
        }

        SetSleeping(shouldSleep);
    }


    // =========================================================
    // GENDER
    // =========================================================

    private void AssignGender()
    {
        if (ForcedGender.HasValue)
        {
            _gender = ForcedGender.Value;

            GD.Print(
                $"{LogPrefix} {_definition?.displayName ?? Name} " +
                $"spawned as forced {_gender}"
            );

            return;
        }

        if (_definition == null ||
            _definition.gender == null ||
            !_definition.gender.enabled)
        {
            _gender = MobGender.Male;
            return;
        }

        float maleChance =
            Mathf.Max(
                0f,
                _definition.gender.maleChance
            );

        float femaleChance =
            Mathf.Max(
                0f,
                _definition.gender.femaleChance
            );

        float total =
            maleChance +
            femaleChance;

        if (total <= 0f)
        {
            maleChance = 0.5f;
            femaleChance = 0.5f;
            total = 1f;
        }

        float roll =
            _rng.RandfRange(
                0f,
                total
            );

        if (roll < maleChance)
            _gender = MobGender.Male;
        else
            _gender = MobGender.Female;

        GD.Print(
            $"{LogPrefix} {_definition.displayName} spawned as {_gender}"
        );
    }


    // =========================================================
    // GET ADULT MODEL PATH
    // =========================================================

    private string GetAdultModelPath()
    {
        string defaultModel =
            "res://Assets/Models/Mobs/pig.gltf";

        if (_definition == null)
            return defaultModel;

        if (_definition.gender != null &&
            _definition.gender.enabled)
        {
            if (_gender == MobGender.Male &&
                !string.IsNullOrWhiteSpace(
                    _definition.gender.maleModel))
            {
                return _definition.gender.maleModel;
            }

            if (_gender == MobGender.Female &&
                !string.IsNullOrWhiteSpace(
                    _definition.gender.femaleModel))
            {
                return _definition.gender.femaleModel;
            }
        }

        if (!string.IsNullOrWhiteSpace(
            _definition.model))
        {
            return _definition.model;
        }

        return defaultModel;
    }


    // =========================================================
    // GET ADULT TEXTURE PATH
    // =========================================================

    private string GetAdultTexturePath()
{
    // ---------------------------------------------------------
    // SHINY
    // ---------------------------------------------------------

    if (_isShiny)
    {
        string modelPath =
            GetAdultModelPath();

        string shinyPath =
            modelPath.GetBaseDir() +
            "/shiny.png";

        if (ResourceLoader.Exists(shinyPath))
        {
            return shinyPath;
        }

        GD.PrintErr(
            $"{LogPrefix} {Name}: Shiny was rolled, " +
            $"but shiny.png was not found at {shinyPath}"
        );
    }

    // ---------------------------------------------------------
    // NORMAL GENDER TEXTURES
    // ---------------------------------------------------------

    if (_definition == null ||
        _definition.gender == null ||
        !_definition.gender.enabled)
    {
        return "";
    }

    if (_gender == MobGender.Male)
    {
        return _definition.gender.maleTexture ?? "";
    }

    return _definition.gender.femaleTexture ?? "";
}


    // =========================================================
    // GET BABY MODEL PATH
    // =========================================================

    private string GetBabyModelPath()
    {
        if (_definition != null &&
            _definition.baby != null &&
            !string.IsNullOrWhiteSpace(
                _definition.baby.model))
        {
            return _definition.baby.model;
        }

        return GetAdultModelPath();
    }


    // =========================================================
    // GET BABY TEXTURE PATH
    // =========================================================

    private string GetBabyTexturePath()
    {
        if (_definition != null &&
            _definition.baby != null &&
            !string.IsNullOrWhiteSpace(
                _definition.baby.texture))
        {
            return _definition.baby.texture;
        }

        return GetAdultTexturePath();
    }


    // =========================================================
    // LOAD TEXTURE
    // =========================================================

    private Texture2D LoadMobTexture(
        string texturePath)
    {
        if (string.IsNullOrWhiteSpace(texturePath))
            return null;

        Texture2D texture =
            GD.Load<Texture2D>(
                texturePath
            );

        if (texture == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Could not load mob texture: {texturePath}"
            );
        }

        return texture;
    }


    // =========================================================
    // APPLY TEXTURE
    // =========================================================

    private void ApplyMobTexture(
        Texture2D texture)
    {
        if (_mobModel == null ||
            texture == null)
        {
            return;
        }

        foreach (Node node in
                 _mobModel.FindChildren(
                     "*",
                     "MeshInstance3D",
                     true,
                     false
                 ))
        {
            if (node is not MeshInstance3D mesh)
                continue;

            Material existingMaterial =
                mesh.GetActiveMaterial(0);

            StandardMaterial3D material;

            if (existingMaterial is StandardMaterial3D existingStandard)
            {
                material =
                    existingStandard.Duplicate()
                        as StandardMaterial3D;
            }
            else
            {
                material =
                    new StandardMaterial3D();
            }

            if (material == null)
                continue;

            material.AlbedoTexture =
                texture;

            material.TextureFilter =
                BaseMaterial3D.TextureFilterEnum.Nearest;

            if (texture.HasAlpha())
            {
                material.Transparency =
                    BaseMaterial3D.TransparencyEnum.Alpha;

                material.ShadingMode =
                    BaseMaterial3D.ShadingModeEnum.PerPixel;

                material.CullMode =
                    BaseMaterial3D.CullModeEnum.Disabled;
            }

            mesh.MaterialOverride =
                material;
        }
    }


    private void ApplyRandomUndeadDamage()
    {
        if (_animation == null)
            return;

        if (_undeadDamageSeed == 0)
        {
            _undeadDamageSeed = SavedUndeadDamageSeedOverride ??
                _rng.RandiRange(1, int.MaxValue);
            if (_undeadDamageSeed == 0)
                _undeadDamageSeed = 1;
        }

        var damageRng = new RandomNumberGenerator
        {
            Seed = unchecked((ulong)_undeadDamageSeed)
        };
        _animation.ApplyUndeadDamage(damageRng);

        // Apply the role derived from the saved damage roll so restored mobs
        // retain the same movement speed, scale, and sight range.
        float baseSpeed = _definition?.stats != null
            ? _definition.stats.moveSpeed
            : MoveSpeed;
        MoveSpeed = baseSpeed;

        if (_animation.IsRunner)
            MoveSpeed *= 2f;
        else if (_animation.IsSlowCrawler)
            MoveSpeed *= 0.5f;

        _animation.SetMoveSpeed(MoveSpeed);
        DetectionRange = _animation.HasNoHead ? 5f : 30f;

        // Dwarves keep the normal model scale. Their missing feet mean
        // the lowest visible leg stumps become their ground contact instead.
        if (_mobModel != null && GodotObject.IsInstanceValid(_mobModel))
            _mobModel.Scale = _adultModelScale;
    }

    // =========================================================
    // BUILD MOB MODEL
    // =========================================================

    private void BuildMobModel()
    {
        string modelPath =
            GetAdultModelPath();

        string texturePath =
            GetAdultTexturePath();

        var scene =
            GD.Load<PackedScene>(
                modelPath
            );

        if (scene == null)
        {
            GD.PrintErr(
                $"{LogPrefix} Could not load mob model: {modelPath}"
            );

            return;
        }

        _mobModel =
            scene.Instantiate<Node3D>();

        // Bulba's source model faces the opposite local forward axis.
        // Correct the model root once so both its walk and turn poses face
        // the direction selected by the shared mob navigation.
        if (string.Equals(_definition?.id, "bulba", StringComparison.OrdinalIgnoreCase))
            _mobModel.RotateY(Mathf.Pi);

        AddChild(
            _mobModel
        );

        Node3D skeletonLayer =
            _mobModel.FindChild("bones", true, false) as Node3D;

        if (skeletonLayer != null)
        {
            skeletonLayer.Visible =
                _definition?.showSkeleton ?? false;
        }

        _mobModel.Scale =
    Vector3.One *
    _mobScaleMultiplier;

        _adultModelScale =
            _mobModel.Scale;

        _animation =
            new MobAnimation();

        _animation.Setup(
            _mobModel,
            MoveSpeed
        );

        if (_definition?.randomUndeadDamage == true)
        {
            ApplyRandomUndeadDamage();

            if (_animation.IsCrawler)
            {
                // Apply the crawler pose, then align its visible body to ground.
                _animation.Update(0f, Vector3.Zero);
                AlignCrawlerModelToGround();
            }
            else if (_animation.IsDwarf)
            {
                // Keep full-size proportions, but lower the model until the
                // remaining leg stumps rest on the ground.
                AlignCrawlerModelToGround();
            }

            if (_animation.IsDwarf || _animation.IsRunner || _animation.IsSlowCrawler)
            {
                string variant = _animation.IsDwarf ? "Dwarf walker" :
                    _animation.IsRunner ? "Runner" : "Slow crawler";
                GD.Print($"{LogPrefix} {Name}: {variant} variant. MoveSpeed={MoveSpeed:0.##}");
            }
        }

        if (!string.IsNullOrWhiteSpace(
            texturePath))
        {
            Texture2D texture =
                LoadMobTexture(
                    texturePath
                );

            ApplyMobTexture(
                texture
            );
        }

        GD.Print(
            $"{LogPrefix} {Name}: Loaded adult model {modelPath}"
        );

        if (!string.IsNullOrWhiteSpace(
            texturePath))
        {
            GD.Print(
                $"{LogPrefix} {Name}: Applied texture {texturePath}"
            );
        }
    }


    // =========================================================
    // ALIGN CRAWLER MODEL TO GROUND
    // =========================================================

    private void AlignCrawlerModelToGround()
    {
        if (_mobModel == null || !GodotObject.IsInstanceValid(_mobModel))
            return;

        float lowestY = float.MaxValue;
        Transform3D mobInverse = GlobalTransform.AffineInverse();

        foreach (Node node in _mobModel.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh ||
                mesh.Mesh == null ||
                !mesh.IsVisibleInTree())
            {
                continue;
            }

            Aabb bounds = mesh.Mesh.GetAabb();
            Vector3 min = bounds.Position;
            Vector3 max = bounds.Position + bounds.Size;

            Vector3[] corners =
            {
                new Vector3(min.X, min.Y, min.Z),
                new Vector3(max.X, min.Y, min.Z),
                new Vector3(min.X, max.Y, min.Z),
                new Vector3(max.X, max.Y, min.Z),
                new Vector3(min.X, min.Y, max.Z),
                new Vector3(max.X, min.Y, max.Z),
                new Vector3(min.X, max.Y, max.Z),
                new Vector3(max.X, max.Y, max.Z)
            };

            foreach (Vector3 corner in corners)
            {
                Vector3 point = mobInverse * (mesh.GlobalTransform * corner);
                lowestY = Mathf.Min(lowestY, point.Y);
            }
        }

        if (lowestY == float.MaxValue)
            return;

        // The mob root marks the ground contact height.
        _mobModel.Position -= new Vector3(0f, lowestY, 0f);
    }


    // =========================================================
    // REPLACE MOB MODEL
    // =========================================================

    private bool ReplaceMobModel(
        string modelPath,
        string texturePath,
        bool customBabyModel)
    {
        if (string.IsNullOrWhiteSpace(
            modelPath))
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Model path is empty."
            );

            return false;
        }

        var scene =
            GD.Load<PackedScene>(
                modelPath
            );

        if (scene == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Could not load model: {modelPath}"
            );

            return false;
        }

        RemoveModelCollision();

        if (_mobModel != null &&
            IsInstanceValid(_mobModel))
        {
            _mobModel.QueueFree();
        }

        _mobModel = null;

        _animation = null;

        _mobModel =
            scene.Instantiate<Node3D>();

        AddChild(
            _mobModel
        );

        Node3D skeletonLayer =
            _mobModel.FindChild("bones", true, false) as Node3D;

        if (skeletonLayer != null)
        {
            skeletonLayer.Visible =
                _definition?.showSkeleton ?? false;
        }

        _mobModel.Scale =
    Vector3.One *
    _mobScaleMultiplier;

        _usingCustomBabyModel =
            customBabyModel;

        _animation =
            new MobAnimation();

        _animation.Setup(
            _mobModel,
            MoveSpeed
        );

        if (_definition?.randomUndeadDamage == true)
        {
            ApplyRandomUndeadDamage();
        }

        if (!string.IsNullOrWhiteSpace(
            texturePath))
        {
            Texture2D texture =
                LoadMobTexture(
                    texturePath
                );

            ApplyMobTexture(
                texture
            );
        }

        CreateCollision();
        UpdateHealthBarPosition();

        GD.Print(
            $"{LogPrefix} {Name}: Switched model to {modelPath}"
        );

        return true;
    }


    // =========================================================
    // HEALTH BAR
    // =========================================================

    private void BuildHealthBar()
    {
        var bg =
            new MeshInstance3D();

        bg.Mesh =
            new QuadMesh
            {
                Size =
                    new Vector2(
                        HealthBarWidth,
                        HealthBarHeight
                    )
            };

        bg.Position =
            new Vector3(
                0,
                HealthBarYOffset,
                0
            );

        var bgMat =
            new StandardMaterial3D
            {
                AlbedoColor =
                    new Color(
                        0.1f,
                        0.1f,
                        0.1f,
                        0.85f
                    ),

                ShadingMode =
                    BaseMaterial3D.ShadingModeEnum.Unshaded,

                BillboardMode =
                    BaseMaterial3D.BillboardModeEnum.Enabled,

                Transparency =
                    BaseMaterial3D.TransparencyEnum.Alpha
            };

        bg.MaterialOverride =
            bgMat;

        bg.Visible = false;

        AddChild(bg);

        _healthBarBackground =
            bg;

        _healthBarFill =
            new MeshInstance3D();

        _healthBarFill.Mesh =
            new QuadMesh
            {
                Size =
                    new Vector2(
                        HealthBarWidth,
                        HealthBarHeight
                    )
            };

        _healthBarFill.Position =
            new Vector3(
                0,
                HealthBarYOffset,
                0.01f
            );

        var fillMat =
            new StandardMaterial3D
            {
                AlbedoColor =
                    new Color(
                        0.2f,
                        0.85f,
                        0.2f
                    ),

                ShadingMode =
                    BaseMaterial3D.ShadingModeEnum.Unshaded,

                BillboardMode =
                    BaseMaterial3D.BillboardModeEnum.Enabled
            };

        _healthBarFill.MaterialOverride =
            fillMat;

        _healthBarFill.Visible = false;

        AddChild(_healthBarFill);
    }


    private void UpdateHealthBarPosition()
    {
        float y = _collisionBuilt
            ? _adultCollisionPosition.Y +
              _adultCollisionSize.Y * 0.5f +
              0.35f
            : HealthBarYOffset;

        if (_healthBarBackground != null)
            _healthBarBackground.Position = new Vector3(0f, y, 0f);

        if (_healthBarFill != null)
            _healthBarFill.Position = new Vector3(0f, y, 0.01f);
    }

    private void UpdateHealthBar()
    {
        if (_healthBarBackground == null ||
            _healthBarFill == null)
        {
            return;
        }

        bool shouldShow =
            ShowHealthBars &&
            _health < MaxHealth &&
            _health > 0f;

        _healthBarBackground.Visible =
            shouldShow;

        _healthBarFill.Visible =
            shouldShow;

        if (!shouldShow)
            return;

        float frac =
            Mathf.Clamp(
                _health / MaxHealth,
                0f,
                1f
            );

        var mesh =
            _healthBarFill.Mesh as QuadMesh;

        if (mesh == null)
            return;

        mesh.Size =
            new Vector2(
                HealthBarWidth * frac,
                HealthBarHeight
            );

        _healthBarFill.Position =
            new Vector3(
                -(HealthBarWidth *
                  (1f - frac)) / 2f,

                HealthBarYOffset,

                0.01f
            );
    }


    // =========================================================
    // PHYSICS PROCESS
    // =========================================================

    // Distance and crowd LOD is handled by the shared MobLodScheduler.
    // SetProcess(false) avoids one per-frame callback for every entity.

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        float physicsInterval = GetMobPhysicsInterval();

        if (physicsInterval > 0f)
        {
            _physicsAccumulatedDelta += dt;

            // Give every mob a different phase so a wave of spawned mobs
            // does not all perform collision work on the same physics frame.
            if (!_crowdPhysicsPhaseInitialized)
            {
                _physicsLodTimer = _rng.RandfRange(0f, physicsInterval);
                _crowdPhysicsPhaseInitialized = true;
            }
            else
            {
                _physicsLodTimer -= dt;
            }

            if (_physicsLodTimer > 0f)
                return;

            dt = _physicsAccumulatedDelta;
            _physicsAccumulatedDelta = 0f;
            _physicsLodTimer = physicsInterval;
        }
        else
        {
            _physicsAccumulatedDelta = 0f;
            _physicsLodTimer = 0f;
            _crowdPhysicsPhaseInitialized = false;
        }

        // A larger crowd still moves at the correct average speed: the
        // helper scales velocity for the elapsed interval before sliding.
        _aiThinkTimer -= dt;
        _aiAccumulatedDelta += dt;
        bool runAiThink = _aiThinkTimer <= 0f;
        float aiDt = _aiAccumulatedDelta;
        if (runAiThink)
        {
            _aiThinkTimer = GetMobAiThinkInterval();
            _aiAccumulatedDelta = 0f;
        }

        _visualUpdateTimer -= dt;
        _visualAccumulatedDelta += dt;
        bool updateVisuals = _visualUpdateTimer <= 0f;
        float visualDt = _visualAccumulatedDelta;
        if (updateVisuals)
        {
            _visualUpdateTimer = GetMobVisualUpdateInterval();
            _visualAccumulatedDelta = 0f;
        }

        UpdateMobFallAndVoidDamage(dt);
        UpdateFireDamage(dt);
        UpdateWebContact(dt);
        UpdatePerkWebSlow(dt);

        bool bombFusing = UpdateBombBehavior(dt);

        if (UpdateDayDespawn(dt))
            return;

        // Only mobs whose original definition is hostile despawn in daylight.
        // Beefalo can become angry, but remain in the world.
        if (!_isDayDespawning &&
            IsNaturallyHostile() &&
            IsDaytime())
        {
            BeginDayDespawn();
            UpdateDayDespawn(dt);
            return;
        }

        UpdateBeefaloAnger(dt);

        if (_sleepWakeTimer > 0f)
            _sleepWakeTimer = Mathf.Max(0f, _sleepWakeTimer - dt);

        UpdateSleepSchedule();

            if (_stepTimer > 0f)
{
    _stepTimer -= dt;

    float progress =
        1f -
        Mathf.Clamp(
            _stepTimer / StepDuration,
            0f,
            1f
        );

    progress =
        progress * progress *
        (3f - 2f * progress);

    Vector3 pos =
        GlobalPosition;

    pos.Y =
        Mathf.Lerp(
            _stepStartY,
            _stepTargetY,
            progress
        );

    GlobalPosition =
        pos;
}

        if (_stepCooldownTimer > 0f)
        {
            _stepCooldownTimer -= dt;
        }

        if (_breedCooldownTimer > 0f)
        {
            _breedCooldownTimer -= dt;
        }

        // Partner searches scan the nearby mob population. Run them at the
        // staggered AI cadence instead of once per physics frame.
        if (runAiThink &&
            _breedingReady &&
            !_isBreeding &&
            !_isBaby &&
            _breedCooldownTimer <= 0f)
        {
            TryFindBreedingPartner();
        }

        if (_isBaby)
        {
            _babyGrowthTimer -= dt;

            if (_babyGrowthTimer <= 0f)
            {
                GrowUp();
            }
        }

        if (_player == null ||
            !IsInstanceValid(_player))
        {
            var found =
                GetTree()
                    .Root
                    .FindChild(
                        "player",
                        true,
                        false
                    );

            _player =
                found as Node3D;
        }

        UpdateHitFeedback(dt);

        if (_player is Player stompPlayer &&
            IsInstanceValid(stompPlayer) &&
            TryGetStompedByPlayer(stompPlayer))
        {
            return;
        }

        Vector3 velocity =
            Velocity;

        // -----------------------------------------------------
        // GRAVITY
        // -----------------------------------------------------

        if (!IsOnFloor())
        {
            velocity.Y -=
                Gravity * dt;
        }
        else
        {
            velocity.Y = 0f;

            if (_mountedJumpRequested)
            {
                velocity.Y =
                    _mountedJumpVelocity *
                    MountJumpMultiplier;

                _mountedJumpRequested = false;
            }
        }

        // -----------------------------------------------------
        // INITIAL LANDING
        // -----------------------------------------------------

        if (!_hasLanded)
        {
            if (IsOnFloor())
            {
                _hasLanded = true;

                _homePosition =
                    GlobalPosition;

                _stuckCheckLastPosition =
                    GlobalPosition;

                _state =
                    State.Idle;

                _hasMovementTarget =
                    false;

                _idleTimer =
                    _rng.RandfRange(
                        MinIdleTime,
                        MaxIdleTime
                    );
            }

            ApplyLiquidFlow(ref velocity, dt);
            Velocity = velocity;

            MoveAndSlideForElapsedDelta(dt);

            return;
        }

        // -----------------------------------------------------
        // KNOCKBACK
        // -----------------------------------------------------

        if (_knockbackTimer > 0f)
        {
            velocity.X =
                _knockbackVelocity.X;

            velocity.Y =
                _knockbackVelocity.Y;

            velocity.Z =
                _knockbackVelocity.Z;

            ApplyLiquidFlow(ref velocity, dt);
            Velocity = velocity;

            MoveAndSlideForElapsedDelta(dt);

            return;
        }

        // -----------------------------------------------------
        // SLEEPING
        // -----------------------------------------------------

        if (_isSleeping)
        {
            velocity.X = 0f;
            velocity.Z = 0f;

            if (updateVisuals)
            {
                if (_animation != null)
                {
                    Node3D lookTarget =
                        _hostileTarget != null && IsInstanceValid(_hostileTarget)
                            ? _hostileTarget
                            : _player;

                    _animation.SetLookTarget(lookTarget);
                    _animation.Update(
                        visualDt,
                        velocity
                    );
                }

                UpdateHealthBar();
            }

            ApplyLiquidFlow(ref velocity, dt);
            Velocity = velocity;

            MoveAndSlideForElapsedDelta(dt);

            return;
        }

        // -----------------------------------------------------
        // MOUNTED
        // -----------------------------------------------------

        if (IsMounted)
        {
            float mountSpeed =
                GetMountSpeed(
                    _mountedSprinting
                );
            if (_cachedWebContact)
                mountSpeed *= 0.5f;

            if (_mountedMoveDirection.LengthSquared() >
                0.0001f)
            {
                Vector3 moveDirection =
                    _mountedMoveDirection.Normalized();

                velocity.X =
                    moveDirection.X *
                    mountSpeed;

                velocity.Z =
                    moveDirection.Z *
                    mountSpeed;

                FaceDirection(
                    moveDirection,
                    dt
                );
            }
            else
            {
                velocity.X =
                    Mathf.MoveToward(
                        velocity.X,
                        0f,
                        mountSpeed * 10f * dt
                    );

                velocity.Z =
                    Mathf.MoveToward(
                        velocity.Z,
                        0f,
                        mountSpeed * 10f * dt
                    );
            }
        }
        else
        {
            // -------------------------------------------------
            // AI
            // -------------------------------------------------

            if (runAiThink && !bombFusing)
            {
                UpdateState(aiDt);

                RunState(aiDt);

                ApplySimpleAIMovement(
                    aiDt,
                    ref velocity
                );
            }
            else if (bombFusing)
            {
                // Keep normal gravity and MoveAndSlide active during the fuse,
                // but stop steering so the creature holds its ground.
                velocity.X = 0f;
                velocity.Z = 0f;
            }
        }

        // -----------------------------------------------------
        // VISUALS
        // -----------------------------------------------------

        if (updateVisuals)
        {
            if (_animation != null)
            {
                Node3D lookTarget =
                    _hostileTarget != null && IsInstanceValid(_hostileTarget)
                        ? _hostileTarget
                        : _player;

                _animation.SetLookTarget(lookTarget);
                _animation.Update(
                    visualDt,
                    velocity
                );
            }

            UpdateHealthBar();
        }

        ApplyLiquidFlow(ref velocity, dt);
            Velocity = velocity;

        MoveAndSlideForElapsedDelta(dt);
    }


    // CharacterBody3D.MoveAndSlide integrates using one engine physics
    // tick. When a crowd update is intentionally skipped, scale velocity for
    // the accumulated elapsed time, then restore units-per-second afterwards.
    private void MoveAndSlideForElapsedDelta(float elapsedDelta)
    {
        float physicsDelta = Mathf.Max((float)GetPhysicsProcessDeltaTime(), 0.0001f);
        float scale = Mathf.Max(1f, elapsedDelta / physicsDelta);

        if (scale > 1.001f)
            Velocity *= scale;

        MoveAndSlide();

        if (scale > 1.001f)
            Velocity /= scale;
    }

    private void UpdateWebContact(float dt)
    {
        _webContactCheckTimer -= dt;
        if (_webContactCheckTimer > 0f)
            return;

        _cachedWebContact = IsMobTouchingWeb();
        _webContactCheckTimer = 0.15f;
    }

    private bool IsMobTouchingWeb()
    {
        ChunkManager world = ChunkManager.Instance;
        if (world == null)
            return false;

        float height = _collisionBuilt ? Mathf.Max(1f, _adultCollisionSize.Y) : 1.8f;
        float feetOffset = _collisionBuilt
            ? _adultCollisionPosition.Y - _adultCollisionSize.Y * 0.5f
            : 0f;
        float halfWidth = _collisionBuilt
            ? Mathf.Clamp(Mathf.Max(_adultCollisionSize.X, _adultCollisionSize.Z) * 0.4f, 0.2f, 0.45f)
            : 0.3f;

        int minX = Mathf.FloorToInt(GlobalPosition.X - halfWidth);
        int maxX = Mathf.FloorToInt(GlobalPosition.X + halfWidth);
        int minZ = Mathf.FloorToInt(GlobalPosition.Z - halfWidth);
        int maxZ = Mathf.FloorToInt(GlobalPosition.Z + halfWidth);
        int minY = Mathf.FloorToInt(GlobalPosition.Y + feetOffset);
        int maxY = Mathf.FloorToInt(GlobalPosition.Y + feetOffset + height - 0.05f);

        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        for (int z = minZ; z <= maxZ; z++)
        {
            if (world.GetBlockAtWorld(new Vector3I(x, y, z)).BlockId == "web")
                return true;
        }

        return false;
    }

    private void UpdateFireDamage(float dt)
    {
        _fireContactCheckTimer -= dt;
        if (_fireContactCheckTimer <= 0f)
        {
            _cachedFireContact = IsMobTouchingFire();
            _fireContactCheckTimer = 0.15f;
        }

        if (_cachedFireContact)
        {
            _burningTimer = 2f;
            _fireDamageTimer += dt;
            while (_fireDamageTimer >= 0.5f)
            {
                _fireDamageTimer -= 0.5f;
                TakeDamage(2f);
                if (_health > 0f)
                    ApplyKnockback(Vector3.Up, 3f);
            }
        }
        else
        {
            _fireDamageTimer = 0f;
            _burningTimer = Mathf.Max(0f, _burningTimer - dt);
        }

        if (_burningEffect != null && IsInstanceValid(_burningEffect))
            _burningEffect.SetBurning(_burningTimer > 0f);
    }

    private bool IsMobTouchingFire()
    {
        ChunkManager world = ChunkManager.Instance;
        if (world == null)
            return false;

        float height = _collisionBuilt ? Mathf.Max(1f, _adultCollisionSize.Y) : 1.8f;
        float feetOffset = _collisionBuilt
            ? _adultCollisionPosition.Y - _adultCollisionSize.Y * 0.5f
            : 0f;
        float halfWidth = _collisionBuilt
            ? Mathf.Clamp(Mathf.Max(_adultCollisionSize.X, _adultCollisionSize.Z) * 0.4f, 0.2f, 0.45f)
            : 0.3f;

        int centerX = Mathf.FloorToInt(GlobalPosition.X);
        int centerZ = Mathf.FloorToInt(GlobalPosition.Z);
        int minX = Mathf.FloorToInt(GlobalPosition.X - halfWidth);
        int maxX = Mathf.FloorToInt(GlobalPosition.X + halfWidth);
        int minZ = Mathf.FloorToInt(GlobalPosition.Z - halfWidth);
        int maxZ = Mathf.FloorToInt(GlobalPosition.Z + halfWidth);
        int bottomY = Mathf.FloorToInt(GlobalPosition.Y + feetOffset - 0.05f);
        int middleY = Mathf.FloorToInt(GlobalPosition.Y + feetOffset + Mathf.Min(0.55f, height * 0.45f));
        int upperY = Mathf.FloorToInt(GlobalPosition.Y + Mathf.Max(
            feetOffset + 0.8f, feetOffset + height - 0.1f));

        // The center column catches ground contact and body overlap. The
        // four footprint corners catch a flame at the edge of a wide mob.
        if (IsFireBlockAt(world, centerX, bottomY, centerZ) ||
            IsFireBlockAt(world, centerX, middleY, centerZ) ||
            IsFireBlockAt(world, centerX, upperY, centerZ))
            return true;

        if (IsFireBlockAt(world, minX, bottomY, minZ) ||
            IsFireBlockAt(world, minX, bottomY, maxZ) ||
            IsFireBlockAt(world, maxX, bottomY, minZ) ||
            IsFireBlockAt(world, maxX, bottomY, maxZ) ||
            IsFireBlockAt(world, minX, middleY, minZ) ||
            IsFireBlockAt(world, minX, middleY, maxZ) ||
            IsFireBlockAt(world, maxX, middleY, minZ) ||
            IsFireBlockAt(world, maxX, middleY, maxZ))
            return true;

        return false;
    }

    private static bool IsFireBlockAt(ChunkManager world, int x, int y, int z)
    {
        BlockState block = world.GetBlockAtWorld(new Vector3I(x, y, z));
        return block.BlockId == "fire" ||
               (CampfireUtils.IsKindling(block) && CampfireUtils.IsLit(block));
    }


    private void UpdateMobFallAndVoidDamage(float dt)
    {
        if (IsMounted)
        {
            _fallDamageTracking = false;
            return;
        }

        // Bedrock is generated from Y=0 upward; below Y=0 is the void.
        if (GlobalPosition.Y < 0f)
            TakeDamage(VoidDamagePerSecond * dt);

        if (!IsOnFloor())
        {
            if (!_fallDamageTracking)
            {
                _fallDamageTracking = true;
                _fallStartY = GlobalPosition.Y;
            }
            else
            {
                _fallStartY = Mathf.Max(_fallStartY, GlobalPosition.Y);
            }
            return;
        }

        if (_fallDamageTracking)
        {
            float distanceFallen = Mathf.Max(0f, _fallStartY - GlobalPosition.Y);
            int damage = Mathf.Max(0, Mathf.CeilToInt(distanceFallen - FallSafeDistance));
            if (damage > 0)
                TakeDamage(damage);
        }

        _fallDamageTracking = false;
    }


    private void ApplyLiquidFlow(ref Vector3 velocity, float dt)
    {
        _liquidFlowRefreshTimer -= dt;
        if (_liquidFlowRefreshTimer <= 0f)
        {
            if (_liquidWorld == null || !GodotObject.IsInstanceValid(_liquidWorld))
            {
                _liquidWorld = GetTree().Root.FindChild(
                    "ChunkManager", true, false) as ChunkManager;
            }

            if (_liquidWorld == null)
            {
                _cachedLiquidFlow = Vector3.Zero;
                _liquidFlowRefreshTimer = 0.1f;
                return;
            }

            Vector3I liquidPos = new Vector3I(
                Mathf.FloorToInt(GlobalPosition.X),
                Mathf.FloorToInt(GlobalPosition.Y + 0.5f),
                Mathf.FloorToInt(GlobalPosition.Z));

            _cachedLiquidFlow = _liquidWorld.GetLiquidFlowVectorAtWorld(liquidPos);
            _liquidFlowRefreshTimer = 0.1f;
        }

        if (_cachedLiquidFlow.LengthSquared() > 0.001f)
            velocity += _cachedLiquidFlow * (1.25f * Mathf.Max(dt * 60f, 1f));
    }


    // =========================================================
    // SIMPLE AI MOVEMENT
    // =========================================================
    //
    // This intentionally ignores Y.
    //
    // The AI only decides:
    //
    // "I want to move in this X/Z direction."
    //
    // Physics decides whether that movement is possible.
    //
    // A one-block obstacle is handled by TryStepUp().
    //
    // A taller obstacle is treated as a wall and the AI
    // chooses another direction.
    //
    // Falling is allowed.
    //
    // =========================================================

    private void ApplySimpleAIMovement(
        float dt,
        ref Vector3 velocity)
    {
        float movementSpeed = (_cachedWebContact ? MoveSpeed * 0.5f : MoveSpeed) *
            GetPerkWebMovementMultiplier();
        _navigationRetryTimer = Mathf.Max(0f, _navigationRetryTimer - dt);

        if (_isSleeping)
        {
            velocity.X = 0f;
            velocity.Z = 0f;
            return;
        }

        if (!_hasMovementTarget)
        {
            _navigationPath = null;
            _navigationPathIndex = 0;
            velocity.X = Mathf.MoveToward(velocity.X, 0f, movementSpeed * 6f * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, 0f, movementSpeed * 6f * dt);
            return;
        }

        Vector3 steeringTarget = GetNavigationSteeringTarget();
        Vector3 toTarget = steeringTarget - GlobalPosition;
        toTarget.Y = 0f;
        float distance = toTarget.Length();

        // The active navigation target has been reached.
        if (distance < 0.35f)
        {
            _hasMovementTarget = false;
            _navigationPath = null;
            _navigationPathIndex = 0;
            velocity.X = 0f;
            velocity.Z = 0f;

            if (_state == State.Wander || _state == State.Flee)
                EnterIdle();
            return;
        }

        Vector3 direction = toTarget.Normalized();

        if (IsMovementBlocked(direction, out bool bambooAhead))
        {
            // Barricades have physical collision. Only scan voxel cells for a
            // barricade after the physics probe confirms an actual obstacle;
            // open-ground chasers should not pay for a full barricade scan.
            if (!bambooAhead &&
                TryAttackBarricadeAhead(direction, dt, ref velocity))
                return;

            // A physical player target should be held at attack reach, not
            // treated as a wall that the mob tries to circle around.
            if (!bambooAhead &&
                _state == State.Chase &&
                _hostileTarget != null &&
                IsInstanceValid(_hostileTarget) &&
                GetFlatDistance(GlobalPosition, _hostileTarget.GlobalPosition) <= AttackRange + 0.35f)
            {
                velocity.X = 0f;
                velocity.Z = 0f;
                FaceDirection(direction, dt);
                return;
            }

            // Preserve the established one-block step-up behavior.
            if (!bambooAhead && TryStepUp(direction))
            {
                velocity.X = direction.X * movementSpeed;
                velocity.Z = direction.Z * movementSpeed;
                FaceDirection(direction, dt);
                return;
            }

            // Tall walls and bamboo use voxel A* and stable waypoint steering.
            if (_navigationPath == null && _navigationRetryTimer <= 0f)
                TryBuildNavigationPath();

            steeringTarget = GetNavigationSteeringTarget();
            Vector3 toWaypoint = steeringTarget - GlobalPosition;
            toWaypoint.Y = 0f;

            if (_navigationPath != null && toWaypoint.LengthSquared() > 0.0001f)
            {
                Vector3 routeDirection = toWaypoint.Normalized();
                if (!IsMovementBlocked(routeDirection))
                {
                    velocity.X = routeDirection.X * movementSpeed;
                    velocity.Z = routeDirection.Z * movementSpeed;
                    FaceDirection(routeDirection, dt);
                    CheckIfStuck(dt, ref velocity);
                    return;
                }

                // The cached route became obstructed (e.g. a block was placed).
                // Drop it and wait for the bounded retry timer.
                _navigationPath = null;
                _navigationPathIndex = 0;
                _navigationRetryTimer = 0.9f;
            }

            // No route currently exists. Stop instead of oscillating into the
            // wall; CheckIfStuck requests a fresh route or ends wandering.
            velocity.X = Mathf.MoveToward(velocity.X, 0f, movementSpeed * 8f * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, 0f, movementSpeed * 8f * dt);
            CheckIfStuck(dt, ref velocity);
            return;
        }

        velocity.X = direction.X * movementSpeed;
        velocity.Z = direction.Z * movementSpeed;
        FaceDirection(direction, dt);
        CheckIfStuck(dt, ref velocity);
    }

    private Vector3 GetNavigationSteeringTarget()
    {
        if (_navigationPath != null)
        {
            while (_navigationPathIndex < _navigationPath.Count)
            {
                Vector3 waypoint = _navigationPath[_navigationPathIndex];
                Vector3 offset = waypoint - GlobalPosition;
                offset.Y = 0f;

                if (offset.Length() < 0.42f &&
                    Mathf.Abs(waypoint.Y - GlobalPosition.Y) < 0.85f)
                {
                    _navigationPathIndex++;
                    continue;
                }

                return waypoint;
            }

            _navigationPath = null;
            _navigationPathIndex = 0;
        }

        return _movementTarget;
    }

    private bool TryBuildNavigationPath()
    {
        if (!_hasMovementTarget || _navigationRetryTimer > 0f)
            return false;

        // A* runs only after an obstruction and is rate-limited, not once per
        // physics frame. Actual collision dimensions are used for clearance.
        _navigationRetryTimer = 0.9f;

        float width = _collisionBuilt
            ? Mathf.Max(0.25f, _adultCollisionSize.X)
            : 0.7f;
        float depth = _collisionBuilt
            ? Mathf.Max(0.25f, _adultCollisionSize.Z)
            : 0.7f;
        float height = _collisionBuilt
            ? Mathf.Max(0.5f, _adultCollisionSize.Y)
            : 1.8f;

        List<Vector3> route = VoxelPathfinder.FindPath(
            GlobalPosition,
            _movementTarget,
            24,
            width,
            depth,
            height);

        if (route == null || route.Count < 2)
            return false;

        _navigationPath = route;
        _navigationPathIndex = 1; // Index 0 is the pathfinder's start position.
        // FindPath can adjust an invalid goal to the nearest standable voxel.
        _movementTarget = route[route.Count - 1];
        return true;
    }


    // =========================================================
    // MOVEMENT BLOCK CHECK
    // =========================================================
    //
    // Uses the actual CharacterBody collision.
    //
    // This means the same code automatically works for:
    //
    // Pig
    // Beefalo
    // Baby mobs
    // Future mobs of different sizes
    //
    // =========================================================

    private bool IsMovementBlocked(Vector3 direction)
    {
        return IsMovementBlocked(direction, out _);
    }

    private bool IsMovementBlocked(Vector3 direction, out bool bambooBlocked)
    {
        bambooBlocked = false;
        if (direction.LengthSquared() < 0.0001f)
            return false;

        direction.Y = 0f;
        direction = direction.Normalized();

        float checkDistance = Mathf.Max(StepCheckDistance, 0.15f);
        Vector3 motion = direction * checkDistance;

        // Most movement is unobstructed. Test the actual collision first and
        // only scan voxel data for bamboo when a physical obstacle is found.
        // This avoids a multi-sample world lookup for every mob on every tick.
        bool physicalBlocked = TestMove(GlobalTransform, motion);
        if (!physicalBlocked)
            return false;

        float bambooLookAhead = Mathf.Max(checkDistance + 0.5f, 1.25f);
        bambooBlocked = IsBambooVoxelBlocking(direction, bambooLookAhead);
        return true;
    }


    private bool TryAttackBarricadeAhead(
        Vector3 direction,
        float delta,
        ref Vector3 velocity)
    {
        if (string.IsNullOrWhiteSpace(DefinitionPath) ||
            !DefinitionPath.Contains(
                "undead",
                System.StringComparison.OrdinalIgnoreCase))
            return false;

        ChunkManager world = ChunkManager.Instance;
        if (world == null)
            return false;

        direction.Y = 0f;
        if (direction.LengthSquared() < 0.0001f)
            return false;
        direction = direction.Normalized();

        Vector3 lateral = new(-direction.Z, 0f, direction.X);
        Vector3 collisionSize = _adultCollisionSize;
        Vector3 collisionPosition = _adultCollisionPosition;

        if (_modelCollision?.Shape is BoxShape3D collisionBox)
        {
            collisionSize = collisionBox.Size;
            collisionPosition = _modelCollision.Position;
        }

        float feetY = GlobalPosition.Y +
            (_collisionBuilt
                ? collisionPosition.Y - collisionSize.Y * 0.5f
                : 0.05f);
        int baseY = Mathf.FloorToInt(feetY + 0.05f);
        // Probe the mob's forward footprint and both cells of the tall panel.
        // This method only runs after a physical movement obstruction is found,
        // so a small fixed sample grid is enough and avoids per-check collections.
        for (int forwardIndex = 0; forwardIndex <= 5; forwardIndex++)
        {
            float forward = 0.30f + forwardIndex * 0.19f;
            for (int sideIndex = -1; sideIndex <= 1; sideIndex++)
            {
                float side = sideIndex * 0.22f;
                Vector3 sample = GlobalPosition +
                    direction * forward +
                    lateral * side;

                int x = Mathf.FloorToInt(sample.X);
                int z = Mathf.FloorToInt(sample.Z);

                for (int yOffset = 0; yOffset <= 1; yOffset++)
                {
                    Vector3I cell = new(x, baseY + yOffset, z);

                    BlockState block = world.GetBlockAtWorld(cell);
                    if (!BarricadeUtils.IsBarricade(block))
                        continue;

                    Vector3I bottom = BarricadeUtils.GetBottomPosition(cell, block);
                    BlockState lower = world.GetBlockAtWorld(bottom);
                    BlockState upper = world.GetBlockAtWorld(bottom + Vector3I.Up);
                    if (!BarricadeUtils.IsBarricade(lower) ||
                        !BarricadeUtils.IsBarricade(upper))
                        continue;

                    int remainingPlanks = BarricadeUtils.GetPlankCount(lower);
                    if (remainingPlanks <= 0)
                    {
                        // The empty frame is visual-only; never keep an
                        // undead stopped at it after the fifth plank is gone.
                        _barricadeAttackTimer = 0f;
                        _lastBarricadeAttackPosition = new Vector3I(int.MinValue, 0, 0);
                        continue;
                    }

                    if (_lastBarricadeAttackPosition != bottom)
                    {
                        _lastBarricadeAttackPosition = bottom;
                        _barricadeAttackTimer = 0f;
                    }

                    _barricadeAttackTimer += delta;
                    if (_barricadeAttackTimer >= 1.0f)
                    {
                        _barricadeAttackTimer = 0f;
                        lower = BarricadeUtils.SetPlankCount(lower, remainingPlanks - 1);
                        upper = BarricadeUtils.SetPlankCount(upper, remainingPlanks - 1);
                        world.SetBlockAtWorld(bottom, lower);
                        world.SetBlockAtWorld(bottom + Vector3I.Up, upper);

                        GD.Print(
                            $"[Undead] {Name} pulled a plank from barricade at {bottom}. " +
                            $"Remaining planks: {remainingPlanks - 1}/{BarricadeUtils.MaxPlanks}.");
                    }

                    velocity.X = 0f;
                    velocity.Z = 0f;
                    FaceDirection(direction, Mathf.Max(delta, 0.001f));
                    return true;
                }
            }
        }

        return false;
    }

    // =========================================================
    // BAMBOO VOXEL NAVIGATION
    // =========================================================
    // Bamboo models are intentionally narrow. For mob steering only,
    // treat the whole grid cell as occupied so mobs choose a route around
    // the stalk rather than walking into its thin physical collision.
    // No block model, dimensions, collision shape, or registry data changes.
    // =========================================================

    private bool IsBambooVoxelBlocking(Vector3 direction, float distance)
    {
        ChunkManager world = ChunkManager.Instance;
        if (world == null)
            return false;

        direction.Y = 0f;
        if (direction.LengthSquared() < 0.0001f)
            return false;

        direction = direction.Normalized();

        Vector3 collisionSize = _adultCollisionSize;
        Vector3 collisionPosition = _adultCollisionPosition;

        // Use the live dimensions so baby mobs are checked at their scaled size.
        if (_modelCollision?.Shape is BoxShape3D collisionBox)
        {
            collisionSize = collisionBox.Size;
            collisionPosition = _modelCollision.Position;
        }

        float halfX = _collisionBuilt ? collisionSize.X * 0.5f + 0.04f : 0.24f;
        float halfZ = _collisionBuilt ? collisionSize.Z * 0.5f + 0.04f : 0.24f;
        float feetY = GlobalPosition.Y +
            (_collisionBuilt ? collisionPosition.Y - collisionSize.Y * 0.5f : 0.05f);
        float topY = GlobalPosition.Y +
            (_collisionBuilt ? collisionPosition.Y + collisionSize.Y * 0.5f : 1.5f);

        int minY = Mathf.FloorToInt(feetY + 0.02f);
        int maxY = Mathf.FloorToInt(Mathf.Max(feetY + 0.02f, topY - 0.02f));

        Vector3 bodyBase = GlobalPosition +
            new Vector3(collisionPosition.X, 0f, collisionPosition.Z);

        static bool IsBambooId(string id)
        {
            return id == "bamboo_shoot" ||
                   id == "bamboo" ||
                   id == "big_bamboo" ||
                   id == "bamboo_stick";
        }

        // Mobs can already be overlapping a bamboo voxel when this check
        // begins (for example, when bamboo grows beside or through them).
        // Remember those occupied cells so they can step OUT of them. Without
        // this escape allowance every possible direction can look blocked.
        HashSet<Vector3I> alreadyOverlapping = _bambooOverlapCells;
        alreadyOverlapping.Clear();

        for (int y = minY; y <= maxY; y++)
        {
            for (int xSample = -1; xSample <= 1; xSample++)
            {
                for (int zSample = -1; zSample <= 1; zSample++)
                {
                    Vector3 currentSample = new Vector3(
                        bodyBase.X + xSample * halfX,
                        y + 0.5f,
                        bodyBase.Z + zSample * halfZ);

                    Vector3I cell = new Vector3I(
                        Mathf.FloorToInt(currentSample.X),
                        Mathf.FloorToInt(currentSample.Y),
                        Mathf.FloorToInt(currentSample.Z));

                    if (IsBambooId(world.GetBlockAtWorld(cell).BlockId))
                        alreadyOverlapping.Add(cell);
                }
            }
        }

        // Treat bamboo as a full occupied voxel along the mob's forward
        // corridor, not as a thin plant mesh. Only cells the mob was already
        // overlapping at the start are ignored, allowing it to escape cleanly.
        const float sampleStep = 0.25f;
        int forwardSamples = Mathf.Max(1, Mathf.CeilToInt(distance / sampleStep));

        for (int forwardSample = 1; forwardSample <= forwardSamples; forwardSample++)
        {
            float forwardDistance = distance * forwardSample / forwardSamples;
            Vector3 bodyCenter = bodyBase + direction * forwardDistance;

            for (int y = minY; y <= maxY; y++)
            {
                for (int xSample = -1; xSample <= 1; xSample++)
                {
                    for (int zSample = -1; zSample <= 1; zSample++)
                    {
                        Vector3 sample = new Vector3(
                            bodyCenter.X + xSample * halfX,
                            y + 0.5f,
                            bodyCenter.Z + zSample * halfZ);

                        Vector3I cell = new Vector3I(
                            Mathf.FloorToInt(sample.X),
                            Mathf.FloorToInt(sample.Y),
                            Mathf.FloorToInt(sample.Z));

                        if (alreadyOverlapping.Contains(cell))
                            continue;

                        if (IsBambooId(world.GetBlockAtWorld(cell).BlockId))
                            return true;
                    }
                }
            }
        }

        return false;
    }

    // =========================================================
    // AUTOMATIC STEP UP
    // ============================================================
    //
    // We do NOT raycast for a floor and teleport onto it.
    //
    // Instead:
    //
    // 1. Test normal movement.
    // 2. Raise the whole collision box one block.
    // 3. Test moving forward while raised.
    // 4. If it fits, move the body onto the raised position.
    //
    // Because TestMove uses this CharacterBody's actual
    // collision shape, the mob's real size is respected.
    //
    // =========================================================

    private bool TryStepUp(
        Vector3 direction)
    {
        if (_stepCooldownTimer > 0f || !IsOnFloor() ||
            !_collisionBuilt || _modelCollision == null ||
            direction.LengthSquared() < 0.0001f)
            return false;

        direction.Y = 0f;
        direction = direction.Normalized();

        float maxStep = Mathf.Clamp(StepHeight, 0.1f, 1.05f);
        float forwardDistance = Mathf.Max(StepCheckDistance, 0.25f);

        if (!TestMove(GlobalTransform, direction * forwardDistance))
            return false;

        // Try the smallest rise first. The old code always lifted a full
        // block, even for short obstacles, which caused awkward movement.
        for (float step = 0.1f; step <= maxStep + 0.001f; step += 0.1f)
        {
            Transform3D raised = GlobalTransform;
            raised.Origin += Vector3.Up * step;

            if (TestMove(raised, direction * forwardDistance))
                continue;

            Transform3D destination = raised;
            destination.Origin += direction * forwardDistance;

            KinematicCollision3D floorCollision = new KinematicCollision3D();
            if (!TestMove(destination, Vector3.Down * (step + 0.2f), floorCollision))
                continue;

            destination.Origin += floorCollision.GetTravel();

            // Commit the validated step in one physics-safe move. The old
            // vertical interpolation fought gravity/MoveAndSlide and could
            // leave mobs scraping the obstacle they had already cleared.
            _stepTimer = 0f;
            _stepStartY = destination.Origin.Y;
            _stepTargetY = destination.Origin.Y;
            GlobalPosition = destination.Origin;

            velocityAfterStep();
            _stepCooldownTimer = StepCooldown;
            _stuckCheckFailCount = 0;
            _stuckCheckLastPosition = GlobalPosition;
            return true;
        }

        return false;
    }


    // =========================================================
    // STEP VELOCITY RESET
    // =========================================================

    private void velocityAfterStep()
    {
        Velocity =
            new Vector3(
                Velocity.X,
                0f,
                Velocity.Z
            );
    }


    // =========================================================
    // ALTERNATE WALL DIRECTION
    // =========================================================
    //
    // If the direct route is blocked by a 2+ block wall,
    // try left and right.
    //
    // This is deliberately simple.
    //
    // It is not a heavy pathfinding system.
    // =========================================================

    private Vector3 FindAlternateDirection(
        Vector3 desired)
    {
        desired.Y = 0f;
        if (desired.LengthSquared() < 0.0001f)
            return Vector3.Zero;

        desired = desired.Normalized();

        // Two diagonal alternatives are enough for this lightweight
        // steering system. The previous six-way fan multiplied physics and
        // voxel checks every frame while a mob was blocked.
        float[] angles =
        {
            Mathf.Pi / 4f,
            -Mathf.Pi / 4f,
            Mathf.Pi / 2f,
            -Mathf.Pi / 2f
        };

        Vector3 bestDirection = Vector3.Zero;
        float bestScore = float.NegativeInfinity;

        foreach (float angle in angles)
        {
            float cosine = Mathf.Cos(angle);
            float sine = Mathf.Sin(angle);
            Vector3 candidate = new Vector3(
                desired.X * cosine - desired.Z * sine,
                0f,
                desired.X * sine + desired.Z * cosine
            ).Normalized();

            if (!IsDirectionUsable(candidate))
                continue;

            float score = DirectionTargetScore(candidate);
            if (score > bestScore)
            {
                bestScore = score;
                bestDirection = candidate;
            }
        }

        return bestDirection;
    }


    // =========================================================
    // DIRECTION SCORE
    // =========================================================

    private float DirectionTargetScore(
        Vector3 direction)
    {
        Vector3 toTarget =
            _movementTarget -
            GlobalPosition;

        toTarget.Y = 0f;

        if (toTarget.LengthSquared() <
            0.0001f)
        {
            return 0f;
        }

        toTarget =
            toTarget.Normalized();

        return direction.Dot(
            toTarget
        );
    }


    // =========================================================
    // DIRECTION USABLE
    // =========================================================

    private bool IsDirectionUsable(
        Vector3 direction)
    {
        if (direction.LengthSquared() <
            0.0001f)
        {
            return false;
        }

        direction.Y = 0f;
        direction = direction.Normalized();

        // Alternate routes are only used when their immediate corridor is
        // clear. The direct route already gets the full one-block step test;
        // repeating that multi-height test for every side direction caused
        // many unnecessary physics queries.
        return !IsMovementBlocked(direction);
    }


    // =========================================================
    // STEP TEST WITHOUT APPLYING
    // =========================================================

    // =========================================================
    // HIT FEEDBACK
    // =========================================================

    private void UpdateHitFeedback(
        float dt)
    {
        if (_knockbackTimer > 0f)
        {
            _knockbackTimer -= dt;

            float t =
                Mathf.Clamp(
                    _knockbackTimer /
                    Mathf.Max(
                        KnockbackDuration,
                        0.001f
                    ),
                    0f,
                    1f
                );

            float originalSpeed =
                _knockbackVelocity.Length();

            if (originalSpeed > 0.001f)
            {
                _knockbackVelocity =
                    _knockbackVelocity.Normalized() *
                    (originalSpeed * t);
            }

            if (_knockbackTimer <= 0f)
            {
                _knockbackVelocity =
                    Vector3.Zero;

                _stuckCheckFailCount =
                    0;

                _stuckCheckLastPosition =
                    GlobalPosition;
            }
        }

        if (_flashTimer > 0f)
        {
            _flashTimer -= dt;
        }
    }


    // =========================================================
    // APPLY KNOCKBACK
    // =========================================================

    public void ApplyKnockback(
        Vector3 direction,
        float force)
    {
        if (_health <= 0f)
            return;

        if (force <= 0f)
            return;

        direction.Y = 0f;

        if (direction.LengthSquared() <
            0.0001f)
        {
            return;
        }

        direction =
            direction.Normalized();

        _knockbackVelocity =
            direction * force;

        _knockbackVelocity.Y =
            force *
            KnockbackVerticalMultiplier;

        _knockbackTimer =
            KnockbackDuration;

        _stuckCheckFailCount =
            0;

        _stuckCheckLastPosition =
            GlobalPosition;
    }


    // =========================================================
    // FUR / SHEARING
    // =========================================================

    public bool TryShear(
        bool isSleeping)
    {
        if (!HasFur)
            return false;

        if (!CanBeSheared)
            return false;

        HasFur = false;

        if (!string.IsNullOrWhiteSpace(FurItem))
        {
            var pickup =
                new ItemPickup();

            pickup.ItemId =
                FurItem;

            pickup.Count =
                FurShearAmount;

            pickup.TossVelocity =
                new Vector3(
                    _rng.RandfRange(
                        -0.8f,
                        0.8f
                    ),

                    _rng.RandfRange(
                        1.5f,
                        2.2f
                    ),

                    _rng.RandfRange(
                        -0.8f,
                        0.8f
                    )
                );

            pickup.GlobalPosition =
                GlobalPosition +
                Vector3.Up * 0.5f;

            GetParent().AddChild(
                pickup
            );
        }

        if (!isSleeping &&
            AngerWhenShearedAwake)
        {
            BecomeHostile();
        }

        GD.Print(
            $"{LogPrefix} {Name} was sheared. " +
            $"Fur={FurItem} Amount={FurShearAmount}"
        );

        return true;
    }


    // =========================================================
    // BECOME HOSTILE
    // =========================================================

    private void BecomeHostile(
        bool alertNearby = true)
    {
        if (_health <= 0f)
            return;

        bool wasAlreadyHostile =
            BehaviorType ==
            MobBehaviorType.Hostile;

        BehaviorType =
            MobBehaviorType.Hostile;

        if (IsBeefalo())
            _beefaloAngerTimer = BeefaloAngerDuration;

        if (_isSleeping)
        {
            SetSleeping(false);
        }

        _threat = null;

        _hostileTarget = null;

        _hasMovementTarget = false;

        _attackTimer = 0f;

        if (alertNearby &&
            IsBeefalo())
        {
            AlertNearbyBeefalo();
        }

        Node3D closestTarget =
            FindClosestValidTarget();

        if (closestTarget != null)
        {
            _hostileTarget =
                closestTarget;

            if (IsWithinAttackReach(closestTarget))
            {
                _state =
                    State.Attack;
            }
            else
            {
                _state =
                    State.Chase;
            }
        }
        else
        {
            _state =
                State.Idle;
        }

        if (!wasAlreadyHostile)
        {
            GD.Print(
                $"{LogPrefix} {Name} became HOSTILE."
            );
        }
    }


    // =========================================================
    // CHECK BEEFALO
    // =========================================================

    private bool IsBeefalo()
    {
        if (_definition == null)
            return false;

        return string.Equals(
            _definition.id,
            "beefalo",
            StringComparison.OrdinalIgnoreCase
        );
    }


    // =========================================================
    // ALERT BEEFALO
    // =========================================================

    private void AlertNearbyBeefalo()
    {
        float alertRange =
            Mathf.Max(
                DetectionRange,
                1f
            );

        float alertRangeSquared =
            alertRange *
            alertRange;

        foreach (Mob other in ActiveSimulationMobs)
        {
            if (other == this || !GodotObject.IsInstanceValid(other))
                continue;

            if (other.Health <= 0f)
                continue;

            if (!other.IsBeefalo())
                continue;

            Vector3 difference =
                other.GlobalPosition -
                GlobalPosition;

            if (difference.LengthSquared() >
                alertRangeSquared)
            {
                continue;
            }

            other.BecomeHostile(false);
        }
    }


    // =========================================================
    // FIND CLOSEST VALID TARGET
    // =========================================================

    private Node3D FindClosestValidTarget()
    {
        Node3D closest = null;

        float closestDistanceSquared =
            float.MaxValue;

        if (_player != null && IsInstanceValid(_player))
        {
            bool playerIsAlive = true;
            if (_player is Player cachedPlayer)
            {
                var cachedStats = cachedPlayer.GetStats();
                playerIsAlive = cachedStats == null || !cachedStats.IsDead;
            }

            if (playerIsAlive)
            {
                Vector3 playerOffset = _player.GlobalPosition - GlobalPosition;
                playerOffset.Y = 0f;
                closestDistanceSquared = playerOffset.LengthSquared();
                closest = _player;
            }
        }

        // Recovery path for unusual scenes where the cached player reference
        // has not been assigned yet.
        if (closest == null)
        {
            foreach (Node node in GetTree().GetNodesInGroup("player"))
            {
                if (node is not Node3D candidate ||
                    !IsInstanceValid(candidate))
                    continue;

                if (candidate is Player player &&
                    player.GetStats() != null &&
                    player.GetStats().IsDead)
                    continue;

                Vector3 playerOffset = candidate.GlobalPosition - GlobalPosition;
                playerOffset.Y = 0f;
                float distanceSquared = playerOffset.LengthSquared();

                if (distanceSquared < closestDistanceSquared)
                {
                    closest = candidate;
                    closestDistanceSquared = distanceSquared;
                }
            }
        }

        if (IsBeefalo())
        {
            foreach (Mob otherMob in ActiveSimulationMobs)
            {
                if (otherMob == this || !GodotObject.IsInstanceValid(otherMob))
                    continue;

                if (otherMob.Health <= 0f)
                    continue;

                if (otherMob.IsBeefalo())
                    continue;

                Vector3 mobOffset =
                    otherMob.GlobalPosition - GlobalPosition;
                mobOffset.Y = 0f;

                float distanceSquared =
                    mobOffset.LengthSquared();

                if (distanceSquared <
                    closestDistanceSquared)
                {
                    closest = otherMob;
                    closestDistanceSquared =
                        distanceSquared;
                }
            }
        }

        if (closest == null &&
            _player != null &&
            IsInstanceValid(_player) &&
            !(_player is Player fallbackPlayer &&
              fallbackPlayer.GetStats() != null &&
              fallbackPlayer.GetStats().IsDead))
        {
            closest =
                _player;
        }

        return closest;
    }


    // =========================================================
    // BREEDING
    // =========================================================

    private void TryFindBreedingPartner()
    {
        if (!CanBreed ||
            !_breedingReady)
        {
            return;
        }

        foreach (Mob other in ActiveSimulationMobs)
        {
            if (other == this || !GodotObject.IsInstanceValid(other))
                continue;

            if (!other.IsBreedingReady())
                continue;

            if (other._definition == null ||
                other._definition.id !=
                _definition.id)
            {
                continue;
            }

            if (other.Gender == Gender)
                continue;

            if (GlobalPosition.DistanceSquaredTo(other.GlobalPosition) >
                BreedSearchRadius * BreedSearchRadius)
            {
                continue;
            }

            BreedWith(other);

            return;
        }
    }


    public bool IsBreedingReady()
    {
        return _breedingReady &&
               _breedCooldownTimer <= 0f &&
               !_isBreeding &&
               !_isBaby &&
               IsCurrentSeasonAllowedForBreeding();
    }


    private bool IsCurrentSeasonAllowedForBreeding()
    {
        if (_definition == null ||
            _definition.breeding == null)
        {
            return false;
        }

        string[] allowedSeasons =
            _definition.breeding.seasons;

        if (allowedSeasons == null ||
            allowedSeasons.Length == 0)
        {
            return true;
        }

        SeasonManager seasonManager =
            GetTree().Root.FindChild(
                "SeasonManager",
                true,
                false
            ) as SeasonManager;

        if (seasonManager == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: SeasonManager not found. " +
                "Seasonal breeding is blocked."
            );

            return false;
        }

        string currentSeason =
            seasonManager.GetSeasonName();

        foreach (string allowedSeason in
                 allowedSeasons)
        {
            if (string.IsNullOrWhiteSpace(
                allowedSeason))
            {
                continue;
            }

            if (string.Equals(
                allowedSeason.Trim(),
                currentSeason,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }


    private void BreedWith(
        Mob partner)
    {
        if (partner == null ||
            partner == this ||
            _isBreeding ||
            partner._isBreeding)
        {
            return;
        }

        if (_definition == null ||
            _definition.breeding == null ||
            !_definition.breeding.enabled)
        {
            return;
        }

        if (partner._definition == null ||
            partner._definition.breeding == null ||
            !partner._definition.breeding.enabled)
        {
            return;
        }

        _isBreeding = true;
        partner._isBreeding = true;

        _breedingReady = false;
        partner._breedingReady = false;

        float cooldown =
            _definition.breeding.breedCooldown;

        _breedCooldownTimer =
            cooldown;

        partner._breedCooldownTimer =
            cooldown;

        GD.Print(
            $"{LogPrefix} {Name} and {partner.Name} are breeding!"
        );

        SpawnBabies(partner);

        _isBreeding = false;
        partner._isBreeding = false;
    }


    // =========================================================
    // SPAWN BABIES
    // =========================================================

    private void SpawnBabies(
        Mob partner)
    {
        if (partner == null ||
            _definition == null ||
            _definition.breeding == null)
        {
            return;
        }

        int litterMin =
            Mathf.Max(
                1,
                _definition.breeding.litterMin
            );

        int litterMax =
            Mathf.Max(
                litterMin,
                _definition.breeding.litterMax
            );

        int litterSize =
            GD.RandRange(
                litterMin,
                litterMax
            );

        string scenePath =
            SceneFilePath;

        if (string.IsNullOrEmpty(scenePath))
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: SceneFilePath is empty."
            );

            return;
        }

        PackedScene mobScene =
            ResourceLoader.Load<PackedScene>(
                scenePath
            );

        if (mobScene == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Could not load mob scene: {scenePath}"
            );

            return;
        }

        Vector3 center =
            (
                GlobalPosition +
                partner.GlobalPosition
            ) * 0.5f;

        for (int i = 0;
             i < litterSize;
             i++)
        {
            Mob baby =
                mobScene.Instantiate<Mob>();

            if (baby == null)
            {
                GD.PrintErr(
                    LogPrefix + " Failed to create baby mob."
                );

                continue;
            }

            baby.DefinitionPath =
                DefinitionPath;

            GetParent().AddChild(
                baby
            );

            Vector3 offset =
                new Vector3(
                    (float)GD.RandRange(
                        -1.0,
                        1.0
                    ),

                    0f,

                    (float)GD.RandRange(
                        -1.0,
                        1.0
                    )
                );

            Vector3 spawnPosition =
                center +
                offset;

            spawnPosition.Y += 2.5f;

            baby.GlobalPosition =
                spawnPosition;

            baby.MakeBaby();

            GD.Print(
                $"{LogPrefix} Baby {baby.Name} was born. " +
                $"Definition={baby.DefinitionPath} " +
                $"Growth={baby._babyGrowthTimer:F1}s"
            );
        }
    }


    // =========================================================
    // MAKE BABY
    // =========================================================

    private void MakeBaby()
    {
        _isBaby = true;

        float growthMin = 300f;
        float growthMax = 900f;

        if (_definition != null &&
            _definition.breeding != null)
        {
            growthMin =
                Mathf.Max(
                    1f,
                    _definition.breeding.babyGrowthMin
                );

            growthMax =
                Mathf.Max(
                    growthMin,
                    _definition.breeding.babyGrowthMax
                );
        }

        _babyGrowthTimer =
            _rng.RandfRange(
                growthMin,
                growthMax
            );

        _breedingReady = false;

        _state =
            State.Idle;

        _hasMovementTarget =
            false;

        _hostileTarget = null;

        _idleTimer =
            _rng.RandfRange(
                MinIdleTime,
                MaxIdleTime
            );

        bool hasCustomBabyModel =
            _definition != null &&
            _definition.baby != null &&
            !string.IsNullOrWhiteSpace(
                _definition.baby.model
            );

        if (hasCustomBabyModel)
        {
            string babyModel =
                GetBabyModelPath();

            string babyTexture =
                GetBabyTexturePath();

            if (ReplaceMobModel(
                    babyModel,
                    babyTexture,
                    true))
            {
                _usingCustomBabyModel = true;

                GD.Print(
                    $"{LogPrefix} {Name}: Using custom baby model."
                );
            }
            else
            {
                _usingCustomBabyModel = false;

                if (_mobModel != null)
                {
                    _adultModelScale =
                        _mobModel.Scale;

                    _mobModel.Scale =
                        _adultModelScale * 0.55f;

                    UpdateCollisionScale(
                        0.55f
                    );
                }
            }
        }
        else
        {
            _usingCustomBabyModel = false;

            _adultModelScale =
                _mobModel != null
                    ? _mobModel.Scale
                    : Vector3.One;

            if (_mobModel != null)
            {
                _mobModel.Scale =
                    _adultModelScale * 0.55f;
            }

            UpdateCollisionScale(
                0.55f
            );
        }

        GD.Print(
            $"{LogPrefix} {Name} is a baby. " +
            $"Growth time: {_babyGrowthTimer:F1} seconds."
        );
    }


    // =========================================================
    // GROW UP
    // =========================================================

    private void GrowUp()
    {
        if (!_isBaby)
            return;

        _isBaby = false;

        if (_usingCustomBabyModel)
        {
            string adultModel =
                GetAdultModelPath();

            string adultTexture =
                GetAdultTexturePath();

            ReplaceMobModel(
                adultModel,
                adultTexture,
                false
            );

            _usingCustomBabyModel = false;
        }
        else
        {
            if (_mobModel != null)
            {
                _mobModel.Scale =
                    _adultModelScale;
            }

            UpdateCollisionScale(
                1f
            );
        }

        _state =
            State.Idle;

        _hasMovementTarget =
            false;

        _hostileTarget = null;

        _idleTimer =
            _rng.RandfRange(
                MinIdleTime,
                MaxIdleTime
            );

        GD.Print(
            $"{LogPrefix} {Name} has grown into an adult."
        );
    }


    // =========================================================
    // STATE MACHINE
    // =========================================================

    private bool IsBombBomb =>
        string.Equals(_definition?.id, "bomb_bomb", StringComparison.OrdinalIgnoreCase);

    private bool UpdateBombBehavior(float dt)
    {
        if (!IsBombBomb || _bombExploded || _health <= 0f)
            return false;

        if (_bombFuseTimer < 0f)
        {
            if (_player == null || !GodotObject.IsInstanceValid(_player))
                return false;

            Vector3 toPlayer = _player.GlobalPosition - GlobalPosition;
            toPlayer.Y = 0f;
            if (toPlayer.LengthSquared() > BombTriggerDistance * BombTriggerDistance)
                return false;

            _bombFuseTimer = BombFuseDuration;
            _bombFlashTimer = 0f;
            _state = State.Idle;
            _hasMovementTarget = false;
            Velocity = new Vector3(0f, Velocity.Y, 0f);
        }

        _bombFuseTimer -= dt;
        _bombFlashTimer -= dt;
        if (_bombFlashTimer <= 0f)
        {
            _bombFlashTimer = 0.12f;
            bool showRed = ((int)Mathf.Ceil(_bombFuseTimer / 0.12f) & 1) == 0;
            if (_mobModel != null)
            {
                foreach (Node node in _mobModel.FindChildren("*", "MeshInstance3D", true, false))
                {
                    if (node is MeshInstance3D mesh)
                        mesh.MaterialOverlay = showRed ? _bombFlashMaterial : null;
                }
            }
        }

        if (_bombFuseTimer <= 0f)
            ExplodeBombBomb();

        return true;
    }

    private void ExplodeBombBomb()
    {
        if (_bombExploded)
            return;

        _bombExploded = true;
        ChunkManager.Instance?.ExplodeAtWorld(
            new Vector3I(
                Mathf.FloorToInt(GlobalPosition.X),
                Mathf.FloorToInt(GlobalPosition.Y),
                Mathf.FloorToInt(GlobalPosition.Z)),
            BombExplosionRadius,
            BombExplosionDamage);

        QueueFree();
    }

    private void UpdateState(
        float dt)
    {
        if (_isSleeping)
            return;

        // -----------------------------------------------------
        // FLEE
        // -----------------------------------------------------

        if (_state == State.Flee)
        {
            bool threatGone =
                _threat == null ||
                !IsInstanceValid(_threat);

            bool threatFar =
                !threatGone &&
                GlobalPosition.DistanceTo(
                    _threat.GlobalPosition
                ) >
                FleeDistance * 1.5f;

            if (threatGone ||
                threatFar)
            {
                RestoreNormalSpeed();
                EnterIdle();
            }

            return;
        }

        // -----------------------------------------------------
        // HOSTILE
        // -----------------------------------------------------

        if (BehaviorType ==
            MobBehaviorType.Hostile)
        {
            Node3D closestTarget =
                FindClosestValidTarget();

            if (closestTarget != null)
            {
                _hostileTarget =
                    closestTarget;

                float distance =
                    GetFlatDistance(
                        GlobalPosition,
                        closestTarget.GlobalPosition
                    );

                if (IsWithinAttackReach(closestTarget))
                {
                    if (_state != State.Attack)
                        _attackTimer = 0f;

                    _state = State.Attack;
                    _hasMovementTarget = false;
                    return;
                }

                if (distance <=
                    DetectionRange)
                {
                    if (_state != State.Chase)
                    {
                        _state =
                            State.Chase;
                    }

                    return;
                }
            }

            if (_state == State.Chase ||
                _state == State.Attack)
            {
                _hostileTarget = null;
                EnterIdle();
            }
        }

        // -----------------------------------------------------
        // PASSIVE
        // -----------------------------------------------------

        if (_state == State.Idle)
        {
            _idleTimer -= dt;

            if (_idleTimer <= 0f)
            {
                PickWanderTarget();
            }
        }
        else if (_state == State.Wander &&
                 !_hasMovementTarget)
        {
            EnterIdle();
        }
    }


    // =========================================================
    // STATE ACTIONS
    // =========================================================

    private void RunState(
        float dt)
    {
        if (_isSleeping)
            return;

        switch (_state)
        {
            case State.Chase:

                if (_hostileTarget != null &&
                    IsInstanceValid(_hostileTarget))
                {
                    float distance =
                        GetFlatDistance(
                            GlobalPosition,
                            _hostileTarget.GlobalPosition
                        );

                    if (IsWithinAttackReach(_hostileTarget))
                    {
                        if (_state != State.Attack)
                            _attackTimer = 0f;

                        _state = State.Attack;
                        _hasMovementTarget = false;
                        return;
                    }

                    if (distance <= DetectionRange)
                    {
                        Vector3 toTarget =
                            _hostileTarget.GlobalPosition - GlobalPosition;
                        toTarget.Y = 0f;

                        if (toTarget.LengthSquared() > 0.0001f)
                        {
                            Vector3 approachPoint =
                                _hostileTarget.GlobalPosition -
                                toTarget.Normalized() * Mathf.Min(1.0f, AttackRange * 0.75f);

                            SetMovementTarget(approachPoint);
                        }
                    }
                    else
                    {
                        EnterIdle();
                    }
                }
                else
                {
                    EnterIdle();
                }

                break;


            case State.Flee:

                if (_threat != null &&
                    IsInstanceValid(_threat))
                {
                    Vector3 away =
                        GlobalPosition -
                        _threat.GlobalPosition;

                    away.Y = 0f;

                    if (away.LengthSquared() <
                        0.0001f)
                    {
                        away =
                            Vector3.Forward;
                    }
                    else
                    {
                        away =
                            away.Normalized();
                    }

                    SetMovementTarget(
                        GlobalPosition +
                        away * FleeDistance
                    );
                }

                break;


            case State.Attack:

                if (_hostileTarget != null &&
                    IsInstanceValid(_hostileTarget))
                {
                    Vector3 faceTarget =
                        _hostileTarget.GlobalPosition - GlobalPosition;
                    faceTarget.Y = 0f;
                    FaceDirection(faceTarget, dt);
                }

                _attackTimer -= dt;

                if (_attackTimer <= 0f)
                {
                    _attackTimer = AttackInterval;

                    Node3D attackTarget = FindClosestValidTarget();

                    if (attackTarget != null &&
                        IsInstanceValid(attackTarget))
                    {
                        _hostileTarget = attackTarget;

                        if (!IsWithinAttackReach(attackTarget))
                        {
                            _state = State.Chase;
                            return;
                        }

                        DealAttackDamage(attackTarget);
                    }
                    else
                    {
                        _hostileTarget = null;
                        EnterIdle();
                    }
                }

                break;
        }
    }


    // =========================================================
    // SET MOVEMENT TARGET
    // =========================================================

    private float GetFlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private bool IsWithinAttackReach(Node3D target)
    {
        if (target == null || !GodotObject.IsInstanceValid(target))
            return false;

        const float verticalReach = 1.25f;

        return GetFlatDistance(GlobalPosition, target.GlobalPosition) <= AttackRange &&
               Mathf.Abs(target.GlobalPosition.Y - GlobalPosition.Y) <= verticalReach;
    }

    private void SetMovementTarget(
        Vector3 target)
    {
        Vector3 newTarget = new(target.X, GlobalPosition.Y, target.Z);
        bool targetChanged = !_hasMovementTarget ||
            GetFlatDistance(_movementTarget, newTarget) > 0.9f;

        _movementTarget = newTarget;
        _hasMovementTarget = true;

        if (targetChanged)
        {
            _navigationPath = null;
            _navigationPathIndex = 0;

            // Keep the existing retry timer. A moving player can change the
            // chase destination every AI tick; clearing this timer here would
            // let every chasing mob launch A* again on every destination update.
        }
    }


    // =========================================================
    // DEAL ATTACK DAMAGE
    // =========================================================

    private void DealAttackDamage(
        Node3D target)
    {
        if (target == null ||
            !IsInstanceValid(target))
        {
            return;
        }

        if (target is Mob targetMob)
        {
            if (targetMob == this ||
                targetMob.Health <= 0f)
            {
                return;
            }

            if (IsBeefalo() &&
                targetMob.IsBeefalo())
            {
                return;
            }

            targetMob.TakeDamage(
                AttackDamage,
                GlobalPosition,
                this
            );

            GD.Print(
                $"{LogPrefix} {Name} hits {targetMob.Name} " +
                $"for {AttackDamage} damage."
            );

            return;
        }

        if (target is Player player)
        {
            PlayerStats playerStats = player.GetStats();

            // Do not damage or report attacks against a dead player.
            if (playerStats != null && playerStats.IsDead)
                return;

            player.TakeDamage(
                AttackDamage,
                GlobalPosition,
                $"Death by {GetDeathDisplayName()}"
            );

            GD.Print(
                $"{LogPrefix} {Name} attacks the player " +
                $"for {AttackDamage} damage."
            );

            return;
        }

        if (IsPlayerNode(target))
        {
            GD.Print(
                $"{LogPrefix} {Name} found a player target, " +
                $"but the target is not a Player instance."
            );
        }
    }


    // =========================================================
    // CHECK PLAYER NODE
    // =========================================================

    private bool IsPlayerNode(
        Node3D node)
    {
        if (node == null ||
            !IsInstanceValid(node))
        {
            return false;
        }

        if (node.IsInGroup("player"))
            return true;

        return node.Name.ToString()
            .Equals(
                "player",
                StringComparison.OrdinalIgnoreCase
            );
    }


    // =========================================================
    // IDLE
    // =========================================================

    private void EnterIdle()
    {
        _state =
            State.Idle;

        _hasMovementTarget =
            false;

        _idleTimer =
            _rng.RandfRange(
                MinIdleTime,
                MaxIdleTime
            );
    }


    // =========================================================
    // WANDER
    // =========================================================

    private void PickWanderTarget()
    {
        Vector2 offset =
            new Vector2(
                _rng.RandfRange(
                    -WanderRadius,
                    WanderRadius
                ),

                _rng.RandfRange(
                    -WanderRadius,
                    WanderRadius
                )
            );

        Vector3 target =
            _homePosition +
            new Vector3(
                offset.X,
                0f,
                offset.Y
            );

        SetMovementTarget(
            target
        );

        _state =
            State.Wander;
    }


    // =========================================================
    // STUCK CHECK
    // =========================================================

    private void CheckIfStuck(
        float dt,
        ref Vector3 velocity)
    {
        _stuckCheckTimer += dt;
        if (_stuckCheckTimer < StuckCheckInterval)
            return;

        _stuckCheckTimer = 0f;
        float moved = GlobalPosition.DistanceTo(_stuckCheckLastPosition);
        _stuckCheckLastPosition = GlobalPosition;

        if (moved < StuckDistanceThreshold)
        {
            _stuckCheckFailCount++;
            if (_stuckCheckFailCount >= StuckChecksBeforeGivingUp)
            {
                _stuckCheckFailCount = 0;
                _navigationPath = null;
                _navigationPathIndex = 0;
                _navigationRetryTimer = 0f;

                // A stuck collision body embedded in terrain gets a gentle
                // upward escape impulse. The intentional daylight despawn
                // sequence is excluded so mobs still sink out of sight.
                if (!_isDayDespawning && IsCollisionBodyEmbeddedInSolidBlocks())
                {
                    GlobalPosition += Vector3.Up * 0.25f;
                    velocity.Y = Mathf.Max(velocity.Y, 4f);
                    return;
                }

                // Chasers retain their target and retry a route. Wanderers and
                // fleeing mobs only abandon after repeated failed attempts.
                if (_state == State.Wander || _state == State.Flee)
                {
                    _hasMovementTarget = false;
                    EnterIdle();
                }
            }
        }
        else
        {
            _stuckCheckFailCount = 0;
        }
    }


    private bool IsCollisionBodyEmbeddedInSolidBlocks()
    {
        if (_isDayDespawning ||
            !_collisionBuilt ||
            _modelCollision == null ||
            !GodotObject.IsInstanceValid(_modelCollision) ||
            _modelCollision.Shape is not BoxShape3D box)
            return false;

        ChunkManager world = ChunkManager.Instance;
        BlockRegistry registry = BlockRegistry.Instance;
        if (world == null || registry == null)
            return false;

        Vector3 half = box.Size * 0.38f;
        int embeddedSamples = 0;

        // Sample points inside the body, inset from its edges so ordinary
        // floor contact does not count as being buried in a solid block.
        for (int yi = -1; yi <= 1; yi++)
        {
            for (int xi = -1; xi <= 1; xi++)
            {
                for (int zi = -1; zi <= 1; zi++)
                {
                    Vector3 localPoint = new(
                        half.X * xi,
                        half.Y * yi,
                        half.Z * zi);
                    Vector3 sampleWorld = _modelCollision.GlobalTransform * localPoint;
                    Vector3I cell = new(
                        Mathf.FloorToInt(sampleWorld.X),
                        Mathf.FloorToInt(sampleWorld.Y),
                        Mathf.FloorToInt(sampleWorld.Z));

                    if (!world.IsWorldPositionLoaded(cell))
                        continue;

                    BlockState block = world.GetBlockAtWorld(cell);
                    if (block.IsAir())
                        continue;

                    BlockResource resource = registry.GetBlock(block.BlockId);
                    if (resource == null || !resource.IsSolid || resource.IsLiquid)
                        continue;

                    embeddedSamples++;
                    if (embeddedSamples >= 2)
                        return true;
                }
            }
        }

        return false;
    }

    // =========================================================
    // FACE DIRECTION
    // =========================================================

    private void FaceDirection(
        Vector3 dir,
        float dt)
    {
        if (dir.LengthSquared() <
            0.0001f)
        {
            return;
        }

        Transform3D targetXform =
            Transform3D.Identity
                .LookingAt(
                    dir,
                    Vector3.Up
                );

        Quaternion current =
            Transform.Basis
                .GetRotationQuaternion();

        Quaternion target =
            targetXform.Basis
                .GetRotationQuaternion();

        Quaternion smoothed =
            current.Slerp(
                target,
                Mathf.Clamp(
                    TurnSpeed * dt,
                    0f,
                    1f
                )
            );

        Transform3D t =
            Transform;

        t.Basis =
            new Basis(smoothed);

        Transform =
            t;
    }


    // =========================================================
    // MOUNT / RIDING
    // =========================================================

    public bool CanRide()
    {
        if (!MountEnabled)
            return false;

        if (IsMounted)
            return false;

        if (_health <= 0f)
            return false;

        return _health >= MaxHealth;
    }


    public bool EquipSaddle()
    {
        if (!MountEnabled)
            return false;

        if (!SaddleAllowed)
            return false;

        if (HasSaddle)
            return false;

        if (_health <= 0f)
            return false;

        HasSaddle = true;

        GD.Print(
            $"{LogPrefix} {Name} was saddled."
        );

        return true;
    }


    public bool RemoveSaddle()
    {
        if (!HasSaddle)
            return false;

        if (IsMounted)
            return false;

        HasSaddle = false;

        GD.Print(
            $"{LogPrefix} {Name} saddle removed."
        );

        return true;
    }


    public bool StartRiding(
        Player player)
    {
        if (player == null ||
            !IsInstanceValid(player))
        {
            return false;
        }

        if (!CanRide())
            return false;

        if (_isSleeping)
            SetSleeping(false);

        _mountedPlayer =
            player;

        _mountedMoveDirection =
            Vector3.Zero;

        _mountedSprinting = false;

        _mountedJumpRequested = false;

        _state =
            State.Idle;

        _hasMovementTarget =
            false;

        _hostileTarget = null;

        _threat = null;

        Velocity =
            Vector3.Zero;

        GD.Print(
            $"{LogPrefix} {Name} is now being ridden by {player.Name}."
        );

        return true;
    }


    public void StopRiding()
    {
        if (!IsMounted)
        {
            _mountedPlayer = null;
            return;
        }

        Player rider =
            _mountedPlayer;

        _mountedMoveDirection =
            Vector3.Zero;

        _mountedSprinting = false;

        _mountedJumpRequested = false;

        _mountedPlayer = null;

        Velocity =
            Vector3.Zero;

        _state =
            State.Idle;

        _hasMovementTarget =
            false;

        _hostileTarget = null;

        _idleTimer =
            _rng.RandfRange(
                MinIdleTime,
                MaxIdleTime
            );

        GD.Print(
            $"{LogPrefix} {Name} was dismounted by {rider.Name}."
        );
    }


    public float GetMountSpeed(
        bool sprinting)
    {
        float speed =
            MoveSpeed *
            MountSpeedMultiplier;

        if (sprinting &&
            MountCanSprint)
        {
            speed *=
                MountSprintMultiplier;
        }

        return speed;
    }


    public void JumpFromPlayer(
        float playerJumpVelocity)
    {
        if (!IsMounted)
            return;

        if (!IsOnFloor())
            return;

        _mountedJumpVelocity =
            playerJumpVelocity;

        _mountedJumpRequested =
            true;
    }


    public float GetMountJumpVelocity(
        float playerJumpVelocity)
    {
        return playerJumpVelocity *
               MountJumpMultiplier;
    }


    public void DriveFromPlayer(
        Vector3 direction,
        bool sprinting)
    {
        if (!IsMounted)
            return;

        direction.Y = 0f;

        if (direction.LengthSquared() >
            0.0001f)
        {
            direction =
                direction.Normalized();
        }
        else
        {
            direction =
                Vector3.Zero;
        }

        _mountedMoveDirection =
            direction;

        _mountedSprinting =
            sprinting;
    }


    // =========================================================
    // FOOD / FEEDING
    // =========================================================

    private bool IsBreedingFood(
        string itemId)
    {
        if (_definition == null ||
            _definition.breeding == null ||
            !_definition.breeding.enabled ||
            _definition.breeding.foodItems == null ||
            string.IsNullOrEmpty(itemId))
        {
            return false;
        }

        foreach (string foodItem in
                 _definition.breeding.foodItems)
        {
            if (string.Equals(
                foodItem,
                itemId,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }


    public bool CanEat(
        string itemId)
    {
        if (_definition == null ||
            _definition.food == null ||
            !_definition.food.enabled ||
            string.IsNullOrEmpty(itemId))
        {
            return false;
        }

        if (_definition.food.items == null)
            return false;

        foreach (string foodItem in
                 _definition.food.items)
        {
            if (string.Equals(
                foodItem,
                itemId,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }


    public bool IsBreedFood(
        string itemId)
    {
        return IsBreedingFood(itemId);
    }


    public bool TryFeed(
        string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        if (!CanEat(itemId) && !IsBreedFood(itemId))
            return false;

        return Feed(itemId);
    }


    public bool Feed(
        string itemId)
    {
        if (!CanEat(itemId) && !IsBreedFood(itemId))
            return false;

        bool breedingFood =
            IsBreedFood(itemId);

        if (_health >= MaxHealth &&
            !breedingFood)
        {
            return false;
        }

        if (_definition.food != null &&
            _health < MaxHealth)
        {
            _health +=
                _definition.food.healAmount;

            _health =
                Mathf.Clamp(
                    _health,
                    0f,
                    MaxHealth
                );
        }

        if (breedingFood &&
            !_isBaby &&
            _breedCooldownTimer <= 0f)
        {
            _breedingReady = true;

            GD.Print(
                $"{LogPrefix} {Name} is ready to breed."
            );
        }

        return true;
    }


    // =========================================================
    // DAMAGE
    // =========================================================

    public void TakeDamage(
        float amount,
        Vector3? sourcePosition = null,
        Node3D sourceEntity = null)
    {
        if (amount <= 0f ||
            _health <= 0f)
        {
            return;
        }

        if (_isSleeping)
        {
            SetSleeping(false);
            _sleepWakeTimer = 30f;
        }

        Node3D sourceTarget =
            sourceEntity;

        if (sourceTarget == null &&
            sourcePosition.HasValue)
        {
            sourceTarget =
                FindClosestPlayerToPosition(
                    sourcePosition.Value
                );
        }

        if (sourceTarget == null &&
            _player != null &&
            IsInstanceValid(_player))
        {
            sourceTarget =
                _player;
        }

        // Only award Looting when the damage came directly from a player
        // holding the weapon; a nearby player must not get credit for fire
        // or other environmental damage that happens to have a source position.
        if (sourceEntity is Player attacker)
            _lastLootingBonus = attacker.GetHeldToolTraitMagnitude("looting");

        _lastDamageSourcePosition = sourcePosition ?? sourceEntity?.GlobalPosition;

        _health -= amount;

        _health =
            Mathf.Max(
                _health,
                0f
            );

        _flashTimer =
            FlashDuration;

        // Directional hits get a small push so the impact is readable.
        // Environmental damage (fire, falling, etc.) has no attacker and
        // therefore does not shove the creature around.
        if ((sourceEntity != null || sourcePosition.HasValue) &&
            sourceTarget != null &&
            IsInstanceValid(sourceTarget) &&
            sourceTarget != this)
        {
            Vector3 pushDirection = GlobalPosition - sourceTarget.GlobalPosition;
            pushDirection.Y = 0f;
            if (pushDirection.LengthSquared() > 0.0001f)
                ApplyKnockback(pushDirection, 0.9f);
        }

        if (IsBeefalo())
        {
            BecomeHostile();
        }

        if (_health > 0f &&
            _fleeEnabled &&
            BehaviorType ==
                MobBehaviorType.Passive &&
            sourceTarget != null &&
            IsInstanceValid(sourceTarget) &&
            _state != State.Flee)
        {
            _threat =
                sourceTarget;

            _state =
                State.Flee;

            if (!_fleeSpeedApplied &&
                FleeSpeedMultiplier > 0f)
            {
                MoveSpeed *=
                    FleeSpeedMultiplier;

                _fleeSpeedApplied = true;
            }
        }

        if (_health <= 0f)
        {
            // Only a direct player finishing blow earns the kill XP reward.
            if (sourceEntity is Player killer && IsInstanceValid(killer))
                killer.GrantExperience((int)_rng.RandiRange(1, 10));

            Die();
        }
    }


    private bool TryGetStompedByPlayer(Player player)
    {
        if (_definition == null ||
            !string.Equals(_definition.id, "rat", StringComparison.OrdinalIgnoreCase) ||
            _health <= 0f ||
            !player.IsOnFloor())
        {
            return false;
        }

        CollisionShape3D playerShape =
            player.GetNodeOrNull<CollisionShape3D>("CollisionShape3D");

        if (playerShape == null ||
            playerShape.Shape == null)
        {
            return false;
        }

        float playerHalfHeight = 0.9f;
        if (playerShape.Shape is CapsuleShape3D capsule)
            playerHalfHeight = capsule.Height * 0.5f;
        else if (playerShape.Shape is BoxShape3D box)
            playerHalfHeight = box.Size.Y * 0.5f;

        float playerFeetY =
            playerShape.GlobalPosition.Y - playerHalfHeight;

        float ratTopY =
            GlobalPosition.Y +
            _adultCollisionPosition.Y +
            (_adultCollisionSize.Y * 0.5f);

        float footToRatTop = playerFeetY - ratTopY;

        // The player must be standing on, or just barely above, the rat.
        if (footToRatTop < -0.12f || footToRatTop > 0.22f)
            return false;

        Vector2 playerFlat = new Vector2(player.GlobalPosition.X, player.GlobalPosition.Z);
        Vector2 ratFlat = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        float stompRadius =
            Mathf.Max(_adultCollisionSize.X, _adultCollisionSize.Z) * 0.5f + 0.28f;

        if (playerFlat.DistanceTo(ratFlat) > stompRadius)
            return false;

        GD.Print($"{LogPrefix} {Name} was stomped flat!");
        TakeDamage(_health, player.GlobalPosition, player);
        return true;
    }

    // =========================================================
    // FIND CLOSEST PLAYER
    // =========================================================

    private Node3D FindClosestPlayerToPosition(
        Vector3 position)
    {
        Node3D closest = null;

        float closestDistanceSquared =
            float.MaxValue;

        foreach (Node node in
                 GetTree().GetNodesInGroup("player"))
        {
            if (node is not Node3D candidate)
                continue;

            if (!IsInstanceValid(candidate))
                continue;

            float distanceSquared =
                position.DistanceSquaredTo(
                    candidate.GlobalPosition
                );

            if (distanceSquared <
                closestDistanceSquared)
            {
                closest =
                    candidate;

                closestDistanceSquared =
                    distanceSquared;
            }
        }

        if (closest == null &&
            _player != null &&
            IsInstanceValid(_player))
        {
            closest =
                _player;
        }

        return closest;
    }


    // =========================================================
    // RESTORE NORMAL SPEED
    // =========================================================

    private void RestoreNormalSpeed()
    {
        if (!_fleeSpeedApplied)
            return;

        if (FleeSpeedMultiplier > 0f)
        {
            MoveSpeed /=
                FleeSpeedMultiplier;
        }

        _fleeSpeedApplied = false;
    }


    // =========================================================
    // DROP ITEMS
    // =========================================================

    private void SpawnDrops()
    {
        if (_definition == null)
            return;

        Node parent =
            GetParent();

        if (parent == null)
        {
            GD.PrintErr(
                $"{LogPrefix} {Name}: Cannot spawn drops because parent is null."
            );

            return;
        }

        if (_definition.drops != null &&
            _definition.drops.enabled &&
            _definition.drops.items != null &&
            _definition.drops.items.Length > 0)
        {
            foreach (MobDrop drop in
                     _definition.drops.items)
            {
                if (drop == null)
                    continue;

                if (string.IsNullOrWhiteSpace(
                    drop.item))
                {
                    continue;
                }

                float chance =
                    Mathf.Clamp(
                        drop.chance,
                        0f,
                        1f
                    );

                float roll =
                    _rng.Randf();

                if (roll > chance)
                    continue;

                int min =
                    Mathf.Max(
                        1,
                        drop.min
                    );

                int max =
                    Mathf.Max(
                        min,
                        drop.max
                    );

                int count =
                    _rng.RandiRange(
                        min,
                        max
                    );

                // Looting is a flat chance to add one extra item to each
                // eligible drop entry; it never increases the drop chance.
                if (_lastLootingBonus > 0f &&
                    _rng.Randf() < Mathf.Clamp(_lastLootingBonus, 0f, 1f))
                    count++;

                if (count <= 0)
                    continue;

                SpawnItemDrop(
                    parent,
                    drop.item,
                    count
                );
            }
        }

        if (HasFur &&
            !string.IsNullOrWhiteSpace(
                FurItem))
        {
            int furCount = FurDeathAmount;
            if (_lastLootingBonus > 0f &&
                _rng.Randf() < Mathf.Clamp(_lastLootingBonus, 0f, 1f))
                furCount++;

            SpawnItemDrop(
                parent,
                FurItem,
                furCount
            );

            GD.Print(
                $"{LogPrefix} {Name} dropped fur: " +
                $"{FurItem} x{FurDeathAmount}"
            );
        }
    }


    // =========================================================
    // CREATE ITEM DROP
    // =========================================================

    private void SpawnItemDrop(
        Node parent,
        string itemId,
        int count)
    {
        if (parent == null ||
            string.IsNullOrWhiteSpace(itemId) ||
            count <= 0)
        {
            return;
        }

        ItemPickup pickup =
            new ItemPickup();

        pickup.ItemId =
            itemId;

        pickup.Count =
            count;

        float angle =
            _rng.RandfRange(
                0f,
                Mathf.Tau
            );

        float horizontalSpeed =
            _rng.RandfRange(
                0.5f,
                1.2f
            );

        pickup.TossVelocity =
            new Vector3(
                Mathf.Cos(angle) *
                horizontalSpeed,

                _rng.RandfRange(
                    1.8f,
                    2.6f
                ),

                Mathf.Sin(angle) *
                horizontalSpeed
            );

        parent.AddChild(
            pickup
        );

        pickup.GlobalPosition =
            GlobalPosition +
            new Vector3(
                0f,
                0.5f,
                0f
            );

        GD.Print(
            $"{LogPrefix} {Name} dropped " +
            $"{count}x {itemId}"
        );
    }


    // =========================================================
    // DEATH
    // =========================================================

    private void Die()
    {
        RestoreNormalSpeed();

        if (GameModeManager.Instance?.IsStory == true)
        {
            _hasMovementTarget = false;
            _hostileTarget = null;
            SpawnDrops();
            QueueFree();
            return;
        }

        _hasMovementTarget =
            false;

        _hostileTarget = null;

        // Keep the visual model alive as a physics-driven corpse instead
        // of deleting it immediately. Loot is released when the corpse is
        // struck, matching the intended corpse-interaction loop.
        if (_mobModel != null && GodotObject.IsInstanceValid(_mobModel) && GetParent() is Node parent)
        {
            Vector3 impactDirection = _lastDamageSourcePosition.HasValue
                ? GlobalPosition - _lastDamageSourcePosition.Value
                : -GlobalTransform.Basis.Z;
            var corpse = new MobRagdoll();
            corpse.Name = "MobCorpse";
            parent.AddChild(corpse);
            corpse.GlobalTransform = GlobalTransform;
            corpse.Configure(this, _adultCollisionSize, Velocity, impactDirection);

            Transform3D modelTransform = _mobModel.Transform;
            RemoveChild(_mobModel);
            corpse.AddChild(_mobModel);
            _mobModel.Transform = modelTransform;
            corpse.AttachVisualModel(_mobModel);
            corpse.AttachDeathAnimation(_animation);
            _mobModel = null;
        }
        else
        {
            SpawnDrops();
            QueueFree();
            return;
        }

        foreach (Node node in FindChildren("*", "CollisionShape3D", true, false))
            if (node is CollisionShape3D collisionShape)
                collisionShape.Disabled = true;
        CollisionLayer = 0;
        CollisionMask = 0;
        SetPhysicsProcess(false);
        SetProcess(false);
        Visible = false;
    }

    public void ReleaseCorpseDrops()
    {
        if (_corpseDropsReleased)
            return;
        _corpseDropsReleased = true;
        SpawnDrops();
    }
}