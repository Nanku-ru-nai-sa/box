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
    private readonly List<Button> _colorSwatches = new();

    private static readonly Vector3[] OrbitOrbPositions =
    {
        new Vector3(-2.42f,  1.40f, 0.10f),
        new Vector3( 0.00f,  2.78f, 0.10f),
        new Vector3( 2.42f,  1.40f, 0.10f),
        new Vector3( 2.42f, -1.40f, 0.10f),
        new Vector3( 0.00f, -2.78f, 0.10f),
        new Vector3(-2.42f, -1.40f, 0.10f)
    };

    // The label locations follow the six blue orbs in the original selector.
    private static readonly Vector2[] OrbitLabelAnchors =
    {
        new Vector2(0.475f, 0.285f),
        new Vector2(0.645f, 0.145f),
        new Vector2(0.815f, 0.285f),
        new Vector2(0.815f, 0.605f),
        new Vector2(0.645f, 0.755f),
        new Vector2(0.475f, 0.605f)
    };

    // Circular order around the mini CMY/RGB name-color wheel.
    private static readonly int[] ColorWheelOrder = { 3, 2, 4, 0, 5, 1 };

    private SubViewport _viewport;
    private Node3D _wheelRoot;
    private Node3D _selectedPreviewRoot;
    private Node3D _selectedPreviewModel;
    private MeshInstance3D _selectedOrb;

    private BitmapFontLabel _selectedName;
    private BitmapFontLabel _selectedDetails;
    private BitmapFontLabel _fileNumber;
    private BitmapFontLabel _activeColorLabel;
    private BitmapFontButton _backButton;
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
        if (_selectedPreviewModel == null ||
            !GodotObject.IsInstanceValid(_selectedPreviewModel))
            return;

        UpdateRunningPreview((float)delta);
    }

    public void SetCharacters(List<CharacterMeta> characters, string activeCharacterId)
    {
        _characters.Clear();
        if (characters != null)
            _characters.AddRange(characters);

        _selectedIndex = _characters.FindIndex(c => c.Id == activeCharacterId);
        if (_selectedIndex < 0)
            _selectedIndex = 0;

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
        BuildColorWheel();
        BuildBottomFileBar();
        BuildViewport();
        BuildOrbitNameLabels();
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
        // Yellow "Play / Select" text sits behind the character, as in the
        // reference screen. The transparent 3D viewport is added above it.
        var playSelect = new BitmapFontLabel
        {
            Text = "Play     Select",
            AnchorLeft = 0.53f,
            AnchorRight = 0.92f,
            AnchorTop = 0.57f,
            AnchorBottom = 0.65f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        playSelect.AddThemeFontSizeOverride("font_size", 24);
        playSelect.AddThemeColorOverride("font_color", new Color(1f, 0.89f, 0.10f));
        AddChild(playSelect);

        var viewportContainer = new SubViewportContainer
        {
            AnchorLeft = 0.30f,
            AnchorRight = 0.99f,
            AnchorTop = 0.085f,
            AnchorBottom = 0.81f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(viewportContainer);

        _viewport = new SubViewport
        {
            Size = new Vector2I(1000, 700),
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            World3D = new World3D()
        };
        viewportContainer.AddChild(_viewport);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0f, 0f, 0f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.90f, 0.95f, 1f),
            AmbientLightEnergy = 0.95f
        };
        _viewport.AddChild(new WorldEnvironment { Environment = environment });

        var camera = new Camera3D
        {
            Position = new Vector3(0f, 0.72f, 8.45f),
            Current = true,
            Fov = 42f
        };
        _viewport.AddChild(camera);
        camera.LookAt(Vector3.Zero, Vector3.Up);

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

        for (int i = 0; i < OrbitOrbPositions.Length; i++)
        {
            var orb = CreateOrb(
                $"CharacterOrb{i}",
                new Color(0.015f, 0.17f, 0.95f),
                0.235f);
            orb.Position = OrbitOrbPositions[i];
            _wheelRoot.AddChild(orb);
            _orbitOrbs.Add(orb);
        }

        // The active selection is the red orb at the foot of the circle.
        _selectedOrb = CreateOrb(
            "SelectedCharacterOrb",
            new Color(0.98f, 0.045f, 0.035f),
            0.255f);
        _selectedOrb.Position = new Vector3(0f, -3.28f, 0.24f);
        _wheelRoot.AddChild(_selectedOrb);

        _selectedPreviewRoot = new Node3D { Name = "SelectedCharacterPreview" };
        _viewport.AddChild(_selectedPreviewRoot);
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
        foreach (Vector2 anchor in OrbitLabelAnchors)
        {
            var label = new BitmapFontLabel
            {
                Text = "",
                AnchorLeft = anchor.X,
                AnchorRight = anchor.X,
                AnchorTop = anchor.Y,
                AnchorBottom = anchor.Y,
                OffsetLeft = -82f,
                OffsetRight = 82f,
                OffsetTop = -13f,
                OffsetBottom = 13f,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            label.AddThemeFontSizeOverride("font_size", 12);
            label.AddThemeColorOverride("font_color", Colors.White);
            AddChild(label);
            _orbitLabels.Add(label);
        }
    }

    private void BuildColorWheel()
    {
        var colorPanel = new Control
        {
            AnchorLeft = 0.045f,
            AnchorRight = 0.245f,
            AnchorTop = 0.49f,
            AnchorBottom = 0.80f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(colorPanel);

        var title = new BitmapFontLabel
        {
            Text = "NAME COLOR",
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetTop = 0f,
            OffsetBottom = 22f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 12);
        title.AddThemeColorOverride("font_color", new Color(0.88f, 0.92f, 0.98f));
        colorPanel.AddChild(title);

        var wheel = new Control
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetLeft = -70f,
            OffsetRight = 70f,
            OffsetTop = 22f,
            OffsetBottom = 162f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        colorPanel.AddChild(wheel);

        const float center = 70f;
        const float radius = 48f;
        for (int wheelPosition = 0; wheelPosition < ColorWheelOrder.Length; wheelPosition++)
        {
            int colorIndex = ColorWheelOrder[wheelPosition];
            float angle = -Mathf.Pi * 0.5f + Mathf.Tau * wheelPosition / ColorWheelOrder.Length;
            Vector2 offset = new Vector2(
                Mathf.Cos(angle) * radius,
                Mathf.Sin(angle) * radius);

            var swatch = new Button
            {
                Position = new Vector2(center + offset.X - 15f, center + offset.Y - 15f),
                Size = new Vector2(30f, 30f),
                CustomMinimumSize = new Vector2(30f, 30f),
                TooltipText = CharacterNamePalette.GetName(colorIndex),
                FocusMode = Control.FocusModeEnum.None
            };
            swatch.AddThemeStyleboxOverride("normal", MakeRoundSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex),
                new Color(0.02f, 0.04f, 0.08f), 2));
            swatch.AddThemeStyleboxOverride("hover", MakeRoundSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex).Lightened(0.16f),
                Colors.White, 3));
            swatch.AddThemeStyleboxOverride("pressed", MakeRoundSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex).Darkened(0.12f),
                Colors.White, 3));
            swatch.Pressed += () => SetSelectedNameColor(colorIndex);
            wheel.AddChild(swatch);
            _colorSwatches.Add(swatch);
        }

        _activeColorLabel = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetTop = -27f,
            OffsetBottom = -4f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _activeColorLabel.AddThemeFontSizeOverride("font_size", 11);
        _activeColorLabel.AddThemeColorOverride("font_color", Colors.White);
        colorPanel.AddChild(_activeColorLabel);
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
            AnchorRight = 0.15f,
            AnchorTop = 0f,
            AnchorBottom = 1f,
            OffsetLeft = 12f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fileLabel.AddThemeFontSizeOverride("font_size", 18);
        fileLabel.AddThemeColorOverride("font_color", Colors.White);
        fileBar.AddChild(fileLabel);

        var fileOrb = new Panel
        {
            AnchorLeft = 0.14f,
            AnchorRight = 0.14f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -26f,
            OffsetRight = 26f,
            OffsetTop = -26f,
            OffsetBottom = 26f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        fileOrb.AddThemeStyleboxOverride("panel", MakeRoundSwatchStyle(
            new Color(0.98f, 0.045f, 0.035f), new Color(0.02f, 0.035f, 0.07f), 3));
        fileBar.AddChild(fileOrb);

        _fileNumber = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 1f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _fileNumber.AddThemeFontSizeOverride("font_size", 20);
        _fileNumber.AddThemeColorOverride("font_color", Colors.White);
        fileOrb.AddChild(_fileNumber);

        var namePlate = new Panel
        {
            AnchorLeft = 0.235f,
            AnchorRight = 1f,
            AnchorTop = 0.09f,
            AnchorBottom = 0.91f,
            OffsetLeft = 0f,
            OffsetRight = -10f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        namePlate.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.98f, 0.98f, 0.94f),
            new Color(0.015f, 0.025f, 0.04f), 4));
        fileBar.AddChild(namePlate);

        _selectedName = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 0.70f,
            OffsetLeft = 10f,
            OffsetRight = -10f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedName.AddThemeFontSizeOverride("font_size", 26);
        _selectedName.AddThemeColorOverride("font_color", new Color(0.10f, 0.38f, 1f));
        namePlate.AddChild(_selectedName);

        _selectedDetails = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0.67f,
            AnchorBottom = 1f,
            OffsetLeft = 10f,
            OffsetRight = -10f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedDetails.AddThemeFontSizeOverride("font_size", 11);
        _selectedDetails.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.20f));
        namePlate.AddChild(_selectedDetails);
    }

    private void BuildActionControls()
    {
        _backButton = MakeButton("BACK", 94f);
        _backButton.AnchorLeft = 0.045f;
        _backButton.AnchorRight = 0.045f;
        _backButton.AnchorTop = 0.105f;
        _backButton.AnchorBottom = 0.105f;
        _backButton.OffsetLeft = 0f;
        _backButton.OffsetRight = 94f;
        _backButton.OffsetTop = 0f;
        _backButton.OffsetBottom = 38f;
        _backButton.Pressed += () => BackRequested?.Invoke();
        AddChild(_backButton);

        _previousButton = MakeButton("<", 48f);
        _previousButton.AnchorLeft = 0.29f;
        _previousButton.AnchorRight = 0.29f;
        _previousButton.AnchorTop = 0.44f;
        _previousButton.AnchorBottom = 0.44f;
        _previousButton.OffsetRight = 48f;
        _previousButton.OffsetBottom = 44f;
        _previousButton.Pressed += Previous;
        AddChild(_previousButton);

        _nextButton = MakeButton(">", 48f);
        _nextButton.AnchorLeft = 0.945f;
        _nextButton.AnchorRight = 0.945f;
        _nextButton.AnchorTop = 0.44f;
        _nextButton.AnchorBottom = 0.44f;
        _nextButton.OffsetRight = 48f;
        _nextButton.OffsetBottom = 44f;
        _nextButton.Pressed += Next;
        AddChild(_nextButton);

        _selectButton = MakeButton("PLAY / SELECT", 176f);
        _selectButton.AnchorLeft = 0.555f;
        _selectButton.AnchorRight = 0.555f;
        _selectButton.AnchorTop = 0.755f;
        _selectButton.AnchorBottom = 0.755f;
        _selectButton.OffsetRight = 176f;
        _selectButton.OffsetBottom = 40f;
        _selectButton.CaptionColor = new Color(1f, 0.89f, 0.10f);
        _selectButton.Pressed += ConfirmSelection;
        AddChild(_selectButton);

        _deleteButton = MakeButton("DELETE", 100f);
        _deleteButton.AnchorLeft = 0.83f;
        _deleteButton.AnchorRight = 0.83f;
        _deleteButton.AnchorTop = 0.755f;
        _deleteButton.AnchorBottom = 0.755f;
        _deleteButton.OffsetRight = 100f;
        _deleteButton.OffsetBottom = 40f;
        _deleteButton.CaptionColor = new Color(1f, 0.36f, 0.32f);
        _deleteButton.Pressed += DeleteSelected;
        AddChild(_deleteButton);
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

        Node3D bones = model.FindChild("bones", true, false) as Node3D;
        if (bones != null)
            bones.Visible = false;

        model.Position = new Vector3(0f, -0.96f, 0.24f);
        model.Rotation = new Vector3(-0.035f, Mathf.Pi, 0f);
        model.Scale = new Vector3(1.28f, 1.28f, 1.28f);
        _previewBasePosition = model.Position;

        _selectedPreviewRoot.AddChild(model);
        _selectedPreviewModel = model;

        BuildPreviewRig(model);
        _previewRunTime = 0f;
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

        _previewRunTime += delta;
        float phase = _previewRunTime * 7.4f;
        float leftSwing = Mathf.Sin(phase);
        float rightSwing = Mathf.Sin(phase + Mathf.Pi);
        float leftLift = Mathf.Max(0f, Mathf.Cos(phase));
        float rightLift = Mathf.Max(0f, Mathf.Cos(phase + Mathf.Pi));

        const float stride = 0.48f;
        ApplyPreviewLimbRotation(_leftLegParts, leftSwing * stride, 0f, -0.035f);
        ApplyPreviewLimbRotation(_rightLegParts, rightSwing * stride, 0f, 0.035f);

        float leftKnee = 0.58f * leftLift + Mathf.Max(0f, -leftSwing) * 0.12f;
        float rightKnee = 0.58f * rightLift + Mathf.Max(0f, -rightSwing) * 0.12f;
        ApplyPreviewLimbRotation(_leftLowerLegParts, -leftKnee, 0f, -0.02f);
        ApplyPreviewLimbRotation(_rightLowerLegParts, -rightKnee, 0f, 0.02f);

        ApplyPreviewLimbRotation(_leftArmParts, -rightSwing * 0.70f, 0f, -0.03f);
        ApplyPreviewLimbRotation(_rightArmParts, -leftSwing * 0.70f, 0f, 0.03f);

        float leftElbow = 0.18f + Mathf.Max(0f, -rightSwing) * 0.28f;
        float rightElbow = 0.18f + Mathf.Max(0f, -leftSwing) * 0.28f;
        ApplyPreviewLimbRotation(_leftForearmParts, leftElbow, 0f, 0f);
        ApplyPreviewLimbRotation(_rightForearmParts, rightElbow, 0f, 0f);

        float bounce = 0.024f * (0.5f + 0.5f * Mathf.Cos(phase * 2f));
        _selectedPreviewModel.Position = _previewBasePosition + new Vector3(0f, bounce, 0f);

        Vector3 modelRotation = _selectedPreviewModel.Rotation;
        modelRotation.X = -0.035f + 0.025f * Mathf.Sin(phase);
        modelRotation.Y = Mathf.Pi + 0.025f * Mathf.Sin(_previewRunTime * 0.8f);
        _selectedPreviewModel.Rotation = modelRotation;

        if (_headPivot != null && GodotObject.IsInstanceValid(_headPivot))
        {
            Vector3 headRotation = _headPivot.Rotation;
            headRotation.X = -0.025f + 0.025f * Mathf.Sin(phase * 2f);
            headRotation.Z = 0.018f * Mathf.Sin(phase);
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

    private void UpdateSelection()
    {
        if (_characters.Count >= 0)
            _selectedIndex = Mathf.Clamp(_selectedIndex, 0, _characters.Count);

        bool createSlot = _selectedIndex >= _characters.Count;
        RebuildSelectedPreview();
        UpdateOrbitLabels();
        UpdateColorWheel();
        UpdateBottomFileBar();

        if (createSlot)
        {
            _selectedName.Text = "NEW CHARACTER";
            _selectedName.FontColor = CharacterNamePalette.GetColor("Blue");
            _selectedDetails.Text = "";
            _selectButton.Text = "CREATE / SELECT";
            _deleteButton.Disabled = true;
            SetColorWheelDisabled(true);
        }
        else
        {
            CharacterMeta character = _characters[_selectedIndex];
            string race = string.IsNullOrWhiteSpace(character.Race) ? "Human" : character.Race;
            string characterClass = string.IsNullOrWhiteSpace(character.Class) ? "Saber" : character.Class;
            if (characterClass.Equals("Archer", StringComparison.OrdinalIgnoreCase))
                characterClass = "Ranger";

            string nameColorName = string.IsNullOrWhiteSpace(character.NameColor)
                ? "Blue"
                : character.NameColor;
            Color nameColor = CharacterNamePalette.GetColor(nameColorName);
            _selectedName.Text = character.DisplayName.ToUpperInvariant();
            _selectedName.FontColor = nameColor;
            string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase) ? "???" : race;
            _selectedDetails.Text = "";
            _selectButton.Text = "PLAY / SELECT";
            _deleteButton.Disabled = false;
            SetColorWheelDisabled(false);
        }

        string activeColorName = createSlot || string.IsNullOrWhiteSpace(_characters[_selectedIndex].NameColor)
            ? "Blue"
            : _characters[_selectedIndex].NameColor;
        _activeColorLabel.Text = activeColorName.ToUpperInvariant();
        _activeColorLabel.FontColor = CharacterNamePalette.GetColor(activeColorName);
    }

    private void UpdateOrbitLabels()
    {
        int totalSlots = _characters.Count + 1;
        int[] offsets = { -3, -2, -1, 1, 2, 3 };
        var used = new HashSet<int>();

        for (int i = 0; i < _orbitLabels.Count; i++)
        {
            BitmapFontLabel label = _orbitLabels[i];
            if (label == null || !GodotObject.IsInstanceValid(label))
                continue;

            int slotIndex = Mathf.PosMod(_selectedIndex + offsets[i], totalSlots);
            if (!used.Add(slotIndex) || slotIndex == _selectedIndex)
            {
                label.Text = "";
                continue;
            }

            if (slotIndex == _characters.Count)
            {
                label.Text = "NEW";
                label.FontColor = Colors.White;
            }
            else
            {
                CharacterMeta neighbour = _characters[slotIndex];
                label.Text = neighbour.DisplayName.ToUpperInvariant();
                label.FontColor = CharacterNamePalette.GetColor(neighbour.NameColor);
            }
        }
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

    private void UpdateColorWheel()
    {
        bool createSlot = _selectedIndex >= _characters.Count;
        int selectedColor = createSlot
            ? CharacterNamePalette.GetIndex("Blue")
            : CharacterNamePalette.GetIndex(_characters[_selectedIndex].NameColor);

        for (int i = 0; i < _colorSwatches.Count; i++)
        {
            int colorIndex = ColorWheelOrder[i];
            bool selected = colorIndex == selectedColor;
            Color baseColor = CharacterNamePalette.GetColor(colorIndex);
            _colorSwatches[i].AddThemeStyleboxOverride("normal", MakeRoundSwatchStyle(
                baseColor,
                selected ? Colors.White : new Color(0.02f, 0.04f, 0.08f),
                selected ? 4 : 2));
        }
    }

    private void SetColorWheelDisabled(bool disabled)
    {
        foreach (Button swatch in _colorSwatches)
            swatch.Disabled = disabled;
    }

    private void SetSelectedNameColor(int colorIndex)
    {
        if (_selectedIndex < 0 || _selectedIndex >= _characters.Count)
            return;

        CharacterMeta character = _characters[_selectedIndex];
        character.NameColor = CharacterNamePalette.GetName(colorIndex);
        SaveManager.Instance?.SaveCharacterMeta(character);

        _selectedName.FontColor = CharacterNamePalette.GetColor(character.NameColor);
        _activeColorLabel.Text = character.NameColor.ToUpperInvariant();
        _activeColorLabel.FontColor = CharacterNamePalette.GetColor(character.NameColor);
        UpdateColorWheel();
        UpdateOrbitLabels();
    }

    private void Previous()
    {
        int count = _characters.Count + 1;
        _selectedIndex = (_selectedIndex - 1 + count) % count;
        UpdateSelection();
    }

    private void Next()
    {
        int count = _characters.Count + 1;
        _selectedIndex = (_selectedIndex + 1) % count;
        UpdateSelection();
    }

    private void ConfirmSelection()
    {
        if (_selectedIndex >= _characters.Count)
            NewCharacterRequested?.Invoke();
        else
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
