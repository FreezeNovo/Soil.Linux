using StbImageSharp;

namespace XIVLauncher.Core;

internal static class LauncherImage
{
    internal static ImageResult Decode(byte[] data)
    {
        if (data.Length is < 8 or > 16777216)
            throw new InvalidDataException("Invalid launcher image size");
        using var stream = new MemoryStream(data, writable: false);
        var info = ImageInfo.FromStream(stream);
        if (info is not { Width: > 0 and <= 8192, Height: > 0 and <= 8192 }
            || (long)info.Value.Width * info.Value.Height > 16777216)
            throw new InvalidDataException("Unsupported image dimensions");
        return ImageResult.FromMemory(data, ColorComponents.RedGreenBlueAlpha);
    }
}
