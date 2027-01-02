using Godot;
using System;
using System.Collections.Generic;

// A physical item drop that appears in the world when a block is broken,
// or when the player manually drops an item with Q.
//
// Real (approximated) physics: pops out with velocity, falls under gravity,
// bounces a little on impact, comes to rest — no Minecraft-style idle
// bob/spin once it's settled.
//
// Two visual styles:
//
//   - Block items render as a small 3D cube using the block's texture.
//   - Everything else renders as a small textured pickup.
//
// This does NOT use Godot's physics engine. It manually checks world block
// data through ChunkManager instead.
public partial class ItemPickup : Node3D
{
    // Set these fields right after creating the node, before adding it to
    // the scene tree. See Player.SpawnItemDrop().
    public string ItemId = "";
    public int Count = 1;
    public string CustomName = "";
    public int AmmoInMagazine = 0;
    public int CurrentDurability = 0;

    // If set, used as the initial velocity instead of the random
    // "popped out of a broken block" toss.
    public Vector3? TossVelocity = null;
    public bool IsPlayerDropped = false;
    public bool ArmAsBomb = false;
    public bool UseFullItemTexture = false;


    // ============================================================
    // GAMEPLAY TUNING
    // ============================================================

    private const float PickupRadius = 1.0f;
    private const float MagnetRadius = 2.0f;
    private const float MagnetSpeed = 7f;

    private const float PickupDelay = 0.5f;
    private const float DespawnSeconds = 300f;
    private const float CampfireHealTickSeconds = 1f;
    private const float CampfireHealRadius = 3f;


    // ============================================================
    // PHYSICS FEEL
    // ============================================================

    private const float Gravity = 18f;

    private const float PopHorizontalMin = 0.4f;
    private const float PopHorizontalMax = 1.0f;

    private const float PopVerticalMin = 1.6f;
    private const float PopVerticalMax = 2.4f;

    private const float Bounciness = 0.35f;
    private const float BounceSettleSpeed = 0.8f;

    private const float AirDrag = 2.2f;


    // ============================================================
    // SPIN
    // ============================================================

    private const float TwistMin = 4f;
    private const float TwistMax = 7f;
    private const float TwistDrag = 3f;


    // ============================================================
    // TEXTURE PATHS
    // ============================================================

    private const string BlockTexturePath =
        "res://Assets/Textures/Blocks/{0}.png";

    // Items are searched recursively.
    //
    // Examples that will all work:
    //
    // res://Assets/Textures/Items/beefalo_fur.png
    // res://Assets/Textures/Items/fur/beefalo_fur.png
    // res://Assets/Textures/Items/animals/fur/beefalo_fur.png
    //
    private const string ItemTextureRoot =
        "res://Assets/Textures/Items";

    private const string CelestialTexturePath =
        "res://Assets/Textures/Celestial/{0}.png";

    private static readonly HashSet<string> MissingTextureWarnings =
        new(StringComparer.OrdinalIgnoreCase);


    // ============================================================
    // VISUAL SETTINGS
    // ============================================================

    private const int CropPixels = 4;


    // ============================================================
    // INTERNAL STATE
    // ============================================================

    private MeshInstance3D _visual;

    private float _dropSize;
    private float _rollRadius;
    private float _dropDepth = 1f / 16f;
    private Vector3 _restRotation = Vector3.Zero;
    private float _restAlignment;
    private bool _isToolDrop;

    private Vector3 _velocity;
    private Vector3 _angularVelocity;

    private float _age;

    private bool _settled;
    private bool _collected;
    private bool _isBlock;
    private bool _isArmedBomb;
    private float _bombFuseTimer = -1f;
    private float _bombFlashTimer;
    private bool _bombExploded;
    private const float DroppedBombFuseDuration = 1.5f;
    private const float DroppedBombExplosionRadius = 2f;
    private const float DroppedBombExplosionDamage = 8f;
    private readonly StandardMaterial3D _bombFlashMaterial = new()
    {
        AlbedoColor = new Color(1f, 0.05f, 0.05f, 0.9f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
    };

    private float _restHeight;
    private bool _burningOnCampfire;
    private Vector3I _campfireBurnPosition;
    private float _campfireBurnTimer;
    private Player _player;
    private Player _boomerangReturnTarget;


    // ============================================================
    // READY
    // ============================================================

    public override void _Ready()
    {
        AddToGroup("world_item_pickups");
        // Only a bomb item that has actually been dropped into the world
        // arms itself. Primed placed blocks use PrimedBomb instead.
        // --------------------------------------------------------
        // Build possible texture paths.
        // --------------------------------------------------------

        string blockPath =
            string.Format(
                BlockTexturePath,
                ItemId
            );

        string celestialPath =
            string.Format(
                CelestialTexturePath,
                ItemId
            );


        Texture2D sourceTexture = null;
        ItemResource itemResource = ItemRegistry.Instance?.GetItem(ItemId);
        _isToolDrop = itemResource != null &&
            (itemResource.HasDurability || itemResource.IsChisel ||
             !string.IsNullOrWhiteSpace(itemResource.ToolType) ||
             itemResource.MagazineSize > 0);


        // --------------------------------------------------------
        // BAMBOO ITEMS
        // These share names with block/tool textures in other folders.
        // Always use the dedicated stick-item art before checking Blocks/.
        // --------------------------------------------------------

        // Silk blocks are real placeable block pickups with their exact
        // BlockState encoded in ItemId; show them as a little cube in the world.
        if (SilkBlockItem.TryDecode(ItemId, out BlockState silkState))
        {
            _isBlock = true;
            BlockResource silkBlock = BlockRegistry.Instance?.GetBlock(silkState.BlockId);
            sourceTexture = silkBlock?.TextureSide ?? silkBlock?.TextureTop;
        }

        bool isBambooItem =
            ItemId == "bamboo" ||
            ItemId == "bamboo_stick" ||
            ItemId == "big_bamboo";

        string bambooItemPath =
            $"{ItemTextureRoot}/stick/{ItemId}.png";

        if (sourceTexture == null && isBambooItem && ResourceLoader.Exists(bambooItemPath))
        {
            _isBlock = false;
            sourceTexture = ResourceLoader.Load<Texture2D>(bambooItemPath);
            GD.Print($"[ItemPickup] Loaded bamboo item texture: {bambooItemPath}");
        }

        // --------------------------------------------------------
        // 1. BLOCK
        // --------------------------------------------------------

        else if (sourceTexture == null && ResourceLoader.Exists(blockPath))
        {
            _isBlock = true;

            sourceTexture =
                ResourceLoader.Load<Texture2D>(
                    blockPath
                );

            GD.Print(
                $"[ItemPickup] Loaded block texture: {blockPath}"
            );
        }


        // --------------------------------------------------------
        // 2. NORMAL ITEM
        //
        // Search the entire Items folder recursively.
        // This means item subfolders do not need to be listed.
        // --------------------------------------------------------

        else if (sourceTexture == null)
        {
            string itemPath =
                FindItemTexturePath(
                    ItemTextureRoot,
                    ItemId
                );

            if (!string.IsNullOrWhiteSpace(itemPath))
            {
                _isBlock = false;
                sourceTexture = ResourceLoader.Load<Texture2D>(itemPath);
                GD.Print($"[ItemPickup] Loaded item texture: {itemPath}");
            }
            else
            {
                string gunTexturePath = $"res://Assets/Models/Custom/guns/{ItemId}.png";
                if (ResourceLoader.Exists(gunTexturePath))
                {
                    _isBlock = false;
                    sourceTexture = ResourceLoader.Load<Texture2D>(gunTexturePath);
                }
                else if (itemResource?.Icon != null)
                {
                    _isBlock = false;
                    sourceTexture = itemResource.Icon;
                }
                else if (ResourceLoader.Exists(celestialPath))
                {
                    _isBlock = false;
                    sourceTexture = ResourceLoader.Load<Texture2D>(celestialPath);
                    GD.Print($"[ItemPickup] Loaded celestial texture: {celestialPath}");
                }
                else
                {
                    _isBlock = false;
                    if (MissingTextureWarnings.Add(ItemId ?? ""))
                        GD.PushWarning($"[ItemPickup] No pickup texture found for '{ItemId}'. Searched Blocks, Items, gun artwork, registered icon, and Celestial.");
                }
            }
        }


        // --------------------------------------------------------
        // PICKUP ART AND FOOTPRINT
        // --------------------------------------------------------

        // Only block pickups need a cropped face texture for their cubes.
        // Ordinary flat items retain the original full-resolution texture.
        Texture2D croppedTexture = _isBlock
            ? CropCenter(sourceTexture, CropPixels)
            : sourceTexture;
        // Every non-block pickup uses its complete item-model artwork.
        // The full image is scaled to the compact campfire display footprint.
        Texture2D visualTexture = sourceTexture;

        if (_isBlock)
        {
            int sourceResolution = sourceTexture != null ? sourceTexture.GetWidth() : 16;
            _dropSize = CropPixels / (float)Mathf.Max(1, sourceResolution);
            _dropDepth = _dropSize;
        }
        else
        {
            _dropSize = _isToolDrop ? 1f : 0.25f;
            _dropDepth = _isToolDrop ? 1f / 16f : 1f / 32f;
        }

        _rollRadius = Mathf.Max(0.01f, _dropSize * 0.5f);
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = _isBlock ? croppedTexture : visualTexture,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest
        };
        if (!_isBlock)
        {
            mat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            mat.AlphaScissorThreshold = 0.5f;
        }

        Mesh pickupMesh;
        float itemWidth = 0f;
        float itemHeight = 0f;
        if (_isBlock)
        {
            // Preserve the existing small cube representation for full blocks.
            pickupMesh = BuildUniformFaceCube(_dropSize);
        }
        else if (visualTexture != null)
        {
            float targetLongestEdge = _isToolDrop ? 1f : 0.25f;
            float scale = targetLongestEdge /
                Mathf.Max(visualTexture.GetWidth(), visualTexture.GetHeight());
            itemWidth = visualTexture.GetWidth() * scale;
            itemHeight = visualTexture.GetHeight() * scale;
            pickupMesh = BuildItemVoxelMesh(
                visualTexture, itemWidth, itemHeight, _dropDepth);
        }
        else
        {
            pickupMesh = BuildUniformFaceCube(_dropSize);
        }

        _visual = new MeshInstance3D
        {
            Mesh = pickupMesh,
            MaterialOverride = mat
        };

        var rng = new RandomNumberGenerator();
        rng.Randomize();
        float yaw = rng.RandfRange(0f, Mathf.Tau);
        if (_isToolDrop && !_isBlock)
        {
            // Full-size tools rest at a shallow angle, like the beach flint model.
            _restRotation = new Vector3(Mathf.DegToRad(78f), yaw,
                rng.RandfRange(-0.06f, 0.06f));
            float tilt = _restRotation.X;
            _restHeight = itemHeight * 0.5f * Mathf.Cos(tilt) +
                          _dropDepth * 0.5f * Mathf.Sin(tilt) + 0.012f;
        }
        else if (!_isBlock)
        {
            // Compact non-tool drops settle flat like a coin.
            _restRotation = new Vector3(Mathf.Pi * 0.5f, yaw, 0f);
            _restHeight = _dropDepth * 0.5f + 0.006f;
        }
        else
        {
            _restRotation = Vector3.Zero;
            _restHeight = _dropSize * 0.5f;
        }

        // Start at a randomized airborne attitude; the body tumbles from
        // the moment it is thrown rather than being pre-aligned to the floor.
        _visual.Rotation = new Vector3(
            rng.RandfRange(-Mathf.Pi, Mathf.Pi),
            rng.RandfRange(0f, Mathf.Tau),
            rng.RandfRange(-Mathf.Pi, Mathf.Pi));

        // GlobalPosition already includes the support offset (_restHeight).
        // A second local half-height offset caused the old 2-pixel hover gap.
        _visual.Position = Vector3.Zero;
        AddChild(_visual);


        // --------------------------------------------------------
        // INITIAL VELOCITY
        // --------------------------------------------------------

        if (TossVelocity.HasValue)
        {
            _velocity =
                TossVelocity.Value;
        }
        else
        {
            float angle =
                rng.RandfRange(
                    0f,
                    Mathf.Tau
                );

            float hSpeed =
                rng.RandfRange(
                    PopHorizontalMin,
                    PopHorizontalMax
                );

            _velocity =
                new Vector3(
                    Mathf.Cos(angle) * hSpeed,
                    rng.RandfRange(
                        PopVerticalMin,
                        PopVerticalMax
                    ),
                    Mathf.Sin(angle) * hSpeed
                );
        }


        // --------------------------------------------------------
        // INITIAL TWIST
        // --------------------------------------------------------

        Vector3 twistAxis =
            new Vector3(
                rng.RandfRange(
                    -1f,
                    1f
                ),
                rng.RandfRange(
                    -1f,
                    1f
                ),
                rng.RandfRange(
                    -1f,
                    1f
                )
            ).Normalized();

        _angularVelocity =
            twistAxis *
            rng.RandfRange(
                TwistMin,
                TwistMax
            );

        // Choose a random d6-like resting face; this is eased into rather
        // than applied as a last-frame snap.
        if (_isBlock)
        {
            const float quarterTurn = Mathf.Pi * 0.5f;
            _restRotation = new Vector3(
                rng.RandiRange(0, 3) * quarterTurn,
                rng.RandiRange(0, 3) * quarterTurn,
                rng.RandiRange(0, 3) * quarterTurn);
        }
    }


    // Builds ordinary dropped items as actual extruded pixel-art meshes.
    // Every opaque source texel becomes a one-pixel voxel, with exposed sides.
    private Mesh BuildItemVoxelMesh(Texture2D texture, float width, float height, float depth)
    {
        Image image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return BuildUniformFaceCube(Mathf.Max(width, height));

        image.Convert(Image.Format.Rgba8);
        int w = image.GetWidth();
        int h = image.GetHeight();
        float pxSize = width / w;
        float pySize = height / h;
        float halfDepth = depth * 0.5f;
        float left = -width * 0.5f;
        float top = height * 0.5f;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Color color = image.GetPixel(x, y);
            if (color.A < 0.5f)
                continue;

            float x0 = left + x * pxSize;
            float x1 = x0 + pxSize;
            float y1 = top - y * pySize;
            float y0 = y1 - pySize;
            Vector2 uv = new Vector2((x + 0.5f) / w, (y + 0.5f) / h);

            AddItemPixelQuad(st, new Vector3(x0,y0,-halfDepth), new Vector3(x1,y0,-halfDepth),
                new Vector3(x1,y1,-halfDepth), new Vector3(x0,y1,-halfDepth), Vector3.Forward, uv);
            AddItemPixelQuad(st, new Vector3(x1,y0,halfDepth), new Vector3(x0,y0,halfDepth),
                new Vector3(x0,y1,halfDepth), new Vector3(x1,y1,halfDepth), Vector3.Back, uv);

            if (x == 0 || image.GetPixel(x - 1, y).A < 0.5f)
                AddItemPixelQuad(st, new Vector3(x0,y0,halfDepth), new Vector3(x0,y0,-halfDepth),
                    new Vector3(x0,y1,-halfDepth), new Vector3(x0,y1,halfDepth), Vector3.Left, uv);
            if (x == w - 1 || image.GetPixel(x + 1, y).A < 0.5f)
                AddItemPixelQuad(st, new Vector3(x1,y0,-halfDepth), new Vector3(x1,y0,halfDepth),
                    new Vector3(x1,y1,halfDepth), new Vector3(x1,y1,-halfDepth), Vector3.Right, uv);
            if (y == 0 || image.GetPixel(x, y - 1).A < 0.5f)
                AddItemPixelQuad(st, new Vector3(x0,y1,-halfDepth), new Vector3(x1,y1,-halfDepth),
                    new Vector3(x1,y1,halfDepth), new Vector3(x0,y1,halfDepth), Vector3.Up, uv);
            if (y == h - 1 || image.GetPixel(x, y + 1).A < 0.5f)
                AddItemPixelQuad(st, new Vector3(x0,y0,halfDepth), new Vector3(x1,y0,halfDepth),
                    new Vector3(x1,y0,-halfDepth), new Vector3(x0,y0,-halfDepth), Vector3.Down, uv);
        }

        return st.Commit();
    }

    private void AddItemPixelQuad(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector3 normal, Vector2 uv)
    {
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(c);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(b);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(d);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(c);
    }

    // ============================================================
    // FIND ITEM TEXTURE RECURSIVELY
    // ============================================================
    //
    // Searches:
    //
    // res://Assets/Textures/Items/
    //
    // and every folder underneath it.
    //
    // The first PNG matching ItemId is returned.
    //
    // Example:
    //
    // ItemId = "beefalo_fur"
    //
    // Can find:
    //
    // res://Assets/Textures/Items/beefalo_fur.png
    // res://Assets/Textures/Items/fur/beefalo_fur.png
    // res://Assets/Textures/Items/animals/beefalo_fur.png
    //
    // ============================================================

    private string FindItemTexturePath(
        string folderPath,
        string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return "";


        DirAccess dir =
            DirAccess.Open(
                folderPath
            );

        if (dir == null)
        {
            return "";
        }


        // --------------------------------------------------------
        // Check files in this folder.
        // --------------------------------------------------------

        string[] files =
            dir.GetFiles();

        foreach (string fileName in files)
        {
            if (!fileName.EndsWith(
                    ".png",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string baseName =
                System.IO.Path.GetFileNameWithoutExtension(
                    fileName
                );

            if (!string.Equals(
                    baseName,
                    itemId,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fullPath =
                $"{folderPath}/{fileName}";

            if (ResourceLoader.Exists(fullPath))
            {
                return fullPath;
            }
        }


        // --------------------------------------------------------
        // Search subfolders.
        // --------------------------------------------------------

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
            {
                return result;
            }
        }


        return "";
    }


    // ============================================================
    // UNIFORM TEXTURED CUBE
    // ============================================================

    private Mesh BuildUniformFaceCube(float size)
    {
        var st =
            new SurfaceTool();

        st.Begin(
            Mesh.PrimitiveType.Triangles
        );

        float h =
            size /
            2f;


        AddFace(
            st,
            new Vector3(h, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 0, -1),
            new Vector3(0, 1, 0),
            size
        );

        AddFace(
            st,
            new Vector3(-h, 0, 0),
            new Vector3(-1, 0, 0),
            new Vector3(0, 0, 1),
            new Vector3(0, 1, 0),
            size
        );

        AddFace(
            st,
            new Vector3(0, h, 0),
            new Vector3(0, 1, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 0, -1),
            size
        );

        AddFace(
            st,
            new Vector3(0, -h, 0),
            new Vector3(0, -1, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 0, 1),
            size
        );

        AddFace(
            st,
            new Vector3(0, 0, h),
            new Vector3(0, 0, 1),
            new Vector3(1, 0, 0),
            new Vector3(0, 1, 0),
            size
        );

        AddFace(
            st,
            new Vector3(0, 0, -h),
            new Vector3(0, 0, -1),
            new Vector3(-1, 0, 0),
            new Vector3(0, 1, 0),
            size
        );

        return st.Commit();
    }


    // ============================================================
    // ADD TEXTURED FACE
    // ============================================================

    private void AddFace(
        SurfaceTool st,
        Vector3 center,
        Vector3 normal,
        Vector3 right,
        Vector3 up,
        float size)
    {
        Vector3 r =
            right *
            (size / 2f);

        Vector3 u =
            up *
            (size / 2f);

        Vector3 p0 =
            center -
            r -
            u;

        Vector3 p1 =
            center +
            r -
            u;

        Vector3 p2 =
            center +
            r +
            u;

        Vector3 p3 =
            center -
            r +
            u;


        st.SetNormal(normal);
        st.SetUV(new Vector2(0, 1));
        st.AddVertex(p0);

        st.SetNormal(normal);
        st.SetUV(new Vector2(1, 0));
        st.AddVertex(p2);

        st.SetNormal(normal);
        st.SetUV(new Vector2(1, 1));
        st.AddVertex(p1);


        st.SetNormal(normal);
        st.SetUV(new Vector2(0, 1));
        st.AddVertex(p0);

        st.SetNormal(normal);
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(p3);

        st.SetNormal(normal);
        st.SetUV(new Vector2(1, 0));
        st.AddVertex(p2);
    }


    // ============================================================
    // CROP CENTER OF TEXTURE
    // ============================================================

    private Texture2D CropCenter(
        Texture2D source,
        int size)
    {
        if (source == null)
            return null;

        Image img =
            source.GetImage();

        img.Convert(
            Image.Format.Rgba8
        );

        int w =
            img.GetWidth();

        int h =
            img.GetHeight();

        int cropW =
            Mathf.Min(
                size,
                w
            );

        int cropH =
            Mathf.Min(
                size,
                h
            );

        int startX =
            Mathf.Clamp(
                (w - cropW) / 2,
                0,
                Mathf.Max(
                    0,
                    w - cropW
                )
            );

        int startY =
            Mathf.Clamp(
                (h - cropH) / 2,
                0,
                Mathf.Max(
                    0,
                    h - cropH
                )
            );

        Image cropped =
            img.GetRegion(
                new Rect2I(
                    startX,
                    startY,
                    cropW,
                    cropH
                )
            );

        return ImageTexture.CreateFromImage(
            cropped
        );
    }


    // ============================================================
    // PHYSICS
    // ============================================================

    public override void _PhysicsProcess(
        double delta)
    {
        if (_collected)
            return;

        float dt =
            (float)delta;

        if (_boomerangReturnTarget != null && GodotObject.IsInstanceValid(_boomerangReturnTarget))
        {
            Vector3 target = _boomerangReturnTarget.GlobalPosition + Vector3.Up * 0.65f;
            Vector3 offset = target - GlobalPosition;
            if (offset.Length() <= 0.75f)
            {
                _player = _boomerangReturnTarget;
                _age = PickupDelay;
                _boomerangReturnTarget = null;
                Collect();
                return;
            }
            GlobalPosition += offset.Normalized() * 16f * dt;
            _settled = false;
            return;
        }

        _age += dt;


        if (_age >= DespawnSeconds)
        {
            QueueFree();
            return;
        }


        var cm =
            GetTree()
                .Root
                .FindChild(
                    "ChunkManager",
                    true,
                    false
                ) as ChunkManager;

        // Flowing water can carry even items that had already settled.
        if (cm != null)
        {
            Vector3I liquidPos = new Vector3I(
                Mathf.FloorToInt(GlobalPosition.X),
                Mathf.FloorToInt(GlobalPosition.Y - _restHeight),
                Mathf.FloorToInt(GlobalPosition.Z));

            Vector3 flow = cm.GetLiquidFlowVectorAtWorld(liquidPos);
            if (flow.LengthSquared() < 0.001f)
            {
                liquidPos.Y -= 1;
                flow = cm.GetLiquidFlowVectorAtWorld(liquidPos);
            }

            if (flow.LengthSquared() > 0.001f)
            {
                _velocity += flow * 1.5f * dt;
                _settled = false;
            }
        }

        if (!_settled)
        {
            _velocity.Y -=
                Gravity *
                dt;


            float dragMul =
                Mathf.Max(
                    0f,
                    1f -
                    AirDrag *
                    dt
                );

            _velocity.X *=
                dragMul;

            _velocity.Z *=
                dragMul;


            Vector3 nextPos =
                GlobalPosition +
                _velocity *
                dt;

            bool grounded = false;

            if (cm != null)
            {
                var belowCoord =
                    new Vector3I(
                        Mathf.FloorToInt(
                            nextPos.X
                        ),
                        Mathf.FloorToInt(
                            nextPos.Y -
                            _restHeight
                        ),
                        Mathf.FloorToInt(
                            nextPos.Z
                        )
                    );

                var below =
                    cm.GetBlockAtWorld(
                        belowCoord
                    );


                if (!below.IsAir())
                {
                    float supportHeight = CampfireUtils.IsKindling(below)
                        ? CampfireUtils.GetTopPixels(CampfireUtils.GetLogCount(below)) / 16f
                        : 1f;
                    nextPos.Y = belowCoord.Y + supportHeight + _restHeight;

                    if (Mathf.Abs(_velocity.Y) > BounceSettleSpeed)
                    {
                        // Keep the small bounce, and let the object keep
                        // tumbling until it has actually landed.
                        _velocity.Y = -_velocity.Y * Bounciness;
                    }
                    else
                    {
                        _velocity.Y = 0f;
                        grounded = true;
                    }
                }
            }


            GlobalPosition =
                nextPos;

            // A thrown tomato behaves like a snowball: it deals 1 damage to
            // the first mob it reaches, then disappears. The flying visual
            // remains the actual pixel-art tomato pickup texture.
            if (ItemId == "tomato" && IsPlayerDropped && TossVelocity.HasValue)
            {
                foreach (Node node in GetTree().GetNodesInGroup("mobs"))
                {
                    if (node is not Mob mob || !GodotObject.IsInstanceValid(mob)) continue;
                    if (mob.GlobalPosition.DistanceTo(GlobalPosition) > 0.65f) continue;
                    Player thrower = GetTree().GetFirstNodeInGroup("player") as Player;
                    mob.TakeDamage(1f, GlobalPosition, thrower);
                    QueueFree();
                    return;
                }
            }

            // ----------------------------------------------------
            // CONTINUOUS ROLL / TUMBLE
            // ----------------------------------------------------

            Vector3 horizontalVelocity = new(_velocity.X, 0f, _velocity.Z);
            float horizontalSpeed = horizontalVelocity.Length();

            if (horizontalSpeed > 0.008f)
            {
                Vector3 rollAxis = Vector3.Up.Cross(horizontalVelocity).Normalized();
                float rollAngle = horizontalSpeed / Mathf.Max(0.01f, _rollRadius) * dt;
                _visual.Basis = new Basis(rollAxis, rollAngle) * _visual.Basis;
            }

            float twistSpeed = _angularVelocity.Length();
            if (twistSpeed > 0.008f)
                _visual.Basis = new Basis(_angularVelocity / twistSpeed, twistSpeed * dt) * _visual.Basis;

            if (grounded)
            {
                // Rolling friction fades the last horizontal and angular
                // momentum over time, rather than zeroing it at first contact.
                float linearFriction = Mathf.Exp(-5.5f * dt);
                _velocity.X *= linearFriction;
                _velocity.Z *= linearFriction;
                _angularVelocity *= Mathf.Exp(-8f * dt);

                // Ease toward the stable face/coin/tool pose while the body
                // is still moving. No terminal rotation snap is used.
                float alignWeight = 1f - Mathf.Exp(-3.8f * dt);
                Basis resting = Basis.FromEuler(_restRotation);
                _visual.Basis = _visual.Basis.Orthonormalized()
                    .Slerp(resting, alignWeight).Orthonormalized();

                float remainingLinear = new Vector2(_velocity.X, _velocity.Z).Length();
                if (remainingLinear < 0.025f &&
                    _angularVelocity.LengthSquared() < 0.0025f)
                {
                    _velocity.X = 0f;
                    _velocity.Z = 0f;
                    _angularVelocity = Vector3.Zero;
                    _restAlignment = Mathf.Min(1f, _restAlignment + dt * 2f);
                    if (_restAlignment >= 0.98f)
                        _settled = true;
                }
                else
                {
                    _restAlignment = 0f;
                }
            }
            else
            {
                _angularVelocity *= Mathf.Exp(-0.7f * dt);
            }
        }


        // A player-thrown log placed on a lit kindling pile burns for fuel
        // and heals every nearby player. Ordinary fire blocks never trigger
        // this campfire-only behavior.
        if (IsPlayerDropped && CampfireUtils.GetHealingPerTick(ItemId) > 0 && cm != null)
        {
            // Catch the log as soon as it enters the campfire flame area.
            // Once ignited, it keeps burning even if its momentum carries it
            // just beyond the pile; extinguishing that campfire still cancels it.
            if (!_burningOnCampfire &&
                TryFindLitCampfireBelow(cm, out Vector3I campfirePosition))
            {
                _burningOnCampfire = true;
                _campfireBurnPosition = campfirePosition;
                _campfireBurnTimer = 0f;
            }

            if (_burningOnCampfire)
            {
                BlockState campfire = cm.GetBlockAtWorld(_campfireBurnPosition);
                if (!CampfireUtils.IsLit(campfire))
                {
                    // Extinguishing the pile cancels the burn; any remaining
                    // dropped logs become ordinary collectible items again.
                    _burningOnCampfire = false;
                    _campfireBurnTimer = 0f;
                }
                else
                {
                    _campfireBurnTimer += dt;
                    int healingPerLog = CampfireUtils.GetHealingPerTick(ItemId);
                    while (_campfireBurnTimer >= CampfireHealTickSeconds && Count > 0)
                    {
                        _campfireBurnTimer -= CampfireHealTickSeconds;
                        Vector3 campfireCenter = new(
                            _campfireBurnPosition.X + 0.5f,
                            _campfireBurnPosition.Y + 0.5f,
                            _campfireBurnPosition.Z + 0.5f);

                        foreach (Node node in GetTree().GetNodesInGroup("player"))
                        {
                            if (node is Player nearbyPlayer &&
                                GodotObject.IsInstanceValid(nearbyPlayer) &&
                                nearbyPlayer.GlobalPosition.DistanceTo(campfireCenter) <= CampfireHealRadius)
                            {
                                nearbyPlayer.HealFromCampfire(healingPerLog);
                            }
                        }

                        Count--;
                        if (Count <= 0)
                        {
                            QueueFree();
                            return;
                        }
                    }

                    // Keep the burning log out of the pickup/magnet logic.
                    return;
                }
            }
        }

        // Every bomb item left in the world arms after its final bounce,
        // flashes red, and counts down. A bomb activated by right-clicking a
        // placed block is primed (ArmAsBomb) and cannot be picked up.
        if (string.Equals(ItemId, "bomb", StringComparison.OrdinalIgnoreCase) &&
            !_bombExploded && _settled)
        {
            if (_bombFuseTimer < 0f)
                _bombFuseTimer = DroppedBombFuseDuration;

            _bombFuseTimer -= dt;
            _bombFlashTimer -= dt;
            if (_bombFlashTimer <= 0f)
            {
                _bombFlashTimer = 0.12f;
                bool showRed = ((int)Mathf.Ceil(_bombFuseTimer / 0.12f) & 1) == 0;
                if (_visual != null)
                    _visual.MaterialOverlay = showRed ? _bombFlashMaterial : null;
            }

            if (_bombFuseTimer <= 0f)
            {
                _bombExploded = true;
                Vector3I explosionCell = new Vector3I(
                    Mathf.FloorToInt(GlobalPosition.X),
                    Mathf.FloorToInt(GlobalPosition.Y - _restHeight),
                    Mathf.FloorToInt(GlobalPosition.Z));
                cm?.ExplodeAtWorld(
                    explosionCell,
                    DroppedBombExplosionRadius,
                    DroppedBombExplosionDamage);
                QueueFree();
                return;
            }
        }

        // ========================================================
        // PICKUP
        // ========================================================

        if (ArmAsBomb)
            return;

        if (_age < PickupDelay)
            return;


        if (
            _player == null ||
            !IsInstanceValid(_player)
        )
        {
            _player =
                GetTree()
                    .GetFirstNodeInGroup(
                        "player"
                    ) as Player;
        }


        if (_player == null)
            return;


        float dist =
            GlobalPosition.DistanceTo(
                _player.GlobalPosition
            );


        if (dist <= PickupRadius)
        {
            Collect();
        }
        else if (dist <= MagnetRadius)
        {
            Vector3 toPlayer =
                (
                    _player.GlobalPosition +
                    new Vector3(
                        0,
                        0.6f,
                        0
                    ) -
                    GlobalPosition
                ).Normalized();

            GlobalPosition +=
                toPlayer *
                MagnetSpeed *
                dt;

            _settled =
                false;
        }
    }


    private bool TryFindLitCampfireBelow(ChunkManager manager, out Vector3I position)
    {
        position = Vector3I.Zero;
        int x = Mathf.FloorToInt(GlobalPosition.X);
        int z = Mathf.FloorToInt(GlobalPosition.Z);
        int supportCellY = Mathf.FloorToInt(GlobalPosition.Y - _restHeight);

        // Full-height piles place an item at the next cell's boundary, while
        // a partially stacked pile's actual top remains inside its own cell.
        // Check both layouts, then a couple of cells below for small offsets.
        for (int offset = 0; offset <= 2; offset++)
        {
            Vector3I candidate = new(x, supportCellY - offset, z);
            BlockState block = manager.GetBlockAtWorld(candidate);
            if (CampfireUtils.IsLit(block))
            {
                position = candidate;
                return true;
            }
        }

        return false;
    }

    public void StartBoomerangReturn(Player player)
    {
        if (_collected || player == null || !GodotObject.IsInstanceValid(player))
            return;
        _boomerangReturnTarget = player;
        _player = player;
        _age = PickupDelay;
        _settled = false;
    }

    // ============================================================
    // COLLECT
    // ============================================================

    private void Collect()
    {
        if (
            _collected ||
            _player == null
        )
            return;


        _collected =
            true;


        int leftover =
            _player.CollectPickup(
                ItemId,
                Count,
                CurrentDurability > 0 ? (int?)CurrentDurability : null,
                CustomName,
                AmmoInMagazine
            );


        if (leftover > 0)
        {
            Count =
                leftover;

            _collected =
                false;

            _age =
                PickupDelay;

            return;
        }


        QueueFree();
    }
}