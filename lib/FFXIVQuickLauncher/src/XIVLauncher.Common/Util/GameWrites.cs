using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace XIVLauncher.Common.Util;

/// <summary>Protects cooperating Linux launchers. The game itself does not honor this lock.</summary>
public static class GameWrites
{
    private const string Entry = "sdologinentry64.dll";
    private const string BundledHash = "A7AE15660D00EB0B15E76902736721D2CC7450FED811DFBDE879A07336AE65CD";

    public static void RequireClosed()
    {
        if (GameHelpers.CheckIsGameOpen())
            throw new IOException("请关闭游戏和官方启动器后再修改客户端。");
    }

    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget != null)
            throw new IOException($"拒绝向符号链接写入：{path}");
    }

    public static FileStream Acquire(DirectoryInfo root)
    {
        if (!Directory.Exists(root.FullName)) throw new DirectoryNotFoundException(root.FullName);
        RequireClosed();
        var path = Path.Combine(root.FullName, ".soil-linux-write.lock");
        RejectLink(path);
        try
        {
            // Never unlink a lock file while another instance could be opening it.
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new IOException($"无法锁定客户端，请检查目录权限及其他启动器：{root.FullName}", ex);
        }
    }

    private static void Probe(string directory)
    {
        RejectLink(directory);
        var path = Path.Combine(directory, $".soil-probe-{Guid.NewGuid():N}");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    public static IDisposable BeginPatch(DirectoryInfo root, DirectoryInfo cache, IEnumerable<Repository> targets)
    {
        var lease = Acquire(root);
        try
        {
            RejectLink(cache.FullName);
            Directory.CreateDirectory(cache.FullName);
            Probe(cache.FullName);
            // FinishInstall copies every installed version marker to .bck, including unchanged repositories.
            var installed = Enum.GetValues<Repository>().Where(repo => repo.GetVerFile(root).Exists);
            foreach (var repo in targets.Concat(installed).Distinct())
            {
                var folder = root.FullName;
                var relative = Path.GetRelativePath(folder, repo.GetVerFile(root).DirectoryName!);
                foreach (var part in relative.Split(Path.DirectorySeparatorChar))
                {
                    var next = Path.Combine(folder, part);
                    RejectLink(next);
                    if (!Directory.Exists(next))
                    {
                        if (folder == root.FullName || File.Exists(next))
                            throw new DirectoryNotFoundException(next);
                        break; // First install of an expansion: check the existing parent.
                    }
                    folder = next;
                }
                Probe(folder);
                foreach (var backup in new[] { false, true })
                {
                    var path = repo.GetVerFile(root, backup).FullName;
                    RejectLink(path);
                    if (!File.Exists(path)) continue;
                    using var stream = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.Read);
                }
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    // ZiPatch uses one leading slash for paths relative to game/ or boot/.
    public static string PatchPath(string root, string name)
    {
        var relative = name.Replace('\\', '/').TrimEnd('/');
        if (relative.StartsWith('/')) relative = relative[1..];
        return CachePath(new DirectoryInfo(root), relative);
    }

    public static string CachePath(DirectoryInfo cache, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains('\\')) throw new InvalidDataException("补丁路径无效。");
        var path = cache.FullName;
        RejectLink(path);
        foreach (var part in relative.Split('/'))
        {
            if (part is "" or "." or "..") throw new InvalidDataException("补丁路径无效。");
            path = Path.Combine(path, part);
            RejectLink(path);
        }
        return path;
    }

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void InstallCopy(string source, string destination, string digest, bool replace)
    {
        var staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = File.Open(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
            if (Digest(staging) != digest) throw new IOException("登录组件复制校验失败。");
            RejectLink(destination);
            File.Move(staging, destination, replace);
        }
        finally { File.Delete(staging); }
    }

    public static void EnsureLoginEntry(DirectoryInfo root, string bundled)
    {
        RejectLink(bundled);
        if (Digest(bundled) != BundledHash) throw new InvalidDataException("登录组件与发行清单不匹配。");
        var parent = Path.Combine(root.FullName, "sdo");
        var directory = Path.Combine(parent, "sdologin");
        var entry = Path.Combine(directory, Entry);
        var backup = Path.Combine(directory, "sdologinentry64.sdo.dll");
        RejectLink(parent);
        RejectLink(directory);
        RejectLink(entry);
        RejectLink(backup);
        // The upstream proxy actually loads the fixed .sdo.dll name at runtime.
        var original = File.Exists(entry) ? Digest(entry) : null;
        var previous = File.Exists(backup) ? Digest(backup) : null;
        if (previous == BundledHash || (previous == null && (original == null || original == BundledHash)))
            throw new IOException("缺少可用的盛趣登录原件，请先从原客户端恢复。");
        if (original == BundledHash) return;

        using var lease = Acquire(root);
        Probe(directory);
        void Snapshot(string source, string digest)
        {
            var target = Path.Combine(directory, $"sdologinentry64.sdo.{digest}.dll");
            RejectLink(target);
            if (!File.Exists(target)) InstallCopy(source, target, digest, false);
            if (Digest(target) != digest) throw new IOException("已有备份与文件名中的校验值不符。");
        }
        void CheckUnchanged(string path, string expected)
        {
            RejectLink(path);
            if ((File.Exists(path) ? Digest(path) : null) != expected)
                throw new IOException("登录组件或备份已变化，取消替换。");
        }
        CheckUnchanged(entry, original);
        CheckUnchanged(backup, previous);
        if (original != null && previous != original)
        {
            if (previous != null)
            {
                Snapshot(backup, previous);
                Snapshot(entry, original);
            }
            RequireClosed();
            CheckUnchanged(backup, previous);
            InstallCopy(entry, backup, original, previous != null);
        }
        RequireClosed();
        CheckUnchanged(backup, original ?? previous);
        CheckUnchanged(entry, original);
        InstallCopy(bundled, entry, BundledHash, original != null);
    }
}
