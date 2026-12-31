using Serilog;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Exceptions;
using XIVLauncher.Core.Accounts;
using XIVLauncher.Core.Accounts.Cred;
using XIVLauncher.Core.Accounts.Cred.CredProviders;

namespace XIVLauncher.Core.Components.MainPage;

internal static class QuickLogin
{
    // Startup and manual login must agree about the selected account and credential kind.
    private static string? StoredValue(LoginType mode, string username, XivAccount? account)
    {
        if (account is not { AccountType: XivAccountType.Sdo, AutoLogin: true } ||
            string.IsNullOrWhiteSpace(username) || account.UserName != username) return null;
        return mode switch
        {
            LoginType.SdoStatic => account.Password,
            LoginType.SdoQrCode or LoginType.SdoSlide => account.AutoLoginSessionKey,
            _ => null,
        };
    }

    internal static bool CanStart(LoginType mode, string username, XivAccount? account,
        string? currentId, bool enabled, ICredProvider provider) =>
        enabled && provider is not null and not NoCred &&
        (string.IsNullOrEmpty(currentId) || account?.Id == currentId) &&
        !string.IsNullOrWhiteSpace(StoredValue(mode, username, account));

    internal static async Task<(LoginType Type, string Secret)> Resolve(LoginType mode, string username,
        string typedPassword, XivAccount? account, bool enabled, bool forceQr, ICredProvider provider)
    {
        if (forceQr) return (LoginType.SdoQrCode, string.Empty);
        if (mode == LoginType.SdoStatic && !string.IsNullOrEmpty(typedPassword))
            return (mode, typedPassword);

        var stored = enabled && provider is not NoCred ? StoredValue(mode, username, account) : null;
        if (!string.IsNullOrWhiteSpace(stored))
        {
            try
            {
                var plain = await provider.Decrypt(stored).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(plain))
                    return (mode == LoginType.SdoStatic ? mode : LoginType.AutoLoginSession, plain);
            }
            catch (Exception ex)
            {
                Log.Warning("Saved login unavailable ({Type})", ex.GetType().Name);
            }
        }
        // QR and slide can proceed interactively. Password login needs new user input.
        return (mode, string.Empty);
    }

    internal static async Task<T> WithSessionFallback<T>(Func<Task<T>> useSession, Func<Task<T>> interactive)
    {
        try { return await useSession().ConfigureAwait(false); }
        catch (SdoLoginException ex) when (ex.RemoveAutoLoginSessionKey)
        {
            Log.Information("Saved session rejected, requesting interactive login");
            return await interactive().ConfigureAwait(false);
        }
    }

    // Only update an existing record after the replacement was encrypted successfully.
    internal static async Task<bool> Protect(XivAccount account, LoginType used, string secret,
        string? refreshedSession, ICredProvider provider)
    {
        if (!account.AutoLogin) return true;
        var password = used == LoginType.SdoStatic;
        var value = password ? secret : refreshedSession;
        if (provider is NoCred || string.IsNullOrEmpty(value)) return false;
        try
        {
            var encrypted = await provider.Encrypt(value).ConfigureAwait(false);
            if (string.IsNullOrEmpty(encrypted)) return false;
            if (password) account.Password = encrypted;
            else account.AutoLoginSessionKey = encrypted;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning("Could not protect login credentials ({Type})", ex.GetType().Name);
            return false;
        }
    }
}
