using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Sonic Adventure-style character selection layout, rebuilt with Box's bitmap
/// font, race models, saved character files, and CMY/RGB name-color palette.
/// The sky backdrop is intentionally omitted so it can be added later.
/// </summary>
public partial class CharacterSelectWheelPanel : Control
{
    public event Action BackRequested;
    public event Action NewCharacterRequested;
    public event Action<CharacterMeta> CharacterPicked;
    public event Action<CharacterMeta> DeleteRequested;

    private readonly List<CharacterMeta> _characters = new();
    private readonly List<MeshInstance3D> _orbitOrbs = new();
    private readonly List<BitmapFontLabel> _orbitLabels = new();
    private BitmapFontLabel _selectedFrontLabel;
    private readonly List<Vector3> _orbitOrbBasePositions = new();
    private readonly List<StandardMaterial3D> _orbitOrbMaterials = new();
    private readonly List<int> _orbSlotIndices = new();
    private Panel _namePlate;

    private SubViewport _viewport;
    private SubViewportContainer _viewportContainer;
    private Camera3D _wheelCamera;
    private Node3D _wheelRoot;
    private Node3D _orbitOrbRoot;
    private Node3D _selectedPreviewRoot;
    private Node3D _selectedPreviewModel;
    private float _targetOrbRotation;
    private float _currentOrbRotation;
    private bool _orbSpinPending;

    private bool _isDraggingPreview;
    private bool _suppressMouseLookUntilPointerLeaves;
    private Vector2 _lastDragMousePosition;
    private float _dragYawOffset;
    private float _mouseLookYaw;
    private float _targetMouseLookYaw;
    private float _mouseLookPitch;
    private float _targetMouseLookPitch;
    private float _dragMotionStrength;
    private float _dragMotionTimer;

    private BitmapFontLabel _selectedName;
    private BitmapFontLabel _selectedDetails;
    private BitmapFontLabel _fileNumber;
    private ProgressBar _completionBar;
    private BitmapFontLabel _completionPercent;
    private BitmapFontLabel _clearLabel;
    private SubViewportContainer _previewViewportContainer;
    private SubViewport _previewViewport;
    private Camera3D _previewCamera;
    private BitmapFontButton _previousButton;
    private BitmapFontButton _nextButton;
    private BitmapFontButton _selectButton;
    private BitmapFontButton _deleteButton;

    private Node3D _leftShoulderPivot;
    private Node3D _rightShoulderPivot;
    private Node3D _leftElbowPivot;
    private Node3D _rightElbowPivot;
    private Node3D _leftHipPivot;
    private Node3D _rightHipPivot;
    private Node3D _leftKneePivot;
    private Node3D _rightKneePivot;
    private Node3D _headPivot;

    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftArmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightArmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftForearmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightForearmParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _leftLowerLegParts = new();
    private readonly List<(Node3D Node, Vector3 RestRotation)> _rightLowerLegParts = new();

    private int _selectedIndex;
    private float _previewRunTime;
    private Vector3 _previewBasePosition;
    private bool _built;

    public CharacterSelectWheelPanel()
    {
        Build();
    }

    public override void _Process(double delta)
    {
        float frameDelta = (float)delta;

        UpdatePointerLook(frameDelta);

        if (_dragMotionTimer > 0f)
            _dragMotionTimer = Mathf.Max(0f, _dragMotionTimer - frameDelta);
        else
            _dragMotionStrength = Mathf.MoveToward(_dragMotionStrength, 0f, frameDelta * 3.5f);

        if (!_isDraggingPreview)
            _dragYawOffset = Mathf.MoveToward(_dragYawOffset, 0f, frameDelta * 1.9f);

        if (_selectedPreviewModel != null &&
            GodotObject.IsInstanceValid(_selectedPreviewModel))
            UpdateRunningPreview(frameDelta);

        UpdateOrbitSystem(frameDelta);
    }



    public override void _Input(InputEvent @event)
    {
        if (_isDraggingPreview &&
            @event is InputEventMouseButton mouseButton &&
            mouseButton.ButtonIndex == MouseButton.Left &&
            !mouseButton.Pressed)
        {
            _isDraggingPreview = false;
            _suppressMouseLookUntilPointerLeaves = true;
            _targetMouseLookYaw = 0f;
            _targetMouseLookPitch = 0f;
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseButton &&
            mouseButton.ButtonIndex == MouseButton.Left)
        {
            if (mouseButton.Pressed)
            {
                if (TrySelectOrbAt(mouseButton.Position))
                {
                    AcceptEvent();
                    return;
                }

                if (IsPointerOverPreview(mouseButton.Position))
                {
                    _isDraggingPreview = true;
                    _lastDragMousePosition = mouseButton.Position;
                    _targetMouseLookYaw = 0f;
                    _targetMouseLookPitch = 0f;
                    _suppressMouseLookUntilPointerLeaves = true;
                    AcceptEvent();
                    return;
                }
            }
            else if (_isDraggingPreview)
            {
                _isDraggingPreview = false;
                _suppressMouseLookUntilPointerLeaves = true;
                _targetMouseLookYaw = 0f;
                _targetMouseLookPitch = 0f;
                AcceptEvent();
                return;
            }
        }

        if (@event is InputEventMouseMotion motion && _isDraggingPreview)
        {
            Vector2 mouseDelta = motion.Position - _lastDragMousePosition;
            _lastDragMousePosition = motion.Position;

            // Dragging the model turns it left/right. The motion adds a small
            // outward arm/leg flare, then settles naturally when the pointer stops.
            _dragYawOffset = WrapAngle(_dragYawOffset + mouseDelta.X * 0.012f);
            _dragMotionStrength = Mathf.Clamp(Mathf.Abs(mouseDelta.X) / 22f, 0f, 1f);
            _dragMotionTimer = 0.16f;
            _targetMouseLookYaw = 0f;
            _targetMouseLookPitch = 0f;
            AcceptEvent();
        }
    }

    private bool TrySelectOrbAt(Vector2 panelPosition)
    {
        if (_orbSpinPending)
            return false;

        const float hitRadius = 34f;
        float closestDistanceSquared = hitRadius * hitRadius;
        int clickedOrb = -1;

        for (int i = 0; i < _orbitOrbs.Count; i++)
        {
            if (i >= _orbSlotIndices.Count)
                continue;

            if (!TryProjectWorldToPanel(_orbitOrbs[i].GlobalPosition, out Vector2 orbPoint))
                continue;

            float distanceSquared = (panelPosition - orbPoint).LengthSquared();
            if (distanceSquared <= closestDistanceSquared)
            {
                closestDistanceSquared = distanceSquared;
                clickedOrb = i;
            }
        }

        if (clickedOrb < 0)
            return false;

        int clickedSlot = _orbSlotIndices[clickedOrb] < 0
            ? _characters.Count
            : _orbSlotIndices[clickedOrb];

        float orbitCount = Mathf.Max(1, _orbitOrbs.Count);
        float orbBaseAngle = Mathf.Pi * 0.5f + Mathf.Tau * clickedOrb / orbitCount;
        float rotationToBottom = WrapAngle(-Mathf.Pi * 0.5f - (orbBaseAngle + _currentOrbRotation));

        _selectedIndex = clickedSlot;
        _targetOrbRotation = _currentOrbRotation + rotationToBottom;
        _orbSpinPending = Mathf.Abs(rotationToBottom) > 0.001f;
        UpdateSelection(false);

        if (!_orbSpinPending)
            UpdateOrbitLabels();

        return true;
    }

    private bool IsPointerOverPreview(Vector2 panelPosition)
    {
        if (_selectedPreviewModel == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewModel) ||
            _viewportContainer == null ||
            _viewportContainer.Size.X <= 0f ||
            _viewportContainer.Size.Y <= 0f ||
            !TryProjectWorldToPanel(
                _selectedPreviewModel.ToGlobal(new Vector3(0f, 1.15f, 0f)),
                out Vector2 previewCenter))
            return false;

        Vector2 offset = panelPosition - previewCenter;
        float xRadius = _viewportContainer.Size.X * 0.24f;
        float yRadius = _viewportContainer.Size.Y * 0.40f;
        float ellipse = (offset.X * offset.X) / (xRadius * xRadius) +
                        (offset.Y * offset.Y) / (yRadius * yRadius);
        return ellipse <= 1f;
    }

    private bool TryProjectWorldToPanel(Vector3 worldPosition, out Vector2 panelPosition)
    {
        panelPosition = Vector2.Zero;
        if (_wheelCamera == null ||
            _viewportContainer == null ||
            _viewport == null ||
            !_wheelCamera.IsInsideTree() ||
            !_viewportContainer.IsInsideTree() ||
            _viewport.Size.X <= 0 ||
            _viewport.Size.Y <= 0)
            return false;

        Vector2 containerSize = _viewportContainer.Size;
        if (containerSize.X <= 0f || containerSize.Y <= 0f)
            return false;

        Vector2 viewportPoint = _wheelCamera.UnprojectPosition(worldPosition);
        Vector2 viewportScale = new Vector2(
            containerSize.X / _viewport.Size.X,
            containerSize.Y / _viewport.Size.Y);
        panelPosition = _viewportContainer.Position + viewportPoint * viewportScale;
        return true;
    }

    private void ResetPreviewLookToMouse()
    {
        if (_selectedPreviewModel == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewModel))
            return;

        _suppressMouseLookUntilPointerLeaves = false;
        UpdatePointerLook(1f);
        _mouseLookYaw = _targetMouseLookYaw;
        _mouseLookPitch = _targetMouseLookPitch;
    }

    private void UpdatePointerLook(float delta)
    {
        _targetMouseLookYaw = 0f;
        _targetMouseLookPitch = 0f;

        if (_isDraggingPreview)
        {
            _mouseLookYaw = Mathf.Lerp(_mouseLookYaw, 0f, Mathf.Clamp(delta * 6f, 0f, 1f));
            _mouseLookPitch = Mathf.Lerp(_mouseLookPitch, 0f, Mathf.Clamp(delta * 6f, 0f, 1f));
            return;
        }

        if (_previewViewportContainer == null || _previewCamera == null ||
            _selectedPreviewModel == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewModel))
            return;

        // Match the equipment preview: map the real mouse position into this
        // SubViewport, then cast a camera ray through it toward the head.
        Rect2 previewRect = _previewViewportContainer.GetGlobalRect();
        if (previewRect.Size.X <= 0f || previewRect.Size.Y <= 0f ||
            _previewViewport == null || _previewViewport.Size.X <= 0 ||
            _previewViewport.Size.Y <= 0)
            return;

        Vector2 mouse = GetViewport().GetMousePosition();
        Vector2 previewMouse = new Vector2(
            (mouse.X - previewRect.Position.X) / previewRect.Size.X * _previewViewport.Size.X,
            (mouse.Y - previewRect.Position.Y) / previewRect.Size.Y * _previewViewport.Size.Y);

        Vector3 headWorld = _headPivot != null && GodotObject.IsInstanceValid(_headPivot)
            ? _headPivot.GlobalPosition
            : _selectedPreviewModel.GlobalPosition + new Vector3(0f, 1.35f, 0f);
        Vector3 cameraBack = _previewCamera.GlobalBasis.Z.Normalized();
        Vector3 lookPlanePoint = headWorld + cameraBack * 2f;
        Vector3 rayOrigin = _previewCamera.ProjectRayOrigin(previewMouse);
        Vector3 rayDirection = _previewCamera.ProjectRayNormal(previewMouse);
        float denominator = rayDirection.Dot(cameraBack);
        if (Mathf.Abs(denominator) < 0.0001f)
            return;

        float rayDistance = (lookPlanePoint - rayOrigin).Dot(cameraBack) / denominator;
        Vector3 mouseTarget = rayOrigin + rayDirection * rayDistance;
        Vector3 lookDirection = mouseTarget - headWorld;
        float horizontalDistance = new Vector2(lookDirection.X, lookDirection.Z).Length();

        // Same head-target ray math used by the equipment preview, with a
        // smaller range so the selector keeps its forward-facing presentation.
        // This preview model is rotated 180 degrees to face the camera, so
        // its forward direction is +Z (unlike the inventory preview's -Z).
        _targetMouseLookYaw = Mathf.Clamp(
            Mathf.Atan2(lookDirection.X, lookDirection.Z), -0.72f, 0.72f);
        _targetMouseLookPitch = Mathf.Clamp(
            Mathf.Atan2(lookDirection.Y, horizontalDistance), -0.48f, 0.48f);

        float weight = 1f - Mathf.Exp(-Mathf.Max(0f, delta) * 5.5f);
        _mouseLookYaw = Mathf.LerpAngle(_mouseLookYaw, _targetMouseLookYaw, weight);
        _mouseLookPitch = Mathf.LerpAngle(_mouseLookPitch, _targetMouseLookPitch, weight);
    }

    private static float WrapAngle(float angle)
    {
        while (angle > Mathf.Pi)
            angle -= Mathf.Tau;
        while (angle < -Mathf.Pi)
            angle += Mathf.Tau;
        return angle;
    }

    public void SetCharacters(List<CharacterMeta> characters, string activeCharacterId)
    {
        _characters.Clear();
        if (characters != null)
            _characters.AddRange(characters);

        _selectedIndex = _characters.FindIndex(c => c.Id == activeCharacterId);
        if (_selectedIndex < 0)
            _selectedIndex = 0;

        RebuildOrbitVisuals();
        UpdateSelection();
    }

    private void Build()
    {
        if (_built)
            return;
        _built = true;

        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        // Flat neutral backdrop for now. The sky image/background is deliberately
        // left out so the matching sky layer can be added as its own later pass.
        var background = new ColorRect
        {
            Color = new Color(0.035f, 0.045f, 0.060f, 1f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(background);

        BuildTitleBar();
        BuildBottomFileBar();
        BuildViewport();
        // Draw orbit labels over the ring/balls while keeping their projected
        // positions tied to each orb. The central model remains the focal point.
        BuildOrbitNameLabels();
        BuildPreviewOverlay();
        BuildActionControls();
    }

    private void BuildTitleBar()
    {
        var titleBar = new Panel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetTop = 0f,
            OffsetBottom = 62f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleBar.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.035f, 0.40f, 0.13f),
            new Color(0.015f, 0.19f, 0.065f), 3));
        AddChild(titleBar);

        var title = new BitmapFontLabel
        {
            Text = "Select a character",
            AnchorLeft = 0f,
            AnchorRight = 0.72f,
            AnchorTop = 0f,
            AnchorBottom = 1f,
            OffsetLeft = 34f,
            OffsetTop = 0f,
            OffsetBottom = 0f,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 28);
        title.AddThemeColorOverride("font_color", Colors.White);
        titleBar.AddChild(title);
    }

    private void BuildViewport()
    {
        _viewportContainer = new SubViewportContainer
        {
            AnchorLeft = 0.155f,
            AnchorRight = 0.845f,
            AnchorTop = 0.085f,
            AnchorBottom = 0.81f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_viewportContainer);

        _viewport = new SubViewport
        {
            Size = new Vector2I(1000, 700),
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            World3D = new World3D()
        };
        _viewportContainer.AddChild(_viewport);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0f, 0f, 0f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.90f, 0.95f, 1f),
            AmbientLightEnergy = 0.95f
        };
        _viewport.AddChild(new WorldEnvironment { Environment = environment });

        _wheelCamera = new Camera3D
        {
            // Keep the orbit's optical center aligned with the viewport center.
            // The wider field of view also leaves headroom for taller race models.
            Position = new Vector3(0f, 0f, 9.35f),
            Current = true,
            Fov = 48f
        };
        _viewport.AddChild(_wheelCamera);
        _wheelCamera.Rotation = Vector3.Zero;

        var keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-30f, -24f, 0f),
            LightEnergy = 1.22f,
            ShadowEnabled = false
        };
        _viewport.AddChild(keyLight);

        var fillLight = new OmniLight3D
        {
            Position = new Vector3(-2.8f, 2.4f, 4f),
            LightEnergy = 0.42f,
            OmniRange = 9f
        };
        _viewport.AddChild(fillLight);

        _wheelRoot = new Node3D { Name = "CharacterSelectionRing" };
        _viewport.AddChild(_wheelRoot);

        // The ring is a hollow orange torus, not a solid disc.
        var ring = new MeshInstance3D
        {
            Name = "OrangeCharacterRing",
            Mesh = new TorusMesh
            {
                InnerRadius = 2.67f,
                OuterRadius = 2.83f,
                Rings = 96,
                RingSegments = 16
            },
            Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f),
            Position = new Vector3(0f, 0f, -0.58f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.55f, 0.035f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                EmissionEnabled = true,
                Emission = new Color(0.70f, 0.22f, 0.01f),
                Roughness = 1f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            }
        };
        _wheelRoot.AddChild(ring);

        // Orbs are built from the actual saved character list in SetCharacters.
        _orbitOrbRoot = new Node3D { Name = "CharacterOrbOrbit" };
        _wheelRoot.AddChild(_orbitOrbRoot);
    }

    private void BuildPreviewOverlay()
    {
        _previewViewportContainer = new SubViewportContainer
        {
            AnchorLeft = 0.155f,
            AnchorRight = 0.845f,
            AnchorTop = 0.085f,
            AnchorBottom = 0.81f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_previewViewportContainer);

        // The selected name is the only orbit label drawn above the character.
        _selectedFrontLabel = new BitmapFontLabel
        {
            Text = "",
            Size = new Vector2(380f, 42f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            PixelScale = 3,
            OutlineColor = Colors.Black,
            OutlineSize = 1
        };
        AddChild(_selectedFrontLabel);

        _previewViewport = new SubViewport
        {
            Size = new Vector2I(1000, 700),
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            World3D = new World3D()
        };
        _previewViewportContainer.AddChild(_previewViewport);
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0f, 0f, 0f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.90f, 0.95f, 1f),
            AmbientLightEnergy = 0.95f
        };
        _previewViewport.AddChild(new WorldEnvironment { Environment = environment });
        _previewViewport.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-30f, -24f, 0f),
            LightEnergy = 1.22f,
            ShadowEnabled = false
        });
        _previewViewport.AddChild(new OmniLight3D
        {
            Position = new Vector3(-2.8f, 2.4f, 4f),
            LightEnergy = 0.42f,
            OmniRange = 9f
        });
        _previewCamera = new Camera3D
        {
            Position = new Vector3(0f, 0f, 9.35f),
            Current = true,
            Fov = 48f
        };
        _previewViewport.AddChild(_previewCamera);
        _selectedPreviewRoot = new Node3D { Name = "SelectedCharacterPreview" };
        _previewViewport.AddChild(_selectedPreviewRoot);
    }

    private static MeshInstance3D CreateOrb(string name, Color color, float radius)
    {
        var orb = new MeshInstance3D
        {
            Name = name,
            Mesh = new SphereMesh
            {
                Radius = radius,
                Height = radius * 2f,
                RadialSegments = 24,
                Rings = 16
            },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = color,
                Metallic = 0.10f,
                Roughness = 0.22f,
                EmissionEnabled = true,
                Emission = new Color(0f, 0f, 0f),
                EmissionEnergyMultiplier = 1.25f,
                SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled
            }
        };

        var highlight = new MeshInstance3D
        {
            Name = "GlossHighlight",
            Position = new Vector3(-radius * 0.28f, radius * 0.34f, radius * 0.76f),
            Scale = new Vector3(0.45f, 0.23f, 0.10f),
            Mesh = new SphereMesh
            {
                Radius = radius * 0.48f,
                Height = radius * 0.96f,
                RadialSegments = 12,
                Rings = 8
            },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 1f, 1f, 0.75f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            }
        };
        orb.AddChild(highlight);
        return orb;
    }

    private void BuildOrbitNameLabels()
    {
        // Name labels are created alongside their matching character orbs.
    }

    private static Vector3 GetOrbitPosition(int index, int count)
    {
        const float radius = 2.75f;
        float angle = Mathf.Pi * 0.5f + Mathf.Tau * index / Mathf.Max(1, count);
        return new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0.10f);
    }

    private void RebuildOrbitVisuals()
    {
        foreach (MeshInstance3D orb in _orbitOrbs)
            if (GodotObject.IsInstanceValid(orb)) orb.QueueFree();
        foreach (BitmapFontLabel label in _orbitLabels)
            if (GodotObject.IsInstanceValid(label)) label.QueueFree();

        _orbitOrbs.Clear();
        _orbitLabels.Clear();
        _orbitOrbBasePositions.Clear();
        _orbitOrbMaterials.Clear();
        _orbSlotIndices.Clear();

        int characterCount = _characters.Count;
        int orbitCount = characterCount + 1; // The final orb is the create-character slot.
        _orbSpinPending = false;
        for (int i = 0; i < orbitCount; i++)
        {
            bool createOrb = i == characterCount;
            Vector3 position = GetOrbitPosition(i, orbitCount);
            var orb = CreateOrb(createOrb ? "NewCharacterOrb" : $"CharacterOrb{i}",
                new Color(0.015f, 0.17f, 0.95f), 0.36f);
            orb.Position = position;
            _orbitOrbRoot.AddChild(orb);
            _orbitOrbs.Add(orb);
            _orbitOrbBasePositions.Add(position);
            _orbitOrbMaterials.Add(orb.MaterialOverride as StandardMaterial3D);
            _orbSlotIndices.Add(createOrb ? -1 : i);

            var label = new BitmapFontLabel
            {
                Text = "",
                Position = Vector2.Zero,
                Size = new Vector2(orbitCount >= 8 ? 170f : orbitCount >= 6 ? 210f : 270f, 42f),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
                PixelScale = 3,
                OutlineColor = Colors.Black,
                OutlineSize = 1,
                FontColor = Colors.White
            };
            AddChild(label);
            if (_previewViewportContainer != null)
                MoveChild(label, _previewViewportContainer.GetIndex());
            _orbitLabels.Add(label);
        }

        if (_selectedFrontLabel != null)
        {
            _selectedFrontLabel.Text = "";
            _selectedFrontLabel.Visible = false;
        }

        if (characterCount > 0)
        {
            float angle = Mathf.Pi * 0.5f + Mathf.Tau * _selectedIndex / orbitCount;
            _currentOrbRotation = WrapAngle(-Mathf.Pi * 0.5f - angle);
            _targetOrbRotation = _currentOrbRotation;
            _orbitOrbRoot.Rotation = new Vector3(0f, 0f, _currentOrbRotation);
        }
        else
        {
            _currentOrbRotation = 0f;
            _targetOrbRotation = 0f;
            _orbitOrbRoot.Rotation = Vector3.Zero;
        }
    }



    private void BuildBottomFileBar()
    {
        var fileBar = new Panel
        {
            AnchorLeft = 0.045f,
            AnchorRight = 0.955f,
            AnchorTop = 0.845f,
            AnchorBottom = 0.965f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fileBar.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.045f, 0.55f, 0.94f),
            new Color(0.015f, 0.12f, 0.27f), 3));
        AddChild(fileBar);

        var fileLabel = new BitmapFontLabel
        {
            Text = "FILE",
            AnchorLeft = 0f,
            AnchorRight = 0.075f,
            AnchorTop = 0f,
            AnchorBottom = 1f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fileLabel.AddThemeFontSizeOverride("font_size", 18);
        fileLabel.AddThemeColorOverride("font_color", Colors.White);
        fileBar.AddChild(fileLabel);

        CreateUiBall(fileBar, new Color(0.98f, 0.045f, 0.035f), 0.115f);
        _fileNumber = new BitmapFontLabel
        {
            AnchorLeft = 0.115f,
            AnchorRight = 0.115f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -30f,
            OffsetRight = 30f,
            OffsetTop = -30f,
            OffsetBottom = 30f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _fileNumber.AddThemeFontSizeOverride("font_size", 20);
        _fileNumber.AddThemeColorOverride("font_color", Colors.White);
        fileBar.AddChild(_fileNumber);

        // The name/progress panel is centered between the two outer balls.
        _namePlate = new Panel
        {
            AnchorLeft = 0.205f,
            AnchorRight = 0.795f,
            AnchorTop = 0.09f,
            AnchorBottom = 0.91f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _namePlate.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.98f, 0.98f, 0.94f),
            new Color(0.015f, 0.025f, 0.04f), 4));
        fileBar.AddChild(_namePlate);

        _selectedName = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0.04f,
            AnchorBottom = 0.40f,
            OffsetLeft = 18f,
            OffsetRight = -18f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedName.AddThemeFontSizeOverride("font_size", 24);
        _selectedName.FontColor = Colors.Black;
        _namePlate.AddChild(_selectedName);

        _selectedDetails = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0.04f,
            AnchorBottom = 0.40f,
            OffsetLeft = 18f,
            OffsetRight = -18f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        _selectedDetails.AddThemeFontSizeOverride("font_size", 24);
        _selectedDetails.FontColor = Colors.Black;
        _namePlate.AddChild(_selectedDetails);

        _completionBar = new ProgressBar
        {
            AnchorLeft = 0.08f,
            AnchorRight = 0.92f,
            AnchorTop = 0.44f,
            AnchorBottom = 0.59f,
            MinValue = 0,
            MaxValue = 100,
            ShowPercentage = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _completionBar.AddThemeStyleboxOverride("background", MakeStyle(
            new Color(0.16f, 0.17f, 0.18f), new Color(0.02f, 0.03f, 0.04f), 1));
        _completionBar.AddThemeStyleboxOverride("fill", MakeStyle(
            new Color(0.12f, 0.78f, 0.20f), new Color(0.035f, 0.34f, 0.075f), 1));
        _namePlate.AddChild(_completionBar);

        CreateUiBall(fileBar, new Color(0.12f, 0.78f, 0.20f), 0.875f);
        _completionPercent = new BitmapFontLabel
        {
            AnchorLeft = 0.875f,
            AnchorRight = 0.875f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -30f,
            OffsetRight = 30f,
            OffsetTop = -30f,
            OffsetBottom = 30f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            PixelScale = 2,
            FontColor = Colors.White
        };
        fileBar.AddChild(_completionPercent);

        _clearLabel = new BitmapFontLabel
        {
            Text = "CLEAR",
            AnchorLeft = 0.925f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 1f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            PixelScale = 2,
            FontColor = Colors.White,
            Visible = true
        };
        _clearLabel.AddThemeFontSizeOverride("font_size", 18);
        fileBar.AddChild(_clearLabel);
    }

    private static Control CreateUiBall(Control parent, Color color, float centerX)
    {
        var container = new SubViewportContainer
        {
            AnchorLeft = centerX,
            AnchorRight = centerX,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -30f,
            OffsetRight = 30f,
            OffsetTop = -30f,
            OffsetBottom = 30f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(container);

        var viewport = new SubViewport
        {
            Size = new Vector2I(72, 72),
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            World3D = new World3D()
        };
        container.AddChild(viewport);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0f, 0f, 0f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.9f, 0.95f, 1f),
            AmbientLightEnergy = 0.75f
        };
        viewport.AddChild(new WorldEnvironment { Environment = environment });
        viewport.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-28f, -35f, 0f),
            LightEnergy = 1.35f,
            ShadowEnabled = false
        });
        viewport.AddChild(new OmniLight3D
        {
            Position = new Vector3(-1.2f, 1.4f, 2.3f),
            LightEnergy = 0.55f,
            OmniRange = 5f
        });
        viewport.AddChild(new Camera3D
        {
            // Keep the same 0.36-radius sphere used by the character ring;
            // move the camera closer so the 72px viewport shows it as a full ball.
            Position = new Vector3(0f, 0f, 1.0f),
            Current = true,
            Fov = 43f
        });
        viewport.AddChild(new MeshInstance3D
        {
            Name = "SelectorUiBall",
            Mesh = new SphereMesh
            {
                Radius = 0.36f,
                Height = 0.72f,
                RadialSegments = 32,
                Rings = 24
            },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = color,
                Metallic = 0.12f,
                Roughness = 0.20f,
                EmissionEnabled = true,
                Emission = color * 0.035f,
                EmissionEnergyMultiplier = 1.0f
            }
        });
        return container;
    }

    private void BuildActionControls()
    {
        var backButton = MakeButton("BACK", 94f);
        backButton.AnchorLeft = 0.045f;
        backButton.AnchorRight = 0.045f;
        backButton.AnchorTop = 0.105f;
        backButton.AnchorBottom = 0.105f;
        backButton.OffsetLeft = 0f;
        backButton.OffsetRight = 94f;
        backButton.OffsetTop = 0f;
        backButton.OffsetBottom = 38f;
        backButton.Pressed += () => BackRequested?.Invoke();
        AddChild(backButton);

        _previousButton = MakeButton("<", 48f);
        _previousButton.AnchorLeft = 0.29f;
        _previousButton.AnchorRight = 0.29f;
        _previousButton.AnchorTop = 0.755f;
        _previousButton.AnchorBottom = 0.755f;
        _previousButton.OffsetLeft = 0f;
        _previousButton.OffsetRight = 48f;
        _previousButton.OffsetTop = 0f;
        _previousButton.OffsetBottom = 40f;
        _previousButton.Pressed += Previous;
        AddChild(_previousButton);

        _nextButton = MakeButton(">", 48f);
        _nextButton.AnchorLeft = 0.71f;
        _nextButton.AnchorRight = 0.71f;
        _nextButton.AnchorTop = 0.755f;
        _nextButton.AnchorBottom = 0.755f;
        _nextButton.OffsetLeft = -48f;
        _nextButton.OffsetRight = 0f;
        _nextButton.OffsetTop = 0f;
        _nextButton.OffsetBottom = 40f;
        _nextButton.Pressed += Next;
        AddChild(_nextButton);

        _selectButton = MakeButton("PLAY / SELECT", 210f);
        _selectButton.AnchorLeft = 0.5f;
        _selectButton.AnchorRight = 0.5f;
        _selectButton.AnchorTop = 0.62f;
        _selectButton.AnchorBottom = 0.62f;
        _selectButton.OffsetLeft = -105f;
        _selectButton.OffsetRight = 105f;
        _selectButton.OffsetTop = 0f;
        _selectButton.OffsetBottom = 30f;
        _selectButton.CustomMinimumSize = new Vector2(210f, 30f);
        _selectButton.PixelScale = 2;
        _selectButton.CaptionColor = Colors.White;
        _selectButton.AddThemeStyleboxOverride("normal", MakeStyle(
            new Color(0.035f, 0.48f, 0.16f, 0.98f),
            new Color(0.015f, 0.22f, 0.075f), 2));
        _selectButton.AddThemeStyleboxOverride("hover", MakeStyle(
            new Color(0.07f, 0.66f, 0.23f, 1f),
            new Color(0.24f, 0.88f, 0.38f), 2));
        _selectButton.AddThemeStyleboxOverride("pressed", MakeStyle(
            new Color(0.02f, 0.30f, 0.10f, 1f),
            new Color(0.015f, 0.22f, 0.075f), 2));
        _selectButton.Pressed += ConfirmSelection;
        _namePlate.AddChild(_selectButton);

        _deleteButton = MakeButton("DELETE", 100f);
        _deleteButton.AnchorLeft = 0.84f;
        _deleteButton.AnchorRight = 0.84f;
        _deleteButton.AnchorTop = 0.62f;
        _deleteButton.AnchorBottom = 0.62f;
        _deleteButton.OffsetLeft = -50f;
        _deleteButton.OffsetRight = 50f;
        _deleteButton.OffsetTop = 0f;
        _deleteButton.OffsetBottom = 30f;
        _deleteButton.CustomMinimumSize = new Vector2(100f, 30f);
        _deleteButton.PixelScale = 2;
        _deleteButton.CaptionColor = new Color(1f, 0.36f, 0.32f);
        _deleteButton.Pressed += DeleteSelected;
        _namePlate.AddChild(_deleteButton);
    }

    private void RebuildSelectedPreview()
    {
        if (_selectedPreviewRoot == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewRoot))
            return;

        foreach (Node child in _selectedPreviewRoot.GetChildren())
        {
            _selectedPreviewRoot.RemoveChild(child);
            child.QueueFree();
        }

        _selectedPreviewModel = null;
        ClearPreviewRig();
        _dragYawOffset = 0f;
        _mouseLookYaw = 0f;
        _mouseLookPitch = 0f;
        _dragMotionStrength = 0f;
        _dragMotionTimer = 0f;

        bool createSlot = _selectedIndex >= _characters.Count;
        string race = createSlot
            ? "Human"
            : (string.IsNullOrWhiteSpace(_characters[_selectedIndex].Race)
                ? "Human"
                : _characters[_selectedIndex].Race);
        int skin = createSlot ? 0 : _characters[_selectedIndex].Skin;

        PackedScene previewScene = PlayerModelAppearance.LoadModelForRace(race);
        if (previewScene == null)
            return;

        Node3D model = previewScene.Instantiate<Node3D>();
        PlayerModelAppearance.ApplySkin(model, race, skin);
        PlayerModelAppearance.ApplyMatte(model);
        if (createSlot)
            ApplyBlackSilhouette(model);

        Node3D bones = model.FindChild("bones", true, false) as Node3D;
        if (bones != null)
            bones.Visible = false;

        // Put the model in front of the ring. Use the unscaled Bunny body as
        // the selector's live reference so every race is sized to the Bunny,
        // rather than relying on a guessed constant height.
        model.Position = new Vector3(0f, -0.05f, 1.05f);
        model.Rotation = new Vector3(-0.035f, Mathf.Pi, 0f);
        model.Scale = Vector3.One;
        _selectedPreviewRoot.AddChild(model);
        float bunnyBodyHeight = GetBunnyPreviewBodyHeight();
        FitPreviewModelToViewport(model, bunnyBodyHeight);
        _previewBasePosition = model.Position;
        _selectedPreviewModel = model;

        BuildPreviewRig(model);
        _previewRunTime = 0f;
        _suppressMouseLookUntilPointerLeaves = false;
        CallDeferred(nameof(ResetPreviewLookToMouse));
    }

    private float GetBunnyPreviewBodyHeight()
    {
        PackedScene bunnyScene = PlayerModelAppearance.LoadModelForRace("Bunny");
        if (bunnyScene == null)
            return 5.55f;

        Node3D bunnyReference = bunnyScene.Instantiate<Node3D>();
        _selectedPreviewRoot.AddChild(bunnyReference);
        float height = GetPreviewBodyHeight(bunnyReference);
        _selectedPreviewRoot.RemoveChild(bunnyReference);
        bunnyReference.Free();

        return height > 0.01f ? height : 5.55f;
    }

    private static void FitPreviewModelToViewport(Node3D model, float targetHeight)
    {
        Vector2 bodyBounds = GetPreviewBodyBounds(model);
        float height = bodyBounds.Y - bodyBounds.X;
        if (height > 0.01f)
        {
            float scale = targetHeight / height;
            model.Scale = Vector3.One * scale;
            model.Position = new Vector3(0f, -(bodyBounds.X + bodyBounds.Y) * 0.5f * scale, 1.05f);
        }
        else
        {
            model.Scale = Vector3.One * 2.4f;
            model.Position = new Vector3(0f, -0.05f, 1.05f);
        }
    }

    private static float GetPreviewBodyHeight(Node3D model)
    {
        Vector2 bounds = GetPreviewBodyBounds(model);
        return bounds.Y - bounds.X;
    }

    private static Vector2 GetPreviewBodyBounds(Node3D model)
    {
        // These are the actual body parts used by the preview rig. Deliberately
        // measure only them: race ears and other decorative meshes are excluded.
        var bodyPartNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "body",
            "right leg", "lower right leg",
            "left leg", "lower left leg",
            "left arm", "left bicep", "left hand",
            "right arm", "right bicep", "right hand",
            "head"
        };

        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        foreach (Node node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh ||
                mesh.Mesh == null ||
                !bodyPartNames.Contains(mesh.Name.ToString()))
                continue;

            Aabb bounds = mesh.GetAabb();
            Transform3D toModel = model.GlobalTransform.AffineInverse() * mesh.GlobalTransform;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 localCorner = bounds.Position + new Vector3(
                    (corner & 1) == 0 ? 0f : bounds.Size.X,
                    (corner & 2) == 0 ? 0f : bounds.Size.Y,
                    (corner & 4) == 0 ? 0f : bounds.Size.Z);
                float y = (toModel * localCorner).Y;
                minY = Mathf.Min(minY, y);
                maxY = Mathf.Max(maxY, y);
            }
        }

        return new Vector2(minY, maxY);
    }

    private static void ApplyBlackSilhouette(Node3D model)
    {
        var silhouetteMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.004f, 0.005f, 0.008f, 1f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Roughness = 1f,
            Metallic = 0f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled
        };

        foreach (Node node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is MeshInstance3D mesh)
                mesh.MaterialOverride = silhouetteMaterial;
        }
    }

    private void BuildPreviewRig(Node3D model)
    {
        Node3D playerParts = model.FindChild("player", true, false) as Node3D;
        if (playerParts == null)
        {
            GD.PrintErr("[CharacterSelectWheelPanel] Character preview is missing its player mesh group.");
            return;
        }

        Node3D leftBicep = FindPart(playerParts, "left bicep", "left arm");
        Node3D rightBicep = FindPart(playerParts, "right bicep", "right arm");
        Node3D leftHand = FindPart(playerParts, "left hand");
        Node3D rightHand = FindPart(playerParts, "right hand");
        Node3D leftLowerLeg = FindPart(playerParts, "lower left leg");
        Node3D rightLowerLeg = FindPart(playerParts, "lower right leg");

        var leftUpperLegMeshes = new List<Node3D>();
        var rightUpperLegMeshes = new List<Node3D>();
        foreach (Node node in playerParts.FindChildren("*", "Node3D", true, false))
        {
            if (node is not Node3D part)
                continue;

            string name = part.Name.ToString().ToLowerInvariant();
            if ((name.Contains("left") && name.Contains("thigh")) || name == "left leg")
                leftUpperLegMeshes.Add(part);
            else if ((name.Contains("right") && name.Contains("thigh")) || name == "right leg")
                rightUpperLegMeshes.Add(part);
        }

        _leftShoulderPivot = leftBicep != null
            ? CreatePreviewPivot(playerParts, null, "PreviewLeftShoulder",
                new Vector3(-0.25f, 1.5f, 0f), _leftArmParts, leftBicep)
            : null;
        _rightShoulderPivot = rightBicep != null
            ? CreatePreviewPivot(playerParts, null, "PreviewRightShoulder",
                new Vector3(0.25f, 1.5f, 0f), _rightArmParts, rightBicep)
            : null;

        _leftElbowPivot = leftHand != null && _leftShoulderPivot != null
            ? CreatePreviewPivot(playerParts, _leftShoulderPivot, "PreviewLeftElbow",
                new Vector3(-0.34375f, 1.125f, 0f), _leftForearmParts, leftHand)
            : null;
        _rightElbowPivot = rightHand != null && _rightShoulderPivot != null
            ? CreatePreviewPivot(playerParts, _rightShoulderPivot, "PreviewRightElbow",
                new Vector3(0.34375f, 1.125f, 0f), _rightForearmParts, rightHand)
            : null;

        _leftHipPivot = leftUpperLegMeshes.Count > 0
            ? CreatePreviewPivot(playerParts, null, "PreviewLeftHip",
                new Vector3(-0.125f, 0.75f, 0f), _leftLegParts, leftUpperLegMeshes.ToArray())
            : null;
        _rightHipPivot = rightUpperLegMeshes.Count > 0
            ? CreatePreviewPivot(playerParts, null, "PreviewRightHip",
                new Vector3(0.125f, 0.75f, 0f), _rightLegParts, rightUpperLegMeshes.ToArray())
            : null;

        _leftKneePivot = leftLowerLeg != null && _leftHipPivot != null
            ? CreatePreviewPivot(playerParts, _leftHipPivot, "PreviewLeftKnee",
                new Vector3(-0.125f, 0.375f, 0f), _leftLowerLegParts, leftLowerLeg)
            : null;
        _rightKneePivot = rightLowerLeg != null && _rightHipPivot != null
            ? CreatePreviewPivot(playerParts, _rightHipPivot, "PreviewRightKnee",
                new Vector3(0.125f, 0.375f, 0f), _rightLowerLegParts, rightLowerLeg)
            : null;

        Node3D headNode = playerParts.FindChild("head", true, false) as Node3D;
        if (headNode == null)
            return;

        Vector3 headCenter = headNode is MeshInstance3D headMesh && headMesh.Mesh != null
            ? headMesh.GetAabb().GetCenter()
            : Vector3.Zero;
        float neckY = headNode is MeshInstance3D headMeshForPivot && headMeshForPivot.Mesh != null
            ? headMeshForPivot.GetAabb().Position.Y
            : headCenter.Y;
        Vector3 pivotInModel = model.ToLocal(headNode.ToGlobal(
            new Vector3(headCenter.X, neckY, headCenter.Z)));

        _headPivot = new Node3D { Name = "PreviewHeadPivot" };
        model.AddChild(_headPivot);
        _headPivot.Position = pivotInModel;

        PlayerModelAppearance.AttachRaceEarsToHeadPivot(
            playerParts, headNode, _headPivot);

        foreach (string partName in new[]
        {
            "head", "left eye", "left pupil", "right eye", "right pupil"
        })
        {
            Node3D facePart = playerParts.FindChild(partName, true, false) as Node3D;
            if (facePart != null && GodotObject.IsInstanceValid(facePart))
            {
                facePart.Owner = null;
                facePart.Reparent(_headPivot, true);
            }
        }
    }

    private static Node3D FindPart(Node3D root, params string[] names)
    {
        foreach (string name in names)
        {
            Node3D part = root.FindChild(name, true, false) as Node3D;
            if (part != null)
                return part;
        }

        return null;
    }

    private static Node3D CreatePreviewPivot(
        Node3D playerParts,
        Node3D parentPivot,
        string pivotName,
        Vector3 jointPosition,
        List<(Node3D Node, Vector3 RestRotation)> animationParts,
        params Node3D[] meshes)
    {
        Node3D pivot = new Node3D { Name = pivotName };
        Node3D pivotParent = parentPivot ?? playerParts;
        pivotParent.AddChild(pivot);

        Vector3 jointWorldPosition = playerParts.ToGlobal(jointPosition);
        pivot.Position = pivotParent.ToLocal(jointWorldPosition);

        foreach (Node3D mesh in meshes)
        {
            if (mesh == null || !GodotObject.IsInstanceValid(mesh))
                continue;

            mesh.Owner = null;
            mesh.Reparent(pivot, true);
        }

        animationParts.Add((pivot, pivot.Rotation));
        return pivot;
    }

        private void UpdateRunningPreview(float delta)
    {
        if (_selectedPreviewModel == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewModel))
            return;

        // Each selected character runs for one minute, then settles into a
        // neutral standing pose. Rebuilding the preview resets this timer.
        const float runPreviewDuration = 60f;
        bool running = _previewRunTime < runPreviewDuration;
        if (running)
            _previewRunTime = Mathf.Min(runPreviewDuration, _previewRunTime + delta);

        float phase = _previewRunTime * 7.4f;
        float leftSwing = running ? Mathf.Sin(phase) : 0f;
        float rightSwing = running ? Mathf.Sin(phase + Mathf.Pi) : 0f;
        float leftLift = running ? Mathf.Max(0f, Mathf.Cos(phase)) : 0f;
        float rightLift = running ? Mathf.Max(0f, Mathf.Cos(phase + Mathf.Pi)) : 0f;

        const float stride = 0.48f;
        float legSpread = running ? _dragMotionStrength * 0.11f : 0f;
        ApplyPreviewLimbRotation(_leftLegParts, leftSwing * stride, 0f, running ? -0.035f - legSpread : 0f);
        ApplyPreviewLimbRotation(_rightLegParts, rightSwing * stride, 0f, running ? 0.035f + legSpread : 0f);

        float leftKnee = 0.58f * leftLift + Mathf.Max(0f, -leftSwing) * 0.12f;
        float rightKnee = 0.58f * rightLift + Mathf.Max(0f, -rightSwing) * 0.12f;
        ApplyPreviewLimbRotation(_leftLowerLegParts, -leftKnee, 0f, running ? -0.02f : 0f);
        ApplyPreviewLimbRotation(_rightLowerLegParts, -rightKnee, 0f, running ? 0.02f : 0f);

        float armSpread = running ? _dragMotionStrength * 0.30f : 0f;
        ApplyPreviewLimbRotation(_leftArmParts, -rightSwing * 0.70f, 0f, running ? -0.03f - armSpread : 0f);
        ApplyPreviewLimbRotation(_rightArmParts, -leftSwing * 0.70f, 0f, running ? 0.03f + armSpread : 0f);

        float leftElbow = running ? 0.18f + Mathf.Max(0f, -rightSwing) * 0.28f : 0f;
        float rightElbow = running ? 0.18f + Mathf.Max(0f, -leftSwing) * 0.28f : 0f;
        ApplyPreviewLimbRotation(_leftForearmParts, leftElbow, 0f, 0f);
        ApplyPreviewLimbRotation(_rightForearmParts, rightElbow, 0f, 0f);

        float bounce = running ? 0.024f * (0.5f + 0.5f * Mathf.Cos(phase * 2f)) : 0f;
        _selectedPreviewModel.Position = _previewBasePosition + new Vector3(0f, bounce, 0f);

        Vector3 modelRotation = _selectedPreviewModel.Rotation;
        modelRotation.X = running ? -0.035f + 0.025f * Mathf.Sin(phase) : -0.035f;
        float idleYaw = running ? 0.025f * Mathf.Sin(_previewRunTime * 0.8f) : 0f;
        modelRotation.Y = Mathf.Pi + _dragYawOffset + (_mouseLookYaw * 0.30f) + idleYaw;
        _selectedPreviewModel.Rotation = modelRotation;

        if (_headPivot != null && GodotObject.IsInstanceValid(_headPivot))
        {
            Vector3 headRotation = _headPivot.Rotation;
            headRotation.X = (running ? -0.025f + 0.025f * Mathf.Sin(phase * 2f) : 0f) + _mouseLookPitch;
            headRotation.Y = _mouseLookYaw * 0.70f;
            headRotation.Z = running ? 0.018f * Mathf.Sin(phase) : 0f;
            _headPivot.Rotation = headRotation;
        }

        for (int i = 0; i < _orbitOrbs.Count; i++)
        {
            MeshInstance3D orb = _orbitOrbs[i];
            if (orb != null && GodotObject.IsInstanceValid(orb))
            {
                Vector3 rotation = orb.Rotation;
                rotation.Y += delta * 0.45f;
                orb.Rotation = rotation;
            }
        }
    }

    private void UpdateOrbitSystem(float delta)
    {
        if (_orbitOrbRoot == null || !GodotObject.IsInstanceValid(_orbitOrbRoot))
            return;

        if (_orbSpinPending)
        {
            _currentOrbRotation = Mathf.MoveToward(
                _currentOrbRotation,
                _targetOrbRotation,
                delta * 5.4f);
            _orbitOrbRoot.Rotation = new Vector3(0f, 0f, _currentOrbRotation);

            if (Mathf.Abs(_targetOrbRotation - _currentOrbRotation) <= 0.001f)
            {
                _currentOrbRotation = _targetOrbRotation;
                _orbitOrbRoot.Rotation = new Vector3(0f, 0f, _currentOrbRotation);
                _orbSpinPending = false;
                UpdateOrbitLabels();
            }
        }

        UpdateOrbLightingAndBounce();
        UpdateOrbitLabelPositions();
    }

    private void UpdateOrbLightingAndBounce()
    {
        const float bottomStartY = -1.55f;
        const float bottomFullY = -2.42f;
        Color blue = new Color(0.015f, 0.17f, 0.95f);
        Color red = new Color(0.98f, 0.045f, 0.035f);

        for (int i = 0; i < _orbitOrbs.Count; i++)
        {
            MeshInstance3D orb = _orbitOrbs[i];
            if (orb == null || !GodotObject.IsInstanceValid(orb))
                continue;

            Vector3 baseGlobalPosition = _orbitOrbRoot.ToGlobal(_orbitOrbBasePositions[i]);
            float glow = Mathf.Clamp(
                (bottomStartY - baseGlobalPosition.Y) / (bottomStartY - bottomFullY),
                0f,
                1f);
            glow = glow * glow * (3f - 2f * glow);

            // The orb at the foot of the circle bobs just like the former red
            // marker, but remains the same character orb and stays attached
            // to its name label.
            if (glow > 0.97f)
                baseGlobalPosition.Y += 0.035f * Mathf.Sin(_previewRunTime * 3.2f);

            // Keep every orb on the same depth plane so perspective does not
            // make the selected orb appear larger than the others.
            orb.GlobalPosition = baseGlobalPosition;

            if (i < _orbitOrbMaterials.Count && _orbitOrbMaterials[i] != null)
            {
                StandardMaterial3D material = _orbitOrbMaterials[i];
                material.AlbedoColor = blue.Lerp(red, glow);
                material.Emission = red * glow;
                material.EmissionEnabled = glow > 0.01f;
            }
        }
    }

    private void UpdateOrbitLabelPositions()
    {
        if (_wheelCamera == null ||
            _viewportContainer == null ||
            _viewport == null)
            return;

        for (int i = 0; i < _orbitOrbs.Count && i < _orbitLabels.Count; i++)
        {
            MeshInstance3D orb = _orbitOrbs[i];
            BitmapFontLabel label = _orbitLabels[i];
            if (orb == null || label == null ||
                !GodotObject.IsInstanceValid(orb) ||
                !GodotObject.IsInstanceValid(label) ||
                string.IsNullOrEmpty(label.Text) ||
                !TryProjectWorldToPanel(orb.GlobalPosition, out Vector2 panelPoint))
                continue;

            label.Position = new Vector2(
                panelPoint.X - label.Size.X * 0.5f,
                panelPoint.Y - label.Size.Y - 3f);
            if (i == _selectedIndex && _selectedFrontLabel != null)
                _selectedFrontLabel.Position = label.Position;
        }
    }



    private static void ApplyPreviewLimbRotation(
        List<(Node3D Node, Vector3 RestRotation)> parts,
        float pitch,
        float yaw,
        float roll)
    {
        foreach (var part in parts)
        {
            if (part.Node == null || !GodotObject.IsInstanceValid(part.Node))
                continue;

            part.Node.Rotation = part.RestRotation + new Vector3(pitch, yaw, roll);
        }
    }

    private void ClearPreviewRig()
    {
        _leftShoulderPivot = null;
        _rightShoulderPivot = null;
        _leftElbowPivot = null;
        _rightElbowPivot = null;
        _leftHipPivot = null;
        _rightHipPivot = null;
        _leftKneePivot = null;
        _rightKneePivot = null;
        _headPivot = null;

        _leftArmParts.Clear();
        _rightArmParts.Clear();
        _leftForearmParts.Clear();
        _rightForearmParts.Clear();
        _leftLegParts.Clear();
        _rightLegParts.Clear();
        _leftLowerLegParts.Clear();
        _rightLowerLegParts.Clear();
    }

    private void UpdateSelection(bool refreshOrbitLabels = true)
    {
        _selectedIndex = Mathf.Clamp(_selectedIndex, 0, _characters.Count);
        bool createSlot = _selectedIndex >= _characters.Count;
        RebuildSelectedPreview();
        if (refreshOrbitLabels)
            UpdateOrbitLabels();
        UpdateBottomFileBar();

        if (createSlot)
        {
            _selectedName.Text = "CREATE NEW CHARACTER";
            _selectedName.FontColor = Colors.Black;
            _selectedDetails.Text = "";
            _selectedDetails.Visible = false;
            RefreshCompletionDisplay(0);
            _selectButton.Text = "CREATE";
            _selectButton.CustomMinimumSize = new Vector2(210f, 30f);
            _selectButton.Size = new Vector2(210f, 30f);
            _selectButton.PixelScale = 2;
            _deleteButton.Visible = false;
        }
        else
        {
            CharacterMeta character = _characters[_selectedIndex];
            string characterClass = string.IsNullOrWhiteSpace(character.Class)
                ? "Saber"
                : character.Class;
            if (characterClass.Equals("Archer", StringComparison.OrdinalIgnoreCase))
                characterClass = "Ranger";

            string displayName = string.IsNullOrWhiteSpace(character.DisplayName)
                ? "CHARACTER"
                : character.DisplayName.Trim();
            _selectedName.Text = $"{displayName} THE {characterClass.ToUpperInvariant()}";
            _selectedName.FontColor = Colors.Black;
            _selectedDetails.Text = "";
            _selectedDetails.Visible = false;
            RefreshCompletionDisplay(character.ProgressionPercent);
            _selectButton.Text = "PLAY / SELECT";
            _selectButton.CustomMinimumSize = new Vector2(210f, 30f);
            _selectButton.Size = new Vector2(210f, 30f);
            _selectButton.PixelScale = 2;
            _deleteButton.Visible = true;
            _deleteButton.Disabled = false;
        }
    }



    private void UpdateOrbitLabels()
    {
        if (_selectedFrontLabel != null)
        {
            _selectedFrontLabel.Text = "";
            _selectedFrontLabel.Visible = false;
        }

        for (int i = 0; i < _orbitLabels.Count; i++)
        {
            BitmapFontLabel label = _orbitLabels[i];
            if (i >= _orbSlotIndices.Count)
            {
                label.Text = "";
                label.Visible = false;
                continue;
            }

            bool selected = i == _selectedIndex;
            if (_orbSlotIndices[i] < 0)
            {
                label.Text = "NEW CHARACTER";
                label.FontColor = new Color(0.55f, 0.92f, 0.65f);
            }
            else
            {
                CharacterMeta character = _characters[_orbSlotIndices[i]];
                label.Text = (character.DisplayName ?? "CHARACTER").ToUpperInvariant();
                Color nameColor = CharacterNamePalette.GetColor(character.NameColor);
                label.FontColor = selected
                    ? nameColor
                    : nameColor.Lerp(new Color(0.58f, 0.60f, 0.64f), 0.58f);
            }

            label.OutlineColor = Colors.Black;
            label.OutlineSize = 1;
            label.PixelScale = 3;
            label.Visible = !selected;

            if (selected && _selectedFrontLabel != null)
            {
                _selectedFrontLabel.Text = label.Text;
                _selectedFrontLabel.FontColor = label.FontColor;
                _selectedFrontLabel.OutlineColor = Colors.Black;
                _selectedFrontLabel.OutlineSize = 1;
                _selectedFrontLabel.PixelScale = 3;
                _selectedFrontLabel.Visible = true;
            }
        }
    }

    private void RefreshCompletionDisplay(int percent)
    {
        percent = Mathf.Clamp(percent, 0, 100);
        if (_completionBar != null) _completionBar.Value = percent;
        if (_completionPercent != null) _completionPercent.Text = $"{percent}%";
        if (_clearLabel != null) _clearLabel.Visible = true;
    }

    private void UpdateBottomFileBar()
    {
        if (_fileNumber == null)
            return;

        bool createSlot = _selectedIndex >= _characters.Count;
        _fileNumber.Text = createSlot
            ? "+"
            : (_selectedIndex + 1).ToString();
    }

    private void Previous()
    {
        int count = _orbitOrbs.Count;
        if (count <= 1) return;
        _selectedIndex = (_selectedIndex - 1 + count) % count;
        float angle = Mathf.Pi * 0.5f + Mathf.Tau * _selectedIndex / count;
        _targetOrbRotation = _currentOrbRotation + WrapAngle(-Mathf.Pi * 0.5f - (angle + _currentOrbRotation));
        _orbSpinPending = true;
        UpdateSelection(false);
    }



    private void Next()
    {
        int count = _orbitOrbs.Count;
        if (count <= 1) return;
        _selectedIndex = (_selectedIndex + 1) % count;
        float angle = Mathf.Pi * 0.5f + Mathf.Tau * _selectedIndex / count;
        _targetOrbRotation = _currentOrbRotation + WrapAngle(-Mathf.Pi * 0.5f - (angle + _currentOrbRotation));
        _orbSpinPending = true;
        UpdateSelection(false);
    }



    private void ConfirmSelection()
    {
        if (_selectedIndex >= _characters.Count)
            NewCharacterRequested?.Invoke();
        else if (_selectedIndex >= 0)
            CharacterPicked?.Invoke(_characters[_selectedIndex]);
    }

    private void DeleteSelected()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _characters.Count)
            return;

        DeleteRequested?.Invoke(_characters[_selectedIndex]);
    }

    private static BitmapFontButton MakeButton(string text, float width)
    {
        var button = new BitmapFontButton
        {
            Text = text,
            PixelScale = 2,
            CustomMinimumSize = new Vector2(width, 40f)
        };
        button.AddThemeStyleboxOverride("normal", MakeStyle(
            new Color(0.035f, 0.075f, 0.12f, 0.88f),
            new Color(0.02f, 0.035f, 0.055f), 2));
        button.AddThemeStyleboxOverride("hover", MakeStyle(
            new Color(0.08f, 0.19f, 0.27f, 0.96f),
            new Color(0.35f, 0.72f, 0.96f), 2));
        button.AddThemeStyleboxOverride("pressed", MakeStyle(
            new Color(0.02f, 0.11f, 0.20f, 0.98f),
            new Color(0.35f, 0.72f, 0.96f), 2));
        return button;
    }

    private static StyleBoxFlat MakeRoundSwatchStyle(Color fill, Color border, int borderWidth)
    {
        return new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            BorderWidthTop = borderWidth,
            BorderWidthBottom = borderWidth,
            BorderWidthLeft = borderWidth,
            BorderWidthRight = borderWidth,
            CornerRadiusTopLeft = 18,
            CornerRadiusTopRight = 18,
            CornerRadiusBottomLeft = 18,
            CornerRadiusBottomRight = 18,
            ContentMarginLeft = 0f,
            ContentMarginRight = 0f,
            ContentMarginTop = 0f,
            ContentMarginBottom = 0f
        };
    }

    private static StyleBoxFlat MakeStyle(Color background, Color border, int width)
    {
        return new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
            BorderWidthTop = width,
            BorderWidthBottom = width,
            BorderWidthLeft = width,
            BorderWidthRight = width,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3
        };
    }
}
