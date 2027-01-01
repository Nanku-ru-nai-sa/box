using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

public partial class Player : CharacterBody3D
{
    [Export] public float WalkSpeed         { get; set; } = 4.317f;
    [Export] public float SprintSpeed       { get; set; } = 5.612f;
    [Export] public float CrouchSpeed       { get; set; } = 1.295f;
    [Export] public float JumpVelocity      { get; set; } = 6f;
    [Export] public float SprintStaminaCost { get; set; } = 1f;
    [Export] public float JumpStaminaCost   { get; set; } = 10f;

    private float _gravity = 20f;
    private bool _fallDamageTracking = false;
    private float _fallStartY = 0f;
    private float _voidDamageTimer = 0f;
    private const float FallSafeDistance = 3f;
    private const float VoidDamagePerSecond = 4f;

    private float _jumpHoldTime = 0f;
    private const float JumpHoldDuration = 0.16f;
    private float _poseSmoothing = 1f;
    private PlayerStats _stats;
    private float _fireDamageTimer = 0f;
    private float _webContactCheckTimer = 0f;
    private bool _touchingWeb = false;
    private float _burningTimer = 0f;
    private float _terrainDamageTimer = 0f;
    private string _lastDamageCause = "Unknown";
    private Vector3 _damageKnockbackVelocity = Vector3.Zero;
    private BurningEffect _burningEffect;
    private PlayerCamera _playerCamera;
    private Node3D _playerModelRoot;
    private Node3D _playerModelParts;
    private Node3D _bonesModel;
    private Node3D _playerHeadPivot;
    private readonly Dictionary<MeshInstance3D, GeometryInstance3D.ShadowCastingSetting> _playerHeadOriginalCastShadowSettings = new();
    private bool _playerHeadShadowsOnly;
    private bool _playerHeadShadowStateInitialized;
    private Vector3 _playerHeadCenterOffset = new(0f, 0.25f, 0f);
    private Node3D _playerUpperBodyPivot;
    private readonly List<GeometryInstance3D> _firstPersonBodyLegVisuals = new();
    private float _firstPersonBodyLegFade = 0f;
    private Vector3 _upperBodyBasePosition;
    private Vector3 _upperBodyBaseRotation;
    private float _sneakBlend = 0f;
    private CylinderShape3D _playerCylinder;
    private float _standingCylinderRadius = 0.43125f;
    private bool _barricadeEHandled;
    private float _standingCapsuleHeight = 1.8f;
    private Vector3 _standingCollisionPosition = Vector3.Zero;
    private float _playerHeadHalfDepth = 0.25f;
    private Vector3 _pendingFirstPersonCameraWorldPosition;
    private bool _hasPendingFirstPersonCameraPosition = false;
    private Vector3 _defaultPlayerCameraPosition = new Vector3(0f, 0.6f, 0f);
    private Node3D _leftBicep;
    private Node3D _rightBicep;
    private Node3D _leftHand;
    private Node3D _rightHand;
    // 0 = first-person, 1 = third-person, 2 = front-facing third-person.
    private int _cameraMode = 0;
    private bool _thirdPersonView = false;
    private float _cameraZoomDistance = 4.5f;
    private const float CameraZoomMin = 1.5f;
    private const float CameraZoomMax = 8.0f;
    private const float CameraZoomStep = 0.5f;
    private float _armAnimationTime = 0f;
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftArmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightArmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftForearmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightForearmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftLowerLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightLowerLegParts = new();
    private RayCast3D _rayCast;
    private RandomNumberGenerator _dropRng = new RandomNumberGenerator();
    private bool _isSprinting = false;
    private bool _isCrouching = false;
    private bool _isCrawling = false;
    private bool _crawlExitRequested = false;
    private const float CrawlSpeed = 1.35f;
    private const float CrawlTriggerClearance = 1.125f;
    private bool _toggleSneakActive = false;
    private bool _isCrouchJumping = false;
    private float _crouchChargeTime = 0f;
    private const float CrouchJumpChargeDuration = 0.15f;
    private bool _hasDoubleJumped = false;
    private bool _isGliding = false;
    private bool _isPlacing = false;
    private bool _isInWater = false;
    private float _placeTimer = 0f;
    private const float PlaceInterval = 0.15f;
    private float _placeSwingTimer = 0f;
    private const float PlaceSwingDuration = 0.28f;
    private bool _isBreaking = false;

    private float _breakTimer = 0f;

    public float GetHeldToolTraitMagnitude(string traitId)
    {
        if (string.IsNullOrEmpty(traitId) || _inventory?.Slots == null)
            return 0f;

        InventorySlot selected = _inventory.Slots[MainInvSize + _selectedSlot];
        if (selected == null || selected.IsEmpty)
            return 0f;

        ItemResource item = ItemRegistry.Instance?.GetItem(selected.ItemId);
        return item?.GetToolTraitMagnitude(traitId) ?? 0f;
    }

    private float GetCurrentMiningInterval()
    {
        ItemResource item = null;
        if (_inventory?.Slots != null)
        {
            InventorySlot selected = _inventory.Slots[MainInvSize + _selectedSlot];
            if (selected != null && !selected.IsEmpty)
                item = ItemRegistry.Instance?.GetItem(selected.ItemId);
        }

        float speedMultiplier = 1f + (item?.GetToolTraitMagnitude("speed") ?? 0f);

        return ToolDefinition.MiningSwingInterval / Mathf.Max(0.1f, speedMultiplier);
    }
    private float _breakSwingTimer = 0f;
    private const float BreakSwingDuration = 0.36f;
    private bool _isDropping = false;
    private float _dropTimer = 0f;
    private const float DropInterval = 0.25f;
    private const float DropForwardSpeed = 7.5f;
    private const float DropUpSpeed = 1.0f;
    private const float DropSpawnHeight = 1.0f;
    private float _heldItemThrowTimer = 0f;
    private const float HeldItemThrowDuration = 0.24f;
    private string _selectedBlockId = "";
    private MeshInstance3D _blockOutline;

    private BlockBreakOverlay _breakOverlay;
    private int _breakHitCount = 0;
    private int _breakMiningPower = 1;
    private Vector3I _breakTargetBlock = new Vector3I(int.MinValue, 0, 0);
    private string _breakTargetBlockId = "";

    private const float UnarmedAttackDamage = 2f;

    private const int HotbarSize = 12;
    private Panel[] _hotbarSlots = new Panel[HotbarSize];
    private Panel[] _invHotbarSlots = new Panel[HotbarSize];
    private BitmapFontLabel[] _hotbarLabels = new BitmapFontLabel[HotbarSize];
    private BitmapFontLabel[] _invHotbarLabels = new BitmapFontLabel[HotbarSize];
    private int _selectedSlot = 0;

    private const int MainInvSize = 48;
    private const int TotalSlots = MainInvSize + HotbarSize;
    private Inventory _inventory;
    private SurvivalProgression _survivalProgression;
    private PlayerWorldStats _worldStats;
    private Panel[] _invSlotPanels = new Panel[MainInvSize];
    private ItemTooltip _invTooltip;
    private ItemTooltip _hotbarTooltip;
    private BitmapFontLabel[] _invSlotLabels = new BitmapFontLabel[MainInvSize];

    private InventorySlot _heldSlot = new InventorySlot();
    private int _heldFromSlot = -1;
    private Panel _cursorPanel;
    private BitmapFontLabel _cursorLabel;
    private TextureRect _cursorTex;

    private enum DragMode { None, LmbWithItem, LmbNoItem, RmbDrag, ShiftLmbNoItem, CreativeDrag }
    private DragMode _dragMode = DragMode.None;
    private List<int> _dragVisited = new List<int>();
    private int _dragOrigCount = 0;
    private int _dragLastSlot = -1;
    private CollisionShape3D _playerCollision;
    private Control _inventoryScreen;
    private bool _inventoryOpen = false;
    private bool _showChunkBorders = false;
    private bool _hudVisible = true;
    private CanvasLayer _hotbarLayer;
    private CanvasLayer _crosshairLayer;
    private CanvasLayer _inventoryLayer;
    private CanvasLayer _cursorLayer;
    private PauseMenu _pauseMenu;

    private CalendarPanel _calendarPanel;
    private CanvasLayer _calendarLayer;

    private CraftingPanel _craftingPanel;
    private CanvasLayer _craftingLayer;
    private const float CraftingTableRange = 5f;

    private EquipmentPanel _equipmentPanel;
    private CanvasLayer _equipmentLayer;
    private SkillTreePanel _skillTreePanel;
    private BAPointsPanel _baPointsPanel;
    private BitmapFontButton _skillTreeModeButton;
    private bool _skillTreeMode = false;

    private ToolBenchPanel _toolBenchPanel;
    private KilnPanel _kilnPanel;

    private Control _stationTabBar;
    private readonly Panel[] _stationSlots = new Panel[4];
    private readonly TextureRect[] _stationSlotIcons = new TextureRect[4];
    private readonly string[] _stationSlotIds = new string[4];
    private readonly string[] _stationSlotTooltips = new string[4];
    private readonly Vector3I[] _stationSlotPositions = new Vector3I[4];
    private Panel _stationTooltip;
    private BitmapFontLabel _stationTooltipLabel;
    private string _activeStation = "default";
    private Vector3I _activeStationPosition = Vector3I.Zero;
    private bool _kilnPanelHasPosition = false;

    private CreativeMenu _creativeMenu;
    private CanvasLayer _creativeMenuLayer;
    private bool _creativeMenuOpen = false;
    private bool _creativeMenuOpenedInventory = false;

    private StatsHud _statsHud;
    private CanvasLayer _statsHudLayer;

    private bool _isFlying = false;
    private float _flySpeed = 12f;
    private float _flyVertSpeed = 8f;
    private bool _chatOpen = false;
    private readonly List<string> _chatHistory = new();
    private int _chatHistoryIndex = -1;
    private const int MaxChatHistory = 20;
    private CanvasLayer _chatLayer;
    private LineEdit _chatInput;
    private BitmapFontLabel _chatFeedback;
    private float _feedbackTimer = 0f;
    private const float FeedbackDuration = 3f;
    private double _lastJumpTime = 0.0;
    private const double DoubleJumpWindow = 0.35;

    private readonly List<MeshInstance3D> _chunkBorderMeshes = new();
    private Mob _mountedMob;

public bool IsMounted =>
    _mountedMob != null &&
    IsInstanceValid(_mountedMob);
    public Mob MountedMob => _mountedMob;
    

    public bool CanDoubleJump { get; set; } = false;
    public bool CanWallClimb { get; set; } = false;
    public bool CanGlide { get; set; } = false;
    public bool CanGrapple { get; set; } = false;

    private const int SlotSize = 56;
    private const int SlotGap = 5;

    private Dictionary<string, Texture2D> _iconCache = new();

    // =========================================================================
    // READY
    // =========================================================================

    public override void _Ready()
    {
        _stats = new PlayerStats();
        AddChild(_stats);

        InitializeDeathSystem();

        _playerCamera = GetNodeOrNull<PlayerCamera>("PlayerCamera");
        _defaultPlayerCameraPosition = _playerCamera?.Position ?? new Vector3(0f, 0.6f, 0f);
        _rayCast = GetNode<RayCast3D>("PlayerCamera/Camera3D/RayCast3D");
        _rayCast.AddException(this);
        _dropRng.Randomize();
        _playerCollision = GetNodeOrNull<CollisionShape3D>("CollisionShape3D");
        _playerCylinder = _playerCollision?.Shape as CylinderShape3D;
        if (_playerCylinder != null)
        {
            _standingCapsuleHeight = _playerCylinder.Height;
            _standingCylinderRadius = _playerCylinder.Radius;
            _standingCollisionPosition = _playerCollision.Position;
        }

        SetupPlayerModel();

        _burningEffect = new BurningEffect { Name = "BurningEffect" };
        // The overlay is 1.8 blocks tall, so anchor its base at the player's feet
        // instead of centering it around the CharacterBody origin.
        _burningEffect.Position = new Vector3(0f, -0.9f, 0f);
        AddChild(_burningEffect);
        BuildCampfirePromptUi();
        BuildBarricadePromptUi();
        BuildPerkMachinePromptUi();
        BuildDebrisPromptUi();
        BuildWallChalkPromptUi();

        AddToGroup("player");

        _inventory = new Inventory();
        _inventory.SlotCount = TotalSlots;
        AddChild(_inventory);

        _survivalProgression = new SurvivalProgression();
        _survivalProgression.Name = "SurvivalProgression";
        AddChild(_survivalProgression);
        _survivalProgression.Init(_inventory);
        _survivalProgression.ProgressChanged += SyncAvailableLevelChoice;
        _survivalProgression.AllocationsReset += OnProgressionAllocationsReset;
        _stats.RestoreProgression(
            _survivalProgression.Level,
            _survivalProgression.HealthPips,
            _survivalProgression.ManaPips,
            _survivalProgression.StaminaPips,
            _survivalProgression.PendingStatChoices);

        _worldStats = new PlayerWorldStats();
        _worldStats.Name = "PlayerWorldStats";
        AddChild(_worldStats);
        _worldStats.Init();


        _crosshairLayer = new CanvasLayer();
        GetTree().Root.CallDeferred("add_child", _crosshairLayer);

        var crosshair = new ColorRect();
        crosshair.Color = new Color(1, 1, 1);
        crosshair.Size = new Vector2(2, 2);
        crosshair.PivotOffset = new Vector2(1, 1);
        crosshair.MouseFilter = Control.MouseFilterEnum.Ignore;
        crosshair.AnchorLeft = 0.5f;
        crosshair.AnchorRight = 0.5f;
        crosshair.AnchorTop = 0.5f;
        crosshair.AnchorBottom = 0.5f;
        crosshair.OffsetLeft = -1;
        crosshair.OffsetTop = -1;
        crosshair.OffsetRight = 1;
        crosshair.OffsetBottom = 1;
        _crosshairLayer.CallDeferred("add_child", crosshair);

        _blockOutline = new MeshInstance3D();
        // The selection wireframe is a screen-space aid, never a world
        // shadow caster. Prevent its cube silhouette from appearing in shadows.
        _blockOutline.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Lines);

        Vector3[] corners =
        {
            new(0,0,0), new(1,0,0), new(1,0,1), new(0,0,1),
            new(0,1,0), new(1,1,0), new(1,1,1), new(0,1,1)
        };

        int[][] edges =
        {
            new[]{0,1}, new[]{1,2}, new[]{2,3}, new[]{3,0},
            new[]{4,5}, new[]{5,6}, new[]{6,7}, new[]{7,4},
            new[]{0,4}, new[]{1,5}, new[]{2,6}, new[]{3,7}
        };

        foreach (var e in edges)
        {
            st.AddVertex(corners[e[0]]);
            st.AddVertex(corners[e[1]]);
        }

        _blockOutline.Mesh = st.Commit();

        var outlineMat = new StandardMaterial3D();
        outlineMat.AlbedoColor = new Color(0, 0, 0);
        outlineMat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        _blockOutline.MaterialOverride = outlineMat;
        _blockOutline.Visible = false;

        GetTree().Root.CallDeferred("add_child", _blockOutline);

        _breakOverlay = new BlockBreakOverlay();
        GetTree().Root.CallDeferred("add_child", _breakOverlay);

        BuildHotbarHUD();
        BuildPerkHud();
        BuildInventoryScreen();
        BuildCursorPanel();
        BuildCraftingPanel();
        BuildToolBenchPanel();
        BuildKilnPanel();
        BuildStationTabBar();
        BuildEquipmentPanel();
        BuildCreativeMenu();

        if (_stats == null)
        {
            _stats = new PlayerStats();
            AddChild(_stats);
        }

        if (_playerCamera == null)
        {
            _playerCamera = new PlayerCamera();
            _playerCamera.Position = new Vector3(0, 1.6f, 0);
            AddChild(_playerCamera);
        }

        BuildStatsHud();
        BuildCalendarPanel();
        _equipmentPanel.Init(_stats);

        Input.MouseMode = Input.MouseModeEnum.Captured;
        _inventory.OnInventoryChanged += RefreshAllSlotVisuals;
        RefreshAllSlotVisuals();
        SelectHotbarSlot(0);

        _pauseMenu = new PauseMenu();
        _pauseMenu.Init(this);
        AddChild(_pauseMenu);

        LoadChatHistory();
        BuildChatBar();
        BuildLevelUpChoiceUi();
        RestorePendingLevelChoices();

        // Load after the inventory UI panels have entered the tree and built
        // their slot controls, so saved crafting/equipment contents render too.
        CallDeferred(nameof(LoadInventoryFromSave));

        if (GameModeManager.Instance != null)
            GameModeManager.Instance.OnGameModeChanged += OnGameModeChanged;
        else
            GD.PrintErr("GameModeManager not found — add to Autoload.");

        GD.Print("Player ready.");
    }

    // =========================================================================
    // PLAYER MODEL AND CAMERA MODES
    // =========================================================================

    private void SetupPlayerModel()
    {
        _playerModelRoot = GetNodeOrNull<Node3D>("PlayerModel");

        if (_playerModelRoot == null)
        {
            GD.PrintErr("Player model scene is missing.");
            return;
        }

        // Swap the default Human scene for the active character's chosen
        // race before building the animation pivots and first-person arms.
        CharacterMeta activeCharacter = null;
        if (SaveManager.Instance != null &&
            !string.IsNullOrWhiteSpace(SaveManager.Instance.ActiveCharacterId))
        {
            activeCharacter = SaveManager.Instance.LoadCharacterMeta(
                SaveManager.Instance.ActiveCharacterId);
        }

        string selectedRace = activeCharacter?.Race ?? "Human";
        int selectedSkin = activeCharacter?.Skin ?? 0;
        if (PlayerModelAppearance.GetModelPathForRace(selectedRace) !=
            PlayerModelAppearance.HumanModelPath)
        {
            PackedScene raceModelScene =
                PlayerModelAppearance.LoadModelForRace(selectedRace);

            if (raceModelScene != null)
            {
                RemoveChild(_playerModelRoot);
                _playerModelRoot.Free();

                _playerModelRoot = raceModelScene.Instantiate<Node3D>();
                _playerModelRoot.Name = "PlayerModel";
                AddChild(_playerModelRoot);
            }
        }

        PlayerModelAppearance.ApplySkin(_playerModelRoot, selectedRace, selectedSkin);
        PlayerModelAppearance.ApplyMatte(_playerModelRoot);

        _playerModelParts =
            _playerModelRoot.FindChild("player", true, false) as Node3D;

        _bonesModel =
            _playerModelRoot.FindChild("bones", true, false) as Node3D;

        if (_playerModelParts == null)
        {
            GD.PrintErr("Player model is missing its player mesh group.");
            return;
        }

        // Keep references to the visible arm meshes for first-person view.
        _leftBicep =
            (_playerModelParts.FindChild("left bicep", true, false) ??
             _playerModelParts.FindChild("left arm", true, false)) as Node3D;
        _rightBicep =
            (_playerModelParts.FindChild("right bicep", true, false) ??
             _playerModelParts.FindChild("right arm", true, false)) as Node3D;
        _leftHand =
            _playerModelParts.FindChild("left hand", true, false) as Node3D;
        _rightHand =
            _playerModelParts.FindChild("right hand", true, false) as Node3D;

        // The skeleton is a separate display group. Hide the whole group so
        // none of its bone meshes can accidentally become visible.
        if (_bonesModel != null)
            _bonesModel.Visible = false;

        List<Node3D> leftUpperLegMeshes = new();
        List<Node3D> rightUpperLegMeshes = new();
        Node3D leftLowerLegMesh = null;
        Node3D rightLowerLegMesh = null;

        foreach (Node node in _playerModelParts.FindChildren("*", "Node3D", true, false))
        {
            if (node is not Node3D part)
                continue;

            string partName = part.Name.ToString().ToLowerInvariant();

            if ((partName.Contains("left") && partName.Contains("thigh")) || partName == "left leg")
                leftUpperLegMeshes.Add(part);
            else if ((partName.Contains("right") && partName.Contains("thigh")) || partName == "right leg")
                rightUpperLegMeshes.Add(part);
            else if (partName == "lower left leg")
                leftLowerLegMesh = part;
            else if (partName == "lower right leg")
                rightLowerLegMesh = part;
        }

        BuildPlayerHeadPivot();

        // Build a parent/child joint hierarchy so lower limbs follow the
        // upper limbs while still bending independently at elbows and knees.
        Node3D leftShoulder = null;
        Node3D rightShoulder = null;
        Node3D leftHip = null;
        Node3D rightHip = null;

        if (_leftBicep != null)
            leftShoulder = CreateLimbPivot(
                "LeftShoulderPivot", new Vector3(-0.25f, 1.5f, 0f),
                _leftArmParts, null, _leftBicep);
        if (_rightBicep != null)
            rightShoulder = CreateLimbPivot(
                "RightShoulderPivot", new Vector3(0.25f, 1.5f, 0f),
                _rightArmParts, null, _rightBicep);

        if (_leftHand != null && leftShoulder != null)
            CreateLimbPivot(
                "LeftElbowPivot", new Vector3(-0.34375f, 1.125f, 0f),
                _leftForearmParts, leftShoulder, _leftHand);
        if (_rightHand != null && rightShoulder != null)
            CreateLimbPivot(
                "RightElbowPivot", new Vector3(0.34375f, 1.125f, 0f),
                _rightForearmParts, rightShoulder, _rightHand);

        if (leftUpperLegMeshes.Count > 0)
            leftHip = CreateLimbPivot(
                "LeftHipPivot", new Vector3(-0.125f, 0.75f, 0f),
                _leftLegParts, null, leftUpperLegMeshes.ToArray());
        if (rightUpperLegMeshes.Count > 0)
            rightHip = CreateLimbPivot(
                "RightHipPivot", new Vector3(0.125f, 0.75f, 0f),
                _rightLegParts, null, rightUpperLegMeshes.ToArray());

        if (leftLowerLegMesh != null && leftHip != null)
            CreateLimbPivot(
                "LeftKneePivot", new Vector3(-0.125f, 0.375f, 0f),
                _leftLowerLegParts, leftHip, leftLowerLegMesh);
        if (rightLowerLegMesh != null && rightHip != null)
            CreateLimbPivot(
                "RightKneePivot", new Vector3(0.125f, 0.375f, 0f),
                _rightLowerLegParts, rightHip, rightLowerLegMesh);

        // Group the torso, head and shoulders so sneaking can lower the
        // upper body without moving the feet into the ground or scaling meshes.
        Node3D torsoMesh = _playerModelParts.FindChild("body", true, false) as Node3D;
        if (torsoMesh != null)
        {
            Vector3 torsoCenter = Vector3.Zero;
            if (torsoMesh is MeshInstance3D torsoVisual && torsoVisual.Mesh != null)
                torsoCenter = _playerModelParts.ToLocal(
                    torsoMesh.ToGlobal(torsoVisual.GetAabb().GetCenter()));

            _playerUpperBodyPivot = new Node3D { Name = "PlayerUpperBodyPivot" };
            _playerModelParts.AddChild(_playerUpperBodyPivot);
            _playerUpperBodyPivot.Position = torsoCenter;

            torsoMesh.Reparent(_playerUpperBodyPivot, true);
            if (_playerHeadPivot != null)
                _playerHeadPivot.Reparent(_playerUpperBodyPivot, true);
            if (leftShoulder != null)
                leftShoulder.Reparent(_playerUpperBodyPivot, true);
            if (rightShoulder != null)
                rightShoulder.Reparent(_playerUpperBodyPivot, true);
            // Keep the thigh roots attached to the pelvis as the whole
            // upper-body group lowers and leans into the sneak pose.
            if (leftHip != null)
                leftHip.Reparent(_playerUpperBodyPivot, true);
            if (rightHip != null)
                rightHip.Reparent(_playerUpperBodyPivot, true);

            _upperBodyBasePosition = _playerUpperBodyPivot.Position;
            _upperBodyBaseRotation = _playerUpperBodyPivot.Rotation;
        }

        // Cache torso and leg visuals so first-person can fade them
        // locally for this player without changing the third-person model.
        _firstPersonBodyLegVisuals.Clear();
        foreach (Node node in _playerModelParts.FindChildren("*", "GeometryInstance3D", true, false))
        {
            if (node is not GeometryInstance3D visual)
                continue;

            string partName = visual.Name.ToString().ToLowerInvariant();
            if (partName.Contains("body") ||
                partName.Contains("thigh") ||
                partName == "left leg" || partName == "right leg" ||
                partName.Contains("upper leg") ||
                partName.Contains("lower leg") ||
                partName.Contains("knee"))
            {
                _firstPersonBodyLegVisuals.Add(visual);

                // Keep a separate shadow-only copy. The visible copy can
                // fade for this player's first-person camera while the
                // full body and legs continue casting normal shadows.
                if (visual is MeshInstance3D meshVisual &&
                    meshVisual.GetParent() != null)
                {
                    var shadowCopy = meshVisual.Duplicate() as MeshInstance3D;
                    if (shadowCopy != null)
                    {
                        shadowCopy.Name = meshVisual.Name + "_ShadowOnly";
                        shadowCopy.CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
                        shadowCopy.Transparency = 0f;
                        meshVisual.GetParent().AddChild(shadowCopy);
                    }
                }
            }
        }

        // The imported model is authored with its feet at local Y=0,
        // while the player's capsule is centred on the CharacterBody.
        _playerModelRoot.Position = new Vector3(0f, -0.9f, 0f);

        SetCameraMode(0);
        UpdateHeldItemVisual();
    }

    private void BuildPlayerHeadPivot()
    {
        Node3D headNode = _playerModelParts.FindChild("head", true, false) as Node3D;
        if (headNode == null)
            return;

        // Eyes and pupils are separate imported meshes, so attach all five
        // pieces to the same pivot to keep the face together while looking.
        var faceParts = new List<Node3D>
        {
            headNode,
            _playerModelParts.FindChild("left eye", true, false) as Node3D,
            _playerModelParts.FindChild("left pupil", true, false) as Node3D,
            _playerModelParts.FindChild("right eye", true, false) as Node3D,
            _playerModelParts.FindChild("right pupil", true, false) as Node3D
        };

        Vector3 headPivotInHead = Vector3.Zero;
        if (headNode is MeshInstance3D headMesh && headMesh.Mesh != null)
        {
            Aabb headBounds = headMesh.GetAabb();
            _playerHeadHalfDepth = headBounds.Size.Z * 0.5f;

            // Keep the neck hinge for head rotation, but use the actual
            // centre of the head mesh as the third-person camera target.
            Vector3 headCenterInHead = headBounds.GetCenter();
            headPivotInHead = new Vector3(
                headCenterInHead.X,
                headBounds.Position.Y,
                headCenterInHead.Z
            );
            _playerHeadCenterOffset = headCenterInHead - headPivotInHead;
        }

        // Place the pivot at the neck hinge and preserve the imported face
        // meshes' world transforms as they are parented beneath it.
        Vector3 headPivotInModel = _playerModelParts.ToLocal(
            headNode.ToGlobal(headPivotInHead));
        _playerHeadPivot = new Node3D { Name = "PlayerHeadPivot" };
        _playerModelParts.AddChild(_playerHeadPivot);
        _playerHeadPivot.Position = headPivotInModel;
        PlayerModelAppearance.AttachRaceEarsToHeadPivot(
            _playerModelParts, headNode, _playerHeadPivot);

        foreach (Node3D facePart in faceParts)
        {
            if (facePart != null && IsInstanceValid(facePart))
                facePart.Reparent(_playerHeadPivot, true);
        }

        // Keep the head pivot visible. First-person hides only the head's
        // surface while preserving its shadow through CastShadow=ShadowsOnly.
        _playerHeadPivot.Visible = true;
        foreach (var oldSetting in _playerHeadOriginalCastShadowSettings)
        {
            if (oldSetting.Key != null && GodotObject.IsInstanceValid(oldSetting.Key))
                oldSetting.Key.CastShadow = oldSetting.Value;
        }
        _playerHeadOriginalCastShadowSettings.Clear();
        foreach (Node node in _playerHeadPivot.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is MeshInstance3D mesh && mesh.Mesh != null)
                _playerHeadOriginalCastShadowSettings[mesh] = mesh.CastShadow;
        }
        _playerHeadShadowsOnly = false;
        _playerHeadShadowStateInitialized = false;
    }

    private void UpdatePlayerHeadLook()
    {
        if (_playerHeadPivot == null || !IsInstanceValid(_playerHeadPivot) || _playerCamera == null)
            return;

        // Match the camera's world pitch, compensating for the model's own
        // forward lean and the upper-body sneak bend so the head does not
        // appear to aim above or below the camera cursor.
        Vector3 headRotation = _playerHeadPivot.Rotation;
        float parentPitch = 0f;
        if (_playerHeadPivot.GetParent() is Node3D headParent)
            parentPitch = headParent.GlobalRotation.X;
        headRotation.X = _playerCamera.GetPitch() - parentPitch;
        _playerHeadPivot.Rotation = headRotation;

        if (_cameraMode == 0)
            SetFirstPersonCameraPosition(GetFirstPersonCameraWorldPosition());
    }

    private Node3D CreateLimbPivot(
        string pivotName,
        Vector3 jointPosition,
        List<(Node3D Node, Vector3 RestRotation)> animationParts,
        Node3D parentPivot,
        params Node3D[] meshes)
    {
        Node3D pivot = new Node3D
        {
            Name = pivotName
        };

        Node3D pivotParent = parentPivot ?? _playerModelParts;
        pivotParent.AddChild(pivot);

        // jointPosition is authored in player-model local coordinates.
        // Convert it into the selected parent's local space so nested joints
        // still sit exactly at the elbow or knee in the untouched rest pose.
        Vector3 jointWorldPosition = _playerModelParts.ToGlobal(jointPosition);
        pivot.Position = pivotParent.ToLocal(jointWorldPosition);

        foreach (Node3D mesh in meshes)
        {
            if (mesh == null || !IsInstanceValid(mesh))
                continue;

            mesh.Reparent(pivot, true);
        }

        animationParts.Add((pivot, pivot.Rotation));
        return pivot;
    }

    private void SetCameraMode(int mode)
    {
        _cameraMode = ((mode % 3) + 3) % 3;
        _thirdPersonView = _cameraMode != 0;
        // Pull the first-person view farther back optically so more of the
        // shoulder and upper arm remain visible without changing interaction reach.
        _playerCamera?.SetFirstPersonFovOffset(_cameraMode == 0 ? 80f : 0f);

        if (_playerModelParts != null)
        {
            // Keep the complete model visible in every camera mode for now.
            // This also lets us verify head tracking in first-person.
            SetModelMeshesVisible(_playerModelParts, true);
        }

        if (_bonesModel != null)
            _bonesModel.Visible = false;

        // Keep the head meshes active for lighting/shadows. The camera's
        // cull mask excludes the dedicated head layer only in first-person.
        UpdateCameraModeTransform();
    }

    private Vector3 GetPlayerHeadCenterWorldPosition()
    {
        if (_playerHeadPivot != null && IsInstanceValid(_playerHeadPivot))
            return _playerHeadPivot.ToGlobal(_playerHeadCenterOffset);

        return ToGlobal(new Vector3(0f, 0.9f, 0f));
    }

    private void UpdateThirdPersonCameraAnchor()
    {
        if (_cameraMode == 0 ||
            _playerCamera == null ||
            !IsInstanceValid(_playerCamera))
            return;

        // Both orbit cameras follow the animated centre of the head.
        _playerCamera.Position = ToLocal(GetPlayerHeadCenterWorldPosition());
    }

    private void UpdateFirstPersonHeadShadowVisibility()
    {
        // Do not move the head to a camera-culled layer: Godot also culls that
        // mesh from shadow rendering. Keep it on its normal layer and render
        // only its shadow while the local player is in first person.
        bool shadowsOnly = _cameraMode == 0;
        if (_playerHeadShadowStateInitialized && _playerHeadShadowsOnly == shadowsOnly)
            return;

        foreach (var pair in _playerHeadOriginalCastShadowSettings)
        {
            if (pair.Key == null || !GodotObject.IsInstanceValid(pair.Key))
                continue;

            pair.Key.CastShadow = shadowsOnly
                ? GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
                : pair.Value;
        }

        _playerHeadShadowsOnly = shadowsOnly;
        _playerHeadShadowStateInitialized = true;
    }

    private void UpdateCameraModeTransform()
    {
        Camera3D camera = _playerCamera?.GetCamera();
        if (camera == null)
            return;

        UpdateFirstPersonHeadShadowVisibility();

        if (_cameraMode == 0)
        {
            // Keep first-person placement independent from the animated head.
            // Head pitch/lean can move the face into ceilings, and a collision
            // ray then pushes the camera around from frame to frame.
            SetFirstPersonCameraPosition(GetFirstPersonCameraWorldPosition());
            _playerCamera.SetCameraViewTransform(Vector3.Zero, Vector3.Zero);
        }
        else
        {
            _playerCamera.Position = ToLocal(GetPlayerHeadCenterWorldPosition());

            float direction = _cameraMode == 2 ? -1f : 1f;
            Vector3 cameraPosition = new Vector3(
                0f,
                0f,
                direction * _cameraZoomDistance
            );

            // The front camera sits in front of the character and looks back
            // toward them; the rear camera keeps the normal forward view.
            Vector3 cameraRotation = new Vector3(
                0f,
                _cameraMode == 2 ? Mathf.Pi : 0f,
                0f
            );
            _playerCamera.SetCameraViewTransform(cameraPosition, cameraRotation);
        }
    }

    private void SetModelMeshesVisible(Node parent, bool visible)
    {
        foreach (Node child in parent.GetChildren())
        {
            if (child is GeometryInstance3D visual)
                visual.Visible = visible;

            SetModelMeshesVisible(child, visible);
        }
    }

    private void SetModelPartVisible(Node3D part, bool visible)
    {
        if (part is GeometryInstance3D visual)
            visual.Visible = visible;
    }

    private float _locomotionBlend = 0f;
    private float _locomotionPhase = 0f;
    private float _crawlAnimationPhase = 0f;
    private float _climbAnimationPhase = 0f;
    private Vector3 _locomotionBaseModelPosition;
    private Vector3 _locomotionBaseModelRotation;
    private bool _locomotionBasePoseCaptured = false;

    // Fade the torso/legs as the first-person camera looks down. The camera
    // itself stays at a collision-safe stance height rather than tracking the
    // animated head pivot.
    private void UpdateFirstPersonBodyLegFade(float delta)
    {
        if (_firstPersonBodyLegVisuals.Count == 0 || _playerCamera == null)
            return;

        // PlayerCamera pitch is negative when looking down.
        // Begin fading before the camera reaches the torso, then ease to
        // fully transparent for a clear view of block placement below.
        float target = 0f;
        if (_cameraMode == 0)
        {
            float pitch = _playerCamera.GetPitch();

            // Start the body fade about three source-art pixels sooner as
            // the camera looks down. Convert that vertical offset to its
            // equivalent pitch change using the head-to-body view distance.
            float threePixelPitch = Mathf.Atan((3f * PixelWorldSize) / 0.6f);
            float fadeStartPitch = 0.55f - threePixelPitch;
            target = Mathf.Clamp((-pitch - fadeStartPitch) / 0.55f, 0f, 1f);
        }

        // Smoothly ease both directions instead of snapping when the
        // player looks down or raises the camera again.
        float fadeBlend = 1f - Mathf.Exp(-delta * 5f);
        _firstPersonBodyLegFade = Mathf.Lerp(
            _firstPersonBodyLegFade,
            target,
            fadeBlend
        );

        foreach (GeometryInstance3D visual in _firstPersonBodyLegVisuals)
        {
            if (visual != null && GodotObject.IsInstanceValid(visual))
                visual.Transparency = _firstPersonBodyLegFade;
        }
    }

    private Vector3 GetFirstPersonCameraWorldPosition(float delta = 0f)
    {
        // Follow a point just in front of the actual face pivot. This carries
        // the view with head pitch, upper-body lean, crouching and crawling,
        // preventing the camera from slipping inside the skull when looking down.
        if (_playerHeadPivot != null && IsInstanceValid(_playerHeadPivot))
        {
            // Pull the eye point one 16x16 texture pixel backward
            // into the head to reduce visible gaps at the face boundary.
            const float oneTexturePixel = 1f / 16f;
            Vector3 faceCameraOffset = new(
                0f,
                0.25f,
                -(_playerHeadHalfDepth + 0.08f - oneTexturePixel));
            return _playerHeadPivot.ToGlobal(faceCameraOffset);
        }

        float feetOffset = _standingCollisionPosition.Y - _standingCapsuleHeight * 0.5f;
        float eyeHeight = _isCrawling ? 0.55f : (_isCrouching ? 1.10f : 1.72f);
        return ToGlobal(new Vector3(0f, feetOffset + eyeHeight, -0.33f));
    }

    private const float FirstPersonCameraCollisionRadius = 0.12f;

    private bool IsFirstPersonCameraPositionClear(Vector3 worldPosition)
    {
        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return true;

        var probe = new SphereShape3D
        {
            Radius = FirstPersonCameraCollisionRadius
        };

        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = probe,
            Transform = new Transform3D(Basis.Identity, worldPosition),
            CollisionMask = 1, // voxel world collision only
            CollideWithBodies = true,
            CollideWithAreas = false,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
            Margin = 0f
        };

        return space.IntersectShape(query, 8).Count == 0;
    }

    private void SetFirstPersonCameraPosition(Vector3 desiredWorldPosition)
    {
        if (_playerCamera == null || !IsInstanceValid(_playerCamera))
            return;

        // Head animation is updated in _Process, but physics-space queries
        // must run during _PhysicsProcess. Queue the desired point and resolve
        // its collision at the next physics tick without restricting mouse look.
        _pendingFirstPersonCameraWorldPosition = desiredWorldPosition;
        _hasPendingFirstPersonCameraPosition = true;
    }

    private void ResolvePendingFirstPersonCameraPosition()
    {
        if (!_hasPendingFirstPersonCameraPosition ||
            _playerCamera == null ||
            !IsInstanceValid(_playerCamera))
            return;

        _hasPendingFirstPersonCameraPosition = false;
        Vector3 desiredWorldPosition = _pendingFirstPersonCameraWorldPosition;
        Vector3 currentWorldPosition = _playerCamera.GlobalPosition;
        Vector3 safeWorldPosition = desiredWorldPosition;

        if (!IsFirstPersonCameraPositionClear(desiredWorldPosition))
        {
            if (!IsFirstPersonCameraPositionClear(currentWorldPosition))
            {
                // The player's body collision should normally prevent this
                // starting condition. If already overlapping, do not move
                // farther into the obstruction.
                safeWorldPosition = currentWorldPosition;
            }
            else
            {
                float clearFraction = 0f;
                float blockedFraction = 1f;

                for (int i = 0; i < 12; i++)
                {
                    float testFraction = (clearFraction + blockedFraction) * 0.5f;
                    Vector3 testPosition = currentWorldPosition.Lerp(
                        desiredWorldPosition,
                        testFraction);

                    if (IsFirstPersonCameraPositionClear(testPosition))
                        clearFraction = testFraction;
                    else
                        blockedFraction = testFraction;
                }

                safeWorldPosition = currentWorldPosition.Lerp(
                    desiredWorldPosition,
                    clearFraction);
            }
        }

        _playerCamera.Position = ToLocal(safeWorldPosition);
    }
    private void UpdateFirstPersonArms(float delta)
    {
        if (_playerModelParts == null || !IsInstanceValid(_playerModelParts))
            return;
        _poseSmoothing = 1f - Mathf.Exp(-delta * 14f);

        if (!_locomotionBasePoseCaptured)
        {
            if (_playerModelRoot != null && IsInstanceValid(_playerModelRoot))
            {
                _locomotionBaseModelPosition = _playerModelRoot.Position;
                _locomotionBaseModelRotation = _playerModelRoot.Rotation;
            }
            if (_playerModelRoot != null && IsInstanceValid(_playerModelRoot))
                _locomotionBasePoseCaptured = true;
        }

        _sneakBlend = IsMounted
            ? 0f
            : Mathf.MoveToward(
                _sneakBlend, (_isCrouching || _isSliding) ? 1f : 0f, delta * 8f);

        // Apply the sneak offset before updating the stance camera. The
        // first-person viewpoint now follows the collision-safe eye height,
        // while the visible head continues its separate animation.
        if (_playerUpperBodyPivot != null &&
            IsInstanceValid(_playerUpperBodyPivot))
        {
            // Prone lowers the upper body and face another 4 pixels.
            float crawlLowering = _isCrawling ? 0.25f : 0f;
            _playerUpperBodyPivot.Position = _upperBodyBasePosition +
                Vector3.Down * (0.5f * _sneakBlend + crawlLowering);
        }

        if (_playerCamera != null && _cameraMode != 0)
        {
            // Third-person camera lowers with the crouched character.
            Vector3 cameraTarget = _defaultPlayerCameraPosition +
                                   Vector3.Down * (0.5f * _sneakBlend);
            _playerCamera.Position = _playerCamera.Position.Lerp(
                cameraTarget, Mathf.Clamp(delta * 10f, 0f, 1f));
        }

        Vector3 worldVelocity = new Vector3(Velocity.X, 0f, Velocity.Z);
        float speed = worldVelocity.Length();
        bool grounded = IsOnFloor();

        if (UpdateCampfireRestPose(delta))
            return;

        // Riding uses a stable seated pose instead of the normal walking,
        // jumping or crouching gait.
        if (IsMounted)
        {
            _sneakBlend = 0f;
            ApplyLimbRotation(_leftLegParts, 1.28f, 0f, -0.22f);
            ApplyLimbRotation(_rightLegParts, 1.28f, 0f, 0.22f);
            ApplyLimbRotation(_leftLowerLegParts, -1.18f, 0f, -0.04f);
            ApplyLimbRotation(_rightLowerLegParts, -1.18f, 0f, 0.04f);
            ApplyLimbRotation(_leftArmParts, 0.08f, 0f, -0.025f);
            ApplyLimbRotation(_rightArmParts, 0.08f, 0f, 0.025f);
            ApplyLimbRotation(_leftForearmParts, 0.18f, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, 0.18f, 0f, 0f);
            UpdateLocomotionBodyPose(0f, 0f, 0f, delta);
            return;
        }

        // Prone, alternating army crawl. Arms reach and pull in turn while
        // the legs trail behind the torso instead of using the slide pose.
        if (_isCrawling)
        {
            _locomotionBlend = Mathf.MoveToward(_locomotionBlend, 1f, delta * 10f);
            bool crawlMoving = speed > 0.08f && grounded;
            if (crawlMoving)
                _crawlAnimationPhase = Mathf.PosMod(
                    _crawlAnimationPhase + delta * 5.8f, Mathf.Tau);
            else
                _crawlAnimationPhase = 0f;

            // Hold a static prone pose while idle; alternate limbs only as the
            // player moves forward, backward or sideways.
            float reach = crawlMoving ? Mathf.Sin(_crawlAnimationPhase) : 0f;
            float oppositeReach = crawlMoving
                ? Mathf.Sin(_crawlAnimationPhase + Mathf.Pi) : 0f;
            float pull = crawlMoving ? Mathf.Max(0f, Mathf.Cos(_crawlAnimationPhase)) : 0f;
            float oppositePull = crawlMoving
                ? Mathf.Max(0f, Mathf.Cos(_crawlAnimationPhase + Mathf.Pi)) : 0f;

            ApplyLimbRotation(_leftArmParts, 0.92f + reach * 0.28f, 0f, -0.08f);
            ApplyLimbRotation(_rightArmParts, 0.92f + oppositeReach * 0.28f, 0f, 0.08f);
            ApplyLimbRotation(_leftForearmParts, 0.55f + pull * 0.42f, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, 0.55f + oppositePull * 0.42f, 0f, 0f);
            ApplyLimbRotation(_leftLegParts, 0.72f + oppositeReach * 0.16f, 0f, -0.04f);
            ApplyLimbRotation(_rightLegParts, 0.72f + reach * 0.16f, 0f, 0.04f);
            ApplyLimbRotation(_leftLowerLegParts, -0.30f - oppositePull * 0.30f, 0f, 0f);
            ApplyLimbRotation(_rightLowerLegParts, -0.30f - pull * 0.30f, 0f, 0f);
            UpdateLocomotionBodyPose(0f, 0f, 0f, delta);
            return;
        }

        // Low, forward-leaning slide silhouette with tucked legs and arms
        // swept back to make the movement state readable in third person.
        if (_isSliding)
        {
            _locomotionBlend = Mathf.MoveToward(_locomotionBlend, 1f, delta * 12f);
            ApplyLimbRotation(_leftLegParts, 0.92f, 0f, -0.10f);
            ApplyLimbRotation(_rightLegParts, 0.92f, 0f, 0.10f);
            ApplyLimbRotation(_leftLowerLegParts, -0.92f, 0f, -0.02f);
            ApplyLimbRotation(_rightLowerLegParts, -0.92f, 0f, 0.02f);
            ApplyLimbRotation(_leftArmParts, 0.28f, 0f, -0.08f);
            ApplyLimbRotation(_rightArmParts, 0.28f, 0f, 0.08f);
            ApplyLimbRotation(_leftForearmParts, 0.38f, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, 0.38f, 0f, 0f);
            UpdateLocomotionBodyPose(0f, 0.025f, 0f, delta);
            return;
        }

        // BOTW-style climbing alternates a reaching hand with the opposite
        // foot searching for a foothold, then exchanges sides.
        if (_isClimbing)
        {
            _locomotionBlend = Mathf.MoveToward(_locomotionBlend, 1f, delta * 10f);
            float climbRate = Velocity.Length() > 0.08f ? 3.6f : 1.25f;
            _climbAnimationPhase = Mathf.PosMod(_climbAnimationPhase + delta * climbRate, Mathf.Tau);
            float leftReach = Mathf.Sin(_climbAnimationPhase);
            float rightReach = Mathf.Sin(_climbAnimationPhase + Mathf.Pi);
            float leftLift = Mathf.Max(0f, Mathf.Cos(_climbAnimationPhase));
            float rightLift = Mathf.Max(0f, Mathf.Cos(_climbAnimationPhase + Mathf.Pi));
            ApplyLimbRotation(_leftArmParts, 0.62f + leftReach * 0.48f, 0f, -0.10f);
            ApplyLimbRotation(_rightArmParts, 0.62f + rightReach * 0.48f, 0f, 0.10f);
            ApplyLimbRotation(_leftForearmParts, 0.48f + leftLift * 0.30f, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, 0.48f + rightLift * 0.30f, 0f, 0f);
            ApplyLimbRotation(_leftLegParts, 0.22f + rightReach * 0.30f, 0f, -0.14f);
            ApplyLimbRotation(_rightLegParts, 0.22f + leftReach * 0.30f, 0f, 0.14f);
            ApplyLimbRotation(_leftLowerLegParts, -0.38f - rightLift * 0.58f, 0f, 0f);
            ApplyLimbRotation(_rightLowerLegParts, -0.38f - leftLift * 0.58f, 0f, 0f);
            UpdateLocomotionBodyPose(0.018f * Mathf.Sin(_climbAnimationPhase * 2f), 0f, 0f, delta);
            return;
        }

        // Wall-running is an active locomotion state, not an airborne pose.
        // Keep the same alternating leg/foot cycle running while attached.
        bool moving = speed > 0.12f && (grounded || _isWallRunning);

        // Roll the view toward the wall, matching Titanfall 2's readable
        // wall-run camera lean. The camera smooths the transition itself.
        if (_playerCamera != null)
        {
            float wallSide = 0f;
            if (_isWallRunning)
            {
                Vector3 playerRight = GlobalTransform.Basis.X;
                playerRight.Y = 0f;
                if (playerRight.LengthSquared() > 0.001f)
                    wallSide = Mathf.Sign(-_wallRunNormal.Dot(playerRight.Normalized()));
            }
            _playerCamera.SetWallRunTilt(_isWallRunning, wallSide);
        }

        // Work in the character's own space so forward, backward and strafing
        // each produce a slightly different gait rather than one fixed swing.
        Vector3 localDirection = Vector3.Zero;
        if (speed > 0.001f)
        {
            localDirection =
                _playerModelParts.GlobalTransform.Basis.Inverse() *
                (worldVelocity / speed);
            localDirection.Y = 0f;
            if (localDirection.LengthSquared() > 0.001f)
                localDirection = localDirection.Normalized();
        }

        float forwardAmount = -localDirection.Z;
        float sideAmount = localDirection.X;
        float sprintAmount = Mathf.Clamp(
            (speed - WalkSpeed) / Mathf.Max(0.1f, SprintSpeed - WalkSpeed),
            0f, 1f);

        float targetBlend = _isCrouching
            ? 1f
            : (moving ? 1f : (grounded ? 0.35f : 1f));
        _locomotionBlend = Mathf.MoveToward(
            _locomotionBlend, targetBlend, delta * (moving ? 5.5f : 4.0f));

        if (moving)
        {
            float cadence = Mathf.Lerp(6.4f, 9.0f, sprintAmount);
            _locomotionPhase = Mathf.PosMod(
                _locomotionPhase + delta * cadence, Mathf.Tau);
            _armAnimationTime = _locomotionPhase;
        }

        if (!grounded && !_isWallRunning)
        {
            // A small airborne pose gives jumps a little anticipation without
            // interfering with the player's movement or collision.
            // Lift the thighs slightly during a jump, then fold the knees
            // backward so the lower legs tuck beneath the body naturally.
            float jumpPoseMultiplier = _isCrouchJumping ? 2f : 1f;
            ApplyLimbRotation(_leftLegParts, 0.42f * jumpPoseMultiplier, 0.02f, -0.12f);
            ApplyLimbRotation(_rightLegParts, 0.42f * jumpPoseMultiplier, -0.02f, 0.12f);
            ApplyLimbRotation(_leftLowerLegParts, -0.58f * jumpPoseMultiplier, 0f, 0.12f);
            ApplyLimbRotation(_rightLowerLegParts, -0.58f * jumpPoseMultiplier, 0f, -0.12f);
            // Falling pose is deliberately staged:
            // 1) spread into a level T-pose,
            // 2) hold briefly,
            // 3) rotate both complete arms upward from the shoulders.
            // The forearms keep a small forward bend throughout, so they
            // follow the upper arms instead of flopping independently.
            float fallDistance = _fallDamageTracking
                ? Mathf.Max(0f, _fallStartY - GlobalPosition.Y)
                : 0f;

            float spreadBlend = Mathf.Clamp(fallDistance / 4.5f, 0f, 1f);
            spreadBlend = spreadBlend * spreadBlend *
                          (3f - 2f * spreadBlend);

            // No raising occurs between 4.5 and 7 blocks: this is the short
            // held T-pose before the shoulders begin rotating overhead.
            float raiseBlend = Mathf.Clamp((fallDistance - 7f) / 7f, 0f, 1f);
            raiseBlend = raiseBlend * raiseBlend *
                         (3f - 2f * raiseBlend);

            float jumpArmSpread = _isCrouchJumping ? 0.16f : 0.08f;
            float shoulderRoll = Mathf.Lerp(jumpArmSpread, 1.57f, spreadBlend);
            shoulderRoll = Mathf.Lerp(shoulderRoll, 2.95f, raiseBlend);
            const float shoulderPitch = 0.08f;
            const float forearmForwardPitch = 0.24f;

            ApplyLimbRotation(_leftArmParts, shoulderPitch, 0f, -shoulderRoll);
            ApplyLimbRotation(_rightArmParts, shoulderPitch, 0f, shoulderRoll);
            ApplyLimbRotation(_leftForearmParts, forearmForwardPitch, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, forearmForwardPitch, 0f, 0f);
            UpdateLocomotionBodyPose(0.035f, -0.035f, 0f, delta);
            return;
        }

        if (moving)
        {
            float phaseLeft = _locomotionPhase;
            float phaseRight = _locomotionPhase + Mathf.Pi;
            float leftSwing = Mathf.Sin(phaseLeft);
            float rightSwing = Mathf.Sin(phaseRight);
            float leftLift = Mathf.Max(0f, Mathf.Cos(phaseLeft));
            float rightLift = Mathf.Max(0f, Mathf.Cos(phaseRight));

            float stride = Mathf.Lerp(0.34f, 0.52f, sprintAmount);
            float forwardSwingLeft = leftSwing * forwardAmount;
            float forwardSwingRight = rightSwing * forwardAmount;

            // A forward walk uses a broad hip swing. Strafing shifts the legs
            // laterally and adds a little hip yaw so the feet don't look locked
            // to a single front/back hinge.
            float sideStride = sideAmount * 0.20f;
            float legPitchLeft = forwardSwingLeft * stride;
            float legPitchRight = forwardSwingRight * stride;
            float legYaw = sideAmount * 0.14f;
            float legRollLeft = sideStride * leftSwing + sideAmount * 0.035f;
            float legRollRight = sideStride * rightSwing + sideAmount * 0.035f;

            ApplyLimbRotation(
                _leftLegParts,
                legPitchLeft,
                legYaw + sideAmount * leftLift * 0.035f,
                legRollLeft);
            ApplyLimbRotation(
                _rightLegParts,
                legPitchRight,
                legYaw - sideAmount * rightLift * 0.035f,
                legRollRight);

            // The knee folds most while the foot is travelling forward, then
            // opens as the leg reaches back to support the next step.
            float kneeBase = Mathf.Lerp(0.52f, 0.68f, sprintAmount);
            float leftKnee = kneeBase * leftLift +
                             Mathf.Max(0f, -forwardSwingLeft) * 0.18f;
            float rightKnee = kneeBase * rightLift +
                              Mathf.Max(0f, -forwardSwingRight) * 0.18f;
            // Lower legs hinge backward from the knee (negative local X).
            ApplyLimbRotation(_leftLowerLegParts, -leftKnee, 0f, -sideAmount * 0.035f);
            ApplyLimbRotation(_rightLowerLegParts, -rightKnee, 0f, sideAmount * 0.035f);

            // Arms move opposite the legs. Shoulder roll and yaw add a small
            // amount of 3D follow-through; elbows remain softly bent.
            float armAmount = Mathf.Lerp(0.62f, 0.78f, sprintAmount);
            ApplyLimbRotation(
                _leftArmParts,
                -forwardSwingRight * armAmount + sideAmount * 0.06f,
                -sideAmount * 0.10f,
                -legRollRight * 0.65f - 0.035f);
            ApplyLimbRotation(
                _rightArmParts,
                -forwardSwingLeft * armAmount - sideAmount * 0.06f,
                -sideAmount * 0.10f,
                -legRollLeft * 0.65f + 0.035f);

            float elbowLeft = 0.12f + Mathf.Max(0f, -forwardSwingRight) * 0.28f +
                              sprintAmount * 0.12f;
            float elbowRight = 0.12f + Mathf.Max(0f, -forwardSwingLeft) * 0.28f +
                               sprintAmount * 0.12f;
            ApplyLimbRotation(_leftForearmParts, elbowLeft, -sideAmount * 0.035f, 0f);
            ApplyLimbRotation(_rightForearmParts, elbowRight, sideAmount * 0.035f, 0f);

            float bob = (0.012f + sprintAmount * 0.012f) *
                       (0.5f + 0.5f * Mathf.Cos(_locomotionPhase * 2f));
            float forwardLean = 0.025f + sprintAmount * 0.055f;
            float sideLean = -sideAmount * 0.035f +
                             Mathf.Sin(_locomotionPhase) * sideAmount * 0.018f;
            UpdateLocomotionBodyPose(bob, forwardLean, sideLean, delta);
        }
        else
        {
            // Subtle idle breathing and relaxed, slightly asymmetrical posture.
            float breathe = Mathf.Sin((float)Time.GetTicksMsec() * 0.0012f);
            float idle = 1f - _locomotionBlend;
            ApplyLimbRotation(_leftLegParts, 0.015f * idle, 0f, 0.008f * idle);
            ApplyLimbRotation(_rightLegParts, -0.008f * idle, 0f, -0.006f * idle);
            ApplyLimbRotation(_leftLowerLegParts, 0f, 0f, 0f);
            ApplyLimbRotation(_rightLowerLegParts, 0f, 0f, 0f);
            ApplyLimbRotation(_leftArmParts, 0.025f * breathe, 0f, -0.025f);
            ApplyLimbRotation(_rightArmParts, 0.025f * breathe, 0f, 0.025f);
            ApplyLimbRotation(_leftForearmParts, 0.10f, 0f, 0f);
            ApplyLimbRotation(_rightForearmParts, 0.10f, 0f, 0f);
            UpdateLocomotionBodyPose(
                0.003f * breathe, 0f, 0f, delta);
        }
    }

    private void ApplyLimbRotation(
        List<(Node3D Node, Vector3 RestRotation)> parts,
        float pitch,
        float yaw,
        float roll)
    {
        // Keep the item arm in a steady tool-holding pose. Unlike the empty
        // arm, it must not counter-swing with the walking animation.
        bool holdingHotbarItem = !string.IsNullOrEmpty(_heldVisualItemId);
        bool isHeldUpperArm = holdingHotbarItem &&
            ReferenceEquals(parts, _rightArmParts);
        bool isHeldForearm = holdingHotbarItem &&
            ReferenceEquals(parts, _rightForearmParts);
        bool isHeldArmPart = isHeldUpperArm || isHeldForearm;

        // Tool/block actions animate the right arm independently of the
        // locomotion pose, so the same swing works while standing or walking.
        float placeProgress = PlaceSwingDuration > 0f
            ? 1f - _placeSwingTimer / PlaceSwingDuration
            : 1f;
        float breakProgress = BreakSwingDuration > 0f
            ? 1f - _breakSwingTimer / BreakSwingDuration
            : 1f;
        float placeSwing = _placeSwingTimer > 0f
            ? Mathf.Sin(Mathf.Clamp(placeProgress, 0f, 1f) * Mathf.Pi)
            : 0f;
        float breakSwing = _breakSwingTimer > 0f
            ? Mathf.Sin(Mathf.Clamp(breakProgress, 0f, 1f) * Mathf.Pi)
            : 0f;

        if (ReferenceEquals(parts, _rightArmParts))
            pitch += placeSwing * 0.82f + breakSwing * 1.20f;
        else if (ReferenceEquals(parts, _rightForearmParts))
            pitch += placeSwing * 0.32f + breakSwing * 0.52f;
        bool isActionArmPart =
            (ReferenceEquals(parts, _rightArmParts) ||
             ReferenceEquals(parts, _rightForearmParts)) &&
            (_placeSwingTimer > 0f || _breakSwingTimer > 0f);
        if (isHeldArmPart)
        {
            // While walking, retain the normal gait pose. As movement fades
            // out, smoothly raise the arm into its item-holding position.
            float idleBlend = 1f - Mathf.Clamp(_locomotionBlend, 0f, 1f);
            float heldPitch = isHeldUpperArm ? 0.78f : 0.32f;
            float throwBlend = _heldItemThrowTimer > 0f
                ? Mathf.Sin((1f - _heldItemThrowTimer / HeldItemThrowDuration) * Mathf.Pi)
                : 0f;
            float throwLift = isHeldUpperArm ? 0.50f : 0.30f;
            // Positive pitch sends the throwing arm outward instead of folding it inward.
            // In first person, lift the occupied arm so the hand and a short
            // strip of forearm remain in the camera frame. Keep action swings
            // and the third-person pose unchanged.
            float firstPersonForwardReach = _cameraMode == 0 && !_isCrawling && !IsMounted
                ? (isHeldUpperArm ? 0.56f : 0.28f)
                : 0f;
            pitch = Mathf.Lerp(pitch, heldPitch, idleBlend) + throwLift * throwBlend
                + firstPersonForwardReach;

            // In first person, let the held arm bend with the camera's vertical
            // look angle. This is an additive pose adjustment on the existing
            // shoulder/elbow pivots only; the authored mesh and joint positions
            // remain untouched. Looking up raises the arm into frame, and
            // looking down lowers it with the view.
            if (_cameraMode == 0 && _playerCamera != null &&
                IsInstanceValid(_playerCamera) && !_isCrawling && !IsMounted)
            {
                float lookPitch = Mathf.Clamp(_playerCamera.GetPitch(), -1.2f, 1.2f);
                float cameraFollow = isHeldUpperArm ? 0.74f : 0.48f;
                pitch += lookPitch * cameraFollow;
            }

            yaw = Mathf.Lerp(yaw, 0f, idleBlend);
            roll = Mathf.Lerp(roll, 0f, idleBlend);
        }

        // Raise the empty left hand to meet the gun during its reload roll.
        // This rotates existing shoulder/elbow pivots only; joint positions stay put.
        if (_isReloadingGun && _cameraMode == 0 && !_isCrawling && !IsMounted)
        {
            float reach = Mathf.Clamp(_gunReloadArmBlend, 0f, 1f);
            if (ReferenceEquals(parts, _leftArmParts))
            {
                pitch += 0.72f * reach;
                yaw -= 0.12f * reach;
                roll -= 0.28f * reach;
            }
            else if (ReferenceEquals(parts, _leftForearmParts))
            {
                pitch += 0.95f * reach;
                yaw -= 0.08f * reach;
            }
        }

        // When carrying an item, override the normal held pose while falling
        // so the right arm mirrors the left instead of twisting away from it.
        if (holdingHotbarItem && _fallDamageTracking && !IsOnFloor() &&
            !_isWallRunning && !_isInWater && !_isFlying && !IsMounted)
        {
            float fallDistance = Mathf.Max(0f, _fallStartY - GlobalPosition.Y);
            float spreadBlend = Mathf.Clamp(fallDistance / 4.5f, 0f, 1f);
            spreadBlend = spreadBlend * spreadBlend *
                          (3f - 2f * spreadBlend);
            float raiseBlend = Mathf.Clamp((fallDistance - 7f) / 7f, 0f, 1f);
            raiseBlend = raiseBlend * raiseBlend *
                         (3f - 2f * raiseBlend);
            float shoulderRoll = Mathf.Lerp(0.08f, 1.57f, spreadBlend);
            shoulderRoll = Mathf.Lerp(shoulderRoll, 2.95f, raiseBlend);

            if (isHeldUpperArm)
            {
                pitch = 0.08f;
                roll = shoulderRoll;
            }
            else if (isHeldForearm)
            {
                pitch = 0.24f;
                roll = 0f;
            }
        }

        // Skyrim-inspired sneak stance: knees spread, legs folded, and arms
        // drawn slightly inward. These are joint rotations, never mesh scaling.
        if (_sneakBlend > 0f && !_isSliding && !_isCrawling &&
            !isHeldUpperArm && !isHeldForearm)
        {
            if (ReferenceEquals(parts, _leftLegParts))
            {
                // Drive the thighs forward and spread the knees for a
                // deeper, balanced stealth squat.
                pitch += 1.9f * _sneakBlend;
                roll -= 0.48f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _rightLegParts))
            {
                pitch += 1.9f * _sneakBlend;
                roll += 0.48f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _leftLowerLegParts))
            {
                // Keep the shins folded while allowing the normal walk
                // cycle to continue adding its alternating knee motion.
                pitch -= 1.9f * _sneakBlend;
                roll -= 0.12f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _rightLowerLegParts))
            {
                pitch -= 1.9f * _sneakBlend;
                roll += 0.12f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _leftArmParts))
            {
                // Hold the upper arm farther out to create a wider
                // balancing posture while sneaking.
                roll -= 0.416f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _rightArmParts))
            {
                roll += 0.416f * _sneakBlend;
            }
            else if (ReferenceEquals(parts, _leftForearmParts) ||
                     ReferenceEquals(parts, _rightForearmParts))
            {
                // Bring the forearms forward, as if using them to
                // counterbalance the low crouched centre of gravity.
                pitch += 0.55f * _sneakBlend;
            }
        }

        foreach (var part in parts)
        {
            if (part.Node == null || !IsInstanceValid(part.Node))
                continue;

            // The held arm follows the full walk cycle while moving. At
            // idle, the blended holding pose takes over at full strength.
            bool isCampfireRestPose = _campfireRestPoseBlend > 0.001f;
            float poseBlend = isHeldArmPart || isActionArmPart || isCampfireRestPose
                ? 1f
                : _locomotionBlend;
            Vector3 target = part.RestRotation +
                new Vector3(pitch, yaw, roll) * poseBlend;
            Vector3 current = part.Node.Rotation;
            current.X = Mathf.LerpAngle(current.X, target.X, _poseSmoothing);
            current.Y = Mathf.LerpAngle(current.Y, target.Y, _poseSmoothing);
            current.Z = Mathf.LerpAngle(current.Z, target.Z, _poseSmoothing);
            part.Node.Rotation = current;
        }
    }

    private void UpdateLocomotionBodyPose(
        float bob,
        float forwardLean,
        float sideLean,
        float delta)
    {
        if (_playerModelRoot == null || !IsInstanceValid(_playerModelRoot))
            return;

        float slideBodyDrop = _isSliding ? 0.28f : 0f;
        Vector3 targetPosition = _locomotionBaseModelPosition +
                                 new Vector3(0f, bob - slideBodyDrop, 0f);
        _playerModelRoot.Position = _playerModelRoot.Position.Lerp(
            targetPosition, Mathf.Clamp(delta * 10f, 0f, 1f));

        // Keep the model root upright so movement lean cannot shift the
        // whole character around the capsule when the player stops.
        _playerModelRoot.Rotation = _locomotionBaseModelRotation;
        if (_playerUpperBodyPivot != null && IsInstanceValid(_playerUpperBodyPivot))
        {
            float slideForwardBend = _isSliding ? -0.28f : 0f;
            float crawlForwardBend = _isCrawling ? -0.38f : 0f;
            Vector3 targetUpperRotation = _upperBodyBaseRotation +
                new Vector3(
                    -0.816f * _sneakBlend + forwardLean + slideForwardBend + crawlForwardBend,
                    0f,
                    sideLean);
            float blend = 1f - Mathf.Exp(-delta * 12f);
            _playerUpperBodyPivot.Rotation = new Vector3(
                Mathf.LerpAngle(_playerUpperBodyPivot.Rotation.X, targetUpperRotation.X, blend),
                Mathf.LerpAngle(_playerUpperBodyPivot.Rotation.Y, targetUpperRotation.Y, blend),
                Mathf.LerpAngle(_playerUpperBodyPivot.Rotation.Z, targetUpperRotation.Z, blend));
        }
    }

    private void ApplyLimbSwing(
        List<(Node3D Node, Vector3 RestRotation)> parts,
        float swing)
    {
        foreach (var part in parts)
        {
            if (part.Node == null || !IsInstanceValid(part.Node))
                continue;

            part.Node.Rotation =
                part.RestRotation + new Vector3(swing, 0f, 0f);
        }
    }

    private void ResetLimbParts(
        List<(Node3D Node, Vector3 RestRotation)> parts,
        float delta)
    {
        foreach (var part in parts)
        {
            if (part.Node == null || !IsInstanceValid(part.Node))
                continue;

            Vector3 rotation = part.Node.Rotation;
            rotation.X = Mathf.LerpAngle(
                rotation.X,
                part.RestRotation.X,
                delta * 8f
            );
            rotation.Y = Mathf.LerpAngle(
                rotation.Y,
                part.RestRotation.Y,
                delta * 8f
            );
            rotation.Z = Mathf.LerpAngle(
                rotation.Z,
                part.RestRotation.Z,
                delta * 8f
            );
            part.Node.Rotation = rotation;
        }
    }

    // =========================================================================
    // TEXTURE LOADING
    // =========================================================================

    private Texture2D _unknownItemIconTex;

    private Texture2D GetItemIcon(string itemId, int stackCount = 1)
    {
        if (string.IsNullOrEmpty(itemId))
            return null;

        stackCount = Mathf.Max(1, stackCount);
        string cacheKey = stackCount > 1
            ? $"{itemId}#stack:{stackCount}"
            : itemId;

        if (_iconCache.TryGetValue(cacheKey, out var cached))
            return cached;

        string baseTexturePath = $"res://Assets/Textures/Items/stick/{itemId}.png";
        if (!ResourceLoader.Exists(baseTexturePath))
        {
            baseTexturePath = FindItemTexturePath(
                "res://Assets/Textures/Items",
                itemId
            );
        }

        // Seed item IDs are singular, while their icon files use the
        // plural "_seeds" naming convention.
        if (string.IsNullOrEmpty(baseTexturePath))
        {
            string seedTextureId = itemId switch
            {
                "wheat_seed" => "wheat_seeds",
                "tomato_seed" => "tomato_seeds",
                "corn_seed" => "corn_seeds",
                _ => ""
            };

            if (!string.IsNullOrEmpty(seedTextureId))
            {
                baseTexturePath = FindItemTexturePath(
                    "res://Assets/Textures/Items",
                    seedTextureId
                );
            }
        }

        Texture2D tex = !string.IsNullOrEmpty(baseTexturePath)
            ? StackIconResolver.Load(baseTexturePath, stackCount)
            : null;

        var item = ItemRegistry.Instance?.GetItem(itemId);

        // Use a custom ItemResource icon only after dedicated item-art lookup.
        if (tex == null)
            tex = item?.Icon;

        // Inventory slots must never use a block's world texture.
        if (tex == null)
        {
            if (_unknownItemIconTex == null)
            {
                _unknownItemIconTex =
                    ResourceLoader.Load<Texture2D>(
                        "res://Assets/Textures/Items/tool/chalk/unknown.png"
                    );
            }

            tex = _unknownItemIconTex;
        }

        _iconCache[cacheKey] = tex;
        return tex;
    }

    // =========================================================================
    // RECURSIVE ITEM TEXTURE SEARCH
    // =========================================================================

    private string FindItemTexturePath(
        string folderPath,
        string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return "";

        DirAccess dir =
            DirAccess.Open(folderPath);

        if (dir == null)
            return "";

        string[] files =
            dir.GetFiles();

        foreach (string fileName in files)
        {
            if (!fileName.EndsWith(
                    ".png",
                    StringComparison.OrdinalIgnoreCase))
                continue;

            string baseName =
                System.IO.Path.GetFileNameWithoutExtension(
                    fileName
                );

            if (!string.Equals(
                    baseName,
                    itemId,
                    StringComparison.OrdinalIgnoreCase))
                continue;

            string fullPath =
                $"{folderPath}/{fileName}";

            if (ResourceLoader.Exists(fullPath))
                return fullPath;
        }

        string[] directories =
            dir.GetDirectories();

        foreach (string directoryName in directories)
        {
            string childPath =
                $"{folderPath}/{directoryName}";

            string result =
                FindItemTexturePath(
                    childPath,
                    itemId
                );

            if (!string.IsNullOrWhiteSpace(result))
                return result;
        }

        return "";
    }

    // =========================================================================
    // CRAFTING PROXIMITY
    // =========================================================================

    private static readonly string[] StationBlockIds =
    {
        "crafter",
        "tool_bench",
        "kiln"
    };

    private List<(string Id, Vector3I Position, float Distance)> GetNearbyStations()
    {
        var stations = new List<(string Id, Vector3I Position, float Distance)>();
        var cm =
            GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

        if (cm == null)
            return stations;

        Vector3 pos = GlobalPosition;

        for (int dx = -5; dx <= 5; dx++)
        for (int dy = -3; dy <= 3; dy++)
        for (int dz = -5; dz <= 5; dz++)
        {
            float distance = new Vector3(dx, dy, dz).Length();
            if (distance > CraftingTableRange)
                continue;

            Vector3I blockPosition = new Vector3I(
                Mathf.FloorToInt(pos.X) + dx,
                Mathf.FloorToInt(pos.Y) + dy,
                Mathf.FloorToInt(pos.Z) + dz
            );

            var block = cm.GetBlockAtWorld(blockPosition);
            string id = block.BlockId;

            if (System.Array.IndexOf(StationBlockIds, id) < 0)
                continue;

            stations.Add((id, blockPosition, distance));

        }

        stations.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return stations;
    }

    private void UpdateCraftingProximity()
    {
        if (!_inventoryOpen ||
            RecipeManager.Instance == null)
            return;

        var nearby = GetNearbyStations();
        UpdateStationSelector(nearby);

        bool activeStationStillNearby = _activeStation == "default";
        if (!activeStationStillNearby)
        {
            foreach (var station in nearby)
            {
                if (station.Id == _activeStation &&
                    station.Position == _activeStationPosition)
                {
                    activeStationStillNearby = true;
                    break;
                }
            }
        }

        if (!activeStationStillNearby)
            SwitchStation("default");

        if (_activeStation == "crafter")
            _craftingPanel?.SetGridSize(3, true);
        else if (_activeStation == "default")
            _craftingPanel?.SetGridSize(2, false);

        if (_activeStation == "kiln" && _kilnPanel != null &&
            (!_kilnPanelHasPosition ||
             _kilnPanel.GetKilnPosition() != _activeStationPosition))
        {
            _kilnPanel.SetKiln(
                _activeStationPosition,
                KilnManager.Instance?.GetSlots(_activeStationPosition)
            );
            _kilnPanelHasPosition = true;
        }
    }

    private bool TryOpenCraftingTable()
    {
        if (!_rayCast.IsColliding())
            return false;

        var col =
            _rayCast.GetCollider() as Node;

        if (col == null ||
            !col.HasMeta("chunk"))
            return false;

        Chunk chunk =
            (Chunk)col.GetMeta("chunk").AsGodotObject();

        Vector3 tPos =
            _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.5f;

        Vector3 lPos =
            tPos - chunk.GlobalPosition;

        var b =
            chunk.GetBlock(
                Mathf.FloorToInt(lPos.X),
                Mathf.FloorToInt(lPos.Y),
                Mathf.FloorToInt(lPos.Z)
            );

        if (b.BlockId != "crafter" &&
            b.BlockId != "tool_bench" &&
            b.BlockId != "kiln")
            return false;

        if (!_inventoryOpen)
            ToggleInventory();

        _hotbarLayer.Visible = false;

        if (_craftingPanel != null)
        {
            _craftingPanel.SetGridSize(3, true);
            UpdateCraftingProximity();
        }

        if (_equipmentPanel != null)
            _equipmentPanel.Visible = true;

        _activeStationPosition = new Vector3I(
            Mathf.FloorToInt(tPos.X),
            Mathf.FloorToInt(tPos.Y),
            Mathf.FloorToInt(tPos.Z)
        );

        if (b.BlockId == "kiln")
        {
            _kilnPanel?.SetKiln(
                _activeStationPosition,
                KilnManager.Instance?.GetSlots(_activeStationPosition)
            );
            _kilnPanelHasPosition = true;
        }

        SwitchStation(b.BlockId);

        return true;
    }

    // =========================================================================
    // CRAFTING SLOT CLICK
    // =========================================================================

    private void HandleCraftSlotClicked(
        int idx,
        MouseButton button,
        bool shift)
    {
        if (_craftingPanel == null)
            return;

        var slot =
            _craftingPanel.GetSlot(idx);

        if (slot == null)
            return;

        if (shift &&
            button == MouseButton.Left)
        {
            if (slot.IsEmpty)
                return;

            int leftover =
                AddItemToInventory(
                    slot.ItemId,
                    slot.Count
                );

            int moved =
                slot.Count - leftover;

            slot.Count -= moved;

            if (slot.Count <= 0)
                slot.Clear();

            _craftingPanel.NotifyGridChanged();
            FireChanged();
            UpdateCursorVisual();

            return;
        }

        if (button == MouseButton.Left)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty)
                    return;

                _heldSlot.ItemId =
                    slot.ItemId;

                _heldSlot.Count =
                    slot.Count;

                slot.Clear();
            }
            else
            {
                if (slot.IsEmpty)
                {
                    slot.ItemId =
                        _heldSlot.ItemId;

                    slot.Count =
                        _heldSlot.Count;

                    _heldSlot.Clear();
                }
                else if (slot.ItemId ==
                         _heldSlot.ItemId)
                {
                    int space =
                        _inventory.MaxStackSize -
                        slot.Count;

                    int transfer =
                        Mathf.Min(
                            space,
                            _heldSlot.Count
                        );

                    slot.Count +=
                        transfer;

                    _heldSlot.Count -=
                        transfer;

                    if (_heldSlot.Count <= 0)
                        _heldSlot.Clear();
                }
                else
                {
                    (slot.ItemId, _heldSlot.ItemId) =
                        (_heldSlot.ItemId, slot.ItemId);

                    (slot.Count, _heldSlot.Count) =
                        (_heldSlot.Count, slot.Count);
                }
            }
        }
        else if (button == MouseButton.Right)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty)
                    return;

                int half =
                    Mathf.CeilToInt(
                        slot.Count / 2f
                    );

                _heldSlot.ItemId =
                    slot.ItemId;

                _heldSlot.Count =
                    half;

                slot.Count -= half;

                if (slot.Count <= 0)
                    slot.Clear();
            }
            else
            {
                if (!slot.IsEmpty &&
                    slot.ItemId != _heldSlot.ItemId)
                    return;

                if (!slot.IsEmpty &&
                    slot.Count >= _inventory.MaxStackSize)
                    return;

                if (slot.IsEmpty)
                    slot.ItemId =
                        _heldSlot.ItemId;

                slot.Count++;

                _heldSlot.Count--;

                if (_heldSlot.Count <= 0)
                    _heldSlot.Clear();
            }
        }

        _craftingPanel.NotifyGridChanged();
        FireChanged();
        UpdateCursorVisual();
    }

    private void HandleKilnSlotClicked(int index, MouseButton button, bool shift)
    {
        if (_kilnPanel == null) return;
        InventorySlot slot = _kilnPanel.GetSlot(index);
        if (slot == null) return;

        if (shift && button == MouseButton.Left)
        {
            if (slot.IsEmpty) return;
            int remaining = AddItemToInventory(slot.ItemId, slot.Count);
            slot.Count = remaining;
            if (slot.Count <= 0) slot.Clear();
        }
        else if (button == MouseButton.Left)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty) return;
                _heldSlot.ItemId = slot.ItemId;
                _heldSlot.Count = slot.Count;
                slot.Clear();
            }
            else
            {
                if (index == 1 &&
                    (ItemRegistry.Instance?.GetItem(_heldSlot.ItemId)?.FuelBurnSeconds ?? 0f) <= 0f)
                {
                    ShowFeedback("That item cannot be used as fuel.");
                    return;
                }

                if (slot.IsEmpty)
                {
                    slot.ItemId = _heldSlot.ItemId;
                    slot.Count = _heldSlot.Count;
                    _heldSlot.Clear();
                }
                else if (slot.ItemId == _heldSlot.ItemId)
                {
                    int maxStack = ItemRegistry.Instance?.GetItem(slot.ItemId)?.MaxStackSize ?? 64;
                    int amount = Mathf.Min(maxStack - slot.Count, _heldSlot.Count);
                    if (amount > 0)
                    {
                        slot.Count += amount;
                        _heldSlot.Count -= amount;
                        if (_heldSlot.Count <= 0) _heldSlot.Clear();
                    }
                }
                else
                {
                    (slot.ItemId, _heldSlot.ItemId) = (_heldSlot.ItemId, slot.ItemId);
                    (slot.Count, _heldSlot.Count) = (_heldSlot.Count, slot.Count);
                }
            }
        }
        else if (button == MouseButton.Right)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty) return;
                int take = Mathf.CeilToInt(slot.Count / 2f);
                _heldSlot.ItemId = slot.ItemId;
                _heldSlot.Count = take;
                slot.Count -= take;
                if (slot.Count <= 0) slot.Clear();
            }
            else
            {
                if (index == 1 &&
                    (ItemRegistry.Instance?.GetItem(_heldSlot.ItemId)?.FuelBurnSeconds ?? 0f) <= 0f)
                {
                    ShowFeedback("That item cannot be used as fuel.");
                    return;
                }

                if (slot.IsEmpty)
                {
                    slot.ItemId = _heldSlot.ItemId;
                    slot.Count = 1;
                    _heldSlot.Count--;
                    if (_heldSlot.Count <= 0) _heldSlot.Clear();
                }
                else if (slot.ItemId == _heldSlot.ItemId)
                {
                    int maxStack = ItemRegistry.Instance?.GetItem(slot.ItemId)?.MaxStackSize ?? 64;
                    if (slot.Count < maxStack)
                    {
                        slot.Count++;
                        _heldSlot.Count--;
                        if (_heldSlot.Count <= 0) _heldSlot.Clear();
                    }
                }
            }
        }

        KilnManager.Instance?.NotifyChanged();
        _kilnPanel.Refresh();
        FireChanged();
        UpdateCursorVisual();
    }

    private void HandleKilnOutputClicked()
    {
        if (_kilnPanel == null || !_heldSlot.IsEmpty) return;
        var slots = KilnManager.Instance?.GetSlots(_kilnPanel.GetKilnPosition());
        if (slots == null || slots.Count < 3 || slots[2].IsEmpty) return;

        _heldSlot.ItemId = slots[2].ItemId;
        _heldSlot.Count = slots[2].Count;
        slots[2].Clear();

        KilnManager.Instance?.NotifyChanged();
        _kilnPanel.Refresh();
        FireChanged();
        UpdateCursorVisual();
    }

    private void HandleToolBenchCenterClicked()
    {
        if (_toolBenchPanel == null)
            return;

        if (!_heldSlot.IsEmpty)
        {
            var item =
                ItemRegistry.Instance.GetItem(
                    _heldSlot.ItemId
                );

            if (item != null &&
                item.HasDurability &&
                ToolCrafting.TryGetRecipe(
                    item,
                    out _,
                    out _,
                    out _))
            {
                if (_toolBenchPanel.LoadExistingTool(
                        _heldSlot))
                {
                    FireChanged();
                    UpdateCursorVisual();
                }
            }

            return;
        }

        _toolBenchPanel.ToggleFamilyPicker();
    }

    private void HandleToolBenchSlotClicked(
        int idx,
        MouseButton button,
        bool shift)
    {
        if (_toolBenchPanel == null)
            return;

        var slot =
            _toolBenchPanel.GetSlot(idx);

        if (slot == null)
            return;

        if (shift &&
            button == MouseButton.Left)
        {
            if (slot.IsEmpty)
                return;

            int leftover =
                AddItemToInventory(
                    slot.ItemId,
                    slot.Count
                );

            int moved =
                slot.Count - leftover;

            slot.Count -= moved;

            if (slot.Count <= 0)
                slot.Clear();

            _toolBenchPanel.RefreshAllVisuals();
            FireChanged();
            UpdateCursorVisual();

            return;
        }

        if (button == MouseButton.Left)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty)
                    return;

                _heldSlot.ItemId =
                    slot.ItemId;

                _heldSlot.Count =
                    slot.Count;

                slot.Clear();
            }
            else
            {
                if (slot.IsEmpty)
                {
                    slot.ItemId =
                        _heldSlot.ItemId;

                    slot.Count =
                        _heldSlot.Count;

                    _heldSlot.Clear();
                }
                else if (slot.ItemId ==
                         _heldSlot.ItemId)
                {
                    int space =
                        _inventory.MaxStackSize -
                        slot.Count;

                    int transfer =
                        Mathf.Min(
                            space,
                            _heldSlot.Count
                        );

                    slot.Count +=
                        transfer;

                    _heldSlot.Count -=
                        transfer;

                    if (_heldSlot.Count <= 0)
                        _heldSlot.Clear();
                }
                else
                {
                    (slot.ItemId, _heldSlot.ItemId) =
                        (_heldSlot.ItemId, slot.ItemId);

                    (slot.Count, _heldSlot.Count) =
                        (_heldSlot.Count, slot.Count);
                }
            }
        }
        else if (button == MouseButton.Right)
        {
            if (_heldSlot.IsEmpty)
            {
                if (slot.IsEmpty)
                    return;

                int half =
                    Mathf.CeilToInt(
                        slot.Count / 2f
                    );

                _heldSlot.ItemId =
                    slot.ItemId;

                _heldSlot.Count =
                    half;

                slot.Count -= half;

                if (slot.Count <= 0)
                    slot.Clear();
            }
            else
            {
                if (!slot.IsEmpty &&
                    slot.ItemId != _heldSlot.ItemId)
                    return;

                if (!slot.IsEmpty &&
                    slot.Count >= _inventory.MaxStackSize)
                    return;

                if (slot.IsEmpty)
                    slot.ItemId =
                        _heldSlot.ItemId;

                slot.Count++;

                _heldSlot.Count--;

                if (_heldSlot.Count <= 0)
                    _heldSlot.Clear();
            }
        }

        _toolBenchPanel.RefreshAllVisuals();
        FireChanged();
        UpdateCursorVisual();
    }

    private void HandleToolBenchOutputClicked(
        MouseButton button,
        bool shift)
    {
        if (_toolBenchPanel == null)
            return;

        if (button != MouseButton.Left)
            return;

        if (!_toolBenchPanel.PeekResult(
                out string peekId,
                out int _))
            return;

        if (!_heldSlot.IsEmpty)
            return;

        if (_toolBenchPanel.TryConsumeOneCraft(
                out string resultId,
                out int resultDurability))
        {
            _heldSlot.ItemId =
                resultId;

            _heldSlot.Count =
                1;

            _heldSlot.CurrentDurability =
                resultDurability;

            FireChanged();
            UpdateCursorVisual();
        }
    }

    private void HandleOutputClicked(
        MouseButton button,
        bool shift)
    {
        if (_craftingPanel == null)
            return;

        if (shift &&
            button == MouseButton.Left)
        {
            int safety = 64;

            while (safety-- > 0)
            {
                if (!_craftingPanel.TryConsumeOneCraft(
                        out string rid,
                        out int rcount))
                    break;

                _survivalProgression?.NotifyCrafted(rid);

                int leftover =
                    AddItemToInventory(
                        rid,
                        rcount
                    );

                if (leftover > 0)
                    break;
            }

            FireChanged();
            return;
        }

        if (button == MouseButton.Left)
        {
            if (!_craftingPanel.PeekResult(
                    out string peekId,
                    out int _))
                return;

            if (!_heldSlot.IsEmpty)
            {
                var outputItem = ItemRegistry.Instance?.GetItem(peekId);
                bool outputIsStackable = outputItem == null || outputItem.IsStackable;

                if (_heldSlot.ItemId != peekId ||
                    !outputIsStackable ||
                    _heldSlot.Count >= _inventory.MaxStackSize)
                    return;
            }

            if (_craftingPanel.TryConsumeOneCraft(
                    out string resultId,
                    out int resultCount))
            {
                _survivalProgression?.NotifyCrafted(resultId);

                if (_heldSlot.IsEmpty)
                {
                    _heldSlot.ItemId = resultId;
                    _heldSlot.Count = resultCount;

                    // Crafted tools are non-stackable and must start with full durability.
                    var resultItem = ItemRegistry.Instance?.GetItem(resultId);
                    if (resultItem != null && !resultItem.IsStackable)
                        _heldSlot.CurrentDurability = resultItem.MaxDurability;
                }
                else
                {
                    int space =
                        _inventory.MaxStackSize -
                        _heldSlot.Count;

                    _heldSlot.Count +=
                        Mathf.Min(
                            space,
                            resultCount
                        );
                }

                FireChanged();
                UpdateCursorVisual();
            }
        }
    }

    private void HandleLearnedCraftClicked(
        string resultId,
        int resultCount)
    {
        _survivalProgression?.NotifyCrafted(resultId);
        var resultItem = ItemRegistry.Instance?.GetItem(resultId);
        bool stackable = resultItem == null || resultItem.IsStackable;
        int durability = resultItem?.MaxDurability ?? 0;

        if (!stackable)
        {
            // Tools need their own slot and a full durability value.
            if (_heldSlot.IsEmpty)
            {
                _heldSlot.ItemId = resultId;
                _heldSlot.Count = 1;
                _heldSlot.CurrentDurability = durability;
            }
            else
            {
                AddItemToInventory(resultId, resultCount, durability);
            }
        }
        else if (!_heldSlot.IsEmpty)
        {
            if (_heldSlot.ItemId != resultId ||
                _heldSlot.Count >= _inventory.MaxStackSize)
            {
                AddItemToInventory(resultId, resultCount);
            }
            else
            {
                int space = _inventory.MaxStackSize - _heldSlot.Count;
                _heldSlot.Count += Mathf.Min(space, resultCount);
            }
        }
        else
        {
            _heldSlot.ItemId = resultId;
            _heldSlot.Count = resultCount;
        }

        FireChanged();
        UpdateCursorVisual();
    }

    // =========================================================================
    // CREATIVE MENU
    // =========================================================================

    private void OnCreativeItemChosen(
        string itemId,
        int count)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return;

        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        int itemStackLimit = item == null || !item.IsStackable
            ? 1
            : Mathf.Max(1, item.MaxStackSize);

        if (count > 1)
        {
            // Shift-click places one full stack directly into inventory.
            AddItemToInventory(itemId, Mathf.Min(count, itemStackLimit));
            // The press began over the catalog; do not let it turn into a
            // drag/shift-transfer when the cursor passes over inventory slots.
            _dragMode = DragMode.None;
            _dragVisited.Clear();
            _dragOrigCount = 0;
        }
        else if (_heldSlot.IsEmpty)
        {
            // Regular creative clicks pick up one item and start a drag.
            _heldSlot.ItemId = itemId;
            _heldSlot.Count = 1;
            _heldSlot.CurrentDurability = item?.MaxDurability ?? 0;
            _heldSlot.CustomName = "";
            _heldFromSlot = -1;
            _dragMode = DragMode.CreativeDrag;
            _dragOrigCount = 1;
            _dragVisited.Clear();
            _dragLastSlot = -1;
            UpdateCursorVisual();
        }

        FireChanged();
    }

    // =========================================================================
    // PROCESS
    // =========================================================================

    public override void _Process(double delta)
{
    UpdateModelTuner();
    UpdateMysteryBoxInteraction((float)delta);
    UpdateMysteryBoxSpin((float)delta);
    UpdatePerkDrink((float)delta);
    if (_perkHudLayer != null)
        _perkHudLayer.Visible = _hudVisible && !_inventoryOpen;
    UpdateGunReload((float)delta);
    UpdateGunAmmoPrompt((float)delta);
    UpdateGunRecoil((float)delta);

    _heldItemThrowTimer = Mathf.Max(0f, _heldItemThrowTimer - (float)delta);
    UpdateFirstPersonArms((float)delta);
    UpdatePlayerHeadLook();
    if (_cameraMode == 0)
        SetFirstPersonCameraPosition(GetFirstPersonCameraWorldPosition((float)delta));
    else
        UpdateThirdPersonCameraAnchor();
    UpdateFirstPersonBodyLegFade((float)delta);
    AimHeldGunAtCrosshair();

    if (_feedbackTimer > 0f)
    {
        _feedbackTimer -= (float)delta;

        if (_feedbackTimer <= 0f &&
            _chatFeedback != null)
        {
            _chatFeedback.Visible = false;
        }
    }

    if (_inventoryOpen && !_skillTreeMode)
        UpdateCraftingProximity();

    if (_kilnPanel != null && _kilnPanel.Visible)
        _kilnPanel.Refresh();

    // Automatically close the crate when the player gets too far away.
    if (_containerOpen)
    {
        Vector3 crateCenter =
            (Vector3)_openedCratePosition +
            new Vector3(0.5f, 0.5f, 0.5f);

        if (GlobalPosition.DistanceTo(crateCenter) > CrateCloseRange)
        {
            CloseCrateOnly();
        }
    }

    if (!_inventoryOpen)
        return;

    var mouse =
        GetViewport().GetMousePosition();

    if (!_heldSlot.IsEmpty &&
        _cursorPanel != null)
    {
        // The floating item icon follows the cursor but must not
        // intercept the mouse when dropping items outside the UI.
        _cursorPanel.MouseFilter = Control.MouseFilterEnum.Ignore;

        _cursorPanel.GlobalPosition =
            mouse -
            new Vector2(
                SlotSize / 2f,
                SlotSize / 2f
            );
    }

    if (_dragMode != DragMode.None)
    {
        int under =
            GetSlotUnderMouse();

        if (under >= 0 &&
            under != _dragLastSlot)
        {
            _dragLastSlot = under;
            OnDragEnterSlot(under);
        }
        else if (under < 0 &&
                 _craftingPanel != null)
        {
            int count =
                _craftingPanel.GetActiveSlotCount();

            for (int i = 0; i < count; i++)
            {
                var panel =
                    _craftingPanel.GetSlotPanel(i);

                if (panel == null)
                    continue;

                if (new Rect2(
                        panel.GlobalPosition,
                        panel.Size
                    ).HasPoint(mouse))
                {
                    int craftId =
                        -(i + 1);

                    if (craftId != _dragLastSlot)
                    {
                        _dragLastSlot = craftId;
                        OnDragEnterCraftSlot(i);
                    }

                    break;
                }
            }
        }
    }
}

    private bool HasClearanceForHeight(float requestedHeight)
    {
        if (_playerCollision == null || _playerCylinder == null)
            return true;

        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return true;

        // Keep a small gap at both ends of the probe. The bottom is lifted
        // slightly above the floor so the supporting surface is not treated
        // as an overhead obstruction.
        const float clearanceTolerance = 0.04f;
        float currentHeight = _playerCylinder.Height;
        var probeShape = new CylinderShape3D
        {
            Radius = _playerCylinder.Radius,
            Height = Mathf.Max(0.1f, requestedHeight - clearanceTolerance * 2f)
        };

        // Align the probe's bottom with the player's feet, regardless of
        // whether the active collider is standing, sneaking, sliding or prone.
        Transform3D probeTransform = _playerCollision.GlobalTransform;
        probeTransform.Origin += Vector3.Up *
            ((requestedHeight - currentHeight) * 0.5f + clearanceTolerance);

        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = probeShape,
            Transform = probeTransform,
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
            Margin = 0f
        };

        return space.IntersectShape(query, 8).Count == 0;
    }

    private bool HasStandingClearance() =>
        HasClearanceForHeight(_standingCapsuleHeight);

    // Sliding can stay low through spaces above one block; a one-block
    // tunnel transitions from slide to the 12px army crawl.
    private bool HasCrawlClearance() =>
        HasClearanceForHeight(CrawlTriggerClearance);

    private void UpdateCrouchCollision()
    {
        if (_playerCollision == null || _playerCylinder == null)
            return;

        if (_isCrouching)
        {
            // Sneak is 23px (one pixel below 1.5 blocks), slide is 14px,
            // and army crawl is 12px high. Crawl is slightly narrower so it
            // fits a one-block tunnel while keeping the feet planted.
            // One extra source-art pixel across the full player footprint.
            // Crawl remains narrower than standing so one-block tunnels still fit.
            float crouchRadius = _isCrawling ? 0.40625f : _standingCylinderRadius;
            _playerCylinder.Radius = crouchRadius;

            float crouchHeight = _isCrawling
                ? 0.75f
                : (_isSliding
                    ? 0.875f
                    : Mathf.Min(1.4375f, _standingCapsuleHeight - 0.5f));
            crouchHeight = Mathf.Max(crouchHeight, crouchRadius * 2f);
            _playerCylinder.Height = crouchHeight;
            float centerDrop = (_standingCapsuleHeight - crouchHeight) * 0.5f;
            _playerCollision.Position = _standingCollisionPosition +
                                        Vector3.Down * centerDrop;
        }
        else
        {
            _playerCylinder.Radius = _standingCylinderRadius;
            _playerCylinder.Height = _standingCapsuleHeight;
            _playerCollision.Position = _standingCollisionPosition;
        }
    }

    // =========================================================================
    // PHYSICS
    // =========================================================================

    public override void _PhysicsProcess(double delta)
{
    float dt = (float)delta;
    if (_deathHandled)
    {
        if (_playerDeathRagdoll != null && GodotObject.IsInstanceValid(_playerDeathRagdoll))
            GlobalPosition = _playerDeathRagdoll.GlobalPosition;
        UpdateDeathRagdollPresentation(dt);
        return;
    }
    if (_isDowned)
    {
        UpdateDownedState(dt);
        return;
    }
    UpdateDownedReviveInteraction(dt);
    ResolvePendingFirstPersonCameraPosition();
    Vector3 statsFrameStartPosition = GlobalPosition;
    if (Input.IsActionJustPressed("toggle_sneak"))
        _toggleSneakActive = !_toggleSneakActive;

    _placeSwingTimer = Mathf.Max(0f, _placeSwingTimer - dt);
    _breakSwingTimer = Mathf.Max(0f, _breakSwingTimer - dt);

    // The RayCast3D is a child of the active camera, so keep its local
    // direction exactly on the camera's -Z axis (the screen-centre crosshair).
    // Limit its endpoint to the five-unit interaction sphere around the player
    // so third-person zoom does not increase the player's reach.
    if (_rayCast != null && _playerCamera?.GetCamera() is Camera3D interactionCamera)
    {
        Vector3 interactionOrigin = GlobalPosition + Vector3.Up * 0.6f;
        Vector3 cameraOffset = interactionCamera.GlobalPosition - interactionOrigin;
        Vector3 aimDirection = -interactionCamera.GlobalTransform.Basis.Z;

        float projection = cameraOffset.Dot(aimDirection);
        float discriminant = projection * projection + 25f - cameraOffset.LengthSquared();

        if (discriminant > 0f)
        {
            float rayLength = -projection + Mathf.Sqrt(discriminant);
            _rayCast.TargetPosition = new Vector3(0f, 0f, -rayLength);
        }
        else
        {
            // The camera's centre ray does not pass through the player's
            // interaction range, so it must not hit something out of reach.
            _rayCast.TargetPosition = Vector3.Zero;
        }

        _rayCast.ForceRaycastUpdate();
    }

    UpdateCampfireInteraction(dt);
    UpdatePerkMachineInteraction(dt);
    UpdateWallChalkInteraction(dt);
    UpdateBarricadeInteraction(dt);
    UpdateSmgAutoFire(dt);
    UpdateCorpseGrab(dt);
    UpdateClimbPrompt();
    UpdateDebrisPrompt();
    UpdateBlockOutline();
    UpdateDeathCrossHover();

    if (_isBreaking)
        SyncBreakOverlayPosition();

    // Repeat ordinary block placement while right mouse remains held.
    // Context interactions above clear _isPlacing and therefore remain single-shot.
    if (_isPlacing)
    {
        bool canContinuePlacing =
            Input.IsMouseButtonPressed(MouseButton.Right) &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true && !IsMounted &&
            GameModeManager.Instance?.IsStory != true;

        if (!canContinuePlacing)
        {
            _isPlacing = false;
            _placeTimer = 0f;
        }
        else
        {
            _placeTimer += dt;
            if (_placeTimer >= PlaceInterval)
            {
                _placeTimer -= PlaceInterval;
                TryPlaceBlock();
            }
        }
    }

    if (_stats == null ||
        _stats.IsDead)
        return;

    UpdatePlayerFallAndVoidDamage(dt);
    UpdateFireDamage(dt);
    UpdateTerrainStuck(dt);

    _webContactCheckTimer -= dt;
    if (_webContactCheckTimer <= 0f)
    {
        _touchingWeb = IsPlayerTouchingWeb();
        _webContactCheckTimer = 0.1f;
    }

    if (_chatOpen)
    return;

    if (HandleCampfireRestMovement())
        return;

// =========================================================
// CONTINUOUS BLOCK MINING
// =========================================================

if (_isBreaking)
{
    if (_inventoryOpen ||
        _creativeMenuOpen ||
        IsMounted)
    {
        _isBreaking = false;
        ResetBreak();
    }
    else
    {
        _breakTimer += dt;

        float miningInterval = GetCurrentMiningInterval();
        if (_breakTimer >= miningInterval)
        {
            _breakTimer -= miningInterval;
            TryBreakBlock();
        }
    }
}

// =========================================================
// MOUNTED
// =========================================================
    if (IsMounted)
    {
        if (Input.IsActionJustPressed("crouch") ||
            Input.IsActionJustPressed("toggle_sneak"))
        {
            Mob mob = _mountedMob;

            _mountedMob = null;

            if (mob != null &&
                IsInstanceValid(mob))
            {
                Vector3 mobPosition =
                    mob.GlobalPosition;

                Vector3 dismountRight =
                    mob.GlobalTransform.Basis.X;

                dismountRight.Y = 0f;

                if (dismountRight.LengthSquared() > 0.0001f)
                    dismountRight = dismountRight.Normalized();
                else
                    dismountRight = Vector3.Right;

                mob.StopRiding();

                Vector3 safePosition;

                if (TryGetSafeDismountPosition(
                        mob,
                        mobPosition,
                        dismountRight,
                        out safePosition))
                {
                    GlobalPosition = safePosition;
                }
                else
                {
                    GlobalPosition =
                        mobPosition +
                        new Vector3(0f, 0.5f, 0f);
                }
            }

            if (_playerCollision != null)
                _playerCollision.Disabled = false;

            Velocity = Vector3.Zero;
            return;
        }

        if (Input.IsActionJustPressed("jump"))
        {
            _mountedMob.JumpFromPlayer(
                JumpVelocity
            );
        }

        Vector2 mountInput =
            Input.GetVector(
                "move_left",
                "move_right",
                "move_forward",
                "move_back"
            );

        Vector3 forward =
            -_playerCamera.GlobalTransform.Basis.Z;

        Vector3 right =
            _playerCamera.GlobalTransform.Basis.X;

        forward.Y = 0f;
        right.Y = 0f;

        if (forward.LengthSquared() > 0.0001f)
            forward = forward.Normalized();

        if (right.LengthSquared() > 0.0001f)
            right = right.Normalized();

        Vector3 mountDirection =
            (
                right * mountInput.X +
                forward * -mountInput.Y
            );

        if (mountDirection.LengthSquared() > 0.0001f)
            mountDirection = mountDirection.Normalized();
        else
            mountDirection = Vector3.Zero;

        bool mountSprinting =
            Input.IsActionPressed("sprint");

        _mountedMob.DriveFromPlayer(
            mountDirection,
            mountSprinting
        );

        // Keep player attached to the mount.
        GlobalPosition =
            _mountedMob.GetMountPosition();

        Velocity = Vector3.Zero;

        return;
    }

    // =========================================================
    // NORMAL PLAYER MOVEMENT
    // =========================================================

    CheckWaterStatus();
    _stats?.SetStaminaActivity(_isClimbing && !_isOnLadder);

    // Minecraft-style ladder climbing only begins at the actual wall-mounted
    // face, not anywhere inside the ladder's voxel. Mouse-look stays free.
    if (!_isClimbing && !_isCrawling && !_isFlying && !IsMounted && !_isInWater &&
        TryGetLadderContact(out Vector3 ladderNormal))
    {
        Vector2 ladderInput = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        // Ladder controls are input-based, not compass-side based:
        // W/forward or Space mounts and starts climbing from either side.
        if (ladderInput.Y < -0.05f || Input.IsActionPressed("jump"))
        {
            StartLadderClimbing(ladderNormal);
        }
        else if (Velocity.Y < -3f)
        {
            // Even without active input, contact with a ladder cushions descent
            // to Minecraft's normal ladder fall speed.
            Velocity = new Vector3(Velocity.X, -3f, Velocity.Z);
        }
    }

    if (_isClimbing)
    {
        bool wasLadderClimbing = _isOnLadder;
        HandleClimbing(dt);

        // Free climbing keeps its existing dedicated movement path. A ladder
        // detach falls through into normal movement immediately this frame.
        if (!wasLadderClimbing || _isClimbing)
            return;
    }

    Vector3 velocity = Velocity;

    // ---------------------------------------------------------
    // FLYING
    // ---------------------------------------------------------

    if (_isFlying)
    {
        _isSprinting =
            Input.IsActionPressed("sprint");

        _isCrouching =
            Input.IsActionPressed("crouch") || _toggleSneakActive;

        HandleFlyMovement(
            dt,
            ref velocity
        );

        if (_touchingWeb)
        {
            velocity.X *= 0.5f;
            velocity.Z *= 0.5f;
        }

        StopAtUnloadedChunkBoundary(ref velocity, dt);
        Velocity = velocity;

        MoveAndSlide();

        return;
    }

    // ---------------------------------------------------------
    // GRAVITY
    // ---------------------------------------------------------

    if (!IsOnFloor())
    {
        if (_isInWater)
        {
            velocity.Y =
                Mathf.MoveToward(
                    velocity.Y,
                    -2f,
                    _gravity * 0.25f * dt
                );
        }
        else
        {
            velocity.Y -=
                _gravity * dt;
        }
    }
    else
    {
        _hasDoubleJumped = false;
        _isCrouchJumping = false;
    }

    // ---------------------------------------------------------
    // MOVEMENT INPUT
    // ---------------------------------------------------------

    Vector2 inputDir =
        Input.GetVector(
            "move_left",
            "move_right",
            "move_forward",
            "move_back"
        );

    Vector3 direction =
        (
            Transform.Basis *
            new Vector3(
                inputDir.X,
                0f,
                inputDir.Y
            )
        );

    if (direction.LengthSquared() > 0.0001f)
        direction = direction.Normalized();
    else
        direction = Vector3.Zero;

    // ---------------------------------------------------------
    // CROUCH / SPRINT
    // ---------------------------------------------------------

    bool jumpPressedForCrawl =
        _isCrawling && Input.IsActionJustPressed("jump");

    if (jumpPressedForCrawl)
    {
        // Jump requests an exit; it is never a jump impulse while crawling.
        // If the player is still under a ceiling, remember the request and
        // stand automatically as soon as the full standing shape fits.
        _crawlExitRequested = true;
    }

    if (_isCrawling && _crawlExitRequested && HasStandingClearance())
    {
        _isCrawling = false;
        _crawlExitRequested = false;
        _isSliding = false;
        _pilotSlideTime = 0f;
    }

    bool wantsCrouch =
        _isCrawling ||
        Input.IsActionPressed("crouch") ||
        _toggleSneakActive;

    // Only a true one-block opening switches from sneak into the 12px crawl.
    // A 1.5-block (24px) opening remains a normal 23px crouch.
    if (wantsCrouch && !_isCrawling && !HasCrawlClearance())
    {
        _isCrawling = true;
        _crawlExitRequested = false;
    }

    // Never expand the player's collision shape into a ceiling. Keep the
    // crouched pose until a full standing cylinder fits at the current spot.
    if (!wantsCrouch && _isCrouching && !HasStandingClearance())
        wantsCrouch = true;

    _isCrouching = wantsCrouch;
    UpdateCrouchCollision();

    // Holding crouch briefly on the ground winds up a stronger jump.
    if (Input.IsActionPressed("crouch") && IsOnFloor())
        _crouchChargeTime = Mathf.Min(
            _crouchChargeTime + dt,
            CrouchJumpChargeDuration
        );
    else if (!_isCrouching)
        _crouchChargeTime = 0f;

    _isSprinting =
        Input.IsActionPressed("sprint") &&
        !_isCrouching &&
        direction.LengthSquared() > 0.0001f;

    float moveSpeed = _isCrawling
        ? CrawlSpeed
        : (_isCrouching
            ? CrouchSpeed
            : (_isSprinting ? SprintSpeed : WalkSpeed));
    // ---------------------------------------------------------
    // HORIZONTAL MOVEMENT
    // ---------------------------------------------------------

    // Press C while sprinting to start a slide. The slide carries momentum
    // until it either ends normally or enters a one-block crawl passage.
    if (!_isCrawling && Input.IsActionJustPressed("slide"))
        TryStartPilotSlide(ref velocity, direction);

    if (_isSliding)
    {
        _isCrouching = true;
        UpdateCrouchCollision();

        // Detect the low passage while the short slide collider is already
        // active. Entering crawl changes the pose/state, not the body height.
        if (!HasCrawlClearance())
        {
            _isCrawling = true;
            _crawlExitRequested = false;
            _isSliding = false;
            _pilotSlideTime = 0f;
            _isCrouching = true;
            UpdateCrouchCollision();
        }
        else
        {
            ApplyPilotSlide(ref velocity, direction, dt);
        }

        if (!_isSliding && !_isCrawling)
        {
            _isCrouching =
                Input.IsActionPressed("crouch") || _toggleSneakActive;
            if (!_isCrouching && !HasStandingClearance())
                _isCrouching = true;
            UpdateCrouchCollision();
        }
    }

    if (_isCrawling)
    {
        _isCrouching = true;
        UpdateCrouchCollision();
        moveSpeed = CrawlSpeed;
    }

    if (!_isSliding)
    {
        // Preserve normal acceleration/friction while bringing slide momentum
        // down smoothly to the slower crawl speed after entering the tunnel.
        Vector3 horizontalVelocity = new Vector3(velocity.X, 0f, velocity.Z);
        float acceleration = IsOnFloor() ? 26f : 8.5f;
        float friction = IsOnFloor() ? 22f : 1.6f;
        Vector3 targetHorizontal = direction * moveSpeed;
        horizontalVelocity = direction != Vector3.Zero
            ? horizontalVelocity.MoveToward(targetHorizontal, acceleration * dt)
            : (IsOnFloor()
                ? Vector3.Zero
                : horizontalVelocity.MoveToward(Vector3.Zero, friction * dt));
        velocity.X = horizontalVelocity.X;
        velocity.Z = horizontalVelocity.Z;
    }

    // ---------------------------------------------------------
    // PILOT WALL RUN
    // ---------------------------------------------------------

    ApplyPilotWallRun(ref velocity, direction, dt);

    // ---------------------------------------------------------
    // JUMP
    // ---------------------------------------------------------

    if (!jumpPressedForCrawl &&
        Input.IsActionJustPressed("jump") && !HandlePilotJump(ref velocity))
    {
        if (IsOnFloor())
        {
            bool useCrouchJump =
                _isCrouching &&
                _crouchChargeTime >= CrouchJumpChargeDuration;

            // 1.5x jump height requires sqrt(1.5) times the launch velocity.
            bool slideJump = _isSliding;
            velocity.Y = slideJump
                ? JumpVelocity * 1.22f
                : (useCrouchJump
                    ? JumpVelocity * Mathf.Sqrt(1.5f)
                    : JumpVelocity);
            _jumpHoldTime = 0f;

            if (slideJump)
            {
                // Keep the slide's horizontal momentum and add a small
                // forward carry into the Titanfall-style slide jump.
                Vector3 horizontal = new Vector3(velocity.X, 0f, velocity.Z);
                if (horizontal.LengthSquared() > 0.01f)
                {
                    horizontal *= 1.10f;
                    velocity.X = horizontal.X;
                    velocity.Z = horizontal.Z;
                }
                _isSliding = false;
                _pilotSlideTime = 0f;
            }

            _isCrouchJumping = useCrouchJump;
            _crouchChargeTime = 0f;
            _hasDoubleJumped = false;
        }
        else if (CanDoubleJump &&
                 !_hasDoubleJumped)
        {
            // Pilot double jump: a stronger second impulse while
            // preserving the horizontal momentum from the first jump.
            velocity.Y = JumpVelocity * 1.18f;
            _hasDoubleJumped = true;
        }
        else if (_isInWater)
        {
            velocity.Y =
                JumpVelocity;
        }
    }

    // Holding jump briefly softens gravity near take-off. Releasing jump
    // immediately restores normal gravity, giving the player control over
    // short hops and fuller Titanfall-style jumps.
    if (!IsOnFloor() && velocity.Y > 0f &&
        Input.IsActionPressed("jump") && _jumpHoldTime < JumpHoldDuration)
    {
        float holdStep = Mathf.Min(dt, JumpHoldDuration - _jumpHoldTime);
        velocity.Y += _gravity * 0.45f * holdStep;
        _jumpHoldTime += holdStep;
    }
    else if (!Input.IsActionPressed("jump") || velocity.Y <= 0f)
    {
        _jumpHoldTime = JumpHoldDuration;
    }

    if (IsOnFloor())
        _jumpHoldTime = 0f;

    // ---------------------------------------------------------
    // GLIDING
    // ---------------------------------------------------------

    _isGliding =
        CanGlide &&
        !_isInWater &&
        !IsOnFloor() &&
        Input.IsActionPressed("jump") &&
        velocity.Y < 0f;

    if (_isGliding)
    {
        velocity.Y =
            Mathf.Max(
                velocity.Y,
                -2f
            );
    }

    // ---------------------------------------------------------
    // WATER MOVEMENT
    // ---------------------------------------------------------

    if (_isInWater)
    {
        velocity.Y =
            Mathf.MoveToward(
                velocity.Y,
                0f,
                _gravity * 0.5f * dt
            );

        if (Input.IsActionPressed("jump"))
        {
            velocity.Y =
                JumpVelocity * 0.75f;
        }
    }

    // Flowing water carries the player in its travel direction.
    ChunkManager liquidWorld = GetTree().Root.FindChild(
        "ChunkManager", true, false) as ChunkManager;
    if (liquidWorld != null)
    {
        Vector3I liquidPos = new Vector3I(
            Mathf.FloorToInt(GlobalPosition.X),
            Mathf.FloorToInt(GlobalPosition.Y + 0.5f),
            Mathf.FloorToInt(GlobalPosition.Z));
        Vector3 flow = liquidWorld.GetLiquidFlowVectorAtWorld(liquidPos);
        if (flow.LengthSquared() > 0.001f)
            velocity += flow * 1.25f;
    }

    // Sneak edge protection is temporarily disabled. Its voxel-floor
    // probes were incorrectly reducing horizontal velocity to zero on
    // ordinary ground; restore reliable crouch movement first.

    if (AdvancePilotMantle(dt))
    {
        Velocity = Vector3.Zero;
        return;
    }

    // Let the player walk naturally onto half-height voxel ledges.
    TryWalkUpHalfBlock(ref velocity, dt);

    // A short independent impulse keeps hit knockback readable even
    // while normal movement input and ground friction are being applied.
    if (_damageKnockbackVelocity.LengthSquared() > 0.0001f)
    {
        velocity += _damageKnockbackVelocity;
        _damageKnockbackVelocity =
            _damageKnockbackVelocity.MoveToward(
                Vector3.Zero,
                12f * dt
            );
    }

    // Apply web drag after all movement abilities have contributed velocity,
    // so walking, sprinting, sliding, and wall-running are consistently slowed.
    if (_touchingWeb)
    {
        velocity.X *= 0.5f;
        velocity.Z *= 0.5f;
    }

    StopAtUnloadedChunkBoundary(ref velocity, dt);
    Velocity = velocity;

    MoveAndSlide();

    if (_worldStats != null)
    {
        double travelled = new Vector2(
            GlobalPosition.X - statsFrameStartPosition.X,
            GlobalPosition.Z - statsFrameStartPosition.Z
        ).Length();
        _worldStats.RecordMovement(travelled, _isCrouching, dt);
    }
}

private bool TryWalkUpHalfBlock(ref Vector3 velocity, float dt)
{
    // Allow up to 12 texture pixels of step-up height. Keep a small
    // extra probe lift so the raised collision shape can clear slab edges;
    // the final snap is still limited to the measured ledge height.
    const float maxStepHeight = 12f / 16f;
    const float stepClearance = 1f / 16f;
    const float stepLiftHeight = maxStepHeight + stepClearance;
    const float groundProbeDistance = 0.1875f;

    Vector3 horizontalVelocity = new Vector3(velocity.X, 0f, velocity.Z);
    if (_isFlying || _isInWater || IsMounted || _isClimbing ||
        _isCrouching || _isSliding || _isCrawling || _playerCollision == null ||
        velocity.Y > 0.05f || horizontalVelocity.LengthSquared() < 0.0025f)
        return false;

    bool grounded = IsOnFloor();
    if (!grounded)
    {
        KinematicCollision3D groundContact = new KinematicCollision3D();
        grounded = TestMove(GlobalTransform, Vector3.Down * groundProbeDistance, groundContact) &&
                   groundContact.GetNormal().Y >= 0.6f;
    }
    if (!grounded)
        return false;

    Vector3 direction = horizontalVelocity.Normalized();
    float probeDistance = Mathf.Max(horizontalVelocity.Length() * dt + 0.0625f, 0.125f);
    Vector3 probeMotion = direction * probeDistance;

    // Only engage when the player's current collision shape is blocked.
    if (!TestMove(GlobalTransform, probeMotion))
        return false;

    Transform3D raised = GlobalTransform;
    raised.Origin += Vector3.Up * stepLiftHeight;

    // If the raised shape still hits something, this is too tall or blocked
    // overhead: leave the normal collision response untouched.
    if (TestMove(raised, probeMotion))
        return false;

    Transform3D destination = raised;
    destination.Origin += probeMotion;

    KinematicCollision3D floorCollision = new KinematicCollision3D();
    if (!TestMove(destination, Vector3.Down * (stepLiftHeight + groundProbeDistance), floorCollision))
        return false;

    if (floorCollision.GetNormal().Y < 0.6f)
        return false;

    float downTravel = Mathf.Abs(floorCollision.GetTravel().Y);
    float actualRise = stepLiftHeight - downTravel;
    if (actualRise < 0.04f || actualRise > maxStepHeight)
        return false;

    // Snap by only the measured obstacle height. No upward velocity is
    // added, so this does not behave like a jump or launch the player.
    GlobalPosition += Vector3.Up * actualRise;
    velocity.Y = 0f;
    return true;
}

private void UpdatePlayerFallAndVoidDamage(float dt)
{
    if (_isFlying || IsMounted)
    {
        _fallDamageTracking = false;
        _voidDamageTimer = 0f;
        return;
    }

    // The bedrock layer occupies Y=0 through Y=3 in normal worlds.
    // Being below Y=0 means the player has fallen through the bottom.
    if (GlobalPosition.Y < 0f)
    {
        _voidDamageTimer += dt;
        while (_voidDamageTimer >= 1f)
        {
            _voidDamageTimer -= 1f;
            TakeDamage(VoidDamagePerSecond, null, "The void");
        }
    }
    else
    {
        _voidDamageTimer = 0f;
    }

    bool grounded = IsOnFloor();
    if (!grounded)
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
            TakeDamage(damage, null, "Fall damage");
    }

    _fallDamageTracking = false;
}

private void UpdateFireDamage(float dt)
{
    bool inFire = IsPlayerTouchingFire();
    if (inFire)
        _burningTimer = 2f;
    else
        _burningTimer = Mathf.Max(0f, _burningTimer - dt);

    // Keep receiving burn ticks for the full burning duration after leaving
    // the flame. Reset the accumulator only once the burning effect expires.
    if (_burningTimer > 0f)
    {
        _fireDamageTimer += dt;
        while (_fireDamageTimer >= 0.5f)
        {
            _fireDamageTimer -= 0.5f;
            TakeDamage(2f, null, "Fire");
            if (_stats == null || !_stats.IsDead)
                ApplyDamageImpulse(Vector3.Up, 0f, 1.25f);
        }
    }
    else
    {
        _fireDamageTimer = 0f;
    }

    if (_burningEffect != null && IsInstanceValid(_burningEffect))
        _burningEffect.SetBurning(_burningTimer > 0f);
}

private bool IsPlayerTouchingFire()
{
    ChunkManager world = ChunkManager.Instance;
    if (world == null)
        return false;

    // Count the block immediately beneath the feet as contact too. This
    // catches standing directly on a partially stacked campfire, whose
    // flame planes reach the top surface but whose solid logs do not overlap
    // the usual body-centre sampling points.
    Vector3I feetCell = new(
        Mathf.FloorToInt(GlobalPosition.X),
        Mathf.FloorToInt(GlobalPosition.Y - 0.91f),
        Mathf.FloorToInt(GlobalPosition.Z));
    BlockState feetBlock = world.GetBlockAtWorld(feetCell);
    if (feetBlock.BlockId == "fire" ||
        (CampfireUtils.IsLit(feetBlock) && CampfireUtils.GetLogCount(feetBlock) < 8))
        return true;

    // Test the player's actual horizontal footprint, not only the centre
    // column. A flame placed against the side of the player can overlap the
    // capsule while the centre column remains in the neighbouring block.
    // Player's CharacterBody origin is at the centre of its 1.8-block collider.
    float[] sampleHeights = { -0.75f, -0.25f, 0.25f, 0.75f };
    float[] footprintOffsets = { -0.32f, 0f, 0.32f };
    foreach (float height in sampleHeights)
    foreach (float offsetX in footprintOffsets)
    foreach (float offsetZ in footprintOffsets)
    {
        Vector3 sample = GlobalPosition + new Vector3(offsetX, height, offsetZ);
        BlockState block = world.GetBlockAtWorld(new Vector3I(
            Mathf.FloorToInt(sample.X),
            Mathf.FloorToInt(sample.Y),
            Mathf.FloorToInt(sample.Z)));
        if (block.BlockId == "fire")
            return true;

        // Partial lit kindling piles burn the player; a full eight-log
        // stack keeps its flame safely above the standing player's feet.
        if (CampfireUtils.IsLit(block) && CampfireUtils.GetLogCount(block) < 8)
            return true;
    }
    return false;
}

private void UpdateTerrainStuck(float dt)
{
    if (_isFlying || IsMounted)
    {
        _terrainDamageTimer = 0f;
        return;
    }

    // Do not use upward recovery while entering or moving through a low
    // passage. The old fixed-height voxel sample could see the ceiling above
    // a crouched collider and incorrectly teleport the player upward.
    bool lowStanceRequested =
        _isCrouching || _isSliding || _isCrawling ||
        Input.IsActionPressed("crouch") ||
        Input.IsActionPressed("slide") ||
        _toggleSneakActive;
    if (lowStanceRequested)
    {
        _terrainDamageTimer = 0f;
        return;
    }

    if (_playerCollision == null || _playerCylinder == null)
    {
        _terrainDamageTimer = 0f;
        return;
    }

    PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
    if (space == null)
    {
        _terrainDamageTimer = 0f;
        return;
    }

    // Probe the actual active collider, trimmed slightly at the top, bottom,
    // and sides. This avoids treating a supporting floor, a half-block's
    // empty lower/upper half, or a nearby wall as being inside the player.
    var embeddedProbe = new CylinderShape3D
    {
        Radius = Mathf.Max(0.08f, _playerCylinder.Radius - 0.08f),
        Height = Mathf.Max(0.1f, _playerCylinder.Height - 0.12f)
    };

    var query = new PhysicsShapeQueryParameters3D
    {
        Shape = embeddedProbe,
        Transform = _playerCollision.GlobalTransform,
        CollisionMask = CollisionMask,
        Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        Margin = 0f
    };

    bool embeddedInTerrain = space.IntersectShape(query, 8).Count > 0;
    if (!embeddedInTerrain)
    {
        _terrainDamageTimer = 0f;
        return;
    }

    _terrainDamageTimer += dt;

    // Only standing players use the vertical recovery path above. At this
    // point the central portion of the active standing collider is genuinely
    // intersecting terrain, rather than merely occupying the same voxel cell.
    for (int step = 1; step <= 12; step++)
    {
        Transform3D candidate = GlobalTransform;
        candidate.Origin += Vector3.Up * (step * 0.125f);
        if (!TestMove(candidate, Vector3.Up * 0.015f))
        {
            GlobalTransform = candidate;
            Velocity = new Vector3(Velocity.X, Mathf.Max(0f, Velocity.Y), Velocity.Z);
            // Preserve the elapsed trapped time as proportional damage even
            // when the upward recovery frees the player before a full second.
            if (_terrainDamageTimer > 0f)
                TakeDamage(4f * _terrainDamageTimer, null, "Crushed by terrain");
            _terrainDamageTimer = 0f;
            return;
        }
    }

    if (_terrainDamageTimer >= 1f)
    {
        _terrainDamageTimer -= 1f;
        TakeDamage(4f, null, "Crushed by terrain");
    }
}

private void ApplySneakEdgeProtection(ref Vector3 velocity, float delta)
{
    if (!_isCrouching || _isSliding || !IsOnFloor() || delta <= 0f ||
        _playerCollision == null || _playerCylinder == null)
        return;

    Vector3 horizontalVelocity = new Vector3(velocity.X, 0f, velocity.Z);
    float requestedDistance = horizontalVelocity.Length() * delta;
    if (requestedDistance <= 0.0001f)
        return;

    Vector3 moveDirection = horizontalVelocity.Normalized();
    float safeDistance = requestedDistance;

    // Check the actual ground beneath the capsule footprint at the proposed
    // destination. TestMove only reports collisions along a movement sweep;
    // it is not a reliable "ground exists underneath" test for an edge.
    if (!HasSneakGroundSupport(GlobalTransform))
    {
        // If this terrain does not provide reliable probe hits, leave normal
        // movement alone rather than trapping the player in place.
        return;
    }

    Transform3D candidateTransform = GlobalTransform;
    candidateTransform.Origin += moveDirection * requestedDistance;

    if (!HasSneakGroundSupport(candidateTransform))
    {
        float low = 0f;
        float high = requestedDistance;

        // Binary-search the furthest position that still has ground under
        // the whole sampled footprint, including diagonal block corners.
        for (int i = 0; i < 10; i++)
        {
            float middle = (low + high) * 0.5f;
            candidateTransform = GlobalTransform;
            candidateTransform.Origin += moveDirection * middle;

            if (HasSneakGroundSupport(candidateTransform))
                low = middle;
            else
                high = middle;
        }

        safeDistance = low;
    }

    // Leave a small safety margin so the capsule does not balance exactly
    // on the last supported sample.
    safeDistance = Mathf.Max(0f, safeDistance - 0.025f);
    float safeFraction = Mathf.Clamp(safeDistance / requestedDistance, 0f, 1f);
    velocity.X *= safeFraction;
    velocity.Z *= safeFraction;
}

private bool HasSneakGroundSupport(Transform3D playerTransform)
{
    if (_playerCollision == null || _playerCylinder == null)
        return false;

    PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
    if (space == null)
        return false;

    Vector3 capsuleCenter = playerTransform * _playerCollision.Position;
    float footY = capsuleCenter.Y - (_playerCylinder.Height * 0.5f);
    float sampleRadius = _playerCylinder.Radius * 0.78f;

    // Nine downward rays cover the centre and the capsule's outer footprint.
    // Starting slightly above the feet also accommodates small floor steps.
    Vector3[] sampleOffsets =
    {
        Vector3.Zero,
        new Vector3(sampleRadius, 0f, 0f),
        new Vector3(-sampleRadius, 0f, 0f),
        new Vector3(0f, 0f, sampleRadius),
        new Vector3(0f, 0f, -sampleRadius),
        new Vector3(sampleRadius * 0.7071f, 0f, sampleRadius * 0.7071f),
        new Vector3(-sampleRadius * 0.7071f, 0f, sampleRadius * 0.7071f),
        new Vector3(sampleRadius * 0.7071f, 0f, -sampleRadius * 0.7071f),
        new Vector3(-sampleRadius * 0.7071f, 0f, -sampleRadius * 0.7071f)
    };

    int supportedSamples = 0;

    foreach (Vector3 offset in sampleOffsets)
    {
        Vector3 rayStart = new Vector3(
            capsuleCenter.X + offset.X,
            footY + 0.55f,
            capsuleCenter.Z + offset.Z);
        Vector3 rayEnd = new Vector3(
            rayStart.X,
            footY - 0.4f,
            rayStart.Z);

        var query = PhysicsRayQueryParameters3D.Create(
            rayStart,
            rayEnd,
            CollisionMask);
        query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };

        if (space.IntersectRay(query).Count > 0)
            supportedSamples++;
    }

    // A majority of the capsule footprint must remain over solid ground.
    // Requiring all nine rays made ordinary crouch movement stop entirely
    // on uneven voxel terrain and at tiny gaps between adjacent blocks.
    return supportedSamples >= 5;
}

private bool TryGetSafeDismountPosition(
    Mob mob,
    Vector3 mobPosition,
    Vector3 dismountRight,
    out Vector3 safePosition)
{
    safePosition = mobPosition;

    if (_playerCollision == null ||
        _playerCollision.Shape == null)
    {
        safePosition =
            mobPosition +
            dismountRight * 1.5f +
            new Vector3(0f, 0.5f, 0f);

        return true;
    }

    Vector3 upOffset =
        new Vector3(0f, 0.5f, 0f);

    Vector3 forward =
        -mob.GlobalTransform.Basis.Z;

    forward.Y = 0f;

    if (forward.LengthSquared() > 0.0001f)
        forward = forward.Normalized();
    else
        forward = Vector3.Forward;

    // Try several positions in order.
    Vector3[] candidates =
    {
        // Normal dismount.
        mobPosition +
            dismountRight * 1.5f +
            upOffset,

        // Other side of the mob.
        mobPosition -
            dismountRight * 1.5f +
            upOffset,

        // Slightly farther right.
        mobPosition +
            dismountRight * 2.0f +
            upOffset,

        // Slightly farther left.
        mobPosition -
            dismountRight * 2.0f +
            upOffset,

        // Front.
        mobPosition +
            forward * 1.5f +
            upOffset,

        // Behind.
        mobPosition -
            forward * 1.5f +
            upOffset
    };

    PhysicsDirectSpaceState3D spaceState =
        GetWorld3D().DirectSpaceState;

    foreach (Vector3 candidate in candidates)
    {
        PhysicsShapeQueryParameters3D query =
            new PhysicsShapeQueryParameters3D();

        query.Shape =
            _playerCollision.Shape;

        query.Transform =
            new Transform3D(
                GlobalTransform.Basis,
                candidate
            ) *
            _playerCollision.Transform;

        query.CollisionMask =
            CollisionMask;

        query.CollideWithAreas = false;
        query.CollideWithBodies = true;

        // Ignore the player itself.
        query.Exclude.Add(
            GetRid()
        );

        // Ignore the mount itself.
        if (mob != null &&
            IsInstanceValid(mob))
        {
            query.Exclude.Add(
                mob.GetRid()
            );
        }

        var hits =
            spaceState.IntersectShape(
                query,
                1
            );

        if (hits.Count == 0)
        {
            safePosition = candidate;
            return true;
        }
    }

    return false;
}
// =========================================================================
// MOUNTING
// =========================================================================

private Mob GetMobUnderCrosshair()
{
    if (_rayCast == null ||
        !_rayCast.IsColliding())
    {
        return null;
    }

    Node node =
        _rayCast.GetCollider() as Node;

    while (node != null)
    {
        if (node is Mob mob)
            return mob;

        node = node.GetParent();
    }

    return null;
}
    // =========================================================================
    // INPUT
    // =========================================================================

   
    private bool TryRightClickHarvestCrop()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
            return false;

        var gm = GameModeManager.Instance;
        if (gm != null && gm.IsStory)
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
            return false;

        Vector3 localPosition =
            _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.5f -
            chunk.GlobalPosition;

        int bx = Mathf.FloorToInt(localPosition.X);
        int by = Mathf.FloorToInt(localPosition.Y);
        int bz = Mathf.FloorToInt(localPosition.Z);

        if (bx < 0 || bx >= Chunk.SIZE ||
            by < 0 || by >= Chunk.HEIGHT ||
            bz < 0 || bz >= Chunk.SIZE)
            return false;

        Vector3I worldPosition = new Vector3I(
            chunk.ChunkPosition.X * Chunk.SIZE + bx,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + by,
            chunk.ChunkPosition.Z * Chunk.SIZE + bz
        );

        bool hasCornSeed = false;
        int cornSeedSlot = -1;

        for (int i = 0; i < _inventory.Slots.Length; i++)
        {
            InventorySlot slot = _inventory.Slots[i];
            if (slot != null && !slot.IsEmpty && slot.ItemId == "corn_seed")
            {
                hasCornSeed = true;
                cornSeedSlot = i;
                break;
            }
        }

        if (CropManager.Instance == null ||
            !CropManager.Instance.TryRightClickHarvest(
                worldPosition,
                hasCornSeed,
                out string harvestItem,
                out int harvestCount,
                out bool consumeCornSeed))
            return false;

        if (consumeCornSeed && cornSeedSlot >= 0)
        {
            InventorySlot seedSlot = _inventory.Slots[cornSeedSlot];
            seedSlot.Count--;
            if (seedSlot.Count <= 0)
                seedSlot.Clear();
            FireChanged();
        }

        Vector3 dropPosition = chunk.GlobalPosition +
            new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

        if (!string.IsNullOrEmpty(harvestItem) && harvestCount > 0)
            SpawnItemDrop(harvestItem, harvestCount, dropPosition);

        ResetBreak();
        return true;
    }

private bool IsGameActionKey(
    string action,
    InputEventKey keyEvent,
    Key fallback = Key.None)
{
    if (KeybindsManager.Instance != null)
        return KeybindsManager.Instance.IsBoundKey(action, keyEvent);

    return keyEvent.Keycode == fallback ||
           keyEvent.PhysicalKeycode == fallback;
}

public override void _UnhandledInput(InputEvent @event)
{
    if (HandleModelTunerInput(@event)) return;

    if (@event is InputEventKey gunReloadRelease && !gunReloadRelease.Pressed &&
        (gunReloadRelease.Keycode == Key.R || gunReloadRelease.PhysicalKeycode == Key.R))
    {
        _gunReloadKeyHeld = false;
        _gunReloadInputTimer = 0f;
        GetViewport().SetInputAsHandled();
        return;
    }

    if (@event is InputEventKey mysteryBoxEUp &&
        !mysteryBoxEUp.Pressed &&
        IsGameActionKey("interact", mysteryBoxEUp, Key.E) &&
        _mysteryBoxEHandled)
    {
        _mysteryBoxEHandled = false;
        CancelMysteryBoxPurchaseHold();
        GetViewport().SetInputAsHandled();
        return;
    }

    if (@event is InputEventKey wallBuyEUp &&
        !wallBuyEUp.Pressed &&
        IsGameActionKey("interact", wallBuyEUp, Key.E) &&
        _wallBuyEHandled)
    {
        _wallBuyEHandled = false;
        CancelWallBuyHold();
        GetViewport().SetInputAsHandled();
        return;
    }

    if (@event is InputEventKey perkMachineEUp &&
        !perkMachineEUp.Pressed &&
        IsGameActionKey("interact", perkMachineEUp, Key.E) &&
        _perkMachineEHandled)
    {
        _perkMachineEHandled = false;
        CancelPerkMachineHold();
        GetViewport().SetInputAsHandled();
        return;
    }

    if (@event is InputEventKey barricadeEUp &&
        !barricadeEUp.Pressed &&
        IsGameActionKey("interact", barricadeEUp, Key.E) &&
        _barricadeEHandled)
    {
        _barricadeEHandled = false;
        CancelBarricadeRepairHold();
        GetViewport().SetInputAsHandled();
        return;
    }

    // Finish the current contextual interaction key. A short campfire tap
    // still opens Inventory when that same key is configured as its bonus bind.
    if (@event is InputEventKey eUp &&
        !eUp.Pressed &&
        IsGameActionKey("interact", eUp, Key.E) &&
        _campfireRestHoldPending)
    {
        _campfireRestHoldPending = false;
        if (!_campfireRestHoldCompleted &&
            IsGameActionKey("toggle_inventory", eUp, Key.Tab))
            ToggleInventory();
        _campfireRestHoldCompleted = false;
        _campfireRestHoldTimer = 0f;
        GetViewport().SetInputAsHandled();
        return;
    }

    // Stop continuous dropping when Q is released.
    if (@event is InputEventKey qUp &&
        !qUp.Pressed &&
        IsGameActionKey("drop_item", qUp, Key.Q))
    {
        _isDropping = false;
    }

    // =========================================================
    // MOUSE INPUT
    // =========================================================

    if (@event is InputEventMouseButton mb)
    {
        // Hold Ctrl and use the wheel to zoom while in either third-person view.
        if (mb.Pressed &&
            (mb.ButtonIndex == MouseButton.WheelUp ||
             mb.ButtonIndex == MouseButton.WheelDown) &&
            _cameraMode != 0 &&
            Input.IsKeyPressed(Key.Ctrl) &&
            !_inventoryOpen &&
            !_chatOpen &&
            !_creativeMenuOpen)
        {
            _cameraZoomDistance +=
                mb.ButtonIndex == MouseButton.WheelUp
                    ? -CameraZoomStep
                    : CameraZoomStep;

            _cameraZoomDistance = Mathf.Clamp(
                _cameraZoomDistance,
                CameraZoomMin,
                CameraZoomMax
            );

            UpdateCameraModeTransform();
            return;
        }

        // Ctrl + middle mouse: creative state-copy block picker.
        // Plain middle mouse keeps the existing quick-select behavior.
        if (mb.ButtonIndex == MouseButton.Middle && mb.Pressed)
        {
            PickBlock(mb.CtrlPressed);
            return;
        }

        // Mouse wheel: cycle hotbar.
        if (!_inventoryOpen &&
            !_chatOpen &&
            !_creativeMenuOpen)
        {
            if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
            {
                SelectHotbarSlot(
                    (_selectedSlot + 1) % GetVisibleHotbarSlotCount()
                );
                return;
            }

            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            {
                SelectHotbarSlot(
                    (_selectedSlot - 1 + GetVisibleHotbarSlotCount()) % GetVisibleHotbarSlotCount()
                );
                return;
            }
        }

        // Normal gameplay mouse controls.
        if (!_inventoryOpen &&
            !_chatOpen &&
            !_creativeMenuOpen)
        {
            // Left mouse: break blocks.
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (!mb.Pressed)
                    TryHandleCorpseLeftClick(false);

                // A death marker is a deliberate throw action only when the
                // player is not trying to mine a block. Holding the mouse to
                // break terrain must never consume or launch the marker.
                if (mb.Pressed && (_rayCast == null || !_rayCast.IsColliding() || _rayCast.GetCollider() is Mob) && TryThrowDeathCross())
                {
                    _isBreaking = false;
                    ResetBreak();
                    return;
                }

                if (mb.Pressed && TryHandleCorpseLeftClick(true))
                {
                    _isBreaking = false;
                    ResetBreak();
                    return;
                }

                if (!mb.Pressed)
                {
                    _isFiringSmg = false;
                    _smgFireTimer = 0f;
                }

                if (mb.Pressed && TryFireGameGun())
                {
                    _isFiringSmg = (IsSmgSelected() || HasPerk("perk_double_tap")) &&
                        HasSelectedGunAmmoForFire();
                    _smgFireTimer = TryGetSelectedFirearm(out _, out ItemResource heldGun)
                        ? GetPerkFireInterval(heldGun.FireIntervalSeconds)
                        : SmgFireInterval;
                    _isBreaking = false;
                    ResetBreak();
                    return;
                }

                if (mb.Pressed && TryThrowTomato())
                {
                    _isBreaking = false;
                    ResetBreak();
                    return;
                }

                _isBreaking = mb.Pressed;

                if (mb.Pressed)
                {
                    TryBreakBlock();
                    _breakTimer = 0f;
                }
                else
                {
                    ResetBreak();
                }
            }

            // Right mouse: drink held perk bottles before other interactions.
            if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (TryStartPerkDrink())
                {
                    _isPlacing = false;
                    GetViewport().SetInputAsHandled();
                    return;
                }

                if (TryUseMagicEightBall() || TryThrowBoomerang())
                {
                    _isPlacing = false;
                    GetViewport().SetInputAsHandled();
                    return;
                }

                // Right-clicking a placed bomb detonates it immediately.
                if (TryDetonateBombAtCrosshair())
                {
                    _isPlacing = false;
                    return;
                }

                // The builder's wand uses the block under the crosshair as
                // its template and must take priority over normal interactions.
                if (IsBuilderWandSelected())
                {
                    _isPlacing = false;
                    TryPlaceBlock();
                    _placeTimer = 0f;
                    return;
                }

                if (TryPlaceCampfireFoodAtCrosshair())
                {
                    _isPlacing = false;
                    return;
                }

                if (TryIgniteOakLogPileAtCrosshair())
                {
                    _isPlacing = false;
                    return;
                }

                if (TryInteractOakLogPile())
                {
                    _isPlacing = false;
                    return;
                }

                if (TryToggleDoorAtCrosshair())
                {
                    _isPlacing = false;
                    return;
                }

                if (TryRightClickHarvestCrop())
                    return;

                if (TryCreatePathAtCrosshair())
                {
                    _isPlacing = false;
                    return;
                }

                // Use the selected hotbar slot for mob interactions.
                Mob targetMob = GetMobUnderCrosshair();

                if (targetMob != null)
                {
                    InventorySlot handSlot =
                        _inventory.Slots[MainInvSize + _selectedSlot];

                    // Feeding takes priority over mounting.
                    if (!handSlot.IsEmpty)
                    {
                        if (targetMob.TryFeed(handSlot.ItemId))
                        {
                            handSlot.Count--;

                            if (handSlot.Count <= 0)
                                handSlot.Clear();

                            FireChanged();
                            _isPlacing = false;
                            return;
                        }
                    }
                    // Mounting requires a genuinely empty selected hotbar slot.
                    else if (targetMob.StartRiding(this))
                    {
                        _mountedMob = targetMob;

                        if (_playerCollision != null)
                            _playerCollision.Disabled = true;

                        _isPlacing = false;
                        return;
                    }
                }

                // Interact with blocks.
                _isPlacing = true;

                if (TryOpenCrate())
                {
                    _isPlacing = false;
                }
                else if (TryOpenCraftingTable())
                {
                    _isPlacing = false;
                }
                else
                {
                    TryPlaceBlock();
                    _placeTimer = 0f;
                }
            }
        }
    }

    // =========================================================
    // KEYBOARD INPUT
    // =========================================================

    if (@event is InputEventKey key && key.Pressed)
    {
        // Chat escape.
        if (IsGameActionKey("pause_menu", key, Key.Escape) && _chatOpen)
        {
            CloseChat();
            return;
        }

        if (_chatOpen)
            return;

        if (IsGameActionKey("toggle_fog", key, Key.G))
        {
            SettingsManager settings = SettingsManager.Instance;
            if (settings != null)
            {
                settings.SetFogEnabled(!settings.FogEnabled);
                ShowFeedback(settings.FogEnabled ? "Classic fog enabled." : "Classic fog disabled.");
            }
            GetViewport().SetInputAsHandled();
            return;
        }

        // Prevent held keys from repeatedly toggling menus.
        if (key.Echo)
            return;

        // Shift+P places one copy of the held item as a persistent display.
        if (key.Pressed && (key.Keycode == Key.P || key.PhysicalKeycode == Key.P) && key.ShiftPressed &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            TryPlaceHeldItemDisplay())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        // Hold R briefly to reload the selected gun. The prompt appears after
        // five seconds of holding an empty firearm, but reload is available sooner.
        if ((key.Keycode == Key.R || key.PhysicalKeycode == Key.R) &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen && !_chatOpen &&
            _pauseMenu?.IsOpen != true &&
            GameModeManager.Instance?.IsCreate != true &&
            TryGetSelectedFirearm(out _, out _))
        {
            _gunReloadKeyHeld = true;
            _gunReloadInputTimer = 0f;
            GetViewport().SetInputAsHandled();
            return;
        }

        
// =====================================================
// ESCAPE / PAUSE
// =====================================================
if (IsGameActionKey("pause_menu", key, Key.Escape))
{
    // If pause menu is already open, let it handle settings/keybind navigation first.
    if (_pauseMenu != null && _pauseMenu.IsOpen)
    {
        if (_pauseMenu.HandleEscape())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        _pauseMenu.Close();
        GetViewport().SetInputAsHandled();
        return;
    }

    // Close crate inventory first.
    if (_containerOpen)
    {
        CloseContainerWindow();
        GetViewport().SetInputAsHandled();
        return;
    }

    // Close the creative catalog first. If it opened the inventory itself,
    // ToggleCreativeMenu also closes that inventory; otherwise the inventory
    // remains open underneath it.
    if (_creativeMenuOpen)
    {
        ToggleCreativeMenu();
        GetViewport().SetInputAsHandled();
        return;
    }

    // Otherwise close normal inventory.
    if (_inventoryOpen)
    {
        ToggleInventory();
        GetViewport().SetInputAsHandled();
        return;
    }

    // Nothing else is open, so open pause menu.
    if (_pauseMenu != null)
        _pauseMenu.Open();

    GetViewport().SetInputAsHandled();
    return;
}


        // =====================================================
        // HOTBAR
        // =====================================================

        int mappedHotbarSlot =
            KeybindsManager.Instance?.GetHotbarSlotForKey(key) ?? -1;
        if (mappedHotbarSlot >= 0)
            SelectHotbarSlot(mappedHotbarSlot);

        // =====================================================
        // CONTEXTUAL INTERACT / INVENTORY
        // =====================================================

        bool isInteractKey = IsGameActionKey("interact", key, Key.E);
        bool isInventoryKey = IsGameActionKey("toggle_inventory", key, Key.Tab);

        // Interactions get first chance on the shared E key. If nothing
        // nearby accepts the interaction, E remains the bonus Inventory key.
        if (isInteractKey && !_creativeMenuOpen)
        {
            if (_isClimbing)
            {
                ReleaseClimb(false);
                GetViewport().SetInputAsHandled();
                return;
            }

            if (!_inventoryOpen && !_containerOpen && TryBeginMysteryBoxSpinHold())
            {
                _mysteryBoxEHandled = true;
                GetViewport().SetInputAsHandled();
                return;
            }

            if (!_inventoryOpen && !_containerOpen && TryClearDebris())
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (TryBeginWallBuyHold())
            {
                _wallBuyEHandled = true;
                GetViewport().SetInputAsHandled();
                return;
            }

            if (TryStartClimbing())
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (TryBeginPerkMachineHold())
            {
                _perkMachineEHandled = true;
                GetViewport().SetInputAsHandled();
                return;
            }

            if (TryBeginBarricadeRepairHold())
            {
                _barricadeEHandled = true;
                GetViewport().SetInputAsHandled();
                return;
            }

            if (TryBeginCampfireRestHold())
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (isInventoryKey)
            {
                if (_containerOpen)
                    CloseContainerWindow();
                else
                    ToggleInventory();
            }

            GetViewport().SetInputAsHandled();
            return;
        }

        if (isInventoryKey && !_creativeMenuOpen)
        {
            if (_containerOpen)
                CloseContainerWindow();
            else
                ToggleInventory();

            GetViewport().SetInputAsHandled();
            return;
        }

        // =====================================================
        // CREATIVE MENU
        // =====================================================

        if (IsGameActionKey("toggle_creative_menu", key, Key.V) &&
            !_containerOpen &&
            (_creativeMenuOpen ||
             GameModeManager.Instance?.IsCreate == true))
        {
            ToggleCreativeMenu();
        }

        // =====================================================
        // DROP ITEM
        // =====================================================

        if (IsGameActionKey("drop_item", key, Key.Q))
        {
            _isDropping = true;
            _dropTimer = 0f;
            bool dropStack = Input.IsKeyPressed(Key.Ctrl);
            if (DropOneItem(dropStack))
                _heldItemThrowTimer = HeldItemThrowDuration;
            GetViewport().SetInputAsHandled();
            return;
        }

        // =====================================================
        // GAMEMODE
        // =====================================================

        if (IsGameActionKey("cycle_gamemode", key, Key.F4))
        {
            if (GameModeManager.Instance == null)
            {
                ShowFeedback("GameModeManager not loaded.");
            }
            else
            {
                GameModeManager.Instance.CycleNext();

                ShowFeedback(
                    $"Gamemode: {GameModeManager.Instance.Current}"
                );
            }
        }

        // =====================================================
        // OPEN CHAT
        // =====================================================

        if (IsGameActionKey("open_chat", key, Key.T) &&
            !_chatOpen &&
            !_inventoryOpen &&
            !_pauseMenu.IsOpen)
        {
            OpenChat();
        }

        // =====================================================
        // JUMP / FLY
        // =====================================================

        if (IsGameActionKey("jump", key, Key.Space) &&
            GameModeManager.Instance?.IsCreate == true)
        {
            double now = Time.GetTicksMsec() / 1000.0;

            if (now - _lastJumpTime < DoubleJumpWindow)
                ToggleFly();

            _lastJumpTime = now;
        }

        // =====================================================
        // HUD
        // =====================================================

        if (IsGameActionKey("toggle_hud", key, Key.F1))
        {
            _hudVisible = !_hudVisible;

            if (_hotbarLayer != null)
                _hotbarLayer.Visible = _hudVisible && !_inventoryOpen;

            if (_crosshairLayer != null)
                _crosshairLayer.Visible = _hudVisible;

            if (_statsHudLayer != null)
                _statsHudLayer.Visible = _hudVisible && !_inventoryOpen;
            if (_perkHudLayer != null)
                _perkHudLayer.Visible = _hudVisible && !_inventoryOpen;
            if (_perkHudLayer != null)
                _perkHudLayer.Visible = _hudVisible && !_inventoryOpen;
        }

        // =====================================================
        // PLAYER CAMERA MODE (F3)
        // =====================================================

        if (IsGameActionKey("toggle_camera_mode", key, Key.F3) &&
            !_inventoryOpen &&
            !_chatOpen &&
            !_creativeMenuOpen)
        {
            SetCameraMode((_cameraMode + 1) % 3);

            string cameraModeName = _cameraMode switch
            {
                0 => "First-person view",
                1 => "Third-person view",
                _ => "Front-facing view"
            };

            ShowFeedback(cameraModeName);
            return;
        }

        // =====================================================
        // SCREENSHOT
        // =====================================================

        if (IsGameActionKey("take_screenshot", key, Key.F2))
        {
            var img = GetViewport().GetTexture().GetImage();

            string p =
                $"user://screenshot_{Time.GetDatetimeStringFromSystem().Replace(":", "-")}.png";

            img.SavePng(p);
            GD.Print($"Screenshot saved: {p}");
        }

        // =====================================================
        // SAVE WORLD
        // =====================================================

        if (IsGameActionKey("quick_save", key, Key.F5))
        {
            var cm = GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

            cm.Call("SaveModifiedChunks");
            cm.SaveInventory(_inventory);
            cm.SavePlayerUiState(_craftingPanel, _equipmentPanel, _creativePickedBlockStates, _creativePickedContainerContents);

            cm.SavePlayerPosition(
                GlobalPosition,
                Rotation.Y,
                _playerCamera?.GetPitch() ?? 0f
            );

            GD.Print("World saved!");
        }
    }
}


    private void SelectHotbarSlot(int slot)
    {
        if (slot < 0 ||
            slot >= GetVisibleHotbarSlotCount())
            return;

        _selectedSlot =
            slot;

        var s =
            _inventory.Slots[
                MainInvSize + slot
            ];

        _selectedBlockId =
            s.IsEmpty
                ? ""
                : s.ItemId;

        UpdateHotbarSelectionBorder();
        UpdateHeldItemVisual();
    }

    private void ToggleInventory()
    {
        _inventoryOpen =
            !_inventoryOpen;

        // Hide hover-only XP counts as their owning HUD/inventory layer
        // changes visibility so the numbers never remain stuck on screen.
        if (_xpHudLabel != null)
            _xpHudLabel.Visible = false;
        if (_inventoryXpLabel != null)
            _inventoryXpLabel.Visible = false;

        if (!_inventoryOpen)
        {
            if (_skillTreeTransitionTween != null && _skillTreeTransitionTween.IsRunning())
                _skillTreeTransitionTween.Kill();
            _skillTreeTransitioning = false;
            _skillTreeMode = false;
            ApplySkillTreeModeLayout();
        }

        RefreshLevelUpChoiceVisibility();

        // Apply visibility after deferred panel parenting / proximity updates.
        CallDeferred(nameof(RefreshInventorySidePanelVisibility));

        if (_stationTabBar != null)
            _stationTabBar.Visible = _inventoryOpen;

        _inventoryScreen.Visible =
            _inventoryOpen && !_skillTreeMode;

        if (_inventoryOpen)
        {
            _equipmentPanel?.ResetPreviewLook();
            _hotbarLayer.Visible = false;

            if (_statsHudLayer != null)
                _statsHudLayer.Visible = false;

            if (_craftingPanel != null)
            {
                _craftingPanel.Visible = true;
                UpdateCraftingProximity();
            }

            if (_equipmentPanel != null)
                _equipmentPanel.Visible = true;

            RefreshAllSlotVisuals();

            Input.MouseMode =
                Input.MouseModeEnum.Visible;
        }
        else
        {
            if (!_heldSlot.IsEmpty)
            {
                bool placed = false;

                if (_heldFromSlot >= 0 &&
                    _heldFromSlot < TotalSlots)
                {
                    var orig =
                        _inventory.Slots[
                            _heldFromSlot
                        ];

                    if (orig.IsEmpty)
                    {
                        orig.ItemId =
                            _heldSlot.ItemId;

                        orig.Count =
                            _heldSlot.Count;

                        placed = true;
                    }
                    else if (
                        orig.ItemId ==
                        _heldSlot.ItemId &&
                        orig.Count <
                        _inventory.MaxStackSize)
                    {
                        int fit =
                            Mathf.Min(
                                _inventory.MaxStackSize -
                                orig.Count,
                                _heldSlot.Count
                            );

                        orig.Count += fit;
                        _heldSlot.Count -= fit;

                        placed =
                            _heldSlot.Count <= 0;
                    }
                }

                if (!placed &&
                    _heldSlot.Count > 0)
                {
                    AddItemToInventory(
                        _heldSlot.ItemId,
                        _heldSlot.Count
                    );
                }

                _heldSlot.Clear();
                UpdateCursorVisual();
            }

            _craftingPanel?.OnInventoryClose();

            if (_craftingPanel != null)
                _craftingPanel.Visible = false;

            if (_equipmentPanel != null)
                _equipmentPanel.Visible = false;

            _toolBenchPanel?.ReturnSocketsToInventory();
            KilnManager.Instance?.SaveKilns();

            if (_toolBenchPanel != null)
                _toolBenchPanel.Visible = false;

            if (_kilnPanel != null)
                _kilnPanel.Visible = false;

            if (_stationTabBar != null)
                _stationTabBar.Visible = false;

            _activeStation = "default";

            EndDrag();

            _hotbarLayer.Visible =
                _hudVisible;

            if (_statsHudLayer != null)
                _statsHudLayer.Visible =
                    _hudVisible;

            Input.MouseMode =
                Input.MouseModeEnum.Captured;
        }
    }

    private void CheckWaterStatus()
    {
        var cm =
            GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

        if (cm == null)
        {
            _isInWater = false;
            return;
        }

        _isInWater =
            IsBlockWaterAt(
                cm,
                GlobalPosition +
                new Vector3(0, -0.9f, 0)
            );
    }

    private bool IsBlockWaterAt(
        ChunkManager cm,
        Vector3 worldPos)
    {
        Chunk chunk =
            cm.GetChunk(
                cm.WorldToChunk(worldPos)
            );

        if (chunk == null)
            return false;

        Vector3 lp =
            worldPos -
            chunk.GlobalPosition;

        return chunk.GetBlock(
            Mathf.FloorToInt(lp.X),
            Mathf.FloorToInt(lp.Y),
            Mathf.FloorToInt(lp.Z)
        ).BlockId == "water";
    }

    // =========================================================================
    // CHUNK BORDERS
    // =========================================================================

    public bool AreChunkBordersVisible => _showChunkBorders;

    public string GetDebugLookAtBlockDescription()
    {
        bool hasBarricadeTarget = TryGetAimedBarricade(
            out Vector3I barricadePosition,
            out BlockState barricadeLower,
            out _);
        bool barricadeNeedsRepair = hasBarricadeTarget &&
            HasRepairableConnectedBarricade(ChunkManager.Instance, barricadePosition);

        bool hasDebrisTarget = TryGetDebris(
            out Vector3I debrisPosition, out int debrisCost);
        bool hasPerkTarget = TryGetAimedPerkMachine(
            out Vector3I perkPosition, out string perkBlockId, out _);

        string barricadeInfo = hasBarricadeTarget
            ? $"Barricade: YES at {barricadePosition} | repairable: {(barricadeNeedsRepair ? "YES" : "NO")}"
            : "Barricade: no candidate";
        string debrisInfo = hasDebrisTarget
            ? $"Debris: YES at {debrisPosition} | cost: {debrisCost} XP"
            : "Debris: no candidate";
        string perkInfo = hasPerkTarget
            ? $"Perk: YES {perkBlockId} at {perkPosition}"
            : "Perk: no candidate";

        string rayInfo = _rayCast == null
            ? "Ray: unavailable"
            : $"Ray: length {_rayCast.TargetPosition.Length():0.00} | colliding: {(_rayCast.IsColliding() ? "YES" : "NO")}";

        string colliderInfo = "Collider: none";
        if (_rayCast != null && _rayCast.IsColliding())
        {
            GodotObject colliderObject = _rayCast.GetCollider();
            string colliderName = colliderObject is Node colliderNode
                ? $"{colliderNode.Name} ({colliderNode.GetClass()})"
                : colliderObject?.GetClass().ToString() ?? "unknown";
            Vector3 collisionPoint = _rayCast.GetCollisionPoint();
            Vector3 collisionNormal = _rayCast.GetCollisionNormal();
            colliderInfo =
                $"Collider: {colliderName} | hit {collisionPoint.X:0.00}, {collisionPoint.Y:0.00}, {collisionPoint.Z:0.00} | normal {collisionNormal.X:0.00}, {collisionNormal.Y:0.00}, {collisionNormal.Z:0.00}";
        }

        string interactionDiagnostics =
            $"{barricadeInfo}\n{debrisInfo}\n{perkInfo}\n{rayInfo}\n{colliderInfo}";

        if (_rayCast == null ||
            _playerCamera?.GetCamera() is not Camera3D camera)
            return $"Looking at: None\n{interactionDiagnostics}";

        float rayLength = _rayCast.TargetPosition.Length();
        if (!BlockTargetResolver.TryGetBlockAlongRay(
                camera, _rayCast, rayLength,
                out Vector3I blockPosition,
                out BlockState block,
                out BlockResource resource,
                out Vector3 hitPoint))
            return $"Looking at: None\n{interactionDiagnostics}";

        string displayName = !string.IsNullOrWhiteSpace(resource?.DisplayName)
            ? resource.DisplayName
            : block.BlockId;

        string dimensions = resource != null && resource.IsCustomShape
            ? $"Model: {resource.CustomShapeSize.X * 16f:0.#}x{resource.CustomShapeSize.Y * 16f:0.#}x{resource.CustomShapeSize.Z * 16f:0.#} px"
            : "Model: 16x16x16 px";

        string modelPath = !string.IsNullOrWhiteSpace(resource?.CustomModelPath)
            ? $"Asset: {resource.CustomModelPath}"
            : "Asset: default block mesh";

        string features = block.Features == null || block.Features.Length == 0
            ? "Features: none"
            : $"Features: {string.Join(", ", block.Features)}";

        return $"Looking at: {displayName} ({block.BlockId})\n" +
               $"Block: X {blockPosition.X}, Y {blockPosition.Y}, Z {blockPosition.Z} | Rot {block.Rotation}\n" +
               $"{dimensions}\n" +
               $"{features}\n" +
               $"{interactionDiagnostics}\n" +
               $"{modelPath}\n" +
               $"Hit: {hitPoint.X:0.00}, {hitPoint.Y:0.00}, {hitPoint.Z:0.00} | Mask 0x{block.BitMask:X2}";
    }

    public void SetChunkBordersFromDebugMenu(bool visible)
    {
        _showChunkBorders = visible;
        ToggleChunkBorders();
    }

    private void ToggleChunkBorders()
    {
        foreach (var m in _chunkBorderMeshes)
            m.QueueFree();

        _chunkBorderMeshes.Clear();

        if (!_showChunkBorders)
            return;

        var cm =
            GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

        if (cm == null)
            return;

        var mat =
            new StandardMaterial3D();

        mat.AlbedoColor =
            new Color(1, 1, 0);

        mat.ShadingMode =
            BaseMaterial3D.ShadingModeEnum.Unshaded;

        foreach (var cp in
                 cm.GetLoadedChunkPositions())
        {
            float x0 = cp.X * Chunk.SIZE;
            float x1 = x0 + Chunk.SIZE;

            float y0 = cp.Y * Chunk.HEIGHT;
            float y1 = y0 + Chunk.HEIGHT;

            float z0 = cp.Z * Chunk.SIZE;
            float z1 = z0 + Chunk.SIZE;

            var bst =
                new SurfaceTool();

            bst.Begin(
                Mesh.PrimitiveType.Lines
            );

            bst.AddVertex(new(x0,y0,z0));
            bst.AddVertex(new(x1,y0,z0));

            bst.AddVertex(new(x1,y0,z0));
            bst.AddVertex(new(x1,y0,z1));

            bst.AddVertex(new(x1,y0,z1));
            bst.AddVertex(new(x0,y0,z1));

            bst.AddVertex(new(x0,y0,z1));
            bst.AddVertex(new(x0,y0,z0));

            bst.AddVertex(new(x0,y1,z0));
            bst.AddVertex(new(x1,y1,z0));

            bst.AddVertex(new(x1,y1,z0));
            bst.AddVertex(new(x1,y1,z1));

            bst.AddVertex(new(x1,y1,z1));
            bst.AddVertex(new(x0,y1,z1));

            bst.AddVertex(new(x0,y1,z1));
            bst.AddVertex(new(x0,y1,z0));

            bst.AddVertex(new(x0,y0,z0));
            bst.AddVertex(new(x0,y1,z0));

            bst.AddVertex(new(x1,y0,z0));
            bst.AddVertex(new(x1,y1,z0));

            bst.AddVertex(new(x1,y0,z1));
            bst.AddVertex(new(x1,y1,z1));

            bst.AddVertex(new(x0,y0,z1));
            bst.AddVertex(new(x0,y1,z1));

            var brd =
                new MeshInstance3D
                {
                    Mesh = bst.Commit(),
                    MaterialOverride = mat
                };

            GetTree().Root.AddChild(brd);
            _chunkBorderMeshes.Add(brd);
        }
    }

    // =========================================================================
    // EXIT TREE
    // =========================================================================

    public override void _ExitTree()
    {
        // Save the player's inventory and position when leaving the world,
        // not only when the player manually presses F5.
        var chunkManager = GetTree().Root.FindChild(
            "ChunkManager",
            true,
            false
        ) as ChunkManager;

        if (chunkManager != null && _inventory != null)
        {
            chunkManager.SaveModifiedChunks();
            chunkManager.SaveInventory(_inventory);
            chunkManager.SavePlayerUiState(_craftingPanel, _equipmentPanel, _creativePickedBlockStates, _creativePickedContainerContents);
            chunkManager.SavePlayerPosition(
                GlobalPosition,
                Rotation.Y,
                _playerCamera?.GetPitch() ?? 0f
            );
        }

        SaveManager.Instance?.SaveCurrentWorld();

        _hotbarLayer?.QueueFree();
        _chatLayer?.QueueFree();
        _craftingLayer?.QueueFree();
        _equipmentLayer?.QueueFree();
        _creativeMenuLayer?.QueueFree();
        _statsHudLayer?.QueueFree();
        _breakOverlay?.QueueFree();
        _crosshairLayer?.QueueFree();
        _inventoryLayer?.QueueFree();
        _cursorLayer?.QueueFree();
        _blockOutline?.QueueFree();

        foreach (var m in _chunkBorderMeshes)
            m?.QueueFree();

        _chunkBorderMeshes.Clear();
    }

    // =========================================================================
    // CHAT BAR + COMMANDS
    // =========================================================================

    private void BuildChatBar()
    {
        _chatLayer =
            new CanvasLayer();

        _chatLayer.Layer = 15;
        _chatLayer.ProcessMode =
            ProcessModeEnum.Always;

        GetTree().Root.CallDeferred(
            "add_child",
            _chatLayer
        );

        var bg =
            new ColorRect();

        bg.Color =
            new Color(0f, 0f, 0f, 0.55f);

        bg.AnchorLeft = 0f;
        bg.AnchorRight = 0.6f;
        bg.AnchorTop = 1f;
        bg.AnchorBottom = 1f;

        bg.OffsetTop = -44f;
        bg.OffsetBottom = 0f;
        bg.Visible = false;

        _chatLayer.CallDeferred(
            "add_child",
            bg
        );

        _chatInput =
            new LineEdit();

        _chatInput.PlaceholderText =
            "Type a command... (e.g. /skin 1)";

        _chatInput.AnchorLeft = 0f;
        _chatInput.AnchorRight = 0.6f;
        _chatInput.AnchorTop = 1f;
        _chatInput.AnchorBottom = 1f;

        _chatInput.OffsetTop = -40f;
        _chatInput.OffsetBottom = -4f;
        _chatInput.OffsetLeft = 8f;
        _chatInput.OffsetRight = -8f;

        _chatInput.Visible = false;

        _chatInput.TextSubmitted +=
            OnChatSubmit;

        _chatInput.GuiInput +=
            OnChatInputGuiInput;

        _chatLayer.CallDeferred(
            "add_child",
            _chatInput
        );

        _chatFeedback =
            new BitmapFontLabel();

        _chatFeedback.AnchorLeft = 0f;
        _chatFeedback.AnchorRight = 0.6f;
        _chatFeedback.AnchorTop = 1f;
        _chatFeedback.AnchorBottom = 1f;

        _chatFeedback.OffsetTop = -38f;
        _chatFeedback.OffsetBottom = -18f;
        _chatFeedback.OffsetLeft = 8f;
        _chatFeedback.AnchorRight = 0.45f;

        _chatFeedback.AddThemeColorOverride(
            "font_color",
            new Color(1f, 1f, 0.6f)
        );

        _chatFeedback.AddThemeFontSizeOverride(
            "font_size",
            10
        );

        _chatFeedback.Visible = false;

        _chatLayer.CallDeferred(
            "add_child",
            _chatFeedback
        );
    }

    private void OnChatInputGuiInput(
        InputEvent @event)
    {
        if (!_chatOpen)
            return;

        if (@event is not InputEventKey key)
            return;

        if (!key.Pressed ||
            key.Echo)
            return;

        if (key.Keycode == Key.Tab && _chatInput.Text.Trim().Equals("/fill", StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetCommandTarget(out Vector3I target))
            {
                _chatInput.Text = $"/fill {target.X} {target.Y} {target.Z} ";
                _chatInput.CaretColumn = _chatInput.Text.Length;
            }
            else ShowFeedback("Look at a block first.");
            _chatInput.AcceptEvent();
            return;
        }

        if (key.Keycode == Key.Up)
        {
            NavigateChatHistory(-1);
            _chatInput.AcceptEvent();
            return;
        }

        if (key.Keycode == Key.Down)
        {
            NavigateChatHistory(1);
            _chatInput.AcceptEvent();
            return;
        }
    }

    private void OpenChat()
    {
        _chatOpen = true;
        _chatInput.Visible = true;
        _chatInput.Clear();

        _chatHistoryIndex =
            _chatHistory.Count;

        _chatInput.GrabFocus();
        Input.MouseMode =
            Input.MouseModeEnum.Visible;
    }

    private void CloseChat()
    {
        _chatOpen = false;
        _chatInput.Visible = false;
        _chatInput.ReleaseFocus();

        if (!_inventoryOpen &&
            !_pauseMenu.IsOpen)
        {
            Input.MouseMode =
                Input.MouseModeEnum.Captured;
        }
    }

    private void OnChatSubmit(string text)
    {
        CloseChat();

        text = text.Trim();

        if (string.IsNullOrEmpty(text))
            return;

        _chatHistory.Add(text);

        if (_chatHistory.Count > MaxChatHistory)
            _chatHistory.RemoveAt(0);

        SaveChatHistory();
        _chatHistoryIndex =
            _chatHistory.Count;

        ParseCommand(text);
    }

    private const string ChatHistoryPath = "user://chat_history.cfg";

    private void LoadChatHistory()
    {
        var config = new ConfigFile();
        if (config.Load(ChatHistoryPath) != Error.Ok)
            return;
        var entries = config.GetValue("chat", "entries", new string[0]).AsStringArray();
        _chatHistory.Clear();
        foreach (string entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry))
                _chatHistory.Add(entry);
        }
        while (_chatHistory.Count > MaxChatHistory)
            _chatHistory.RemoveAt(0);
        _chatHistoryIndex = _chatHistory.Count;
    }

    private void SaveChatHistory()
    {
        var config = new ConfigFile();
        config.SetValue("chat", "entries", _chatHistory.ToArray());
        if (config.Save(ChatHistoryPath) != Error.Ok)
            GD.PushWarning("Could not save chat history.");
    }

    private void NavigateChatHistory(int direction)
    {
        if (!_chatOpen ||
            _chatInput == null)
            return;

        if (_chatHistory.Count == 0)
            return;

        _chatHistoryIndex +=
            direction;

        if (_chatHistoryIndex < 0)
            _chatHistoryIndex = 0;

        if (_chatHistoryIndex >= _chatHistory.Count)
        {
            _chatHistoryIndex =
                _chatHistory.Count;

            _chatInput.Text = "";
            _chatInput.CaretColumn = 0;

            return;
        }

        _chatInput.Text =
            _chatHistory[
                _chatHistoryIndex
            ];

        _chatInput.CaretColumn =
            _chatInput.Text.Length;
    }

    private void ShowFeedback(string msg)
    {
        _chatFeedback.FontColor = SettingsManager.Instance?.ChatFeedbackTextColor ?? Colors.Black;
        _chatFeedback.Text = msg;
        _chatFeedback.Visible = true;
        _feedbackTimer =
            FeedbackDuration;
    }

    public void GrantExperience(int amount)
    {
        _survivalProgression?.AddExperience(amount);
    }

    private bool TryGetCommandTarget(out Vector3I target)
    {
        target = default;
        if (_rayCast == null || !_rayCast.IsColliding())
            return false;
        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;
        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null) return false;
        Vector3 p = _rayCast.GetCollisionPoint() - _rayCast.GetCollisionNormal() * 0.001f;
        target = new Vector3I(Mathf.FloorToInt(p.X), Mathf.FloorToInt(p.Y), Mathf.FloorToInt(p.Z));
        return true;
    }

    private bool TryParseTeleportCoordinate(string token, float current, out float value)
    {
        value = current;
        token = token?.Trim() ?? "";
        if (token.StartsWith("~", StringComparison.Ordinal))
        {
            string offsetText = token.Substring(1);
            if (offsetText.Length == 0)
                return true;
            if (!float.TryParse(offsetText, NumberStyles.Float, CultureInfo.InvariantCulture, out float offset))
                return false;
            value = current + offset;
            return true;
        }

        return float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private void StopAtUnloadedChunkBoundary(ref Vector3 velocity, float delta)
    {
        ChunkManager chunks = ChunkManager.Instance;
        if (chunks == null)
            return;

        Vector3 intendedPosition = GlobalPosition + velocity * Mathf.Max(0f, delta);
        if (chunks.IsChunkReadyAtWorldPosition(intendedPosition))
            return;

        // Keep the player on the loaded side of a streaming boundary instead
        // of allowing fast flight to enter missing terrain/collision.
        velocity = Vector3.Zero;
    }

    private void TeleportTo(Vector3 destination)
    {
        GlobalPosition = destination;
        Velocity = Vector3.Zero;
        _isSliding = false;
        _pilotSlideTime = 0f;
        ChunkManager.Instance?.RefreshChunksAroundPlayer();
    }

    private bool TryGetWorldSpawn(out Vector3 spawn)
    {
        spawn = Vector3.Zero;
        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
            return false;

        // The world origin is the designated spawn column. Query terrain
        // directly so /tp spawn also works when the origin chunk is unloaded.
        int surfaceY = cm.GetSurfaceHeightAtWorld(0, 0);
        spawn = new Vector3(0f, surfaceY + 2.1f, 0f);
        return true;
    }

    private void HandleTeleportCommand(string[] parts)
    {
        if (parts.Length == 2 && parts[1].Equals("spawn", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryGetWorldSpawn(out Vector3 spawn))
            {
                ShowFeedback("World spawn is not available.");
                return;
            }
            TeleportTo(spawn);
            ShowFeedback("Teleported to world spawn.");
            return;
        }

        if (parts.Length == 2 && parts[1].Equals("home", StringComparison.OrdinalIgnoreCase))
        {
            SaveManager manager = SaveManager.Instance;
            CharacterMeta character = manager == null || string.IsNullOrWhiteSpace(manager.ActiveCharacterId)
                ? null
                : manager.LoadCharacterMeta(manager.ActiveCharacterId);
            string worldId = manager?.ActiveWorldId ?? "";
            if (character?.WorldHomes == null ||
                !character.WorldHomes.TryGetValue(worldId, out float[] home) ||
                home == null || home.Length < 3)
            {
                ShowFeedback("No home is set in this world. Use /set home first.");
                return;
            }
            TeleportTo(new Vector3(home[0], home[1], home[2]));
            ShowFeedback("Teleported home.");
            return;
        }

        if (parts.Length == 2)
        {
            string requestedName = parts[1];
            Node3D targetPlayer = null;
            foreach (Node candidate in GetTree().GetNodesInGroup("player"))
            {
                if (candidate == this || !GodotObject.IsInstanceValid(candidate) || candidate is not Node3D candidate3D)
                    continue;
                bool nameMatches = candidate.Name.ToString().Equals(requestedName, StringComparison.OrdinalIgnoreCase);
                bool displayNameMatches = candidate.HasMeta("display_name") &&
                    candidate.GetMeta("display_name").AsString().Equals(requestedName, StringComparison.OrdinalIgnoreCase);
                if (nameMatches || displayNameMatches)
                {
                    targetPlayer = candidate3D;
                    break;
                }
            }
            if (targetPlayer != null)
            {
                TeleportTo(targetPlayer.GlobalPosition + Vector3.Up * 1.5f);
                ShowFeedback($"Teleported to {requestedName}.");
            }
            else
                ShowFeedback($"Player '{requestedName}' was not found in this session.");
            return;
        }

        if (parts.Length != 4 ||
            !TryParseTeleportCoordinate(parts[1], GlobalPosition.X, out float x) ||
            !TryParseTeleportCoordinate(parts[2], GlobalPosition.Y, out float y) ||
            !TryParseTeleportCoordinate(parts[3], GlobalPosition.Z, out float z))
        {
            ShowFeedback("Usage: /tp <x> <y> <z> | /tp <player> | /tp spawn | /tp home");
            return;
        }

        TeleportTo(new Vector3(x, y, z));
        ShowFeedback($"Teleported to {x:0.##}, {y:0.##}, {z:0.##}.");
    }

    private void SetHomeCommand()
    {
        SaveManager manager = SaveManager.Instance;
        if (manager == null || string.IsNullOrWhiteSpace(manager.ActiveCharacterId) ||
            string.IsNullOrWhiteSpace(manager.ActiveWorldId))
        {
            ShowFeedback("Character or world data is unavailable.");
            return;
        }

        CharacterMeta character = manager.LoadCharacterMeta(manager.ActiveCharacterId);
        if (character == null)
        {
            ShowFeedback("Character data could not be loaded.");
            return;
        }

        character.WorldHomes ??= new Dictionary<string, float[]>();
        character.WorldHomes[manager.ActiveWorldId] = new[]
        {
            GlobalPosition.X, GlobalPosition.Y, GlobalPosition.Z
        };
        manager.SaveCharacterMeta(character);
        ShowFeedback($"Home set at {GlobalPosition.X:0.##}, {GlobalPosition.Y:0.##}, {GlobalPosition.Z:0.##}.");
    }

    private void ParseCommand(string input)
    {
        if (!input.StartsWith("/"))
            return;

        string[] parts =
            input.Substring(1).Split(' ');

        string cmd =
            parts[0].ToLower();

        switch (cmd)
        {
            case "tp":
                HandleTeleportCommand(parts);
                return;

            case "set":
                if (parts.Length == 2 && parts[1].Equals("home", StringComparison.OrdinalIgnoreCase))
                    SetHomeCommand();
                else
                    ShowFeedback("Usage: /set home");
                return;

            case "sethome":
                SetHomeCommand();
                return;

            case "home":
                HandleTeleportCommand(new[] { "tp", "home" });
                return;

            case "chalk":
            {
                SetWallChalkBuyFromCommand(parts);
                return;
            }

            case "debris":
            {
                if (GameModeManager.Instance?.IsCreate != true) { ShowFeedback("Debris requires Create mode."); return; }
                if (parts.Length != 2 || !int.TryParse(parts[1], out int cost) || cost < 0 || !TryGetCommandTarget(out Vector3I target))
                { ShowFeedback("Look at a block and use /debris <XP cost>."); return; }
                var cm = ChunkManager.Instance;
                var start = cm.GetBlockAtWorld(target);
                if (start.IsAir() || start.HasFeature("debris")) { ShowFeedback("Choose a non-debris block."); return; }
                var queue = new System.Collections.Generic.Queue<Vector3I>();
                var seen = new System.Collections.Generic.HashSet<Vector3I>();
                var cells = new System.Collections.Generic.List<Vector3I>();
                queue.Enqueue(target); seen.Add(target);
                Vector3I[] dirs = { Vector3I.Up, Vector3I.Down, Vector3I.Left, Vector3I.Right, Vector3I.Forward, Vector3I.Back };
                while (queue.Count > 0)
                {
                    var pos = queue.Dequeue(); var state = cm.GetBlockAtWorld(pos);
                    if (state.IsAir() || state.BlockId != start.BlockId || state.HasFeature("debris")) continue;
                    cells.Add(pos);
                    if (cells.Count > 32768) { ShowFeedback("Debris limited to 32768 blocks."); return; }
                    foreach (var d in dirs) { var next = pos + d; if (seen.Add(next)) queue.Enqueue(next); }
                }
                foreach (var pos in cells) { var state = cm.GetBlockAtWorld(pos); state.AddFeature("debris"); state.AddFeature("debris_cost:" + cost); cm.SetBlockAtWorld(pos, state); }
                ShowFeedback($"Marked {cells.Count} blocks as debris."); return;
            }
            case "fill":
            {
                if (GameModeManager.Instance?.IsCreate != true)
                {
                    ShowFeedback("Fill requires Create mode.");
                    return;
                }
                if (parts.Length != 8 ||
                    !int.TryParse(parts[1], out int x1) || !int.TryParse(parts[2], out int y1) ||
                    !int.TryParse(parts[3], out int z1) || !int.TryParse(parts[4], out int x2) ||
                    !int.TryParse(parts[5], out int y2) || !int.TryParse(parts[6], out int z2))
                {
                    ShowFeedback("Usage: /fill x1 y1 z1 x2 y2 z2 block_id");
                    return;
                }
                var cm = ChunkManager.Instance;
                string id = parts[7].ToLowerInvariant();
                if (cm == null || (id != "air" && BlockRegistry.Instance?.GetBlock(id) == null))
                {
                    ShowFeedback("Unknown block or world unavailable.");
                    return;
                }
                int minX = Math.Min(x1,x2), maxX = Math.Max(x1,x2);
                int minY = Math.Min(y1,y2), maxY = Math.Max(y1,y2);
                int minZ = Math.Min(z1,z2), maxZ = Math.Max(z1,z2);
                double volume = ((double)maxX-minX+1) * ((double)maxY-minY+1) * ((double)maxZ-minZ+1);
                if (volume > 32768 || maxX == int.MaxValue || maxY == int.MaxValue || maxZ == int.MaxValue)
                {
                    ShowFeedback("Fill limited to 32768 blocks.");
                    return;
                }
                for (int x=minX; x<=maxX; x++)
                    for (int y=minY; y<=maxY; y++)
                        for (int z=minZ; z<=maxZ; z++)
                            cm.SetBlockAtWorld(new Vector3I(x,y,z), id == "air" ? BlockState.Air : new BlockState(id));
                ShowFeedback($"Filled {(int)volume} blocks.");
                return;
            }

            case "reset":
            {
                if (parts.Length < 2 || !parts[1].Equals("progress", StringComparison.OrdinalIgnoreCase))
                {
                    ShowFeedback("Usage: /reset progress");
                    return;
                }

                if (_survivalProgression == null)
                {
                    ShowFeedback("Progression is not available.");
                    return;
                }

                _survivalProgression.ResetProgress();
                ShowFeedback("Survival progress reset.");
                break;
            }

            case "level":
            {
                if (_survivalProgression == null)
                {
                    ShowFeedback("Progression is not available.");
                    return;
                }

                if (parts.Length >= 2 &&
                    parts[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    _survivalProgression.ClearLevel();
                    ShowFeedback("Level and XP cleared. Level 1.");
                    break;
                }

                if (parts.Length >= 3 &&
                    parts[1].Equals("set", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(parts[2], out int requestedLevel))
                {
                    _survivalProgression.SetLevel(requestedLevel);
                    ShowFeedback($"Level set to {_survivalProgression.Level}.");
                    break;
                }

                ShowFeedback("Usage: /level set <number>  or  /level clear");
                break;
            }

            case "seed":
            {
                ChunkManager chunks = ChunkManager.Instance;
                if (chunks == null || !GodotObject.IsInstanceValid(chunks))
                {
                    ShowFeedback("World seed is not available.");
                    return;
                }

                ShowFeedback($"World seed: {chunks.Seed}");
                break;
            }

            case "admin":
                if (parts.Length < 2)
                {
                    ShowFeedback(
                        "Usage: /admin <password>"
                    );

                    return;
                }

                if (SettingsManager.Instance.TryUnlockAdmin(
                        parts[1]))
                {
                    ShowFeedback(
                        "Admin access granted."
                    );
                }
                else
                {
                    ShowFeedback(
                        "Incorrect password."
                    );
                }

                break;

            // =================================================================
            // /skin <0|1|2>
            // Applies only a texture that belongs to the active character's race.
            // =================================================================

            case "skin":
            {
                if (parts.Length < 2 ||
                    !int.TryParse(parts[1], out int requestedSkin) ||
                    requestedSkin < 0 ||
                    requestedSkin > 2)
                {
                    ShowFeedback("Usage: /skin <0|1|2>");
                    return;
                }

                if (SaveManager.Instance == null ||
                    string.IsNullOrWhiteSpace(SaveManager.Instance.ActiveCharacterId))
                {
                    ShowFeedback("No active character is selected.");
                    return;
                }

                CharacterMeta activeCharacter =
                    SaveManager.Instance.LoadCharacterMeta(
                        SaveManager.Instance.ActiveCharacterId);

                if (activeCharacter == null)
                {
                    ShowFeedback("Active character data could not be loaded.");
                    return;
                }

                string race = string.IsNullOrWhiteSpace(activeCharacter.Race)
                    ? "Human"
                    : activeCharacter.Race;

                if (!PlayerModelAppearance.IsSkinAvailableForRace(race, requestedSkin))
                {
                    int[] availableSkins = PlayerModelAppearance.GetAvailableSkinsForRace(race);
                    ShowFeedback(
                        $"Skin {requestedSkin} is not available for {race}. Available: {string.Join(", ", availableSkins)}");
                    return;
                }

                activeCharacter.Skin = requestedSkin;
                SaveManager.Instance.SaveCharacterMeta(activeCharacter);

                if (_playerModelRoot != null && IsInstanceValid(_playerModelRoot))
                    PlayerModelAppearance.ApplySkin(_playerModelRoot, race, requestedSkin);

                ShowFeedback($"{race} skin set to {requestedSkin}.");
                break;
            }

            // =================================================================
            // /name color <cyan|magenta|yellow|red|green|blue>
            // Changes the active character's saved display-name color.
            // =================================================================

            case "name":
            {
                if (parts.Length < 3 ||
                    !parts[1].Equals("color", StringComparison.OrdinalIgnoreCase))
                {
                    ShowFeedback("Usage: /name color <cyan|magenta|yellow|red|green|blue>");
                    return;
                }

                if (!CharacterNamePalette.TryGetName(parts[2], out string requestedNameColor))
                {
                    ShowFeedback("Color must be cyan, magenta, yellow, red, green, or blue.");
                    return;
                }

                if (SaveManager.Instance == null ||
                    string.IsNullOrWhiteSpace(SaveManager.Instance.ActiveCharacterId))
                {
                    ShowFeedback("No active character is selected.");
                    return;
                }

                CharacterMeta activeCharacter =
                    SaveManager.Instance.LoadCharacterMeta(
                        SaveManager.Instance.ActiveCharacterId);

                if (activeCharacter == null)
                {
                    ShowFeedback("Active character data could not be loaded.");
                    return;
                }

                activeCharacter.NameColor = requestedNameColor;
                SaveManager.Instance.SaveCharacterMeta(activeCharacter);
                ShowFeedback($"Name color set to {requestedNameColor}.");
                break;
            }

            // =================================================================
            // /gamemode
            // =================================================================

            case "gamemode":
            case "gm":
                if (GameModeManager.Instance == null)
                {
                    ShowFeedback(
                        "GameModeManager not loaded."
                    );

                    return;
                }

                if (!SettingsManager.Instance.IsAdmin)
                {
                    ShowFeedback(
                        "You need admin to use this command."
                    );

                    return;
                }

                if (parts.Length < 2)
                {
                    ShowFeedback(
                        "Usage: /gamemode <create|survival|story>"
                    );

                    return;
                }

                switch (parts[1].ToLower())
                {
                    case "create":
                    case "creative":
                    case "c":
                    case "1":
                        GameModeManager.Instance.SetMode(
                            GameModeManager.GameMode.Create
                        );

                        ShowFeedback(
                            "Switched to Create mode."
                        );

                        break;

                    case "survival":
                    case "s":
                    case "0":
                        GameModeManager.Instance.SetMode(
                            GameModeManager.GameMode.Survival
                        );

                        ShowFeedback(
                            "Switched to Survival mode."
                        );

                        break;

                    case "story":
                    case "st":
                    case "2":
                        GameModeManager.Instance.SetMode(
                            GameModeManager.GameMode.Story
                        );

                        ShowFeedback(
                            "Switched to Story mode."
                        );

                        break;

                    default:
                        ShowFeedback(
                            $"Unknown gamemode: {parts[1]}"
                        );

                        break;
                }

                break;

            // =================================================================
            // /spawn
            // =================================================================

            case "spawn":
{
    if (parts.Length < 2)
    {
        ShowFeedback(
            "Usage: /spawn <mob> [male/female] [shiny] [big]"
        );

        return;
    }

    if (_rayCast == null ||
        !_rayCast.IsColliding())
    {
        ShowFeedback(
            "Look at a block or surface to spawn the mob."
        );

        return;
    }

    string mobId =
        parts[1].Trim();

    string gender = "";
    bool? shinyOverride = null;
    bool? bigOverride = null;

    // Options can be supplied in any order:
    // /spawn pig male shiny big
    // /spawn pig big female
    for (int i = 2; i < parts.Length; i++)
    {
        string option = parts[i].Trim().ToLowerInvariant();

        if (option == "male" || option == "m" ||
            option == "female" || option == "f")
        {
            if (!string.IsNullOrEmpty(gender))
            {
                ShowFeedback("Only one gender option can be used.");
                return;
            }

            gender = option;
        }
        else if (option == "shiny")
        {
            shinyOverride = true;
        }
        else if (option == "notshiny")
        {
            shinyOverride = false;
        }
        else if (option == "big")
        {
            bigOverride = true;
        }
        else if (option == "notbig")
        {
            bigOverride = false;
        }
        else
        {
            ShowFeedback("Usage: /spawn <mob> [male/female] [shiny] [big]");
            return;
        }
    }

    MobSpawner spawner =
        GetTree()
            .GetFirstNodeInGroup("mob_spawner")
            as MobSpawner;

    if (spawner == null)
    {
        spawner =
            GetTree()
                .Root
                .FindChild(
                    "MobSpawner",
                    true,
                    false
                ) as MobSpawner;
    }

    if (spawner == null)
    {
        ShowFeedback(
            "MobSpawner not found."
        );

        return;
    }

    Vector3 spawnPosition =
        _rayCast.GetCollisionPoint();

    spawnPosition +=
        _rayCast.GetCollisionNormal() * 0.1f;

    bool spawned =
        spawner.TrySpawnMob(
            mobId,
            gender,
            spawnPosition,
            shinyOverride,
            bigOverride
        );

    if (spawned)
    {
        var spawnDetails = new List<string>();

        spawnDetails.Add(
            string.IsNullOrEmpty(gender) ? "random gender" : gender
        );

        if (shinyOverride == true) spawnDetails.Add("shiny");
        else if (shinyOverride == false) spawnDetails.Add("not shiny");

        if (bigOverride == true) spawnDetails.Add("big");
        else if (bigOverride == false) spawnDetails.Add("not big");

        ShowFeedback(
            $"Spawned {mobId} ({string.Join(", ", spawnDetails)})."
        );
    }
    else
    {
        ShowFeedback(
            $"Could not find or spawn mob: {mobId}"
        );
    }

    break;
}

            // =================================================================
            // /kill
            // =================================================================

            case "kill":
                if (!SettingsManager.Instance.IsAdmin)
                {
                    ShowFeedback(
                        "You need admin to use this command."
                    );

                    return;
                }

                if (parts.Length < 2)
                {
                    ShowFeedback(
                        "Usage: /kill all"
                    );

                    return;
                }

                if (parts[1].ToLower() == "all")
                {
                    int killed = 0;

                    foreach (Node node in
                             GetTree().GetNodesInGroup("mobs"))
                    {
                        if (node is Mob mob)
                        {
                            mob.TakeDamage(
                                999999f
                            );

                            killed++;
                        }
                    }

                    ShowFeedback(
                        $"Killed {killed} mobs."
                    );
                }
                else
                {
                    ShowFeedback(
                        $"Unknown kill target: {parts[1]}"
                    );
                }

                break;

            // =================================================================
            // /fly
            // =================================================================

            case "fly":
                if (GameModeManager.Instance == null)
                {
                    ShowFeedback(
                        "GameModeManager not loaded."
                    );

                    return;
                }

                if (!SettingsManager.Instance.IsAdmin &&
                    !GameModeManager.Instance.IsCreate)
                {
                    ShowFeedback(
                        "Fly is only available in Create mode."
                    );

                    return;
                }

                ToggleFly();

                ShowFeedback(
                    _isFlying
                        ? "Flying: ON"
                        : "Flying: OFF"
                );

                break;

            default:
                ShowFeedback(
                    $"Unknown command: /{cmd}"
                );

                break;
        }
    }

    // =========================================================================
    // GAMEMODE + FLY
    // =========================================================================

    private void OnGameModeChanged(
        GameModeManager.GameMode mode)
    {
        if (mode !=
            GameModeManager.GameMode.Create &&
            _isFlying)
        {
            SetFlying(false);
        }
        RefreshHotbarLayout();
    }

    private void ToggleFly()
    {
        SetFlying(!_isFlying);
    }

    private void SetFlying(bool fly)
    {
        _isFlying = fly;

        if (!fly)
        {
            // Do not carry high-speed flight momentum into normal gravity.
            // Releasing flight should leave the player stationary unless
            // they deliberately provide movement input again.
            Velocity = Vector3.Zero;
            _isSliding = false;
            _pilotSlideTime = 0f;
        }
    }

    private void HandleFlyMovement(
        float dt,
        ref Vector3 velocity)
    {
        Vector2 inputDir =
            Input.GetVector(
                "move_left",
                "move_right",
                "move_forward",
                "move_back"
            );

        Vector3 direction =
            (
                Transform.Basis *
                new Vector3(
                    inputDir.X,
                    0,
                    inputDir.Y
                )
            ).Normalized();

        float speed =
            _isSprinting
                ? _flySpeed * 2f
                : _flySpeed;

        velocity.X =
            direction.X * speed;

        velocity.Z =
            direction.Z * speed;

        if (Input.IsActionPressed("jump"))
        {
            velocity.Y =
                _flyVertSpeed;
        }
        else if (Input.IsActionPressed("crouch"))
        {
            velocity.Y =
                -_flyVertSpeed;
        }
        else
        {
            velocity.Y =
                Mathf.MoveToward(
                    velocity.Y,
                    0f,
                    _flyVertSpeed *
                    dt *
                    10f
                );
        }
    }

    // =========================================================================
    // DAMAGE
    // =========================================================================

    public void TakeDamage(
        float amount,
        Vector3? sourcePosition = null,
        string damageCause = null)
    {
        if (_stats == null || _stats.IsDead || amount <= 0f)
            return;

        if (_isDowned)
        {
            _downedTimer = Mathf.Max(0f, _downedTimer - Mathf.Max(1f, amount * 2f));
            return;
        }

        _lastDamageCause = string.IsNullOrWhiteSpace(damageCause)
            ? "Unknown"
            : damageCause;

        if (HasPerk("perk_phd_flopper"))
        {
            string cause = _lastDamageCause.ToLowerInvariant();
            if (cause.Contains("fall"))
            {
                TriggerFlopperBlast(amount);
                return;
            }
            if (IsFlopperProtectedDamage(_lastDamageCause))
                return;
        }

        bool lethalHit = amount >= _stats.Health;
        if (lethalHit && TryConsumeSoloQuickRevive())
            return;

        if (lethalHit && CanEnterDownedState())
        {
            CaptureTombstoneSnapshot();
            _stats.SetHealth(1f);
            BeginDownedState();
            if (sourcePosition.HasValue)
            {
                Vector3 awayFromSource = GlobalPosition - sourcePosition.Value;
                awayFromSource.Y = 0f;
                if (awayFromSource.LengthSquared() > 0.0001f)
                    ApplyDamageImpulse(awayFromSource.Normalized(), 0.6f, 0.3f);
            }
            return;
        }

        if (lethalHit)
            CaptureTombstoneSnapshot();

        _stats.TakeDamage(amount);
        if (!_stats.IsDead)
        {
            if (_playerCamera != null && IsInstanceValid(_playerCamera))
                _playerCamera.PlayDamageBounce();

            if (sourcePosition.HasValue)
            {
                Vector3 awayFromSource = GlobalPosition - sourcePosition.Value;
                awayFromSource.Y = 0f;
                if (awayFromSource.LengthSquared() > 0.0001f)
                    ApplyDamageImpulse(awayFromSource.Normalized(), 1.2f, 0.8f);
            }

            if (HasPerk("perk_widows_wine"))
                TriggerWidowsWineWave();
        }
    }

    private void ApplyDamageImpulse(Vector3 direction, float horizontalForce, float upwardForce)
    {
        direction.Y = 0f;
        if (direction.LengthSquared() > 0.0001f)
            _damageKnockbackVelocity += direction.Normalized() * horizontalForce;

        Velocity = new Vector3(
            Velocity.X,
            Mathf.Max(Velocity.Y, upwardForce),
            Velocity.Z
        );
    }

    public PlayerStats GetStats()
        => _stats;

    public PlayerCamera GetPlayerCamera()
        => _playerCamera;

    public SurvivalProgression GetSurvivalProgression()
        => _survivalProgression;

    public PlayerWorldStats GetWorldStats() => _worldStats;

    public void SaveWorldStats() => _worldStats?.Save();

    public void SaveInventoryFromPauseMenu(
        ChunkManager cm)
    {
        cm.SaveInventory(_inventory);
        cm.SavePlayerUiState(_craftingPanel, _equipmentPanel, _creativePickedBlockStates, _creativePickedContainerContents);
        _survivalProgression?.SaveProgress();
        _worldStats?.Save();

        cm.SavePlayerPosition(
            GlobalPosition,
            Rotation.Y,
            _playerCamera?.GetPitch() ?? 0f
        );
    }

    public void ApplyGearMovement(
        ItemResource gear)
    {
        if (gear.GrantsDoubleJump)
            CanDoubleJump = true;

        if (gear.GrantsWallClimb)
            CanWallClimb = true;

        if (gear.GrantsGliding)
            CanGlide = true;

        if (gear.GrantsGrapple)
            CanGrapple = true;

        WalkSpeed += gear.BonusMovementSpeed;
        SprintSpeed += gear.BonusSprintSpeed;
        CrouchSpeed += gear.BonusCrouchSpeed;
    }

    public void RemoveGearMovement(
        ItemResource gear)
    {
        if (gear.GrantsDoubleJump)
            CanDoubleJump = false;

        if (gear.GrantsWallClimb)
            CanWallClimb = false;

        if (gear.GrantsGliding)
            CanGlide = false;

        if (gear.GrantsGrapple)
            CanGrapple = false;

        WalkSpeed -= gear.BonusMovementSpeed;
        SprintSpeed -= gear.BonusSprintSpeed;
        CrouchSpeed -= gear.BonusCrouchSpeed;
    }
}