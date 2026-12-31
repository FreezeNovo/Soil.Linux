using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace XIVLauncher.Common.Util;

public static class GameHelpers
{
    /// <summary>
    ///     Returns <see langword="true"/> if the current system region is set to North America.
    /// </summary>
    public static bool IsRegionNorthAmerica()
    {
        return RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "MX" or "CA";
    }

    public static bool IsValidGamePath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        return Directory.Exists(Path.Combine(path, "game")) && Directory.Exists(Path.Combine(path, "sdo"));
    }

    public static bool CanMightNotBeInternationalClient(string path) 
    {
        if (Directory.Exists(Path.Combine(path, "sdo")))
            return true;

        if (File.Exists(Path.Combine(path, "boot", "FFXIV_Boot.exe")))
            return true;

        return false;
    }

    public static bool LetChoosePath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return true;

        var di = new DirectoryInfo(path);

        if (di.Name == "game")
            return false;

        if (di.Name == "boot")
            return false;

        if (di.Name == "sqpack")
            return false;

        return true;
    }

    public static FileInfo GetOfficialLauncherPath(DirectoryInfo gamePath) => new(File.Exists(Path.Combine(gamePath.FullName, "boot", "ffxivboot.exe")) ? Path.Combine(gamePath.FullName, "boot", "ffxivboot.exe") : Path.Combine(gamePath.FullName, "ffxivboot.exe"));

    public static void StartOfficialLauncher(DirectoryInfo gamePath, bool isSteam, bool isFreeTrial)
    {
        var args = string.Empty;

        if (isSteam && isFreeTrial)
        {
            args = "-issteamfreetrial";
        }
        else if (isSteam)
        {
            args = "-issteam";
        }

        var startInfo = new ProcessStartInfo(GetOfficialLauncherPath(gamePath).FullName);
        startInfo.WorkingDirectory = gamePath.FullName;
        startInfo.UseShellExecute = true;

        //Start as admin if needed
        if (!EnvironmentSettings.IsNoRunas && Environment.OSVersion.Version.Major >= 6)
            startInfo.Verb = "runas";

        Process.Start(startInfo);
    }

    public static bool IsGameProcess(string name)
    {
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant() is "ffxiv" or "ffxiv_dx11" or "ffxivboot" or "ffxivlauncher"
            or "ffxivboot64" or "ffxivlauncher64" or "ffxivlauncher.e" or "ffxivupdater" or "ffxivupdater64";
    }

    public static bool CheckIsGameOpen()
    {
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                try { if (IsGameProcess(process.ProcessName)) return true; }
                catch (InvalidOperationException) { /* Process exited during enumeration. */ }
            }
            return false;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    public static string ToMangledSeBase64(byte[] input)
    {
        return Convert.ToBase64String(input)
                      .Replace('+', '-')
                      .Replace('/', '_')
                      .Replace('=', '*');
    }
}
