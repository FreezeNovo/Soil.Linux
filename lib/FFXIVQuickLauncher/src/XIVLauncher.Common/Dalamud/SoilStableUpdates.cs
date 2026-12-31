using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Serilog;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Dalamud;

public static partial class SoilDistribution
{
    private const string ReleaseApi = "https://api.github.com/repos/Dalamud-DailyRoutines/Dalamud/releases/latest";
    private const string InstallRecord = "soil-release.json";
    private static readonly HttpClient FeedClient = CreateFeedClient();

    private static HttpClient CreateFeedClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SoilLinux/1.0");
        return client;
    }

    public sealed record StableRelease(string Tag, string ArchiveUrl, string ArchiveSha256,
        string ManifestUrl, string ManifestSha256);

    public static StableRelease ParseStableRelease(string json)
    {
        var release = JObject.Parse(json);
        if ((bool?)release["draft"] != false || (bool?)release["prerelease"] != false)
            throw new InvalidDataException("The framework release is not a public stable release.");
        var tag = (string)release["tag_name"];
        if (tag == null || !Regex.IsMatch(tag, @"^\d{2}-\d{2}-\d{2}-\d{2}$"))
            throw new InvalidDataException("Invalid Soil release tag.");
        (string Url, string Hash) Asset(string name)
        {
            var entry = ((JArray)release["assets"]).Single(e => (string)e["name"] == name);
            var expectedUrl = $"https://github.com/Dalamud-DailyRoutines/Dalamud/releases/download/{tag}/{name}";
            var digest = (string)entry["digest"];
            if ((string)entry["browser_download_url"] != expectedUrl || digest == null ||
                !Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$"))
                throw new InvalidDataException("Release asset URL or SHA256 is missing/invalid.");
            return (expectedUrl, digest[7..]);
        }
        var archive = Asset("latest.7z");
        var manifest = Asset("hashes.json");
        return new StableRelease(tag, archive.Url, archive.Hash, manifest.Url, manifest.Hash);
    }

    public static bool VerifyStableFramework(string folder)
    {
        try
        {
            var info = JObject.Parse(File.ReadAllText(Path.Combine(folder, InstallRecord)));
            var hashes = info["Hashes"]?.ToObject<Dictionary<string, string>>();
            return hashes != null && VerifyFiles(folder, hashes, "MD5") && hashes.ContainsKey("Dalamud.dll") &&
                   hashes.ContainsKey("Dalamud.Injector.exe");
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or ArgumentException)
        { return false; }
    }

    // An absent declaration is explicitly allowed by the user's stable-channel policy.
    // A known mismatch remains a reason to launch without injection.
    public static bool SupportsGameVersion(string folder, string gameVersion)
    {
        var info = JObject.Parse(File.ReadAllText(Path.Combine(folder, InstallRecord)));
        var supported = (string)info["SupportedGameVer"];
        return string.IsNullOrWhiteSpace(supported) || supported == gameVersion;
    }

    public static async Task<(FileInfo Runner, DirectoryInfo Assets)> EnsureLatest(DalamudUpdater updater,
        DirectoryInfo addon, DirectoryInfo runtime, DirectoryInfo assets, DirectoryInfo config)
    {
        ConfigureMainRepo(config);
        ConfigureAutomaticPluginUpdates(config);
        var release = ParseStableRelease(await SoilGitHubApi.GetStringAsync(ReleaseApi, config).ConfigureAwait(false));
        Log.Information("[SOIL UPDATE] Stable framework {Tag}", release.Tag);
        var cache = Path.Combine(addon.FullName, "soil-downloads");
        // Include the archive fingerprint so a replaced release asset cannot reuse stale files.
        var framework = Path.Combine(addon.FullName, "Hooks", "soil-" + release.Tag + "-" + release.ArchiveSha256[..12]);
        Directory.CreateDirectory(Path.GetDirectoryName(framework));
        if (!VerifyStableFramework(framework))
        {
            updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Dalamud);
            var manifestFile = await CachedDownload(updater, cache, "hashes-" + release.ManifestSha256 + ".json",
                release.ManifestUrl, "SHA256", release.ManifestSha256).ConfigureAwait(false);
            var hashes = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(manifestFile));
            if (hashes == null || !hashes.ContainsKey("Dalamud.dll") || !hashes.ContainsKey("Dalamud.Injector.exe") ||
                hashes.ContainsKey(InstallRecord) || hashes.Any(h => !Regex.IsMatch(h.Value ?? "", "^[a-fA-F0-9]{32}$")))
                throw new InvalidDataException("Invalid framework file manifest.");
            foreach (var name in hashes.Keys) SafePath(framework, name);
            var archive = await CachedDownload(updater, cache, "soil-" + release.ArchiveSha256 + ".7z",
                release.ArchiveUrl, "SHA256", release.ArchiveSha256).ConfigureAwait(false);
            var staged = framework + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staged);
                ExtractFramework(archive, staged);
                if (!VerifyFiles(staged, hashes, "MD5")) throw new InvalidDataException("Framework file verification failed.");
                string supported = null;
                var versionInfo = Path.Combine(staged, "version.json");
                if (File.Exists(versionInfo)) supported = (string)JObject.Parse(File.ReadAllText(versionInfo))["SupportedGameVer"];
                File.WriteAllText(Path.Combine(staged, InstallRecord), JsonConvert.SerializeObject(new
                { release.Tag, release.ArchiveSha256, SupportedGameVer = supported, Hashes = hashes }));
                Activate(staged, framework);
            }
            finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
        }
        await EnsureRequiredRuntime(updater, cache, framework, runtime).ConfigureAwait(false);
        var assetFolder = await EnsureCurrentAssets(updater, cache, assets).ConfigureAwait(false);
        return (new FileInfo(Path.Combine(framework, "Dalamud.Injector.exe")), assetFolder);
    }

    public static void ConfigureAutomaticPluginUpdates(DirectoryInfo config)
    {
        Directory.CreateDirectory(config.FullName);
        var marker = Path.Combine(config.FullName, "soil-plugin-auto-update-v1");
        if (File.Exists(marker)) return;
        var path = DalamudSettings.GetConfigPath(config);
        var settings = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
        if (File.Exists(path)) File.Copy(path, path + ".before-auto-update-" + Guid.NewGuid().ToString("N"));
        settings["AutoUpdatePlugins"] = true;
        settings["AutoUpdateBehavior"] = 3; // UpdateAll: includes the user's enabled third-party repositories.
        var temp = path + ".update-tmp";
        File.WriteAllText(temp, settings.ToString());
        File.Move(temp, path, true);
        File.WriteAllText(marker, "Enabled once; subsequent in-game preferences are preserved.\n");
    }

    private static async Task EnsureRequiredRuntime(DalamudUpdater updater, string cache, string framework, DirectoryInfo runtime)
    {
        var options = JObject.Parse(File.ReadAllText(Path.Combine(framework, "Dalamud.runtimeconfig.json")))["runtimeOptions"];
        var required = ((JArray)options["frameworks"]).Select(f => Version.Parse((string)f["version"])).Max();
        // Retain the already verified runtime when it satisfies this framework's target.
        if (required.Major == 10 && required.Minor == 0 && required <= Version.Parse(RuntimeVersion) &&
            VerifyRuntime(runtime.FullName, Path.Combine(runtime.FullName, "soil-runtime-" + RuntimeVersion + ".json"))) return;
        updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Runtime);
        var json = await FeedClient.GetStringAsync($"https://builds.dotnet.microsoft.com/dotnet/release-metadata/{required.Major}.{required.Minor}/releases.json").ConfigureAwait(false);
        var selected = SelectRuntimeRelease(json, required);
        var version = (string)selected["runtime"]["version"];
        var manifest = Path.Combine(runtime.FullName, "soil-runtime-" + version + ".json");
        if (File.Exists(manifest) && VerifyFiles(runtime.FullName,
                JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(manifest)), "SHA256") &&
            File.Exists(Path.Combine(runtime.FullName, "host", "fxr", version, "hostfxr.dll")) &&
            File.Exists(Path.Combine(runtime.FullName, "shared", "Microsoft.WindowsDesktop.App", version, "PresentationFramework.dll"))) return;
        var staged = runtime.FullName + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staged);
            foreach (var component in new[] { "runtime", "windowsdesktop" })
            {
                var file = SelectRuntimeArchive(selected, component);
                var url = new Uri((string)file["url"]);
                var digest = (string)file["hash"];
                if (url.Scheme != "https" || url.Host is not ("builds.dotnet.microsoft.com" or "download.visualstudio.microsoft.com") ||
                    !Regex.IsMatch(digest ?? "", "^[a-fA-F0-9]{128}$")) throw new InvalidDataException("Invalid Microsoft runtime source/hash.");
                var archive = await CachedDownload(updater, cache, component + "-" + version + ".zip", url.AbsoluteUri, "SHA512", digest).ConfigureAwait(false);
                ExtractZip(archive, staged);
            }
            if (!File.Exists(Path.Combine(staged, "host", "fxr", version, "hostfxr.dll")) ||
                !File.Exists(Path.Combine(staged, "shared", "Microsoft.NETCore.App", version, "coreclr.dll")) ||
                !File.Exists(Path.Combine(staged, "shared", "Microsoft.WindowsDesktop.App", version, "PresentationFramework.dll")))
                throw new InvalidDataException("Runtime files are missing.");
            var hashes = Directory.GetFiles(staged, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(staged, f), f => Hash(f, "SHA256"));
            File.WriteAllText(Path.Combine(staged, Path.GetFileName(manifest)), JsonConvert.SerializeObject(hashes));
            File.WriteAllText(Path.Combine(staged, "version"), version);
            Activate(staged, runtime.FullName);
        }
        finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
    }

    public static JToken SelectRuntimeArchive(JToken release, string component)
    {
        // The runtime feed also lists the win-x64 apphost pack as a ZIP.
        var name = component switch
        {
            "runtime" => "dotnet-runtime-win-x64.zip",
            "windowsdesktop" => "windowsdesktop-runtime-win-x64.zip",
            _ => throw new ArgumentOutOfRangeException(nameof(component))
        };
        if (release[component]?["files"] is not JArray files)
            throw new InvalidDataException($"Missing runtime file list for {component}.");
        var matches = files.Where(f => (string)f["rid"] == "win-x64" && (string)f["name"] == name).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : throw new InvalidDataException($"Expected exactly one {name}.");
    }

    public static JToken SelectRuntimeRelease(string json, Version required) =>
        ((JArray)JObject.Parse(json)["releases"]).Where(r =>
            Version.TryParse((string)r["runtime"]?["version"], out var v) && v.Major == required.Major && v.Minor == required.Minor && v >= required &&
            (string)r["windowsdesktop"]?["version"] == (string)r["runtime"]?["version"])
        .OrderByDescending(r => Version.Parse((string)r["runtime"]["version"])).FirstOrDefault()
        ?? throw new InvalidDataException("No matching stable Windows runtime release.");

    public static Dictionary<string, string> ParseAssetManifest(JObject manifest, string root)
    {
        if (manifest["Version"]?.Type != JTokenType.Integer || (int)manifest["Version"] < 1 ||
            manifest["Assets"] is not JArray entries || entries.Count == 0)
            throw new InvalidDataException("Invalid asset manifest.");
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var name = (string)entry["FileName"];
            var hash = (string)entry["Hash"];
            if (name == null || !name.StartsWith("UIRes/", StringComparison.Ordinal) || name.Contains('\\') ||
                !Regex.IsMatch(hash ?? "", @"\A[A-F0-9]{64}\z") || !hashes.TryAdd(name, hash))
                throw new InvalidDataException("Invalid or duplicate asset entry.");
            SafePath(root, name);
        }
        return hashes;
    }

    private static async Task<DirectoryInfo> EnsureCurrentAssets(DalamudUpdater updater, string cache, DirectoryInfo assets)
    {
        updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Assets);
        const string baseUrl = "https://dalamud-dis.atmoomen.top/assets/";
        var manifest = JObject.Parse(await FeedClient.GetStringAsync(baseUrl + "manifest.json").ConfigureAwait(false));
        var hashes = ParseAssetManifest(manifest, assets.FullName);
        var destination = Path.Combine(assets.FullName, "soil-r2-" + (int)manifest["Version"]);
        if (VerifyFiles(destination, hashes, "SHA256")) return new DirectoryInfo(destination);
        var staged = destination + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staged);
            foreach (var pair in hashes)
            {
                var target = SafePath(staged, pair.Key);
                var file = await CachedDownload(updater, cache, "asset-" + pair.Value,
                    baseUrl + "blobs/" + pair.Value, "SHA256", pair.Value).ConfigureAwait(false);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            if (!VerifyFiles(staged, hashes, "SHA256")) throw new InvalidDataException("Asset verification failed.");
            Activate(staged, destination);
        }
        finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
        return new DirectoryInfo(destination);
    }
}
