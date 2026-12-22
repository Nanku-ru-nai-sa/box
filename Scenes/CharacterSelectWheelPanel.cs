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
    private readonly List<MeshInstance3D> _wheelOrbs = new();

    private SubViewport _viewport;
    private Node3D _wheelRoot;
    private Node3D _selectedPreviewRoot;
    private Node3D _selectedPreviewModel;
    private MeshInstance3D _selectionRing;
    private BitmapFontLabel _selectedName;
    private BitmapFontLabel _selectedDetails;
    private BitmapFontButton _selectButton;
    private BitmapFontButton _deleteButton;

    private int _selectedIndex;
    private float _targetWheelRotation;
    private float _previewIdleTime;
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
            rotation.Z = Mathf.LerpAngle(rotation.Z, _targetWheelRotation, blend);
            _wheelRoot.Rotation = rotation;
        }

        _previewIdleTime += (float)delta;
        if (_selectedPreviewModel != null &&
            GodotObject.IsInstanceValid(_selectedPreviewModel))
        {
            Vector3 rotation = _selectedPreviewModel.Rotation;
            rotation.Y = Mathf.Pi + Mathf.Sin(_previewIdleTime * 0.8f) * 0.035f;
            _selectedPreviewModel.Rotation = rotation;
        }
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
            Color = new Color(0.26f, 0.66f, 0.88f, 1f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(background);

        // Soft cloud bands give the selector the bright, open sky feeling of
        // classic 3D platformer character menus without relying on extra assets.
        AddSkyCloud(new Vector2(95f, 120f), new Vector2(420f, 84f));
        AddSkyCloud(new Vector2(1040f, 85f), new Vector2(500f, 96f));
        AddSkyCloud(new Vector2(80f, 690f), new Vector2(520f, 86f));
        AddSkyCloud(new Vector2(990f, 680f), new Vector2(430f, 76f));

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
            new Color(0.66f, 0.86f, 0.94f, 0.88f),
            new Color(0.96f, 0.55f, 0.12f), 4));
        AddChild(frame);

        var titleBar = new Panel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetTop = 0f,
            OffsetBottom = 54f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleBar.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.035f, 0.36f, 0.13f),
            new Color(0.012f, 0.19f, 0.07f), 2));
        frame.AddChild(titleBar);

        var title = new BitmapFontLabel
        {
            Text = "SELECT A CHARACTER",
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetTop = 8f,
            OffsetBottom = 48f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 24);
        title.AddThemeColorOverride("font_color", Colors.White);
        titleBar.AddChild(title);

        var viewportContainer = new SubViewportContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -475f,
            OffsetRight = 475f,
            OffsetTop = -260f,
            OffsetBottom = 170f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        frame.AddChild(viewportContainer);

        _viewport = new SubViewport
        {
            Size = new Vector2I(950, 430),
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
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = 1.0f
        };
        var worldEnvironment = new WorldEnvironment { Environment = environment };
        _viewport.AddChild(worldEnvironment);

        var camera = new Camera3D
        {
            Position = new Vector3(0f, 0.8f, 7.4f),
            Current = true,
            Fov = 38f
        };
        _viewport.AddChild(camera);

        var keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-28f, -25f, 0f),
            LightEnergy = 1.35f,
            ShadowEnabled = false
        };
        _viewport.AddChild(keyLight);

        // Thick orange ring behind the character orbs and centre preview.
        _selectionRing = new MeshInstance3D
        {
            Name = "OrangeCharacterRing",
            Mesh = new TorusMesh
            {
                InnerRadius = 0.075f,
                OuterRadius = 2.85f,
                Rings = 96,
                RingSegments = 12
            },
            Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, 0f),
            Position = new Vector3(0f, 0f, -0.65f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.56f, 0.08f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                EmissionEnabled = true,
                Emission = new Color(0.95f, 0.34f, 0.015f),
                Roughness = 1f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            }
        };
        _viewport.AddChild(_selectionRing);

        _wheelRoot = new Node3D { Name = "CharacterWheelRoot" };
        _viewport.AddChild(_wheelRoot);

        _selectedPreviewRoot = new Node3D { Name = "SelectedCharacterPreview" };
        _viewport.AddChild(_selectedPreviewRoot);

        var namePlate = new Panel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 120f,
            OffsetRight = -120f,
            OffsetTop = -150f,
            OffsetBottom = -76f,
            MouseFilter = MouseFilterEnum.Ignore
        };
        namePlate.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.98f, 0.98f, 0.92f),
            new Color(0.035f, 0.045f, 0.055f), 4));
        frame.AddChild(namePlate);

        _selectedName = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetLeft = 10f,
            OffsetRight = -10f,
            OffsetTop = 7f,
            OffsetBottom = 40f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedName.AddThemeFontSizeOverride("font_size", 22);
        _selectedName.AddThemeColorOverride("font_color", new Color(0.035f, 0.045f, 0.055f));
        namePlate.AddChild(_selectedName);

        _selectedDetails = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            OffsetLeft = 10f,
            OffsetRight = -10f,
            OffsetTop = 40f,
            OffsetBottom = 68f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _selectedDetails.AddThemeFontSizeOverride("font_size", 11);
        _selectedDetails.AddThemeColorOverride("font_color", new Color(0.08f, 0.23f, 0.36f));
        namePlate.AddChild(_selectedDetails);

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

    private void AddSkyCloud(Vector2 position, Vector2 size)
    {
        var cloud = new Control
        {
            Position = position,
            Size = size,
            MouseFilter = MouseFilterEnum.Ignore
        };
        cloud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        AddChild(cloud);

        var back = new Panel
        {
            Position = new Vector2(size.X * 0.1f, size.Y * 0.28f),
            Size = new Vector2(size.X * 0.78f, size.Y * 0.52f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        back.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.95f, 0.99f, 1f, 0.78f),
            new Color(0.95f, 0.99f, 1f, 0f), 0));
        cloud.AddChild(back);

        AddCloudPuff(cloud, new Vector2(size.X * 0.23f, size.Y * 0.24f), size.Y * 0.56f);
        AddCloudPuff(cloud, new Vector2(size.X * 0.42f, size.Y * 0.08f), size.Y * 0.78f);
        AddCloudPuff(cloud, new Vector2(size.X * 0.64f, size.Y * 0.22f), size.Y * 0.60f);
    }

    private static void AddCloudPuff(Control parent, Vector2 center, float diameter)
    {
        var puff = new Panel
        {
            Position = center - new Vector2(diameter * 0.5f, diameter * 0.5f),
            Size = new Vector2(diameter, diameter),
            MouseFilter = MouseFilterEnum.Ignore
        };
        puff.AddThemeStyleboxOverride("panel", MakeStyle(
            new Color(0.98f, 1f, 1f, 0.82f),
            new Color(0.98f, 1f, 1f, 0f), 0));
        parent.AddChild(puff);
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
        UpdateWheelOrbColors();
        RebuildSelectedPreview();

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
            _selectedName.Text = character.DisplayName.ToUpperInvariant();
            string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase) ? "???" : race;
            int skin = PlayerModelAppearance.GetAvailableSkinOrDefault(race, character.Skin);
            _selectedDetails.Text =
                $"RACE: {raceDisplay.ToUpper()}    CLASS: {characterClass.ToUpper()}    SKIN: {skin}";
            _selectButton.Text = "PLAY CHARACTER";
            _deleteButton.Disabled = false;
        }
    }

    private void UpdateWheelTarget()
    {
        int count = _characters.Count + 1;
        if (count <= 0)
            return;

        // Bring the selected marker to the bottom-center red selection position.
        _targetWheelRotation = Mathf.Pi - Mathf.Tau * _selectedIndex / count;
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
