namespace XIVLauncher.Core.Accounts.Cred.CredProviders;

internal class NoCred : ICredProvider
{
    public string GetName() => "不保存登录凭据";
    public string GetDescription() => "";


    public NoCred(CredData cred)
    {
    }

    public async Task ClearCache()
    {
    }

    public async Task<string?> Decrypt(string? text)
    {
        return null;
    }

    public async Task<string?> Encrypt(string? text)
    {
        return null;
    }

    public async Task<bool> IsSupported()
    {
        return true;
    }

    public async Task Unregister()
    {

    }
}
