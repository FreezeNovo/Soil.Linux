// Soil Linux adaptation, 2026-10-09. Retains upstream GPL-3.0 licensing.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using XIVLauncher.Common.Util;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Dalamud;

/// <summary>Explicit candidate distribution. Never follows latest or falls back to a private mirror.</summary>
public static partial class SoilDistribution
{
    public const string Tag = "26-10-21-01";
    public const string SourceCommit = "e7efef21c1db9fa975b5fd97a4e3b77246bbec0a";
    public const string RuntimeVersion = "10.0.1";
    public const string AssetCommit = "265ddf5e1bf0dcde4968d559afca60e681d152de";
    public const string MainRepoUrl = "https://raw.githubusercontent.com/Dalamud-DailyRoutines/PluginDistD17/main/pluginmaster.json";
    public const string ArchiveHash = "C90ACD1D0B6D89D8CFE2F9F91E773514AD0066A9289466C9D43D947C694172B3";
    private const string RuntimeHash = "C50326F45028C960D72F9B5FA7A54380AA30C043C073ACBE9A4AD38D2E9B96409AAB5A3844CE05B0175DFF620AFF1C2C056D659810BD4B7D925BF27DA2A3E80A";
    private const string DesktopHash = "CA2321D684E19054A0FC4FE990E20677ECB06E90737AA8E5F8C14783FAE0207575D30B8094EAD8AD7505C3A639D88E7A7D9A86E9F3F40E2EB02DAF71D7FD7EB2";

    private static string Resource(string name)
    {
        using var stream = typeof(SoilDistribution).Assembly.GetManifestResourceStream("Soil." + name)
            ?? throw new InvalidDataException("Missing pinned Soil manifest.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static string SafePath(string root, string relative)
    {
        relative = relative.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains(':') || Path.IsPathRooted(relative) ||
            relative.Split('/').Any(p => p is ".." or "." or ""))
            throw new InvalidDataException("Unsafe distribution path.");
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var result = Path.GetFullPath(Path.Combine(root, relative));
        if (!result.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException("Distribution path escapes installation.");
        return result;
    }

    private static string Hash(string file, string algorithm)
    {
        using var stream = File.OpenRead(file);
        using HashAlgorithm hasher = algorithm switch
        {
            "SHA512" => SHA512.Create(), "SHA256" => SHA256.Create(), "SHA1" => SHA1.Create(), "MD5" => MD5.Create(),
            _ => throw new ArgumentException("Unknown hash algorithm.")
        };
        return Convert.ToHexString(hasher.ComputeHash(stream));
    }

    public static bool VerifyFiles(string root, IDictionary<string, string> hashes, string algorithm)
    {
        if (hashes == null || hashes.Count == 0) return false;
        try
        {
            foreach (var pair in hashes)
            {
                var file = SafePath(root, pair.Key);
                if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
                    !Hash(file, algorithm).Equals(pair.Value, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool VerifyFramework(string root) => VerifyFiles(root,
        JsonConvert.DeserializeObject<Dictionary<string, string>>(Resource("hashes.json")), "MD5") &&
        File.Exists(Path.Combine(root, "Dalamud.Injector.exe")) && File.Exists(Path.Combine(root, "Dalamud.dll"));

    private static bool VerifyRuntime(string root, string manifest)
    {
        try
        {
            return File.Exists(manifest) && VerifyFiles(root,
                JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(manifest)), "SHA256") &&
                File.Exists(Path.Combine(root, "host", "fxr", RuntimeVersion, "hostfxr.dll")) &&
                File.Exists(Path.Combine(root, "shared", "Microsoft.NETCore.App", RuntimeVersion, "coreclr.dll")) &&
                File.Exists(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App", RuntimeVersion, "PresentationFramework.dll"));
        }
        catch (JsonException) { return false; }
        catch (IOException) { return false; }
    }

    private static async Task<string> CachedDownload(DalamudUpdater updater, string cache, string name,
        string url, string algorithm, string expectedHash)
    {
        Directory.CreateDirectory(cache);
        var target = SafePath(cache, name);
        if (File.Exists(target) && Hash(target, algorithm).Equals(expectedHash, StringComparison.OrdinalIgnoreCase)) return target;
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            await updater.DownloadFile(url, temp, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
            if (!Hash(temp, algorithm).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Downloaded package failed " + algorithm + " verification: " + name);
            File.Move(temp, target, true);
            return target;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Validate into a sibling folder. Roll back the rename if activation fails, and keep the prior version.
    public static void Activate(string staged, string destination)
    {
        var backup = destination + ".previous-" + Guid.NewGuid().ToString("N");
        var hadPrevious = Directory.Exists(destination);
        if (hadPrevious) Directory.Move(destination, backup);
        try { Directory.Move(staged, destination); }
        catch
        {
            if (hadPrevious) Directory.Move(backup, destination);
            throw;
        }
    }

    private static void ExtractZip(string archive, string root)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            var path = SafePath(root, entry.FullName.TrimEnd('/'));
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            entry.ExtractToFile(path, true);
        }
    }

    private static void ExtractFramework(string archive, string root)
    {
        // Both production callers verify SHA-256 before extraction. The stable distribution
        // uses solid LZMA2:28, which can require more history than the 64 MiB default.
        lock (PlatformHelpers.SevenZipLock)
        {
            var previous = DictionarySizeLimits.Lzma2;
            try
            {
                DictionarySizeLimits.Lzma2 = 256L * 1024 * 1024;
                ExtractVerifiedFramework(archive, root);
            }
            finally { DictionarySizeLimits.Lzma2 = previous; }
        }
    }

    private static void ExtractVerifiedFramework(string archive, string root)
    {
        using var content = ArchiveFactory.OpenArchive(archive);
        // Solid 7z archives must be consumed sequentially; opening every entry separately
        // repeatedly decompresses the solid block and makes installation very slow.
        using var reader = content.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            if (reader.Entry.IsDirectory) continue;
            var path = SafePath(root, reader.Entry.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var output = File.Create(path);
            reader.WriteEntryTo(output);
        }
    }

    public static async Task<(FileInfo Runner, DirectoryInfo Assets)> Ensure(DalamudUpdater updater,
        DirectoryInfo addon, DirectoryInfo runtime, DirectoryInfo assets, DirectoryInfo config)
    {
        var cache = Path.Combine(addon.FullName, "soil-downloads");
        var framework = Path.Combine(addon.FullName, "Hooks", "soil-" + Tag);
        Directory.CreateDirectory(Path.GetDirectoryName(framework));
        if (!VerifyFramework(framework))
        {
            updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Dalamud);
            var archive = await CachedDownload(updater, cache, "soil-" + Tag + ".7z",
                "https://github.com/Dalamud-DailyRoutines/Dalamud/releases/download/" + Tag + "/latest.7z", "SHA256", ArchiveHash);
            var staged = framework + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staged);
                ExtractFramework(archive, staged);
                if (!VerifyFramework(staged)) throw new InvalidDataException("Soil framework manifest verification failed.");
                File.WriteAllText(Path.Combine(staged, "version.json"), JsonConvert.SerializeObject(new
                { AssemblyVersion = "soil-" + Tag, RuntimeVersion, SourceCommit, SupportedGameVer = (string)null }));
                Activate(staged, framework);
            }
            finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
        }

        // The Windows runtime is separate from the Linux launcher SDK. Verify signed-source archives
        // against Microsoft's fixed SHA512, then record SHA256 for every installed runtime file.
        updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Runtime);
        var runtimeManifest = Path.Combine(runtime.FullName, "soil-runtime-" + RuntimeVersion + ".json");
        var runtimeOk = VerifyRuntime(runtime.FullName, runtimeManifest);
        if (!runtimeOk)
        {
            var core = await CachedDownload(updater, cache, "dotnet-runtime-" + RuntimeVersion + "-win-x64.zip",
                "https://builds.dotnet.microsoft.com/dotnet/Runtime/" + RuntimeVersion + "/dotnet-runtime-" + RuntimeVersion + "-win-x64.zip", "SHA512", RuntimeHash);
            var desktop = await CachedDownload(updater, cache, "windowsdesktop-runtime-" + RuntimeVersion + "-win-x64.zip",
                "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/" + RuntimeVersion + "/windowsdesktop-runtime-" + RuntimeVersion + "-win-x64.zip", "SHA512", DesktopHash);
            var staged = runtime.FullName + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staged);
                ExtractZip(core, staged);
                ExtractZip(desktop, staged);
                var hashes = Directory.GetFiles(staged, "*", SearchOption.AllDirectories)
                    .ToDictionary(p => Path.GetRelativePath(staged, p), p => Hash(p, "SHA256"));
                if (!VerifyFiles(staged, hashes, "SHA256") || !File.Exists(Path.Combine(staged, "host", "fxr", RuntimeVersion, "hostfxr.dll")) ||
                    !File.Exists(Path.Combine(staged, "shared", "Microsoft.WindowsDesktop.App", RuntimeVersion, "PresentationFramework.dll")))
                    throw new InvalidDataException("Windows runtime installation verification failed.");
                File.WriteAllText(Path.Combine(staged, Path.GetFileName(runtimeManifest)), JsonConvert.SerializeObject(hashes));
                File.WriteAllText(Path.Combine(staged, "version"), RuntimeVersion);
                Activate(staged, runtime.FullName);
            }
            finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
        }

        updater.SetOverlayProgress(IDalamudLoadingOverlay.DalamudUpdateStep.Assets);
        var manifest = JObject.Parse(Resource("assetCN.json"));
        var entries = (JArray)manifest["Assets"];
        var assetHashes = entries.ToDictionary(e => (string)e["FileName"], e => (string)e["Hash"]);
        var assetPath = Path.Combine(assets.FullName, "soil-6-" + AssetCommit[..12]);
        Directory.CreateDirectory(assets.FullName);
        if (!VerifyFiles(assetPath, assetHashes, "SHA1"))
        {
            var staged = assetPath + ".staging-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staged);
                foreach (var entry in entries)
                {
                    var relative = (string)entry["FileName"];
                    var file = await CachedDownload(updater, cache, "asset-" + (string)entry["Hash"],
                        "https://raw.githubusercontent.com/Dalamud-DailyRoutines/DalamudAssets/" + AssetCommit + "/" + relative,
                        "SHA1", (string)entry["Hash"]);
                    var target = SafePath(staged, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target);
                }
                if (!VerifyFiles(staged, assetHashes, "SHA1")) throw new InvalidDataException("Soil asset verification failed.");
                Activate(staged, assetPath);
            }
            finally { if (Directory.Exists(staged)) Directory.Delete(staged, true); }
        }
        ConfigureMainRepo(config);
        return (new FileInfo(Path.Combine(framework, "Dalamud.Injector.exe")), new DirectoryInfo(assetPath));
    }

    public static void ConfigureMainRepo(DirectoryInfo config)
    {
        Directory.CreateDirectory(config.FullName);
        var path = DalamudSettings.GetConfigPath(config);
        // Invalid JSON is a visible error. Preserve all other settings and retain a backup.
        var settings = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
        if ((string)settings["MainRepoUrl"] == MainRepoUrl && (bool?)settings["AddPresetThirdRepos"] == false) return;
        if (File.Exists(path)) File.Copy(path, path + ".before-soil-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"), false);
        settings["MainRepoUrl"] = MainRepoUrl;
        settings["AddPresetThirdRepos"] = false;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new StreamWriter(File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                writer.Write(settings.ToString());
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static bool IsGameVersionApproved(DirectoryInfo config, string gameVersion)
    {
        // No trustworthy SupportedGameVer is supplied in this release. A candidate test requires
        // a local record for this exact framework/game pair; framework/plugin API checks remain active.
        var path = Path.Combine(config.FullName, "soil-compatibility.json");
        if (!File.Exists(path)) return false;
        var approval = JObject.Parse(File.ReadAllText(path));
        return (string)approval["FrameworkTag"] == Tag && (string)approval["GameVersion"] == gameVersion &&
            (bool?)approval["CandidateTestApproved"] == true && !string.IsNullOrWhiteSpace(gameVersion);
    }
}
