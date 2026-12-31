using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Dalamud;

/// <summary>Optional authentication for the public GitHub update API only.</summary>
public static class SoilGitHubApi
{
    private const string TokenFile = "github-token";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    public static string NormalizeToken(string token)
    {
        var value = (token ?? string.Empty).Trim();
        foreach (var ch in value)
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_')
                throw new ArgumentException("GitHub token 格式无效，请仅粘贴 token 本身。");
        return value;
    }

    public static string LoadToken(DirectoryInfo config)
    {
        var path = Path.Combine(config.FullName, TokenFile);
        if (new FileInfo(path).LinkTarget != null)
            throw new IOException("GitHub token 文件不能是符号链接。");
        if (!File.Exists(path)) return string.Empty;
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) != 0)
            throw new IOException("GitHub token 文件权限过宽，请重新保存或设置为 0600。");
        return NormalizeToken(File.ReadAllText(path));
    }

    public static void SaveToken(DirectoryInfo config, string token)
    {
        var value = NormalizeToken(token);
        var path = Path.Combine(config.FullName, TokenFile);
        if (value.Length == 0)
        {
            File.Delete(path);
            return;
        }

        Directory.CreateDirectory(config.FullName);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(value);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static HttpRequestMessage CreateRequest(Uri uri, string token)
    {
        if (uri.Scheme != "https" || uri.Host != "api.github.com" || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("GitHub authentication is restricted to https://api.github.com.");
        var value = NormalizeToken(token);
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("SoilLinux/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (value.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);
        return request;
    }

    public static async Task<string> GetStringAsync(string url, DirectoryInfo config)
    {
        using var request = CreateRequest(new Uri(url), LoadToken(config));
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        // No redirects: credentials must never reach download hosts or third-party proxies.
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new HttpRequestException("GitHub token 无效或已过期，请在设置 → Dalamud 中修改或清除。", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }
}
