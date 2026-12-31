using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Serilog;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Common.Unix.Compatibility.GameFixes.Implementations;

public class CutsceneMovieOpeningFix : GameFix
{
    public CutsceneMovieOpeningFix(DirectoryInfo gameDirectory, DirectoryInfo configDirectory, DirectoryInfo winePrefixDirectory, DirectoryInfo tempDirectory)
        : base(gameDirectory, configDirectory, winePrefixDirectory, tempDirectory) { }

    public override string LoadingTitle => "正在检查 FFXIV.cfg...";

    public override void Apply()
    {
        var path = Path.Combine(ConfigDir.FullName, "FFXIV.cfg");
        if (!File.Exists(path)) return;
        if (new FileInfo(path).LinkTarget != null) throw new IOException("拒绝修改链接的 FFXIV.cfg。");
        var original = File.ReadAllBytes(path);
        // Preserve BOM, line endings and non-ASCII bytes by editing only the ASCII digit.
        var match = Regex.Match(Encoding.Latin1.GetString(original), @"(?m)^[ \t]*CutsceneMovieOpening[ \t]+(0)[ \t]*\r?$");
        if (!match.Success) return;
        using var lease = GameWrites.Acquire(GameDir);
        var backup = path + ".before-soil";
        if (new FileInfo(backup).LinkTarget != null) throw new IOException("FFXIV.cfg 备份不能是符号链接。");
        if (!File.Exists(backup)) File.Copy(path, backup, false);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var updated = (byte[])original.Clone();
            updated[match.Groups[1].Index] = (byte)'1';
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(updated);
                stream.Flush(true);
            }
            GameWrites.RequireClosed();
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
                throw new IOException("FFXIV.cfg 已变化，取消修改。");
            File.Move(temp, path, true);
            Log.Debug("FFXIV.cfg updated");
        }
        finally { File.Delete(temp); }
    }
}
