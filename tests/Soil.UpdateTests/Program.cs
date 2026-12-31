using Newtonsoft.Json.Linq;
using System.Security.Cryptography;
using XIVLauncher.Common.Dalamud;

if (args.Length == 1 && args[0] == "--patcher-stop")
{
    using var installer = new XIVLauncher.Common.Game.Patch.PatchInstaller(keepPatches: true);
    installer.StartIfNeeded(external: false);
    installer.WaitOnHello();
    Console.WriteLine("Patcher ready; disposing without queued installs.");
    return;
}

void Check(bool result, string message) { if (!result) throw new Exception(message); }
void Reject(Action action) { try { action(); } catch { return; } throw new Exception("Invalid feed accepted"); }
var release = new JObject
{
    ["tag_name"] = "26-11-13-01", ["prerelease"] = false, ["draft"] = false,
    ["assets"] = new JArray(new[] { "latest.7z", "hashes.json" }.Select(name => new JObject
    {
        ["name"] = name, ["digest"] = "sha256:" + new string('a', 64),
        ["browser_download_url"] = "https://github.com/Dalamud-DailyRoutines/Dalamud/releases/download/26-11-13-01/" + name
    }))
};
Check(SoilDistribution.ParseStableRelease(release.ToString()).Tag == "26-11-13-01", "Stable release rejected");
foreach (var key in new[] { "prerelease", "draft" })
{ var bad = (JObject)release.DeepClone(); bad[key] = true; Reject(() => SoilDistribution.ParseStableRelease(bad.ToString())); }
foreach (var tag in new[] { "../escape", "latest", "26-11-13-01/escape" })
{ var bad = (JObject)release.DeepClone(); bad["tag_name"] = tag; Reject(() => SoilDistribution.ParseStableRelease(bad.ToString())); }
foreach (var (key, value) in new[] { ("digest", "sha256:invalid"), ("browser_download_url", "https://example.com/latest.7z") })
{ var bad = (JObject)release.DeepClone(); bad["assets"]![0]![key] = value; Reject(() => SoilDistribution.ParseStableRelease(bad.ToString())); }
var root = Path.Combine(Path.GetTempPath(), "soil-update-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var item = new JObject { ["FileName"] = "UIRes/loc/test.json", ["Hash"] = new string('D', 64) };
    var assets = new JObject { ["Version"] = 7, ["Assets"] = new JArray(item) };
    Check(SoilDistribution.ParseAssetManifest(assets, root).Count == 1, "Valid R2 manifest rejected");
    item["Hash"] = new string('A', 40);
    Reject(() => SoilDistribution.ParseAssetManifest(assets, root));
    item["Hash"] = new string('A', 64);
    item["FileName"] = "UIRes/../escape";
    Reject(() => SoilDistribution.ParseAssetManifest(assets, root));
    item["FileName"] = "UIRes/icon.png";
    ((JArray)assets["Assets"]!).Add(item.DeepClone());
    Reject(() => SoilDistribution.ParseAssetManifest(assets, root));
    assets["Assets"] = new JArray();
    Reject(() => SoilDistribution.ParseAssetManifest(assets, root));

    var config = new DirectoryInfo(Path.Combine(root, "config")); config.Create();
    Check(SoilGitHubApi.LoadToken(config) == "", "Absent GitHub token should allow anonymous access");
    const string syntheticToken = "github_pat_SYNTHETIC_ONLY";
    SoilGitHubApi.SaveToken(config, "  " + syntheticToken + "  ");
    Check(SoilGitHubApi.LoadToken(new DirectoryInfo(config.FullName)) == syntheticToken, "GitHub token not persisted");
    if (!OperatingSystem.IsWindows())
        Check(File.GetUnixFileMode(Path.Combine(config.FullName, "github-token")) ==
              (UnixFileMode.UserRead | UnixFileMode.UserWrite), "GitHub token is not owner-only");
    foreach (var endpoint in new[] { "repos/Dalamud-DailyRoutines/Dalamud/releases/latest", "repos/Dalamud-DailyRoutines/DalamudAssets/commits/master" })
    {
        using var request = SoilGitHubApi.CreateRequest(new Uri("https://api.github.com/" + endpoint), SoilGitHubApi.LoadToken(config));
        Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == syntheticToken, "API request missing authentication");
    }
    foreach (var url in new[] { "https://raw.githubusercontent.com/a", "https://builds.dotnet.microsoft.com/a", "https://api.github.com.evil.invalid/a", "http://api.github.com/a", "https://api.github.com:8443/a", "https://user@api.github.com/a" })
        Reject(() => SoilGitHubApi.CreateRequest(new Uri(url), syntheticToken));
    Reject(() => SoilGitHubApi.SaveToken(config, "secret\r\nInjected: value"));
    Check(SoilGitHubApi.LoadToken(config) == syntheticToken, "Invalid input overwrote stored token");
    SoilGitHubApi.SaveToken(config, "replacement_SYNTHETIC");
    Check(SoilGitHubApi.LoadToken(config) == "replacement_SYNTHETIC", "Token replacement failed");
    var otherConfig = new DirectoryInfo(Path.Combine(root, "other-config"));
    Check(SoilGitHubApi.LoadToken(otherConfig) == "", "Token leaked across config roots");
    SoilGitHubApi.SaveToken(config, " ");
    Check(!File.Exists(Path.Combine(config.FullName, "github-token")), "Clearing token did not remove stored secret");
    using (var request = SoilGitHubApi.CreateRequest(new Uri("https://api.github.com/rate_limit"), SoilGitHubApi.LoadToken(config)))
        Check(request.Headers.Authorization == null, "Cleared token still sent");
    var settingsFile = Path.Combine(config.FullName, "dalamudConfig.json");
    File.WriteAllText(settingsFile, "{\"AutoUpdateBehavior\":1,\"OtherPreference\":42}");
    SoilDistribution.ConfigureAutomaticPluginUpdates(config);
    var settings = JObject.Parse(File.ReadAllText(settingsFile));
    Check((int?)settings["AutoUpdateBehavior"] == 3 && (int?)settings["OtherPreference"] == 42, "Plugin update migration failed");
    settings["AutoUpdateBehavior"] = 1; File.WriteAllText(settingsFile, settings.ToString());
    SoilDistribution.ConfigureAutomaticPluginUpdates(config);
    Check((int?)JObject.Parse(File.ReadAllText(settingsFile))["AutoUpdateBehavior"] == 1, "Repeated migration overwrites user preference");
    var hashes = new JObject();
    foreach (var name in new[] { "Dalamud.dll", "Dalamud.Injector.exe" })
    { File.WriteAllText(Path.Combine(root, name), name); hashes[name] = Convert.ToHexString(MD5.HashData(File.ReadAllBytes(Path.Combine(root, name)))); }
    var record = new JObject { ["Hashes"] = hashes, ["SupportedGameVer"] = null };
    var file = Path.Combine(root, "soil-release.json"); File.WriteAllText(file, record.ToString());
    Check(SoilDistribution.VerifyStableFramework(root), "Valid installed framework rejected");
    Check(SoilDistribution.SupportsGameVersion(root, "new-game"), "User-authorized undeclared compatibility blocked");
    record["SupportedGameVer"] = "known-game"; File.WriteAllText(file, record.ToString());
    Check(!SoilDistribution.SupportsGameVersion(root, "new-game"), "Known incompatible framework accepted");
    Check(SoilDistribution.SupportsGameVersion(root, "known-game"), "Known match rejected");
    File.AppendAllText(Path.Combine(root, "Dalamud.dll"), "corrupted");
    Check(!SoilDistribution.VerifyStableFramework(root), "Corrupted installation accepted");
    File.WriteAllText(file, "{}"); Check(!SoilDistribution.VerifyStableFramework(root), "Empty record accepted");
    File.WriteAllText(file, "broken json"); Check(!SoilDistribution.VerifyStableFramework(root), "Broken record accepted");
}
finally { Directory.Delete(root, true); }
var metadata = new JObject { ["releases"] = new JArray(new[] { "10.0.0", "10.0.2", "10.0.3-preview.1", "11.0.0" }.Select(v => new JObject
{ ["runtime"] = new JObject { ["version"] = v }, ["windowsdesktop"] = new JObject { ["version"] = v } })) };
Check((string?)SoilDistribution.SelectRuntimeRelease(metadata.ToString(), new Version(10,0,1))["runtime"]!["version"] == "10.0.2", "Wrong stable runtime selected");
Reject(() => SoilDistribution.SelectRuntimeRelease(metadata.ToString(), new Version(12,0,0)));
foreach (var (key, name) in new[] { ("runtime", "dotnet-runtime-win-x64.zip"), ("windowsdesktop", "windowsdesktop-runtime-win-x64.zip") })
{
    var files = new JArray();
    var feed = new JObject { [key] = new JObject { ["files"] = files } };
    files.Add(new JObject { ["rid"] = "win-x64", ["name"] = "dotnet-apphost-pack-win-x64.zip" });
    files.Add(new JObject { ["rid"] = "win-x64", ["name"] = Path.ChangeExtension(name, ".exe") });
    files.Add(new JObject { ["rid"] = "win-arm64", ["name"] = name });
    Reject(() => SoilDistribution.SelectRuntimeArchive(feed, key));
    var archive = new JObject { ["rid"] = "win-x64", ["name"] = name };
    files.Add(archive);
    Check(SoilDistribution.SelectRuntimeArchive(feed, key) == archive, "Wrong Windows runtime archive selected");
    files.Add(archive.DeepClone());
    Reject(() => SoilDistribution.SelectRuntimeArchive(feed, key));
}
Console.WriteLine("PASS: stable releases, integrity, compatibility, runtime selection, GitHub token persistence/permissions/clear/isolation and API-only authentication.");
