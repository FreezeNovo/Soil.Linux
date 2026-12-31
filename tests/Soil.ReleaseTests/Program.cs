using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Support;
using XIVLauncher.Common.Util;
using XIVLauncher.Core;
using XIVLauncher.Core.Accounts;
using XIVLauncher.Core.Accounts.Cred.CredProviders;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

void Reject<T>(Action attempt, string name) where T : Exception
{
    try { attempt(); }
    catch (T) { Check(true, name); return; }
    throw new Exception(name);
}

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
var temp = Directory.CreateTempSubdirectory("soil-release-");
var root = temp.CreateSubdirectory("client");
var config = temp.CreateSubdirectory("data");
var cache = new DirectoryInfo(Path.Combine(temp.FullName, "cache"));
var game = root.CreateSubdirectory("game");
var login = root.CreateSubdirectory("sdo/sdologin");
var entry = Path.Combine(login.FullName, "sdologinentry64.dll");
var backup = Path.Combine(login.FullName, "sdologinentry64.sdo.dll");
const string bundled = "src/XIVLauncher.Core/Resources/binaries/sdologinentry64.dll";
try
{
    Reject<IOException>(() => GameWrites.EnsureLoginEntry(root, bundled), "missing original");
    File.WriteAllText(entry, "original");
    Reject<InvalidDataException>(() => GameWrites.EnsureLoginEntry(root, entry), "reject altered payload");
    using (GameWrites.BeginPatch(root, cache, [Repository.Ffxiv, Repository.Ex1]))
        Reject<IOException>(() => GameWrites.EnsureLoginEntry(root, bundled), "exclusive lease");
    GameWrites.EnsureLoginEntry(root, bundled);
    Check(File.ReadAllText(backup) == "original" && File.ReadAllBytes(entry).SequenceEqual(File.ReadAllBytes(bundled)), "backup + install");
    var timestamp = File.GetLastWriteTimeUtc(entry);
    GameWrites.EnsureLoginEntry(root, bundled);
    Check(timestamp == File.GetLastWriteTimeUtc(entry), "no unnecessary replacement");
    File.WriteAllText(entry, "updated");
    var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)));
    var second = Path.Combine(login.FullName, $"sdologinentry64.sdo.{hash}.dll");
    File.WriteAllText(second, "conflict");
    Reject<IOException>(() => GameWrites.EnsureLoginEntry(root, bundled), "backup conflict");
    Check(File.ReadAllText(entry) == "updated", "original retained");
    File.Delete(second);
    GameWrites.EnsureLoginEntry(root, bundled);
    var firstHash = Convert.ToHexString(SHA256.HashData("original"u8));
    var first = Path.Combine(login.FullName, $"sdologinentry64.sdo.{firstHash}.dll");
    Check(File.ReadAllText(first) == "original" && File.ReadAllText(second) == "updated" &&
        File.ReadAllText(backup) == "updated", "both snapshots retained and current original active");
    File.Delete(entry);
    File.CreateSymbolicLink(entry, backup);
    Reject<IOException>(() => GameWrites.EnsureLoginEntry(root, bundled), "linked client file");
    Directory.CreateSymbolicLink(Path.Combine(cache.FullName, "redirect"), login.FullName);
    Reject<IOException>(() => GameWrites.CachePath(cache, "redirect/file"), "linked cache directory");
    Reject<InvalidDataException>(() => GameWrites.CachePath(cache, "../escape"), "cache traversal");
    Check(GameWrites.PatchPath(game.FullName, "/sqpack/ffxiv/data") == Path.Combine(game.FullName, "sqpack/ffxiv/data"), "ZiPatch game-relative path");
    Reject<InvalidDataException>(() => new XIVLauncher.Common.Patching.ZiPatch.Util.SqexFile("/../outside/file")
        .CreateDirectoryTree(game.FullName), "ZiPatch directory escape");
    Directory.CreateSymbolicLink(Path.Combine(game.FullName, "redirect"), config.FullName);
    Reject<IOException>(() => GameWrites.PatchPath(game.FullName, "/redirect/data"), "ZiPatch redirected file");
    var cfg = Path.Combine(config.FullName, "FFXIV.cfg");
    File.WriteAllText(cfg, "CutsceneMovieOpening\t0\r\nOther 10");
    var fix = new XIVLauncher.Common.Unix.Compatibility.GameFixes.Implementations.CutsceneMovieOpeningFix(root, config, temp, temp);
    fix.Apply();
    fix.Apply();
    Check(File.ReadAllText(cfg) == "CutsceneMovieOpening\t1\r\nOther 10" &&
        File.ReadAllText(cfg + ".before-soil") == "CutsceneMovieOpening\t0\r\nOther 10", "config backup and repeat");
    var cred = Path.Combine(config.FullName, "cred.json");
    File.WriteAllText(cred, "{bad");
    Reject<InvalidDataException>(() => new XIVLauncher.Core.Accounts.Cred.CredData("fixture", cred), "invalid credentials");
    Check(File.ReadAllText(cred) == "{bad", "invalid credentials preserved");
    var ver = Repository.Ffxiv.GetVerFile(root).FullName;
    File.WriteAllText(ver, "version");
    if (Environment.UserName != "root")
    {
        File.SetUnixFileMode(ver, UnixFileMode.UserRead);
        Reject<UnauthorizedAccessException>(() => GameWrites.BeginPatch(root, cache, [Repository.Ffxiv]), "read-only marker");
        File.SetUnixFileMode(ver, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.SetUnixFileMode(game.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try { Reject<UnauthorizedAccessException>(() => GameWrites.BeginPatch(root, cache, [Repository.Ffxiv]), "read-only folder"); }
        finally { File.SetUnixFileMode(game.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }
    Check(File.ReadAllText(ver) == "version", "probe does not truncate");
    Check(GameHelpers.IsGameProcess("FFXIV_DX11.EXE") && GameHelpers.IsGameProcess("ffxivlauncher.e") &&
        !GameHelpers.IsGameProcess("ffxiv-helper"), "Wine process names");
    var sleeper = Path.Combine(temp.FullName, "ffxiv_dx11.exe");
    File.Copy("/usr/bin/sleep", sleeper);
    using (var fake = Process.Start(sleeper, "5"))
    {
        try { Reject<IOException>(() => GameWrites.BeginPatch(root, cache, [Repository.Ffxiv]), "busy client"); }
        finally { if (!fake.HasExited) fake.Kill(); fake.WaitForExit(); }
    }
    using (var db = new SQLite.SQLiteConnection(Path.Combine(config.FullName, "accounts.db")))
    {
        db.CreateTable<XivAccount>();
        Check(db.Table<XivAccount>().Count() == 0, "SQLite account table");
    }
    var provider = new NoCred(null);
    Check(await provider.Encrypt("sample") == null && await provider.Decrypt("sample") == null, "no plaintext fallback");
    var token = Path.Combine(config.FullName, "github-token");
    SoilGitHubApi.SaveToken(config, "local_fixture");
    File.SetUnixFileMode(token, UnixFileMode.UserRead | UnixFileMode.GroupRead);
    Reject<IOException>(() => SoilGitHubApi.LoadToken(config), "overly broad token permissions");
    File.Delete(token);
    File.CreateSymbolicLink(token, ver);
    Reject<IOException>(() => SoilGitHubApi.LoadToken(config), "linked token");
    var settings = DalamudSettings.GetConfigPath(config);
    SoilDistribution.ConfigureMainRepo(config);
    Check(!File.ReadAllText(settings).Contains("IsMbCollect"), "inherit market default");
    File.WriteAllText(settings, "{\"IsMbCollect\":false}");
    SoilDistribution.ConfigureMainRepo(config);
    using (var json = JsonDocument.Parse(File.ReadAllText(settings)))
        Check(!json.RootElement.GetProperty("IsMbCollect").GetBoolean(), "preserve market opt-out");
    var log = Path.Combine(config.FullName, "release.log");
    LogInit.Setup(log, []);
    Log.Information("ordinary event");
    Log.Information("token={Token}", "LEAK_MARKER");
    Log.Error(new Exception("Authorization: Bearer LEAK_MARKER"), "request failed");
    Log.CloseAndFlush();
    var lines = File.ReadAllText(log);
    Check(lines.Contains("ordinary event") && !lines.Contains("LEAK_MARKER"), "filter log and exceptions");
    var image = LauncherImage.Decode(File.ReadAllBytes("src/XIVLauncher.Core/Resources/logo.png"));
    Check(image.Data.Length == image.Width * image.Height * 4, "RGBA image decode");
    Reject<InvalidDataException>(() => LauncherImage.Decode([1,2]), "invalid image");
    var archive = Path.Combine(temp.FullName, "sample.7z");
    await QuickLoginTests.Run(temp.CreateSubdirectory("quick-login"), Check);
    // A solid LZMA2:15 stream with 32 KiB of zeroes. A reduced process cap reproduces
    // the distribution failure without checking in a real third-party framework.
    File.WriteAllBytes(archive, Convert.FromBase64String("N3q8ryccAASfrWl8SgAAAAAAAABKAAAAAAAAABPlfCfgf/8AQl0AAG/9//+jt/9HPkgVcjlhUbiSKOajhgf57uQegtMvxTo8AUuxfsmKik0vow3Zf6bjjCMRU+BZGMV1iuJ390TvqgAAAAEEBgABCUoABwsBAAEhIQEGDMAAgAAICgGm/B8BAAAFARkKAAAAAAAAAAAAABEPAHMAYQBtAHAAbABlAAAAGQAVBgEAIICkgQAA"));
    var extract = typeof(SoilDistribution).GetMethod("ExtractFramework", BindingFlags.NonPublic | BindingFlags.Static);
    var previous = SharpCompress.Common.DictionarySizeLimits.Lzma2;
    try
    {
        SharpCompress.Common.DictionarySizeLimits.Lzma2 = 4096;
        extract.Invoke(null, [archive, config.FullName]);
        Check(File.ReadAllBytes(Path.Combine(config.FullName, "sample")).SequenceEqual(new byte[32768]),
            "framework extraction with larger LZMA2 history");
        Check(SharpCompress.Common.DictionarySizeLimits.Lzma2 == 4096, "restore normal dictionary limit");
        File.WriteAllText(archive, "invalid");
        Reject<TargetInvocationException>(() => extract.Invoke(null, [archive, config.FullName]), "reject corrupt framework");
        Check(SharpCompress.Common.DictionarySizeLimits.Lzma2 == 4096, "restore dictionary limit after failure");
    }
    finally { SharpCompress.Common.DictionarySizeLimits.Lzma2 = previous; }
}
finally { temp.Delete(true); }
