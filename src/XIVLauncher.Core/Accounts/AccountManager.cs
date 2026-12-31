using System.Collections.ObjectModel;

using Castle.Core.Internal;

using Newtonsoft.Json;
using Serilog;

using SQLite;

using XIVLauncher.Common.Util;
using XIVLauncher.Core.Accounts.Cred;
using XIVLauncher.Core.Accounts.Cred.CredProviders;

namespace XIVLauncher.Core.Accounts;

public class AccountManager
{
    private readonly object syncRoot = new();
    private SQLiteConnection? db;
    public ObservableCollection<XivAccount> Accounts;

    public XivAccount? CurrentAccount
    {
        get { return Accounts.Count > 1 ? Accounts.FirstOrDefault(a => a.Id == Program.Config.CurrentAccountId) : Accounts.FirstOrDefault(); }
        set => Program.Config.CurrentAccountId = value?.Id;
    }

    private readonly CredData CredData;
    public CredType? CurrentCredType;
    public ICredProvider CredProvider { get; private set; }

    public AccountManager()
    {
        Load();

        var credPath = Program.storage.GetFile("cred.json").FullName;
        this.CredData = new CredData(Secrets.Providers.KeychainSecretProvider.PACKAGE, credPath);

        Accounts.CollectionChanged += Accounts_CollectionChanged;
        ChangeCredType(Program.Config.CredType.GetValueOrDefault(CredType.CredentialManager));
    }

    public async Task<string> Encrypt(string text)
    {
        try
        {
            if (text is null)
                return null;

            if (this.CredProvider == null)
            {
                throw new Exception("CredProvider is null");
            }
            return await this.CredProvider.Encrypt(text);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to encrypt text");
        }
        return null;
    }

    public async Task<string> Decrypt(string text)
    {
        try
        {
            if (text is null)
                return null;

            if (this.CredProvider == null)
            {
                throw new Exception("CredProvider is null");
            }
            return await this.CredProvider.Decrypt(text);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to encrypt text");
        }
        return null;
    }
    
    public async void ChangeCredType(CredType? type)
    {
        if (type == this.CurrentCredType)
            return;
        var oldCred = this.CredProvider;
        var newCred = GetCredProvider(type.Value);
        var isSupported = await newCred.IsSupported();
        if (!isSupported)
        {
            Log.Warning("Keyring unavailable. Login secrets will not be saved.");
            if (oldCred != null) return;
            newCred = new NoCred(this.CredData);
        }
        
        if (oldCred == null)
        {
            this.CurrentCredType = type;
            this.CredProvider = newCred;
            return;
        }

        if (newCred is NoCred) return;
        var testText = EncryptionHelper.GetRandomHexString(32);
        var encrypted = await newCred.Encrypt(testText);
        var decrypted = await newCred.Decrypt(encrypted);
        if (testText != decrypted)
        {
            throw new Exception($"Cred type: {type} test failed");
        }

        Log.Information($"Change cred type from {this.CurrentCredType} to {type}");
        foreach (var item in Accounts)
        {
            if (item.AutoLoginSessionKey != null)
            {
                try
                {
                    var sessionKey = await oldCred.Decrypt(item.AutoLoginSessionKey);
                    item.AutoLoginSessionKey = await newCred.Encrypt(sessionKey);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to change stored auto-login session key");
                }
            }

            if (item.TestSID != null)
            {
                try
                {
                    var testSid = await oldCred.Decrypt(item.TestSID);
                    item.TestSID = await newCred.Encrypt(testSid);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to change stored game session ID");
                }
            }
        }

        this.CurrentCredType = type;
        this.CredProvider = newCred;
        Log.Information($"Changed cred type from {this.CurrentCredType} to {type} successfully");
        Save();
    }

    private ICredProvider GetCredProvider(CredType type)
    {
        switch (type)
        {
            case CredType.CredentialManager:
                return new CredentialManager(this.CredData);
            case CredType.NoEncryption:
                return new NoCred(this.CredData);
        }
        return null;
    }

    private void Accounts_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        Save();
    }

    public void AddAccount(XivAccount account)
    {
        if (account.UserName.IsNullOrEmpty() || account.Id.IsNullOrEmpty())
        {
            throw new Exception("账号名称和 ID 不能为空");
        }

        var existingAccount = Accounts.FirstOrDefault(a => a.Equals(account));

        Log.Verbose("Account exists: {Exists}", existingAccount != null);

        if (existingAccount != null)
        {
            Log.Verbose("Updating account...");
            existingAccount.Id = account.Id;
            existingAccount.SndaId = account.SndaId;
            existingAccount.Password = account.Password;
            existingAccount.AutoLogin = account.AutoLogin;
            existingAccount.AutoLoginSessionKey = account.AutoLoginSessionKey;
            existingAccount.TestSID = account.TestSID;
            existingAccount.AreaName = account.AreaName;
        }
        else
        {
            Accounts.Add(account);
        }
    }

    public void RemoveAccount(XivAccount account)
    {
        account.Password = string.Empty;
        Accounts.Remove(account);

        lock (this.syncRoot)
        {

            this.db.RunInTransaction(() =>
            {
                var record = this.db.Table<XivAccount>().FirstOrDefault(a => a.Id == account.Id);
                if (record != null)
                {
                    this.db.Delete(account);
                }
            });
        }
    }

    #region SaveLoad


    private static readonly string DatabasePath = Program.storage.GetFile("accounts.db").FullName;

    public void Save(XivAccount account)
    {
        lock (this.syncRoot)
        {
            this.db.RunInTransaction(() =>
            {
                var record = this.db.Table<XivAccount>().FirstOrDefault(a => a.Id == account.Id);
                if (record == null)
                {
                    this.db.Insert(account);
                }
                else
                {
                    record = account;
                    this.db.Update(record);
                }
            });
        }
    }

    public void Save()
    {
        foreach (var item in Accounts)
        {
            this.Save(item);
        }
    }

    public void SetupDb()
    {
        this.db = new SQLiteConnection(DatabasePath,
                                       SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
        this.db.CreateTable<XivAccount>();
    }

    public void Load()
    {
        try
        {
            this.SetupDb();
            var accounts = this.db.Table<XivAccount>().ToList();
            Accounts = new ObservableCollection<XivAccount>(
                accounts.Where(a => !string.IsNullOrEmpty(a.UserName) && !string.IsNullOrEmpty(a.Id)));
        }
        catch (Exception ex)
        {
            this.db?.Dispose();
            throw new InvalidOperationException("无法读取账号数据库，已保留原文件。请先备份再检查权限和完整性。", ex);
        }
    }

    #endregion
}
