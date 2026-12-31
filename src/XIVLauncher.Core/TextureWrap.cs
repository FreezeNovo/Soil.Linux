using System.Numerics;

using Veldrid;


namespace XIVLauncher.Core;

public class TextureWrap : IDisposable
{
    public IntPtr ImGuiHandle { get; }

    private readonly Texture deviceTexture;

    public uint Width => this.deviceTexture.Width;

    public uint Height => this.deviceTexture.Height;

    public Vector2 Size => new(this.Width, this.Height);

    protected TextureWrap(byte[] data)
    {
        var image = LauncherImage.Decode(data);
        var device = Program.GraphicsDevice;
        this.deviceTexture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
            (uint)image.Width, (uint)image.Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
        device.UpdateTexture(this.deviceTexture, image.Data, 0, 0, 0, (uint)image.Width, (uint)image.Height, 1, 0, 0);

        this.ImGuiHandle = Program.ImGuiBindings.GetOrCreateImGuiBinding(Program.GraphicsDevice.ResourceFactory, this.deviceTexture);
    }

    public static TextureWrap Load(byte[] data) => new(data);

    public void Dispose()
    {
        this.deviceTexture.Dispose();
    }
}
