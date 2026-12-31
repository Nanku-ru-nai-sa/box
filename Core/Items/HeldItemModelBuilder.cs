using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Shared held/world item geometry. A displayed item uses the exact same
/// pixel-extruded mesh builder as the model attached to the player's hand.
/// </summary>
public static class HeldItemModelBuilder
{
    private const string ItemTextureRoot = "res://Assets/Textures/Items";
    private static readonly Dictionary<string, Mesh> SpriteMeshes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Mesh> CubeMeshes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (Mesh Mesh, float Height)> CustomModelMeshes = new(StringComparer.Ordinal);

    public static Mesh BuildBlockCube(Vector3 size)
    {
        string key = $"{size.X:R}|{size.Y:R}|{size.Z:R}";
        if (CubeMeshes.TryGetValue(key, out Mesh cached) && GodotObject.IsInstanceValid(cached))
            return cached;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 half = size * 0.5f;
        AddFace(st, new Vector3(half.X, 0, 0), Vector3.Right, Vector3.Back, Vector3.Up, size.Z, size.Y);
        AddFace(st, new Vector3(-half.X, 0, 0), Vector3.Left, Vector3.Forward, Vector3.Up, size.Z, size.Y);
        AddFace(st, new Vector3(0, half.Y, 0), Vector3.Up, Vector3.Right, Vector3.Back, size.X, size.Z);
        AddFace(st, new Vector3(0, -half.Y, 0), Vector3.Down, Vector3.Right, Vector3.Forward, size.X, size.Z);
        AddFace(st, new Vector3(0, 0, half.Z), Vector3.Back, Vector3.Right, Vector3.Up, size.X, size.Y);
        AddFace(st, new Vector3(0, 0, -half.Z), Vector3.Forward, Vector3.Left, Vector3.Up, size.X, size.Y);
        Mesh mesh = st.Commit();
        if (mesh != null)
            CubeMeshes[key] = mesh;
        return mesh;
    }

    private static void AddFace(
        SurfaceTool st, Vector3 center, Vector3 normal,
        Vector3 right, Vector3 up, float width, float height)
    {
        Vector3 r = right * (width * 0.5f);
        Vector3 u = up * (height * 0.5f);
        Vector3 p0 = center - r - u;
        Vector3 p1 = center + r - u;
        Vector3 p2 = center + r + u;
        Vector3 p3 = center - r + u;
        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(p2);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 1)); st.AddVertex(p1);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 0)); st.AddVertex(p3);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(p2);
    }

    public static Mesh BuildVoxelSprite(Texture2D texture, float width, float height, float depth)
    {
        if (texture == null || width <= 0f || height <= 0f || depth <= 0f)
            return null;

        string key = $"{texture.ResourcePath}|{width:R}|{height:R}|{depth:R}";
        if (!string.IsNullOrEmpty(texture.ResourcePath) &&
            SpriteMeshes.TryGetValue(key, out Mesh cached) &&
            GodotObject.IsInstanceValid(cached))
            return cached;

        Image image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return null;
        image.Convert(Image.Format.Rgba8);

        int imageWidth = image.GetWidth();
        int imageHeight = image.GetHeight();
        float pixelWidth = width / imageWidth;
        float pixelHeight = height / imageHeight;
        float pixelDepth = Mathf.Max(depth, Mathf.Min(pixelWidth, pixelHeight));
        float leftEdge = -width * 0.5f;
        float topEdge = height * 0.5f;
        float frontZ = -pixelDepth * 0.5f;
        float backZ = pixelDepth * 0.5f;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int py = 0; py < imageHeight; py++)
        for (int px = 0; px < imageWidth; px++)
        {
            if (image.GetPixel(px, py).A < 0.5f)
                continue;

            float x0 = leftEdge + px * pixelWidth;
            float x1 = x0 + pixelWidth;
            float y1 = topEdge - py * pixelHeight;
            float y0 = y1 - pixelHeight;
            Vector2 uv = new((px + 0.5f) / imageWidth, (py + 0.5f) / imageHeight);

            AddPixelQuad(st, new Vector3(x0,y0,frontZ), new Vector3(x1,y0,frontZ),
                new Vector3(x1,y1,frontZ), new Vector3(x0,y1,frontZ), Vector3.Forward, uv);
            AddPixelQuad(st, new Vector3(x1,y0,backZ), new Vector3(x0,y0,backZ),
                new Vector3(x0,y1,backZ), new Vector3(x1,y1,backZ), Vector3.Back, uv);

            if (px == 0 || image.GetPixel(px - 1, py).A < 0.5f)
                AddPixelQuad(st, new Vector3(x0,y0,backZ), new Vector3(x0,y0,frontZ),
                    new Vector3(x0,y1,frontZ), new Vector3(x0,y1,backZ), Vector3.Left, uv);
            if (px == imageWidth - 1 || image.GetPixel(px + 1, py).A < 0.5f)
                AddPixelQuad(st, new Vector3(x1,y0,frontZ), new Vector3(x1,y0,backZ),
                    new Vector3(x1,y1,backZ), new Vector3(x1,y1,frontZ), Vector3.Right, uv);
            if (py == 0 || image.GetPixel(px, py - 1).A < 0.5f)
                AddPixelQuad(st, new Vector3(x0,y1,frontZ), new Vector3(x1,y1,frontZ),
                    new Vector3(x1,y1,backZ), new Vector3(x0,y1,backZ), Vector3.Up, uv);
            if (py == imageHeight - 1 || image.GetPixel(px, py + 1).A < 0.5f)
                AddPixelQuad(st, new Vector3(x0,y0,backZ), new Vector3(x1,y0,backZ),
                    new Vector3(x1,y0,frontZ), new Vector3(x0,y0,frontZ), Vector3.Down, uv);
        }

        Mesh mesh = st.Commit();
        if (mesh != null && !string.IsNullOrEmpty(texture.ResourcePath))
            SpriteMeshes[key] = mesh;
        return mesh;
    }

    private static void AddPixelQuad(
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

    private enum ModelFace { Top, Bottom, North, South, East, West }

    public static Mesh BuildCustomModelMesh(
        string modelPath, out float modelHeight, bool reverseEastWestFaces = false)
    {
        modelHeight = 0f;
        if (string.IsNullOrWhiteSpace(modelPath) ||
            !Godot.FileAccess.FileExists(modelPath))
            return null;

        string cacheKey = modelPath + (reverseEastWestFaces ? "|reverse" : "|normal");
        if (CustomModelMeshes.TryGetValue(cacheKey, out var cachedModel) &&
            cachedModel.Mesh != null && GodotObject.IsInstanceValid(cachedModel.Mesh))
        {
            modelHeight = cachedModel.Height;
            return cachedModel.Mesh;
        }

        try
        {
            using var file = Godot.FileAccess.Open(
                modelPath, Godot.FileAccess.ModeFlags.Read);
            if (file == null)
                return null;

            using JsonDocument document = JsonDocument.Parse(file.GetAsText());
            if (!document.RootElement.TryGetProperty("elements", out JsonElement array) ||
                array.ValueKind != JsonValueKind.Array)
                return null;

            var elements = new List<(Vector3 From, Vector3 To, JsonElement Faces)>();
            float minY = float.MaxValue;
            float maxY = float.MinValue;

            foreach (JsonElement element in array.EnumerateArray())
            {
                if (!element.TryGetProperty("from", out JsonElement from) ||
                    !element.TryGetProperty("to", out JsonElement to) ||
                    from.ValueKind != JsonValueKind.Array ||
                    to.ValueKind != JsonValueKind.Array ||
                    from.GetArrayLength() < 3 ||
                    to.GetArrayLength() < 3 ||
                    !element.TryGetProperty("faces", out JsonElement faces) ||
                    faces.ValueKind != JsonValueKind.Object)
                    continue;

                Vector3 fromVector = new(
                    from[0].GetSingle(), from[1].GetSingle(), from[2].GetSingle());
                Vector3 toVector = new(
                    to[0].GetSingle(), to[1].GetSingle(), to[2].GetSingle());

                minY = Mathf.Min(minY, fromVector.Y);
                maxY = Mathf.Max(maxY, toVector.Y);
                elements.Add((fromVector, toVector, faces));
            }

            if (elements.Count == 0 || maxY <= minY)
                return null;

            modelHeight = (maxY - minY) / 16f;
            float verticalCenter = (maxY + minY) * 0.5f;

            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);

            foreach (var element in elements)
            {
                float x0 = element.From.X / 16f - 0.5f;
                float y0 = (element.From.Y - verticalCenter) / 16f;
                float z0 = element.From.Z / 16f - 0.5f;
                float sx = (element.To.X - element.From.X) / 16f;
                float sy = (element.To.Y - element.From.Y) / 16f;
                float sz = (element.To.Z - element.From.Z) / 16f;

                foreach (JsonProperty faceProperty in element.Faces.EnumerateObject())
                {
                    ModelFace direction;
                    switch (faceProperty.Name.ToLowerInvariant())
                    {
                        case "up": direction = ModelFace.Top; break;
                        case "down": direction = ModelFace.Bottom; break;
                        case "north": direction = ModelFace.North; break;
                        case "south": direction = ModelFace.South; break;
                        case "east": direction = ModelFace.East; break;
                        case "west": direction = ModelFace.West; break;
                        default: continue;
                    }

                    if (reverseEastWestFaces)
                    {
                        direction = direction switch
                        {
                            ModelFace.East => ModelFace.West,
                            ModelFace.West => ModelFace.East,
                            _ => direction
                        };
                    }

                    JsonElement faceData = faceProperty.Value;
                    if (!faceData.TryGetProperty("uv", out JsonElement uv) ||
                        uv.ValueKind != JsonValueKind.Array ||
                        uv.GetArrayLength() < 4)
                        continue;

                    Vector4 pixelUv = new(
                        uv[0].GetSingle(), uv[1].GetSingle(),
                        uv[2].GetSingle(), uv[3].GetSingle());
                    int rotation = faceData.TryGetProperty("rotation", out JsonElement rotationElement)
                        ? rotationElement.GetInt32()
                        : 0;

                    Vector3[] vertices = GetModelFaceVertices(
                        x0, y0, z0, sx, sy, sz, direction);
                    AddHeldModelQuad(st, vertices, pixelUv, rotation);
                }
            }

            st.GenerateNormals();
            Mesh mesh = st.Commit();
            if (mesh != null)
                CustomModelMeshes[cacheKey] = (mesh, modelHeight);
            return mesh;
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Player] Could not build held custom model '{modelPath}': {e.Message}");
            modelHeight = 0f;
            return null;
        }
    }

    private static Vector3[] GetModelFaceVertices(
        float x, float y, float z,
        float width, float height, float depth,
        ModelFace face)
    {
        float x2 = x + width;
        float y2 = y + height;
        float z2 = z + depth;

        return face switch
        {
            ModelFace.Top => new Vector3[]
            {
                new(x, y2, z), new(x2, y2, z),
                new(x2, y2, z2), new(x, y2, z2)
            },
            ModelFace.Bottom => new Vector3[]
            {
                new(x, y, z2), new(x2, y, z2),
                new(x2, y, z), new(x, y, z)
            },
            ModelFace.North => new Vector3[]
            {
                new(x, y, z), new(x2, y, z),
                new(x2, y2, z), new(x, y2, z)
            },
            ModelFace.South => new Vector3[]
            {
                new(x2, y, z2), new(x, y, z2),
                new(x, y2, z2), new(x2, y2, z2)
            },
            ModelFace.East => new Vector3[]
            {
                new(x2, y, z), new(x2, y, z2),
                new(x2, y2, z2), new(x2, y2, z)
            },
            ModelFace.West => new Vector3[]
            {
                new(x, y, z2), new(x, y, z),
                new(x, y2, z), new(x, y2, z2)
            },
            _ => new Vector3[4]
        };
    }

    private static void AddHeldModelQuad(
        SurfaceTool surface,
        Vector3[] vertices,
        Vector4 pixelUv,
        int rotationDegrees)
    {
        float u1 = pixelUv.X / 16f;
        float u2 = pixelUv.Z / 16f;
        float v1 = pixelUv.Y / 16f;
        float v2 = pixelUv.W / 16f;

        float uMin = Mathf.Min(u1, u2);
        float uMax = Mathf.Max(u1, u2);
        float vMin = Mathf.Min(v1, v2);
        float vMax = Mathf.Max(v1, v2);

        Vector2[] uvs =
        {
            new(uMin, vMax),
            new(uMax, vMax),
            new(uMax, vMin),
            new(uMin, vMin)
        };

        if (u2 < u1)
            for (int i = 0; i < uvs.Length; i++)
                uvs[i].X = uMin + uMax - uvs[i].X;
        if (v2 < v1)
            for (int i = 0; i < uvs.Length; i++)
                uvs[i].Y = vMin + vMax - uvs[i].Y;

        int turns = ((rotationDegrees / 90) % 4 + 4) % 4;
        if (turns > 0)
        {
            Vector2[] originalUvs = (Vector2[])uvs.Clone();
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = originalUvs[(i + turns) % 4];
        }

        surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[1]); surface.AddVertex(vertices[1]);
        surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[3]); surface.AddVertex(vertices[3]);
    }

    public static Texture2D FindItemTexture(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return null;
        string bambooPath = $"{ItemTextureRoot}/stick/{itemId}.png";
        if ((itemId == "bamboo" || itemId == "bamboo_stick" || itemId == "big_bamboo") &&
            ResourceLoader.Exists(bambooPath))
            return ResourceLoader.Load<Texture2D>(bambooPath);

        string found = FindItemTextureRecursive(ItemTextureRoot, itemId);
        if (!string.IsNullOrEmpty(found))
            return ResourceLoader.Load<Texture2D>(found);

        string celestial = $"res://Assets/Textures/Celestial/{itemId}.png";
        return ResourceLoader.Exists(celestial) ? ResourceLoader.Load<Texture2D>(celestial) : null;
    }

    private static string FindItemTextureRecursive(string folder, string itemId)
    {
        DirAccess dir = DirAccess.Open(folder);
        if (dir == null)
            return "";

        foreach (string file in dir.GetFiles())
        {
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileNameWithoutExtension(file), itemId, StringComparison.OrdinalIgnoreCase))
                continue;
            string path = $"{folder}/{file}";
            if (ResourceLoader.Exists(path))
                return path;
        }

        foreach (string child in dir.GetDirectories())
        {
            string result = FindItemTextureRecursive($"{folder}/{child}", itemId);
            if (!string.IsNullOrEmpty(result))
                return result;
        }
        return "";
    }

    public static Texture2D CropTextureCenter(Texture2D source, int widthPixels, int heightPixels)
    {
        if (source == null)
            return null;
        Image image = source.GetImage();
        if (image == null || image.IsEmpty())
            return null;
        image.Convert(Image.Format.Rgba8);
        int width = Mathf.Min(widthPixels, image.GetWidth());
        int height = Mathf.Min(heightPixels, image.GetHeight());
        int x = Mathf.Max(0, (image.GetWidth() - width) / 2);
        int y = Mathf.Max(0, (image.GetHeight() - height) / 2);
        return ImageTexture.CreateFromImage(image.GetRegion(new Rect2I(x, y, width, height)));
    }
}
