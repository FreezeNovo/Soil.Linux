using Serilog;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XIVLauncher.Core.Accounts.Cred;

public enum CredType
{
    NoEncryption,
    CredentialManager,
}

public class CredData
{
    public string PackageName { get; set; }
    public string Account { get; set; }
    public string PasswordProtectedKey { get; set; }
    public string LoginSalt { get; set; }

    [JsonConstructor]
    public CredData(string packageName, string account, string passwordProtectedKey, string loginSalt)
    {
        PackageName = packageName;
        Account = account;
        PasswordProtectedKey = passwordProtectedKey;
        LoginSalt = loginSalt;
    }

    public CredData(string packageName, string filename)
    {
        try
        {
            if (new FileInfo(filename).LinkTarget != null)
                throw new IOException("凭据文件不能是符号链接。");
            if (File.Exists(filename))
            {
                var options = new JsonSerializerOptions
                {
                    IncludeFields = true,
                    PropertyNameCaseInsensitive = true
                };

                var data = JsonSerializer.Deserialize<CredData>(File.ReadAllText(filename), options);
                if (data?.PackageName != packageName || string.IsNullOrEmpty(data.Account) || string.IsNullOrEmpty(data.LoginSalt))
                    throw new InvalidDataException("凭据配置不匹配。");
                PackageName = packageName;
                Account = data.Account;
                PasswordProtectedKey = data.PasswordProtectedKey;
                LoginSalt = data.LoginSalt;
                Log.Information($"[Cred] Loaded keys from {filename}");
                return;
            }
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("无法读取凭据配置，已保留原文件。", ex);
        }

        this.PackageName = packageName;
        this.PasswordProtectedKey = EncryptionHelper.GetRandomBase64String(128);
        this.Account = EncryptionHelper.GetRandomHexString(8);
        this.LoginSalt = EncryptionHelper.GenerateSalt();
        Log.Information($"[Cred] Make new keys");
        using var stream = File.Open(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, this);
        Log.Information($"[Cred] Save keys from {filename}");
    }
}
