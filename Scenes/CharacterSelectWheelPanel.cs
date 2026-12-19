using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// A 3D carousel-style character selector. Existing characters orbit the
/// selection point; the final slot is a dark silhouette for creating a new one.
/// </summary>
public partial class CharacterSelectWheelPanel : Control
{
    public event Action BackRequested;
    public event Action NewCharacterRequested;
    public event Action<CharacterMeta> CharacterPicked;
    public event Action<CharacterMeta> DeleteRequested;

    private readonly List<CharacterMeta> _characters = new();
    private readonly List<Node3D> _wheelEntries = new();
    private readonly List<Node3D> _wheelModels = new();

    private SubViewport _viewport;
    private Node3D _wheelRoot;
    private Node3D _blueCube;
    private Node3D _redCube;
    private BitmapFontLabel _selectedName;
    private BitmapFontLabel _selectedDetails;
    private BitmapFontButton _selectButton;
    private BitmapFontButton _deleteButton;

    private PackedScene _playerScene;
    private int _selectedIndex;
    private float _targetWheelRotation;
    private float _cubeSpin;
    private readonly Quaternion _cubeTipOrientation = new Quaternion(
        new Vector3(-1f, 0f, 1f).Normalized(),
        Mathf.Acos(1f / Mathf.Sqrt(3f)));
    private bool _built;

    public CharacterSelectWheelPanel()
    {
        Build();
    }

    public override void _Process(double delta)
    {
        if (_wheelRoot != null)
        {
            float blend = 1f - Mathf.Exp(-(float)delta * 5f);
            Vector3 rotation = _wheelRoot.Rotation;
            rotation.Y = Mathf.LerpAngle(rotation.Y, _targetWheelRotation, blend);
            _wheelRoot.Rotation = rotation;

            // The carousel root rotates to bring each slot to the front.
            // Counter-rotate every preview so its face remains aimed at the
            // camera instead of turning sideways/backwards with the wheel.
            float previewYaw = Mathf.Pi - _wheelRoot.Rotation.Y;
            foreach (Node3D previewModel in _wheelModels)
            {
                if (GodotObject.IsInstanceValid(previewModel))
                {
                    Vector3 modelRotation = previewModel.Rotation;
                    modelRotation.Y = previewYaw;
                    previewModel.Rotation = modelRotation;
                }
            }
        }

        _cubeSpin += (float)delta * 1.55f;
        // Pre-multiply by world-up rotation so the cube spins around the
        // vertical axis through its lower vertex, like a die balanced on a tip.
        if (_blueCube != null)
            _blueCube.Quaternion = new Quaternion(Vector3.Up, _cubeSpin) * _cubeTipOrientation;
        if (_redCube != null)
            _redCube.Quaternion = new Quaternion(Vector3.Up, -_cubeSpin * 1.12f) * _cubeTipOrientation;
    }

    public void SetCharacters(List<CharacterMeta> characters, string activeCharacterId)
    {
        _characters.Clear();
        if (characters != null)
            _characters.AddRange(characters);

        _selectedIndex = _characters.FindIndex(c => c.Id == activeCharacterId);
        if (_selectedIndex < 0)
            _selectedIndex = 0;

        RebuildWheel();
        UpdateSelection();
    }

    private void Build()
    {
        if (_built)
            return;
        _built = true;

        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var background = new ColorRect
        {
            Color = new Color(0.018f, 0.025f, 0.045f, 0.97f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(background);

        var frame = new Panel
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -520f,
            OffsetRight = 520f,
            OffsetTop = -340f,
            OffsetBottom = 340f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        frame.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.045f, 0.06f, 0.09f, 0.96f),
            new Color(0.22f, 0.48f, 0.78f), 3));
        AddChild(frame);

        var title = new BitmapFontLabel
        {
            Text = "CHOOSE YOUR CHARACTER",
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetTop = 18f,
            OffsetBottom = 54f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 24);
        title.AddThemeColorOverride("font_color", new Color(0.75f, 0.88f, 1f));
        frame.AddChild(title);

        var viewportContainer = new SubViewportContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -475f,
            OffsetRight = 475f,
            OffsetTop = -250f,
            OffsetBottom = 180f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        frame.AddChild(viewportContainer);

        _viewport = new SubViewport
        {
            Size = new Vector2I(950, 430),
            TransparentBg = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            World3D = new World3D()
        };
        viewportContainer.AddChild(_viewport);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.025f, 0.04f, 0.07f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.72f, 0.82f, 1f),
            AmbientLightEnergy = 0.9f
        };
        var worldEnvironment = new WorldEnvironment { Environment = environment };
        _viewport.AddChild(worldEnvironment);

        var camera = new Camera3D
        {
            Position = new Vector3(0f, 1.15f, 8.5f),
            Current = true,
            Fov = 42f
        };
        camera.RotationDegrees = new Vector3(-7f, 0f, 0f);
        _viewport.AddChild(camera);

        var keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-32f, -28f, 0f),
            LightEnergy = 1.25f,
            ShadowEnabled = false
        };
        _viewport.AddChild(keyLight);

        _wheelRoot = new Node3D { Name = "CharacterWheelRoot" };
        _viewport.AddChild(_wheelRoot);

        _blueCube = CreateSpinningCube(
            new Vector3(-3.25f, -0.55f, 0.15f),
            new Color(0.12f, 0.43f, 0.95f));
        _viewport.AddChild(_blueCube);

        _redCube = CreateSpinningCube(
            new Vector3(3.25f, -0.55f, 0.15f),
            new Color(0.92f, 0.19f, 0.16f));
        _viewport.AddChild(_redCube);

        _playerScene = GD.Load<PackedScene>("res://Assets/Models/Player/human.gltf");

        _selectedName = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 20f,
            OffsetRight = -20f,
            OffsetTop = -142f,
            OffsetBottom = -108f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedName.AddThemeFontSizeOverride("font_size", 22);
        _selectedName.AddThemeColorOverride("font_color", Colors.White);
        frame.AddChild(_selectedName);

        _selectedDetails = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 20f,
            OffsetRight = -20f,
            OffsetTop = -108f,
            OffsetBottom = -78f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedDetails.AddThemeFontSizeOverride("font_size", 11);
        _selectedDetails.AddThemeColorOverride("font_color", new Color(0.63f, 0.73f, 0.85f));
        frame.AddChild(_selectedDetails);

        var buttonRow = new HBoxContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = -460f,
            OffsetRight = 460f,
            OffsetTop = -66f,
            OffsetBottom = -14f,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        buttonRow.AddThemeConstantOverride("separation", 14);
        frame.AddChild(buttonRow);

        var backButton = MakeButton("BACK", 150f);
        backButton.Pressed += () => BackRequested?.Invoke();
        buttonRow.AddChild(backButton);

        var previousButton = MakeButton("<", 64f);
        previousButton.Pressed += Previous;
        buttonRow.AddChild(previousButton);

        var nextButton = MakeButton(">", 64f);
        nextButton.Pressed += Next;
        buttonRow.AddChild(nextButton);

        _selectButton = MakeButton("SELECT", 220f);
        _selectButton.Pressed += ConfirmSelection;
        buttonRow.AddChild(_selectButton);

        _deleteButton = MakeButton("DELETE", 130f);
        _deleteButton.CaptionColor = new Color(1f, 0.58f, 0.52f);
        _deleteButton.Pressed += DeleteSelected;
        buttonRow.AddChild(_deleteButton);
    }

    private Node3D CreateSpinningCube(Vector3 position, Color color)
    {
        var material = new StandardMaterial3D
        {
            AlbedoColor = color,
            Metallic = 0.12f,
            Roughness = 0.42f
        };
        var cube = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.72f, 0.72f, 0.72f) },
            MaterialOverride = material
        };
        var pivot = new Node3D { Position = position };
        pivot.Quaternion = _cubeTipOrientation;
        pivot.Scale = new Vector3(0.9f, 0.9f, 0.9f);

        // Offset the mesh so one of its vertices sits exactly at the pivot.
        cube.Position = new Vector3(0.36f, 0.36f, 0.36f);
        pivot.AddChild(cube);
        return pivot;
    }

    private void RebuildWheel()
    {
        foreach (Node child in _wheelRoot.GetChildren())
        {
            _wheelRoot.RemoveChild(child);
            child.QueueFree();
        }
        _wheelEntries.Clear();
        _wheelModels.Clear();

        int count = _characters.Count + 1; // Last position is the create-new silhouette.
        float radius = count <= 2 ? 2.35f : 2.8f;

        for (int i = 0; i < count; i++)
        {
            bool isCreateSlot = i == _characters.Count;
            float angle = Mathf.Tau * i / count;

            var entry = new Node3D
            {
                Name = isCreateSlot ? "CreateCharacterSlot" : $"CharacterSlot{i}",
                Position = new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius)
            };
            // Add the slot to the live viewport before calculating any global
            // transforms for its imported model parts.
            _wheelRoot.AddChild(entry);

            string previewRace = isCreateSlot ? "Human" : _characters[i].Race;
            PackedScene previewScene =
                PlayerModelAppearance.LoadModelForRace(previewRace) ?? _playerScene;

            if (previewScene != null)
            {
                Node3D model = previewScene.Instantiate<Node3D>();
                PlayerModelAppearance.ApplyMatte(model);
                model.Position = new Vector3(0f, -0.95f, 0f);
                // The player model's authored front faces -Z; turn it toward
                // the wheel camera, which views the carousel from +Z.
                model.Rotation = new Vector3(0f, Mathf.Pi, 0f);
                float scale = isCreateSlot ? 0.88f : 0.82f;
                model.Scale = new Vector3(scale, scale, scale);
                entry.AddChild(model);
                _wheelModels.Add(model);

                Node3D playerParts = model.FindChild("player", true, false) as Node3D;
                Node3D headNode = playerParts?.FindChild("head", true, false) as Node3D;
                if (playerParts != null && headNode != null)
                {
                    Vector3 headCenter = headNode is MeshInstance3D headMesh && headMesh.Mesh != null
                        ? headMesh.GetAabb().GetCenter() : Vector3.Zero;
                    float neckY = headNode is MeshInstance3D headMeshForPivot && headMeshForPivot.Mesh != null
                        ? headMeshForPivot.GetAabb().Position.Y : headCenter.Y;
                    Vector3 pivotInModel = model.ToLocal(headNode.ToGlobal(
                        new Vector3(headCenter.X, neckY, headCenter.Z)));
                    Node3D headPivot = new Node3D { Name = "WheelPreviewHeadPivot" };
                    model.AddChild(headPivot);
                    headPivot.Position = pivotInModel;
                    PlayerModelAppearance.AttachRaceEarsToHeadPivot(
                        playerParts, headNode, headPivot);
                    foreach (string partName in new[] { "head", "left eye", "left pupil", "right eye", "right pupil" })
                    {
                        Node3D facePart = playerParts.FindChild(partName, true, false) as Node3D;
                        if (facePart != null && GodotObject.IsInstanceValid(facePart))
                        {
                            facePart.Owner = null;
                            facePart.Reparent(headPivot, true);
                        }
                    }
                }

                if (isCreateSlot)
                    ApplySilhouette(model);

                entry.AddChild(model);
            }

            var nameTag = new Label3D
            {
                Text = isCreateSlot ? "NEW CHARACTER" : _characters[i].DisplayName,
                Position = new Vector3(0f, 1.25f, 0f),
                FontSize = 24,
                PixelSize = 0.006f,
                OutlineSize = 5,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                Modulate = isCreateSlot
                    ? new Color(0.78f, 0.78f, 0.82f)
                    : new Color(0.82f, 0.9f, 1f)
            };
            entry.AddChild(nameTag);

            var pedestal = new MeshInstance3D
            {
                Position = new Vector3(0f, -1.05f, 0f),
                Mesh = new BoxMesh { Size = new Vector3(1.1f, 0.12f, 0.8f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = isCreateSlot
                        ? new Color(0.12f, 0.12f, 0.15f)
                        : new Color(0.12f, 0.22f, 0.34f),
                    Metallic = 0.18f,
                    Roughness = 0.55f
                }
            };
            entry.AddChild(pedestal);
            _wheelEntries.Add(entry);
        }

        UpdateWheelTarget();
    }

    private static void ApplySilhouette(Node node)
    {
        var black = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.006f, 0.008f, 0.012f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Metallic = 0f,
            Roughness = 1f
        };

        if (node is GeometryInstance3D geometry)
            geometry.MaterialOverride = black;

        foreach (Node child in node.GetChildren())
            ApplySilhouette(child);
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

    private void UpdateSelection()
    {
        bool createSlot = _selectedIndex >= _characters.Count;
        UpdateWheelTarget();

        if (createSlot)
        {
            _selectedName.Text = "NEW CHARACTER";
            _selectedDetails.Text = "CREATE A NEW ADVENTURER";
            _selectButton.Text = "CREATE CHARACTER";
            _deleteButton.Disabled = true;
        }
        else
        {
            CharacterMeta character = _characters[_selectedIndex];
            string race = string.IsNullOrWhiteSpace(character.Race) ? "Human" : character.Race;
            string characterClass = string.IsNullOrWhiteSpace(character.Class) ? "Saber" : character.Class;
            if (characterClass.Equals("Archer", StringComparison.OrdinalIgnoreCase))
                characterClass = "Ranger";
            _selectedName.Text = character.DisplayName;
            string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase) ? "???" : race;
            _selectedDetails.Text = $"RACE: {raceDisplay.ToUpper()}    CLASS: {characterClass.ToUpper()}";
            _selectButton.Text = "PLAY CHARACTER";
            _deleteButton.Disabled = false;
        }
    }

    private void UpdateWheelTarget()
    {
        int count = _characters.Count + 1;
        if (count <= 0)
            return;
        _targetWheelRotation = -Mathf.Tau * _selectedIndex / count;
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
        return new BitmapFontButton
        {
            Text = text,
            PixelScale = 2,
            CustomMinimumSize = new Vector2(width, 44f)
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
