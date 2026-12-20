using Godot;
using System;

// EquipmentPanel — gear/appearance slot layout, plus a simple text readout of
// the player's core stats (Health / Stamina / Mana) in the panel's reserved
// bottom space. Slots are still placeholder-only (no equip logic yet); the
// stats readout is live and updates whenever PlayerStats changes.

public partial class EquipmentPanel : Control
{
    // Column 1 = actual gear (will affect stats/movement later)
    private static readonly string[] GearLabels = { "Helmet", "Armor", "Belt", "Boots" };
    // Column 2 = cosmetic appearance layer
    private static readonly string[] ApparelLabels = { "Hat", "Shirt", "Pants", "Boots" };

    private const int SlotSz  = 56;
    private const int SlotGap = 5;
    private const int PanelW  = 271;
    private const int PanelH  = 356;

    private Panel _bg;
    private ItemTooltip _itemTooltip;
    public Panel[] GearSlots    { get; private set; } = new Panel[4];
    public Panel[] ApparelSlots { get; private set; } = new Panel[4];

    public event Action<InputEvent, int> GearSlotInput;
    private readonly string[] _gearItemIds = new string[4];
    private readonly BitmapFontLabel[] _gearItemLabels = new BitmapFontLabel[4];
    private readonly TextureRect[] _gearItemIcons = new TextureRect[4];

    public string GetGearSlotItem(int index)
    {
        return index >= 0 && index < _gearItemIds.Length
            ? _gearItemIds[index]
            : "";
    }

    public void SetGearSlotItem(int index, string itemId)
    {
        if (index < 0 || index >= _gearItemIds.Length)
            return;

        _gearItemIds[index] = itemId ?? "";
        bool hasItem = !string.IsNullOrEmpty(itemId);
        ItemResource item = hasItem ? ItemRegistry.Instance?.GetItem(itemId) : null;
        Texture2D icon = GetGearItemIcon(itemId, item);

        if (_gearItemIcons[index] != null)
        {
            PixelIconLayout.Fit(_gearItemIcons[index], icon,
                new Vector2(SlotSz, SlotSz), 6f);
            _gearItemIcons[index].Visible = icon != null;
        }

        if (_gearItemLabels[index] != null)
        {
            string displayName = !hasItem
                ? GearLabels[index]
                : item?.DisplayName ?? itemId;
            _gearItemLabels[index].Text = displayName;
            _gearItemLabels[index].Visible = !hasItem || icon == null;
        }
    }

    private static Texture2D GetGearItemIcon(string itemId, ItemResource item)
    {
        if (item?.Icon != null)
            return item.Icon;

        if (string.IsNullOrEmpty(itemId))
            return null;

        // Match Creative Menu's icon lookup: search nested item texture
        // folders too, then use the shared unknown-item artwork as a fallback.
        string texturePath = FindItemTexturePath(
            "res://Assets/Textures/Items",
            itemId);

        if (!string.IsNullOrEmpty(texturePath) && ResourceLoader.Exists(texturePath))
            return ResourceLoader.Load<Texture2D>(texturePath);

        if (itemId == "sapling")
        {
            const string plantPath = "res://Assets/Textures/Plants/sapling.png";
            if (ResourceLoader.Exists(plantPath))
                return ResourceLoader.Load<Texture2D>(plantPath);
        }

        const string fallbackPath =
            "res://Assets/Textures/Items/tool/chalk/unknown.png";
        return ResourceLoader.Exists(fallbackPath)
            ? ResourceLoader.Load<Texture2D>(fallbackPath)
            : null;
    }

    private static string FindItemTexturePath(string folderPath, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return "";

        using DirAccess dir = DirAccess.Open(folderPath);
        if (dir == null)
            return "";

        foreach (string fileName in dir.GetFiles())
        {
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;

            string baseName = fileName.Substring(0, fileName.Length - 4);
            if (string.Equals(baseName, itemId, StringComparison.OrdinalIgnoreCase))
            {
                string fullPath = $"{folderPath}/{fileName}";
                if (ResourceLoader.Exists(fullPath))
                    return fullPath;
            }
        }

        foreach (string directoryName in dir.GetDirectories())
        {
            string nestedPath = FindItemTexturePath(
                $"{folderPath}/{directoryName}",
                itemId);
            if (!string.IsNullOrEmpty(nestedPath))
                return nestedPath;
        }

        return "";
    }

    public Godot.Collections.Array GetGearSaveData()
    {
        var saved = new Godot.Collections.Array();
        foreach (string itemId in _gearItemIds)
            saved.Add(itemId ?? "");
        return saved;
    }

    public void LoadGearSaveData(Godot.Collections.Array saved)
    {
        if (saved == null) return;
        for (int i = 0; i < _gearItemIds.Length; i++)
        {
            string itemId = i < saved.Count ? (string)saved[i] : "";
            SetGearSlotItem(i, itemId);
        }
    }

    private PlayerStats _stats;
    private BitmapFontLabel _healthLabel;
    private BitmapFontLabel _staminaLabel;
    private BitmapFontLabel _manaLabel;
    private BitmapFontLabel _levelLabel;

    private CanvasLayer _previewLayer;
    private SubViewportContainer _previewContainer;
    private Control _previewClickArea;
    private SubViewport _previewViewport;
    private Camera3D _previewCamera;
    private Node3D _previewPivot;
    private Node3D _previewHeadPivot;
    private float _previewTargetYaw;
    private float _previewTargetHeadYaw;
    private float _previewTargetPitch;
    private bool _previewLookInitialized;
    private Node3D _previewRightShoulderPivot;
    private Node3D _previewRightElbowPivot;
    private float _previewWaveTimer;
    private const float PreviewWaveDuration = 1.5f;

    // Called by Player before this node enters the tree (same pattern as
    // CraftingPanel.Init) — stores the reference; _Ready() reads it once
    // building the stats section, and events keep it live afterward.
    public void Init(PlayerStats stats)
    {
        _stats = stats;
        if (_stats == null) return;

        _stats.HealthChanged  += OnHealthChanged;
        _stats.StaminaChanged += OnStaminaChanged;
        _stats.ManaChanged    += OnManaChanged;
        _stats.LevelChanged   += OnLevelChanged;
        UpdateLevelLabel(_stats.Level);
    }

    public override void _ExitTree()
    {
        if (_stats != null)
        {
            _stats.HealthChanged  -= OnHealthChanged;
            _stats.StaminaChanged -= OnStaminaChanged;
            _stats.ManaChanged    -= OnManaChanged;
            _stats.LevelChanged   -= OnLevelChanged;
        }

        // The preview uses a separate root CanvasLayer, so explicitly clean
        // it up when the equipment panel leaves the tree.
        if (_previewLayer != null && GodotObject.IsInstanceValid(_previewLayer))
            _previewLayer.QueueFree();
    }

    private void OnHealthChanged(float current, float max) => UpdateStatLabel(_healthLabel, "Health Points", current, max);
    private void OnStaminaChanged(float current, float max) => UpdateStatLabel(_staminaLabel, "Stamina Points", current, max);
    private void OnManaChanged(float current, float max) => UpdateStatLabel(_manaLabel, "Mana Points", current, max);
    private void OnLevelChanged(int level) => UpdateLevelLabel(level);

    private void UpdateLevelLabel(int level)
    {
        if (_levelLabel != null)
            _levelLabel.Text = $"Level: {level}";
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(PanelW, PanelH);
        MouseFilter       = MouseFilterEnum.Stop;

        BuildBackground();
        BuildExternalTitle();
        BuildColumn(GearLabels,    0, GearSlots);
        BuildColumn(ApparelLabels, 1, ApparelSlots);
        BuildStatsSection();
        _itemTooltip = new ItemTooltip();
        AddChild(_itemTooltip);
        BuildPlayerPreview();
    }

    private void BuildPlayerPreview()
    {
        // Render the 3D preview on its own canvas layer above the equipment
        // slots. A SubViewportContainer's ZIndex alone was not consistently
        // winning against the slot controls during the arm-wave animation.
        _previewLayer = new CanvasLayer();
        // Render the full-size player preview above inventory/equipment UI
        // (inventory layer 10 and equipment layer 19), while keeping global
        // tooltips on their higher dedicated layer.
        _previewLayer.Layer = 50;
        GetTree().Root.AddChild(_previewLayer);

        _previewContainer = new SubViewportContainer();
        // Give the viewport the full panel width. The old narrow viewport
        // clipped the waving arm as soon as it swung across a slot; changing
        // CanvasLayer order cannot show pixels clipped by the SubViewport.
        _previewContainer.Position = new Vector2(0f, 28f);
        _previewContainer.Size = new Vector2(PanelW, 247f);
        _previewContainer.Stretch = true;
        _previewContainer.MouseFilter = MouseFilterEnum.Ignore;
        // Draw the player preview at the front of the equipment UI.
        // The equipment CanvasLayer sits below the cursor-item layer, so
        // held items and the operating-system mouse cursor remain on top.
        _previewContainer.ZIndex = 0;
        _previewContainer.ZAsRelative = false;
        _previewContainer.ShowBehindParent = false;
        _previewLayer.AddChild(_previewContainer);

        // Keep click-to-wave limited to the character's original footprint.
        // The wider transparent viewport must not steal clicks from gear slots.
        _previewClickArea = new Control();
        _previewClickArea.Position = new Vector2(70f, 28f);
        _previewClickArea.Size = new Vector2(131f, 239f);
        _previewClickArea.MouseFilter = MouseFilterEnum.Stop;
        _previewClickArea.GuiInput += OnPreviewGuiInput;
        _previewLayer.AddChild(_previewClickArea);

        var viewport = new SubViewport();
        _previewViewport = viewport;
        viewport.Size = new Vector2I(542, 494);
        viewport.World3D = new World3D();
        viewport.TransparentBg = true;
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;

        // A private preview world has no ambient lighting by default. Keep
        // the background transparent, but add soft white ambient light so
        // the model's original textures and colors remain visible.
        var previewEnvironment = new Godot.Environment();
        previewEnvironment.BackgroundMode = Godot.Environment.BGMode.Canvas;
        previewEnvironment.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        previewEnvironment.AmbientLightColor = Colors.White;
        previewEnvironment.AmbientLightEnergy = 0.65f;

        var worldEnvironment = new WorldEnvironment();
        worldEnvironment.Environment = previewEnvironment;
        viewport.AddChild(worldEnvironment);
        _previewContainer.AddChild(viewport);

        _previewPivot = new Node3D();
        viewport.AddChild(_previewPivot);

        CharacterMeta activeCharacter = null;
        if (SaveManager.Instance != null &&
            !string.IsNullOrWhiteSpace(SaveManager.Instance.ActiveCharacterId))
        {
            activeCharacter = SaveManager.Instance.LoadCharacterMeta(
                SaveManager.Instance.ActiveCharacterId);
        }

        PackedScene playerScene =
            PlayerModelAppearance.LoadModelForRace(activeCharacter?.Race);

        if (playerScene == null)
        {
            GD.PrintErr("[EquipmentPanel] Could not load player preview model.");
            return;
        }

        Node3D model = playerScene.Instantiate<Node3D>();
        PlayerModelAppearance.ApplyMatte(model);
        _previewPivot.AddChild(model);
        model.Position = new Vector3(0f, -0.9f, 0f);

        Node3D playerParts = model.FindChild("player", true, false) as Node3D;
        Node3D bones = model.FindChild("bones", true, false) as Node3D;

        if (bones != null)
            bones.Visible = false;

        if (playerParts != null)
        {
            SetPreviewMeshesVisible(playerParts, true);
            BuildHeadPreviewPivot(model, playerParts);
            BuildRightArmPreviewPivots(playerParts);
        }

        var camera = new Camera3D();
        _previewCamera = camera;
        // Keep the character at its normal preview scale. The preview's
        // CanvasLayer, not camera zoom, controls which UI draws in front.
        camera.Fov = 34f;
        camera.Position = new Vector3(0f, 0.12f, -5.25f);
        viewport.AddChild(camera);
        camera.LookAt(Vector3.Zero, Vector3.Up);
        camera.Current = true;

        var light = new DirectionalLight3D();
        light.RotationDegrees = new Vector3(-25f, -25f, 0f);
        light.LightEnergy = 1.0f;
        viewport.AddChild(light);
    }

    private void BuildHeadPreviewPivot(Node3D model, Node3D playerParts)
    {
        Node3D headNode = playerParts.FindChild("head", true, false) as Node3D;
        if (headNode == null)
            return;

        // Keep every facial piece on the same pivot so the inventory preview
        // head turns as one model instead of leaving the eyes and pupils behind.
        Node3D[] faceParts =
        {
            headNode,
            playerParts.FindChild("left eye", true, false) as Node3D,
            playerParts.FindChild("left pupil", true, false) as Node3D,
            playerParts.FindChild("right eye", true, false) as Node3D,
            playerParts.FindChild("right pupil", true, false) as Node3D
        };

        Vector3 headPivotInHead = Vector3.Zero;
        if (headNode is MeshInstance3D headMesh && headMesh.Mesh != null)
        {
            // The head mesh's local AABB starts at the bottom of the head.
            // Use its bottom-centre as the hinge so rotation happens where
            // the head meets the neck, rather than around the middle of the cube.
            Aabb headBounds = headMesh.GetAabb();
            headPivotInHead = new Vector3(
                headBounds.GetCenter().X,
                headBounds.Position.Y,
                headBounds.GetCenter().Z
            );
        }

        // Preserve every imported face-part transform while moving the shared
        // pivot down to the neck hinge at the bottom-centre of the head.
        Vector3 headPivotInModel = model.ToLocal(headNode.ToGlobal(headPivotInHead));
        _previewHeadPivot = new Node3D { Name = "PreviewHeadPivot" };
        model.AddChild(_previewHeadPivot);
        _previewHeadPivot.Position = headPivotInModel;
        PlayerModelAppearance.AttachRaceEarsToHeadPivot(
            playerParts, headNode, _previewHeadPivot);

        foreach (Node3D facePart in faceParts)
        {
            if (facePart != null && IsInstanceValid(facePart))
            {
                facePart.Owner = null;
                facePart.Reparent(_previewHeadPivot, true);
            }
        }
    }

    private void BuildRightArmPreviewPivots(Node3D playerParts)
    {
        Node3D rightBicep = (playerParts.FindChild("right bicep", true, false) ??
                             playerParts.FindChild("right arm", true, false)) as Node3D;
        Node3D rightHand = playerParts.FindChild("right hand", true, false) as Node3D;
        if (rightBicep == null || rightHand == null)
            return;

        _previewRightShoulderPivot = CreatePreviewLimbPivot(
            playerParts, null, "PreviewRightShoulderPivot",
            new Vector3(0.25f, 1.5f, 0f), rightBicep);

        _previewRightElbowPivot = CreatePreviewLimbPivot(
            playerParts, _previewRightShoulderPivot, "PreviewRightElbowPivot",
            new Vector3(0.34375f, 1.125f, 0f), rightHand);
    }

    private Node3D CreatePreviewLimbPivot(
        Node3D playerParts,
        Node3D parentPivot,
        string pivotName,
        Vector3 jointPosition,
        Node3D mesh)
    {
        Node3D pivot = new Node3D { Name = pivotName };
        Node3D pivotParent = parentPivot ?? playerParts;
        pivotParent.AddChild(pivot);
        Vector3 jointWorldPosition = playerParts.ToGlobal(jointPosition);
        pivot.Position = pivotParent.ToLocal(jointWorldPosition);
        mesh.Owner = null;
        mesh.Reparent(pivot, true);
        return pivot;
    }

    private void OnPreviewGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseButton &&
            mouseButton.ButtonIndex == MouseButton.Left &&
            mouseButton.Pressed)
        {
            _previewWaveTimer = PreviewWaveDuration;
            AcceptEvent();
        }
    }

    private void UpdatePreviewWave(float delta)
    {
        if (_previewRightShoulderPivot == null ||
            _previewRightElbowPivot == null)
            return;

        if (_previewWaveTimer > 0f)
            _previewWaveTimer = Mathf.Max(0f, _previewWaveTimer - delta);

        float progress = 1f - _previewWaveTimer / PreviewWaveDuration;
        float envelope = _previewWaveTimer > 0f
            ? Mathf.Sin(progress * Mathf.Pi)
            : 0f;
        float wave = Mathf.Sin((float)Time.GetTicksMsec() * 0.018f);

        Vector3 shoulderTarget = new Vector3(
            0.18f * envelope,
            0f,
            1.72f * envelope);
        Vector3 elbowTarget = new Vector3(
            0.72f * envelope,
            0f,
            wave * 0.72f * envelope);

        float weight = 1f - Mathf.Exp(-delta * 14f);
        _previewRightShoulderPivot.Rotation = new Vector3(
            Mathf.LerpAngle(_previewRightShoulderPivot.Rotation.X, shoulderTarget.X, weight),
            Mathf.LerpAngle(_previewRightShoulderPivot.Rotation.Y, shoulderTarget.Y, weight),
            Mathf.LerpAngle(_previewRightShoulderPivot.Rotation.Z, shoulderTarget.Z, weight));
        _previewRightElbowPivot.Rotation = new Vector3(
            Mathf.LerpAngle(_previewRightElbowPivot.Rotation.X, elbowTarget.X, weight),
            Mathf.LerpAngle(_previewRightElbowPivot.Rotation.Y, elbowTarget.Y, weight),
            Mathf.LerpAngle(_previewRightElbowPivot.Rotation.Z, elbowTarget.Z, weight));
    }

    private void SetPreviewMeshesVisible(Node parent, bool visible)
    {
        foreach (Node child in parent.GetChildren())
        {
            if (child is GeometryInstance3D visual)
                visual.Visible = visible;

            SetPreviewMeshesVisible(child, visible);
        }
    }

    // Keep the current pose when the inventory opens, then ease toward the
    // cursor. This avoids the abrupt first-frame snap.
    public void ResetPreviewLook()
    {
        _previewLookInitialized = true;
    }

    public override void _Process(double delta)
    {
        if (_previewContainer == null || _previewLayer == null)
            return;

        // The preview now lives on its own CanvasLayer, so keep its screen
        // position aligned with this panel while the inventory moves/scales.
        bool previewVisible = IsVisibleInTree();
        _previewLayer.Visible = previewVisible;
        if (!previewVisible)
            return;

        _previewContainer.Position =
            GetGlobalTransformWithCanvas() * new Vector2(0f, 28f);
        if (_previewClickArea != null)
        {
            _previewClickArea.Position =
                GetGlobalTransformWithCanvas() * new Vector2(70f, 28f);
        }

        if (_previewPivot == null)
            return;

        // Use the main game viewport, not this small equipment panel, so the
        // preview keeps following the cursor anywhere while the inventory is open.
        // Map the real mouse position into the preview SubViewport. The old
        // code measured from the centre of the entire game window, which is
        // not where the inventory character is drawn and caused the sideways
        // gaze offset.
        Rect2 previewRect = _previewContainer.GetGlobalRect();
        if (previewRect.Size.X <= 0f || previewRect.Size.Y <= 0f ||
            _previewViewport == null || _previewCamera == null)
            return;

        Vector2 mouse = GetViewport().GetMousePosition();
        Vector2 previewMouse = new Vector2(
            (mouse.X - previewRect.Position.X) / previewRect.Size.X * _previewViewport.Size.X,
            (mouse.Y - previewRect.Position.Y) / previewRect.Size.Y * _previewViewport.Size.Y
        );

        // Cast a ray through the cursor and intersect it with a plane just in
        // front of the model's head. This makes the head look at the actual
        // cursor position, including when the cursor is directly over it.
        Vector3 headWorld = _previewHeadPivot != null &&
            IsInstanceValid(_previewHeadPivot)
                ? _previewHeadPivot.GlobalPosition
                : _previewPivot.GlobalPosition + new Vector3(0f, 1.35f, 0f);

        Vector3 cameraBack = _previewCamera.GlobalBasis.Z.Normalized();
        Vector3 lookPlanePoint = headWorld + cameraBack * 2.0f;
        Vector3 rayOrigin = _previewCamera.ProjectRayOrigin(previewMouse);
        Vector3 rayDirection = _previewCamera.ProjectRayNormal(previewMouse);
        float denominator = rayDirection.Dot(cameraBack);

        if (Mathf.Abs(denominator) < 0.0001f)
            return;

        float rayDistance = (lookPlanePoint - rayOrigin).Dot(cameraBack) / denominator;
        Vector3 mouseTarget = rayOrigin + rayDirection * rayDistance;
        Vector3 lookDirection = mouseTarget - headWorld;

        // The preview model faces -Z. Negative yaw turns its face toward a
        // cursor on the right side of the preview, matching the cursor.
        float horizontalDistance = new Vector2(
            lookDirection.X, lookDirection.Z
        ).Length();

        float totalYaw = -Mathf.Atan2(lookDirection.X, -lookDirection.Z);
        float totalPitch = Mathf.Atan2(lookDirection.Y, horizontalDistance);

        totalYaw = Mathf.Clamp(totalYaw, -1.05f, 1.05f);
        totalPitch = Mathf.Clamp(totalPitch, -0.7f, 0.7f);

        // Let the body follow a little, while the head completes the turn.
        // Let the shoulders and torso follow more of the cursor turn;
        // the head still completes the remaining movement.
        _previewTargetYaw = totalYaw * 0.30f;
        _previewTargetHeadYaw = totalYaw - _previewTargetYaw;
        _previewTargetPitch = totalPitch;

        // On the first visible frame, snap the model to the cursor's current
        // position. Starting at a neutral forward pose makes the preview feel
        // offset until the mouse moves, especially when opening the inventory.
        // A gentler exponential follow makes the gaze feel alive instead
        // of snapping to every cursor movement. This is frame-rate independent.
        float weight = _previewLookInitialized
            ? 1f - Mathf.Exp(-(float)delta * 4.0f)
            : 1f;

        Vector3 bodyRotation = _previewPivot.Rotation;
        bodyRotation.Y = _previewLookInitialized
            ? Mathf.LerpAngle(bodyRotation.Y, _previewTargetYaw, weight)
            : _previewTargetYaw;
        _previewPivot.Rotation = bodyRotation;

        if (_previewHeadPivot != null && IsInstanceValid(_previewHeadPivot))
        {
            Vector3 headRotation = _previewHeadPivot.Rotation;
            headRotation.X = _previewLookInitialized
                ? Mathf.LerpAngle(headRotation.X, _previewTargetPitch, weight)
                : _previewTargetPitch;
            headRotation.Y = _previewLookInitialized
                ? Mathf.LerpAngle(headRotation.Y, _previewTargetHeadYaw, weight)
                : _previewTargetHeadYaw;
            _previewHeadPivot.Rotation = headRotation;
        }

        _previewLookInitialized = true;
        UpdatePreviewWave((float)delta);
    }

    private void BuildBackground()
    {
        _bg = new Panel();
        _bg.AnchorRight  = 1f;
        _bg.AnchorBottom = 1f;
        var s = new StyleBoxFlat();
        s.BgColor                = new Color(0.08f, 0.08f, 0.10f, 0.97f);
        s.BorderColor            = new Color(0.35f, 0.35f, 0.40f);
        s.BorderWidthTop         = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft        = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft    = 4; s.CornerRadiusTopRight    = 4;
        s.CornerRadiusBottomLeft = 4; s.CornerRadiusBottomRight = 4;
        _bg.AddThemeStyleboxOverride("panel", s);
        AddChild(_bg);
    }

    private void BuildExternalTitle()
    {
        var title = new BitmapFontLabel();
        title.Text = "Equipment";
        title.Position = new Vector2(0f, -14f);
        title.AddThemeFontSizeOverride("font_size", 10);
        title.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.75f));
        title.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(title);
    }

    // Reserved bottom strip, below the 4-slot columns (columns end at
    // 14 + 4*56 + 3*5 = 253px).
    private void BuildStatsSection()
    {
        float y = 262f;

        var vb = new VBoxContainer();
        vb.Position          = new Vector2(8f, y);
        vb.CustomMinimumSize = new Vector2(PanelW - 16f, PanelH - y - 8f);
        vb.AddThemeConstantOverride("separation", 6);
        AddChild(vb);

        _healthLabel  = MakeStatLabel();
        _staminaLabel = MakeStatLabel();
        _manaLabel    = MakeStatLabel();
        _levelLabel   = MakeStatLabel();
        vb.AddChild(_healthLabel);
        vb.AddChild(_staminaLabel);
        vb.AddChild(_manaLabel);
        vb.AddChild(_levelLabel);

        // Initial text — if Init() already ran (it does, before _Ready, per
        // Player's build order), _stats is already set here.
        if (_stats != null)
        {
            UpdateStatLabel(_healthLabel,  "Health Points",  _stats.Health,  _stats.MaxHealth);
            UpdateStatLabel(_staminaLabel, "Stamina Points", _stats.Stamina, _stats.MaxStamina);
            UpdateStatLabel(_manaLabel,    "Mana Points",    _stats.Mana,    _stats.MaxMana);
            UpdateLevelLabel(_stats.Level);
        }
    }

    private BitmapFontLabel MakeStatLabel()
    {
        var lbl = new BitmapFontLabel();
        lbl.AddThemeFontSizeOverride("font_size", 12);
        lbl.AddThemeColorOverride("font_color", new Color(0.8f, 0.8f, 0.8f));
        lbl.MouseFilter = MouseFilterEnum.Ignore;
        return lbl;
    }

    private void UpdateStatLabel(BitmapFontLabel lbl, string prefix, float cur, float max)
    {
        if (lbl == null) return;
        lbl.Text = $"{prefix}: {Mathf.RoundToInt(cur)}/{Mathf.RoundToInt(max)}";
    }

    private TextureRect MakeTexRect()
    {
        var tex = new TextureRect();
        tex.ExpandMode    = TextureRect.ExpandModeEnum.IgnoreSize;
        tex.StretchMode   = TextureRect.StretchModeEnum.KeepAspectCentered;
        tex.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        tex.AnchorRight   = 1f; tex.AnchorBottom = 1f;
        tex.OffsetLeft    = 6f; tex.OffsetTop    = 6f;
        tex.OffsetRight   = -6f; tex.OffsetBottom = -6f;
        tex.MouseFilter   = MouseFilterEnum.Ignore;
        return tex;
    }

    private void BuildColumn(string[] labels, int columnIndex, Panel[] target)
    {
        bool isGearColumn = ReferenceEquals(target, GearSlots);
        float startX = columnIndex == 0
            ? 8f
            : PanelW - SlotSz - 8f;
        float startY = 14f;

        for (int i = 0; i < labels.Length; i++)
        {
            var slot = new Panel();
            slot.Position           = new Vector2(startX, startY + i * (SlotSz + SlotGap));
            slot.CustomMinimumSize  = new Vector2(SlotSz, SlotSz);
            slot.Size               = new Vector2(SlotSz, SlotSz);
            slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.4f, 0.4f, 0.4f)));
            slot.MouseFilter        = MouseFilterEnum.Stop;
            slot.MouseEntered += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.7f,0.7f,0.7f)));
            slot.MouseExited  += () => slot.AddThemeStyleboxOverride("panel", MakeSlotStyle(new Color(0.4f,0.4f,0.4f)));
            if (isGearColumn)
            {
                int tooltipIndex = i;
                slot.MouseEntered += () =>
                {
                    string itemId = _gearItemIds[tooltipIndex];
                    if (!string.IsNullOrEmpty(itemId))
                        _itemTooltip?.ShowFor(ItemRegistry.Instance?.GetItem(itemId), slot);
                };
                slot.MouseExited += () => _itemTooltip?.HideTooltip();
            }
            AddChild(slot);

            if (isGearColumn)
            {
                var itemIcon = MakeTexRect();
                itemIcon.Visible = false;
                slot.AddChild(itemIcon);
                _gearItemIcons[i] = itemIcon;
            }

            var lbl = new BitmapFontLabel();
            lbl.Text        = labels[i];
            if (isGearColumn)
                _gearItemLabels[i] = lbl;
            lbl.Position    = new Vector2(2f, 2f);
            lbl.AddThemeFontSizeOverride("font_size", 8);
            lbl.AddThemeColorOverride("font_color", new Color(0.55f, 0.55f, 0.55f));
            lbl.MouseFilter = MouseFilterEnum.Ignore;
            slot.AddChild(lbl);

            target[i] = slot;

            if (isGearColumn)
            {
                // Capture this slot's index, not the for-loop variable.
                // Without a local copy every click can report the final loop index.
                int slotIndex = i;
                slot.GuiInput += ev => GearSlotInput?.Invoke(ev, slotIndex);
            }
        }
    }

    private StyleBoxFlat MakeSlotStyle(Color border)
    {
        var s = new StyleBoxFlat();
        s.BgColor         = new Color(0.15f, 0.15f, 0.15f, 0.85f);
        s.BorderColor     = border;
        s.BorderWidthTop  = 2; s.BorderWidthBottom = 2;
        s.BorderWidthLeft = 2; s.BorderWidthRight  = 2;
        s.CornerRadiusTopLeft     = 3; s.CornerRadiusTopRight    = 3;
        s.CornerRadiusBottomLeft  = 3; s.CornerRadiusBottomRight = 3;
        return s;
    }
}