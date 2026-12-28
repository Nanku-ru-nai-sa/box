using Godot;

public static class StackIconResolver
{
    // Art beside the base icon may be named item2.png for exactly two,
    // or item3+.png for three and every larger stack.
    public static Texture2D Load(string basePath, int stackCount)
    {
        if (string.IsNullOrEmpty(basePath) || !ResourceLoader.Exists(basePath))
            return null;

        string selectedPath = basePath;
        if (stackCount > 1)
        {
            int extension = basePath.LastIndexOf('.');
            if (extension > 0)
            {
                string stem = basePath.Substring(0, extension);
                string suffix = basePath.Substring(extension);

                // Exact-count artwork has priority over every threshold image.
                string exactPath = stem + stackCount + suffix;
                if (ResourceLoader.Exists(exactPath))
                    selectedPath = exactPath;
                else
                {
                    // The highest threshold not greater than the stack wins.
                    for (int threshold = stackCount; threshold >= 2; threshold--)
                    {
                        string thresholdPath = stem + threshold + "+" + suffix;
                        if (!ResourceLoader.Exists(thresholdPath))
                            continue;

                        selectedPath = thresholdPath;
                        break;
                    }
                }
            }
        }

        return ResourceLoader.Load<Texture2D>(selectedPath);
    }

    public static string FindVariantPath(string basePath, int stackCount)
    {
        if (string.IsNullOrEmpty(basePath) || !ResourceLoader.Exists(basePath))
            return "";

        if (stackCount <= 1)
            return basePath;

        int extension = basePath.LastIndexOf('.');
        if (extension <= 0)
            return basePath;

        string stem = basePath.Substring(0, extension);
        string suffix = basePath.Substring(extension);
        string exactPath = stem + stackCount + suffix;
        if (ResourceLoader.Exists(exactPath))
            return exactPath;

        for (int threshold = stackCount; threshold >= 2; threshold--)
        {
            string thresholdPath = stem + threshold + "+" + suffix;
            if (ResourceLoader.Exists(thresholdPath))
                return thresholdPath;
        }

        return basePath;
    }
}
