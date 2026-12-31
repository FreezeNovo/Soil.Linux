using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Game.Patch.Acquisition;
using System.Diagnostics;

try
{
    if (args.Length != 3 || args[0] is not ("framework" or "game" or "check"))
        throw new ArgumentException("Usage: Soil.Update <framework|game|check> <game-directory> <config-directory>");
    var game = new DirectoryInfo(Path.GetFullPath(args[1]));
    var config = new DirectoryInfo(Path.GetFullPath(args[2]));
    if (!File.Exists(Path.Combine(game.FullName, "game", "ffxivgame.ver")))
        throw new DirectoryNotFoundException("No existing game version marker.");
    if (XIVLauncher.Common.Util.GameHelpers.CheckIsGameOpen() || Process.GetProcesses().Any(p =>
                                        p.ProcessName.StartsWith("XIVLauncher", StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("Close the game and launcher before maintenance.");
    if (args[0] == "framework")
    {
        var addon = new DirectoryInfo(Path.Combine(config.FullName,"dalamud"));
        var runtime = new DirectoryInfo(Path.Combine(config.FullName,"runtime"));
        var assets = new DirectoryInfo(Path.Combine(config.FullName,"dalamudAssets"));
        var updater = new DalamudUpdater(addon,runtime,assets,config,null,null);
        var installed = await SoilDistribution.EnsureLatest(updater,addon,runtime,assets,config);
        if (!SoilDistribution.VerifyStableFramework(installed.Runner.DirectoryName!)) throw new Exception("Framework verification failed");
        Console.WriteLine("PASS: latest stable framework and dependencies verified: " + installed.Runner.Directory!.Name);
        return;
    }
    var areas = await SdoArea.Get();
    var launcher = new Launcher(steam: null, uniqueIdCache: null!, settings: null!, frontierUrl: "");
    var result = await launcher.CheckGameUpdate(areas[0], game, false);
    Console.WriteLine($"Game {Repository.Ffxiv.GetVer(game)}: {result.State}; patches={result.PendingPatches?.Length ?? 0}; bytes={result.PendingPatches?.Sum(p=>p.Length) ?? 0}");
    if (args[0] == "check" || result.State == Launcher.LoginState.Ok) return;
    if (result.State != Launcher.LoginState.NeedsPatchGame) throw new Exception("Unsupported update state: " + result.State);
    using var installer = new PatchInstaller(keepPatches:true);
    var manager = new PatchManager(AcquisitionMethod.NetDownloader, 0, Repository.Ffxiv,
        result.PendingPatches, game, new DirectoryInfo(Path.Combine(config.FullName,"patch")), installer, launcher, "");
    manager.OnFail += (_, _) => Console.Error.WriteLine("ERROR: game patch download or verification failed.");
    await manager.PatchAsync(new FileInfo(Path.Combine(config.FullName,"logs","maintenance-patch.log")), false);
    if (manager.Downloads.Any(d => d.State != PatchState.Finished)) throw new Exception("Not all patches installed.");
    var after = await launcher.CheckGameUpdate(areas[0], game, false);
    if (after.State != Launcher.LoginState.Ok || after.PendingPatches?.Length > 0) throw new Exception("Server still reports pending patches.");
    Console.WriteLine($"PASS: game updated to {Repository.Ffxiv.GetVer(game)}; server reports no pending patches.");
}
catch (Exception ex)
{
    Console.Error.WriteLine("ERROR: " + ex.Message);
    Environment.ExitCode = 1;
}
