
namespace XIVLauncher.Core;


/// <summary>
///     Local defaults for legacy international launcher fields.
/// </summary>
public readonly struct LauncherClientConfig
{
    private const string FRONTIER_FALLBACK = "https://launcher.finalfantasyxiv.com/v710/index.html?rc_lang={0}&time={1}";

    public string frontierUrl { get; init; }
    public string? cutOffBootver { get; init; }
    public uint flags { get; init; }

    public static LauncherClientConfig GetLocal() => new() { frontierUrl = FRONTIER_FALLBACK };
}
