using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Common.Http;
using XIVLauncher.Common.Util;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
var root = Path.Combine(Path.GetTempPath(), "soil-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var upgradeTarget = JsonDocument.Parse(File.ReadAllText("tests/fixtures/upgrade-target.json")).RootElement;
    Check(upgradeTarget.GetProperty("FrameworkTag").GetString() == SoilDistribution.Tag &&
          upgradeTarget.GetProperty("SourceCommit").GetString() == SoilDistribution.SourceCommit &&
          upgradeTarget.GetProperty("ArchiveSha256").GetString()!.Equals(SoilDistribution.ArchiveHash, StringComparison.OrdinalIgnoreCase),
          "Packaged upgrade target does not match compiled framework pin");
    foreach (var sensitive in new[]
    {
        "DEV.TestSID=synthetic-session", "XL.SndaId=synthetic-account",
        "{\"SessionId\":\"synthetic-session\"}",
        "launch game.exe DEV.TestSID=synthetic-session other=value",
        "https://example.invalid/?ticket=synthetic-ticket"
    })
        Check(SensitiveGameOutput.Redact(sensitive) == "[authentication parameters omitted]", "Native authentication output was not redacted");
    foreach (var diagnostic in new[] { "err: DxvkInstance::createInstance: Failed to create Vulkan 1.1 instance", "{\"pid\":42}", "SessionId@synthetic-address" })
        Check(SensitiveGameOutput.Redact(diagnostic) == diagnostic, "Safe diagnostic/PID output was modified");

    var file = Path.Combine(root, "sample");
    File.WriteAllText(file, "known-content");
    var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    var hashes = new Dictionary<string,string> { ["sample"] = hash };
    Check(SoilDistribution.VerifyFiles(root, hashes, "SHA256"), "Valid file rejected");
    File.AppendAllText(file, "corrupt");
    Check(!SoilDistribution.VerifyFiles(root, hashes, "SHA256"), "Corruption accepted");
    foreach (var path in new[] { "../escape", "C:\\escape", "/absolute", "a/../../escape", "a\\..\\escape" })
    {
        try { SoilDistribution.SafePath(root, path); throw new Exception("Unsafe path accepted"); }
        catch (InvalidDataException) { }
    }
    var target = Path.Combine(root, "installed");
    Directory.CreateDirectory(target);
    File.WriteAllText(Path.Combine(target, "old"), "usable");
    try { SoilDistribution.Activate(Path.Combine(root, "missing-stage"), target); throw new Exception("Missing stage accepted"); }
    catch (DirectoryNotFoundException) { }
    Check(File.ReadAllText(Path.Combine(target, "old")) == "usable", "Activation failure lost previous install");
    var stage = Path.Combine(root, "staged");
    Directory.CreateDirectory(stage);
    File.WriteAllText(Path.Combine(stage, "new"), "verified");
    SoilDistribution.Activate(stage, target);
    Check(File.Exists(Path.Combine(target, "new")), "Activation failed");
    Check(Directory.GetDirectories(root, "installed.previous-*").Length == 1, "Previous install was not retained");
    var config = new DirectoryInfo(Path.Combine(root, "config"));
    config.Create();
    File.WriteAllText(Path.Combine(config.FullName,"dalamudConfig.json"), "{\"OtherSetting\":42,\"MainRepoUrl\":\"old\"}");
    SoilDistribution.ConfigureMainRepo(config);
    var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(config.FullName,"dalamudConfig.json"))).RootElement;
    Check(settings.GetProperty("OtherSetting").GetInt32() == 42, "Unrelated setting lost");
    Check(settings.GetProperty("MainRepoUrl").GetString() == SoilDistribution.MainRepoUrl, "Main repo not configured");
    Check(!settings.GetProperty("AddPresetThirdRepos").GetBoolean(), "Private preset repos still automatic");
    Check(!SoilDistribution.IsGameVersionApproved(config,"candidate"), "Unknown compatibility accepted");
    File.WriteAllText(Path.Combine(config.FullName,"soil-compatibility.json"), JsonSerializer.Serialize(new { FrameworkTag = SoilDistribution.Tag, GameVersion = "candidate", CandidateTestApproved = true }));
    Check(SoilDistribution.IsGameVersionApproved(config,"candidate"), "Exact candidate approval rejected");
    Check(!SoilDistribution.IsGameVersionApproved(config,"changed"), "Changed game version accepted");
    File.WriteAllText(Path.Combine(config.FullName,"soil-compatibility.json"), JsonSerializer.Serialize(new { FrameworkTag = "26-10-08-02", GameVersion = "candidate", CandidateTestApproved = true }));
    Check(!SoilDistribution.IsGameVersionApproved(config,"candidate"), "Old framework approval accepted after upgrade");

    if (args.Length == 1 && args[0] == "--stable-distribution")
    {
        var addon = Directory.CreateDirectory(Path.Combine(root, "stable"));
        var runtime = Directory.CreateDirectory(Path.Combine(root, "runtime"));
        var assets = Directory.CreateDirectory(Path.Combine(root, "assets"));
        var updater = new DalamudUpdater(addon, runtime, assets, config, null, null);
        var cache = Path.Combine(addon.FullName, "soil-downloads");
        var firstWriteTimes = new Dictionary<string, DateTime>();
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var result = await SoilDistribution.EnsureLatest(updater, addon, runtime, assets, config);
            Check(result.Runner.Exists && SoilDistribution.VerifyStableFramework(result.Runner.DirectoryName!), "Stable install failed");
            var version = File.ReadAllText(Path.Combine(runtime.FullName, "version"));
            var writeTimes = Directory.GetFiles(cache).ToDictionary(path => path, File.GetLastWriteTimeUtc);
            if (attempt == 1) firstWriteTimes = writeTimes;
            else Check(firstWriteTimes.Count > 0 && firstWriteTimes.Count == writeTimes.Count &&
                       firstWriteTimes.All(pair => writeTimes.TryGetValue(pair.Key, out var time) && time == pair.Value),
                       "Second install changed the download cache");
            if (attempt == 2 && Environment.GetEnvironmentVariable("SOIL_RESULT_FILE") is { } output)
            {
                var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(result.Runner.DirectoryName!, "soil-release.json"))).RootElement;
                string Digest(string name) => Convert.ToHexString(SHA512.HashData(File.ReadAllBytes(Path.Combine(cache, $"{name}-{version}.zip")))).ToLowerInvariant();
                var files = result.Assets.GetFiles("*", SearchOption.AllDirectories).ToDictionary(
                    f => Path.GetRelativePath(result.Assets.FullName, f.FullName),
                    f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f.FullName))));
                File.WriteAllText(output, JsonSerializer.Serialize(new {
                    tag = record.GetProperty("Tag"), archive = record.GetProperty("ArchiveSha256"),
                    manifest = Path.GetFileNameWithoutExtension(Directory.GetFiles(cache, "hashes-*.json").Single())["hashes-".Length..],
                    runtime = new { version, runtime = Digest("runtime"), windowsdesktop = Digest("windowsdesktop") },
                    assets = result.Assets.Name, files
                }));
            }
            Console.WriteLine($"PASS: stable install {attempt}, runtime {version}, {result.Assets.GetFiles("*", SearchOption.AllDirectories).Length} assets");
        }
        return;
    }

    if (args.Length is 2 or 3 && args[0] == "--extract-framework")
    {
        var extracted = Path.Combine(root, "extracted");
        Directory.CreateDirectory(extracted);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var extract = typeof(SoilDistribution).GetMethod("ExtractFramework", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var originalLimit = SharpCompress.Common.DictionarySizeLimits.Lzma2;
        extract.Invoke(null, new object[] { args[1], extracted });
        Check(SharpCompress.Common.DictionarySizeLimits.Lzma2 == originalLimit, "LZMA2 limit leaked to unrelated archives");
        if (args.Length == 3)
        {
            var stableHashes = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[2]))!;
            Check(SoilDistribution.VerifyFiles(extracted, stableHashes, "MD5"), "Stable framework file verification failed");
            Console.WriteLine($"PASS: extracted {Directory.GetFiles(extracted, "*", SearchOption.AllDirectories).Length} files, verified {stableHashes.Count} manifest entries in {watch.Elapsed.TotalSeconds:F1}s");
            return;
        }
        Check(SoilDistribution.VerifyFramework(extracted), "Sequential extraction failed pinned manifest check");
        Console.WriteLine($"PASS: native output redaction, offline sequential 7z extraction and pinned-file verification ({watch.Elapsed.TotalSeconds:F1}s), hashes/corruption/path/rollback/config/version gate");
        return;
    }

    var selected = "";
    var traveler = new DcTraveler("") { SetSdoAreaFunc = value => selected = value };
    var port = ApiHelpers.GetAvailablePort();
    var listener = new DcTravelListener(traveler, port, false);
    var server = listener.StartAsync();
    try
    {
        await listener.WaitUntilListeningAsync();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        async Task<JsonElement> Rpc(string body)
        {
            using var response = await client.PostAsync($"http://127.0.0.1:{port}/dctravel/", new StringContent(body, Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        var result = await Rpc("{\"Method\":\"SetSdoArea\",\"Params\":[\"smoke-test\"]}");
        Check(result.GetProperty("Error").ValueKind == JsonValueKind.Null && selected == "smoke-test", "Plugin RPC contract failed");
        foreach (var bad in new[] { "null", "{", "{\"Method\":\"Logout\",\"Params\":[]}", "{\"Method\":\"SetSdoArea\",\"Params\":[]}" })
            Check((await Rpc(bad)).GetProperty("Error").ValueKind == JsonValueKind.String, "Invalid RPC accepted");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/dctravel/");
        request.Headers.Add("Origin", "https://example.invalid");
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var denied = await client.SendAsync(request);
        Check(denied.StatusCode == HttpStatusCode.Forbidden, "Browser Origin was accepted");
        var methods = typeof(DcTraveler).GetMethods().Where(m => Attribute.IsDefined(m, typeof(HttpRpcAttribute))).Select(m => m.Name).ToHashSet();
        foreach (var required in new[] { "SetSdoArea", "MigrationConfirmOrder", "TravelOrder", "TravelBack", "RefreshGameSessionId" })
            Check(methods.Contains(required), "Missing RPC: " + required);
    }
    finally { listener.Stop(); listener.Stop(); await server.WaitAsync(TimeSpan.FromSeconds(5)); }
    using var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
    socket.Start(); socket.Stop();
    Console.WriteLine("PASS: hash/corruption, unsafe paths, rollback, config, exact version gate, RPC contract/errors/Origin/idempotent stop/socket release");
    if (args.Length == 2 && args[0] == "--framework")
    {
        Check(SoilDistribution.VerifyFramework(args[1]), "Fixed Soil package files do not match pinned manifest");
        Console.WriteLine("PASS: fixed Soil package manifest");
    }
    if (args.Length == 2 && (args[0] == "--check-game-update" || args[0] == "--download-patch-smoke"))
    {
        // No account, authentication, downloads or patch application. Use an isolated copy:
        // upstream version-sanity checks may repair .ver/.bck markers.
        var game = new DirectoryInfo(Path.GetFullPath(args[1]));
        var areas = await SdoArea.Get();
        var launcher = new Launcher(steam: null, uniqueIdCache: null!, settings: null!, frontierUrl: "");
        var result = await launcher.CheckGameUpdate(areas[0], game, false);
        Console.WriteLine($"PATCH CHECK: local={Repository.Ffxiv.GetVer(game)} state={result.State} count={result.PendingPatches?.Length ?? 0} bytes={result.PendingPatches?.Sum(p => p.Length) ?? 0}");
        foreach (var patch in result.PendingPatches ?? [])
            Console.WriteLine($"PATCH: version={patch.VersionId} bytes={patch.Length} host={new Uri(patch.Url).Host}");
        if (args[0] == "--download-patch-smoke")
        {
            var smallest = result.PendingPatches!.OrderBy(p => p.Length).First();
            Check(smallest.Length <= 2_000_000, "Download smoke requires a patch smaller than 2 MB");
            var store = new DirectoryInfo(Path.Combine(root, "patch-download"));
            store.Create();
            Directory.CreateDirectory(Path.Combine(store.FullName, "temp"));
            var manager = new PatchManager(AcquisitionMethod.NetDownloader, 0, Repository.Ffxiv, [smallest], game, store, null!, launcher, "");
            await manager.InitializeAcquisition(new FileInfo(Path.Combine(store.FullName, "unused-aria.log")));
            var type = typeof(PatchAcquisition).Assembly.GetType("XIVLauncher.Common.Game.Patch.Acquisition.NetDownloaderPatchAcquisition")!;
            var acquisition = (PatchAcquisition)Activator.CreateInstance(type, store, 0L)!;
            var complete = new TaskCompletionSource<AcquisitionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            acquisition.Complete += (_, result) => complete.TrySetResult(result);
            var output = new FileInfo(Path.Combine(store.FullName, "sample.patch"));
            try
            {
                await acquisition.StartDownloadAsync(smallest.Url, output).WaitAsync(TimeSpan.FromSeconds(45));
                Check(await complete.Task.WaitAsync(TimeSpan.FromSeconds(5)) == AcquisitionResult.Success, "Native .NET patch download failed");
                var verify = typeof(PatchManager).GetMethod("CheckPatchValidity", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
                Check(verify.Invoke(null, [smallest, output])!.ToString() == "Pass", "Downloaded patch rejected by production hash verifier");
                Console.WriteLine($"PASS: NetDownloader initialization + real official patch download ({smallest.Length} bytes) + production patch hash verification; no patch applied");
            }
            finally { await acquisition.CancelAsync(); }
        }
    }
    if (args.Length == 2 && args[0] == "--prepare-distribution")
    {
        var data = Path.GetFullPath(args[1]);
        var addon = new DirectoryInfo(Path.Combine(data, "dalamud"));
        var runtime = new DirectoryInfo(Path.Combine(data, "runtime"));
        var assets = new DirectoryInfo(Path.Combine(data, "dalamudAssets"));
        var rootConfig = new DirectoryInfo(data);
        var updater = new DalamudUpdater(addon, runtime, assets, rootConfig, null, null);
        await SoilDistribution.Ensure(updater, addon, runtime, assets, rootConfig);
        await SoilDistribution.Ensure(updater, addon, runtime, assets, rootConfig);
        Console.WriteLine("PASS: prepared pinned framework/runtime/assets and repeated cached ensure (no Wine or game launch)");
    }
    if (args.Length == 1 && args[0] == "--distribution")
    {
        // Contains only synthetic config; never uses an existing game or Wine prefix.
        var data = Path.GetFullPath("artifacts/distribution-smoke");
        Directory.CreateDirectory(data);
        var updater = new DalamudUpdater(new DirectoryInfo(data + "/addon"), new DirectoryInfo(data + "/runtime"), new DirectoryInfo(data + "/assets"), new DirectoryInfo(data + "/config"), null, null);
        await SoilDistribution.Ensure(updater, new DirectoryInfo(data + "/addon"), updater.Runtime, new DirectoryInfo(data + "/assets"), new DirectoryInfo(data + "/config"));
        await SoilDistribution.Ensure(updater, new DirectoryInfo(data + "/addon"), updater.Runtime, new DirectoryInfo(data + "/assets"), new DirectoryInfo(data + "/config"));
        Console.WriteLine("PASS: real public downloads, extraction, framework/runtime/assets hashes, repeat cached ensure");
    }
}
finally { Directory.Delete(root, true); }
