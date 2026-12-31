using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Exceptions;
using XIVLauncher.Core.Accounts;
using XIVLauncher.Core.Accounts.Cred;
using XIVLauncher.Core.Accounts.Cred.CredProviders;
using XIVLauncher.Core.Components.MainPage;
using LauncherProgram = XIVLauncher.Core.Program;

internal static class QuickLoginTests
{
    // Exercise the shipping encryption code with an ephemeral key, never the desktop keyring.
    private sealed class MemoryProvider : ICredProvider
    {
        private readonly EncryptionHelper helper = new(EncryptionHelper.GetRandomBytes(32), EncryptionHelper.GenerateSaltBytes());
        public int Reads { get; private set; }
        public bool Locked { get; set; }
        public string GetName() => "fixture";
        public string GetDescription() => "fixture";
        public Task<bool> IsSupported() => Task.FromResult(true);
        public Task<string> Encrypt(string value) => Task.FromResult(Locked ? null : helper.EncryptString(value));
        public Task<string> Decrypt(string value)
        {
            Reads++;
            if (Locked) throw new InvalidOperationException("Locked");
            return Task.FromResult(helper.DecryptString(value));
        }
        public Task ClearCache() => Task.CompletedTask;
        public Task Unregister() => Task.CompletedTask;
    }

    internal static async Task Run(DirectoryInfo folder, Action<bool, string> check)
    {
        var storage = new Storage("fixture", folder.FullName);
        LauncherProgram.LoadConfig(storage);
        var areas = new[] { new SdoArea { AreaName = "Test", Areaid = "1" } };
        LoginFrame Frame() => new(null, Task.FromResult(areas));
        var frame = Frame();
        check(!frame.IsAutoLogin, "new profile defaults off");
        frame.IsAutoLogin = true;
        LauncherProgram.LoadConfig(storage);
        frame = Frame();
        check(frame.IsAutoLogin, "preference survives reload without an account");
        var provider = new MemoryProvider();
        var noCred = new NoCred(null);
        var account = new XivAccount { LoginAccount = "fixture", AccountType = XivAccountType.Sdo,
            AreaName = "Test", AutoLogin = true };
        account.GenerateId();
        var id = account.Id;
        const LoginType qr = LoginType.SdoQrCode, slide = LoginType.SdoSlide, password = LoginType.SdoStatic;
        bool Eligible(LoginType mode) => QuickLogin.CanStart(mode, account.UserName, account, id, frame.IsAutoLogin, provider);
        check(!Eligible(qr), "missing session does not schedule automatic login");
        check(await QuickLogin.Protect(account, qr, "", "session-a", provider) &&
            account.AutoLoginSessionKey != "session-a" && account.Password == null, "protect QR session");
        var path = storage.GetFile("accounts.db").FullName;
        using (var db = new SQLite.SQLiteConnection(path))
        {
            db.CreateTable<XivAccount>();
            db.Insert(account);
        }
        using (var db = new SQLite.SQLiteConnection(path))
            account = db.Get<XivAccount>(id);
        check(Eligible(qr) && Eligible(slide) && !Eligible(password), "SQLite session restored without password");
        check(!QuickLogin.CanStart(qr, "other", account, id, true, provider) &&
            !QuickLogin.CanStart(qr, account.UserName, account, "other", true, provider) &&
            !QuickLogin.CanStart(qr, account.UserName, account, id, true, noCred), "wrong account or no keyring blocks startup");
        account.AutoLogin = false;
        check(!Eligible(qr), "per-account opt-out");
        account.AutoLogin = true;

        var pending = new TaskCompletionSource<SdoArea[]>();
        frame = new LoginFrame(null, pending.Task);
        frame.SelectAccount(account);
        frame.ScheduleStartup(account.AreaName);
        frame.PollAreas(0);
        check(!frame.TakeStartup(5000), "wait for server list");
        pending.SetResult(areas);
        frame.PollAreas(5000);
        check(!frame.TakeStartup(7999) && frame.TakeStartup(8000) && !frame.TakeStartup(9000), "startup fires once after three seconds");
        frame = Frame();
        frame.ScheduleStartup(account.AreaName);
        frame.PollAreas(0);
        frame.CancelStartup();
        check(!frame.TakeStartup(4000) && frame.IsAutoLogin, "cancel this attempt only");
        frame = Frame();
        frame.ScheduleStartup("Changed");
        frame.PollAreas(0);
        check(!frame.TakeStartup(4000), "different server group suppresses startup");
        frame = new LoginFrame(null, Task.FromException<SdoArea[]>(new IOException()));
        frame.ScheduleStartup(account.AreaName);
        frame.PollAreas(0);
        check(!frame.TakeStartup(4000) && frame.Area == null, "failed server list suppresses startup");
        frame = Frame();
        frame.ScheduleStartup(account.AreaName);
        frame.Password = "old input";
        frame.SelectAccount(account);
        check(frame.Password == "" && !frame.StartupPending && frame.IsAutoLogin, "switch clears password and pending attempt");

        foreach (var mode in new[] { qr, slide })
        {
            var resolved = await QuickLogin.Resolve(mode, account.UserName, "", account, true, false, provider);
            check(resolved == (LoginType.AutoLoginSession, "session-a"), mode + " reuses matching session");
        }
        int reads = provider.Reads;
        check(await QuickLogin.Resolve(slide, account.UserName, "", account, true, true, provider) == (qr, "") &&
            provider.Reads == reads, "forced QR ignores cached session");
        check(await QuickLogin.Resolve(qr, "other", "", account, true, false, provider) == (qr, "") &&
            provider.Reads == reads, "never reuse another account's session");
        var fallbacks = 0;
        Task<string> Interactive() { fallbacks++; return Task.FromResult("interactive"); }
        check(await QuickLogin.WithSessionFallback(() => Task.FromResult("ok"), Interactive) == "ok" &&
            fallbacks == 0, "valid session skips verification");
        check(await QuickLogin.WithSessionFallback(() => throw new SdoLoginException(-10515005, "expired", true),
            Interactive) == "interactive" && fallbacks == 1, "expired session falls back once");
        try
        {
            await QuickLogin.WithSessionFallback(() => throw new HttpRequestException(), Interactive);
            throw new Exception("unexpected retry");
        }
        catch (HttpRequestException) { check(fallbacks == 1, "network error does not trigger a second login"); }

        check(await QuickLogin.Protect(account, LoginType.AutoLoginSession, "session-a", "session-b", provider) &&
            await QuickLogin.Resolve(qr, account.UserName, "", account, true, false, provider) ==
                (LoginType.AutoLoginSession, "session-b"), "use rotated session on next attempt");
        provider.Locked = true;
        var stored = account.AutoLoginSessionKey;
        check(await QuickLogin.Resolve(qr, account.UserName, "", account, true, false, provider) == (qr, "") &&
            !await QuickLogin.Protect(account, qr, "", "new-session", provider) && account.AutoLoginSessionKey == stored,
            "locked provider preserves saved session");
        provider.Locked = false;
        account = new XivAccount { LoginAccount = "fixture", AccountType = XivAccountType.Sdo, AutoLogin = true };
        account.GenerateId();
        check(await QuickLogin.Protect(account, password, "password-a", null, provider) &&
            account.Password != "password-a" && Eligible(password), "protected password allows startup");
        frame.SelectAccount(account);
        check(frame.Password == "" && await QuickLogin.Resolve(password, account.UserName, frame.Password, account,
            true, false, provider) == (password, "password-a"), "decrypt password only for sign-in");
        reads = provider.Reads;
        check(await QuickLogin.Resolve(password, account.UserName, "typed", account, true, false, provider) ==
            (password, "typed") && provider.Reads == reads, "typed password takes precedence");
        frame.IsAutoLogin = false;
        LauncherProgram.LoadConfig(storage);
        frame = Frame();
        check(!frame.IsAutoLogin && !Eligible(password) && await QuickLogin.Resolve(password, account.UserName, "",
            account, false, false, provider) == (password, "") && provider.Reads == reads, "disabled survives reload and skips stored password");
        account.Password = "malformed";
        check(await QuickLogin.Resolve(password, account.UserName, "", account, true, false, provider) ==
            (password, ""), "bad encrypted password requires manual input");
    }
}
