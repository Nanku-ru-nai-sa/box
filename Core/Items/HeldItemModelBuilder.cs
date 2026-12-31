using Godot;
using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Shared held/world item geometry. A displayed item uses the exact same
/// pixel-extruded mesh builder as the model attached to the player's hand.
/// </summary>
public static class HeldItemModelBuilder
{
    private const string ItemTextureRoot = "res://Assets/Textures/Items";
    private static readonly Dictionary<string, Mesh> SpriteMeshes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Mesh> CubeMeshes = new(StringComparer.Ordinal);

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
