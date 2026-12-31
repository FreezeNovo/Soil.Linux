using System.Numerics;

using Serilog;

using ImGuiNET;

using XIVLauncher.Common.Game;
using XIVLauncher.Core.Accounts.Cred.CredProviders;
using XIVLauncher.Core.Accounts;
using XIVLauncher.Core.Components.Common;

namespace XIVLauncher.Core.Components.MainPage;

public class LoginFrame : Component
{
    private readonly MainPage mainPage;

    private readonly Input loginInput;
    private readonly Combo areaCombo;
    private readonly Combo loginTypeCombo;
    private Task<SdoArea[]>? areaRequest;
    private long? startupDue;
    private string? startupArea;
    internal bool StartupPending => startupArea != null;
    private readonly Input passwordInput;
    // private readonly Checkbox oneTimePasswordCheckbox;
    // private readonly Checkbox useSteamServiceCheckbox;
    private readonly Checkbox fastLoginCheckbox;
    private readonly Button loginButton;
    public SdoArea[] SdoAreas = Array.Empty<SdoArea>();

    public string Username
    {
        get => this.loginInput.Value;
        set => this.loginInput.Value = value;
    }
    public string Password
    {
        get => this.passwordInput.Value;
        set => this.passwordInput.Value = value;
    }

    public SdoArea? Area => SdoAreas.FirstOrDefault(area => area.AreaName == this.areaCombo.Value);
    public LoginType LoginType
    {
        get
        {
            var selectedIndex = Array.IndexOf(this.loginTypeCombo.Items, this.loginTypeCombo.Value);
            return Enum.GetValues<LoginType>()[selectedIndex];
        }
    }


    public bool IsOtp
    {
        get => false;
        set
        {
        }
    }

    public bool IsSteam
    {
        get => false;
        set
        {
        }
    }

    public bool IsAutoLogin
    {
        get => this.fastLoginCheckbox.Value;
        set
        {
            CancelStartup();
            this.fastLoginCheckbox.Value = value;
            Program.Config.IsAutologin = value;
        }
    }

    public event Action<LoginAction>? OnLogin;

    private const string POPUP_ID_LOGINACTION = "popup_loginaction";

    public LoginFrame(MainPage mainPage) : this(mainPage, SdoArea.Get()) { }

    internal LoginFrame(MainPage mainPage, Task<SdoArea[]> areas)
    {
        this.areaRequest = areas;
        this.mainPage = mainPage;
        this.areaCombo = new Combo("大区", ["正在获取大区…"], isEnabled: false, onSelectChange: index =>
        {
            CancelStartup();
            Program.Config.SelectedServer = index;
        });
        this.loginInput = new Input("账号", "请输入账号", new Vector2(12f, 0f), 128);
        this.passwordInput = new Input("密码", "请输入密码", new Vector2(12f, 0f), 1280, flags: ImGuiInputTextFlags.Password | ImGuiInputTextFlags.NoUndoRedo);

        var selected = Program.Config.SelectedLoginType ?? (int)LoginType.SdoQrCode;
        this.loginTypeCombo = new Combo("登录方式",
            ["密码登录", "滑动登录", "扫码登录", "Wegame Token 登录", "Wegame SID 登录"],
            defaultItem: selected is >= 0 and < 5 ? selected : (int)LoginType.SdoQrCode,
            onSelectChange: index =>
            {
                CancelStartup();
                Password = string.Empty;
                Program.Config.SelectedLoginType = index;
            });

        this.fastLoginCheckbox = new Checkbox("快速登录（启动时自动登录）", Program.Config.IsAutologin == true);
        this.fastLoginCheckbox.OnChange += enabled => IsAutoLogin = enabled;
        this.loginButton = new Button("登录");
        this.loginButton.Click += () => this.OnLogin?.Invoke(LoginAction.Game);
    }

    internal void SelectAccount(XivAccount account)
    {
        CancelStartup();
        Username = account.UserName;
        Password = string.Empty;
    }

    internal void ScheduleStartup(string? areaName)
    {
        if (!string.IsNullOrWhiteSpace(areaName)) startupArea = areaName;
    }

    internal void CancelStartup()
    {
        startupDue = null;
        startupArea = null;
    }

    // Only the UI thread changes combo contents. Never auto-select a different world group.
    internal void PollAreas(long now)
    {
        if (areaRequest == null) return;
        if (!areaRequest.IsCompleted)
        {
            Program.Invalidate(2);
            return;
        }
        try
        {
            SdoAreas = areaRequest.GetAwaiter().GetResult() ?? [];
            if (SdoAreas.Length == 0 || SdoAreas.Any(a => a == null || string.IsNullOrWhiteSpace(a.AreaName) ||
                string.IsNullOrWhiteSpace(a.Areaid) || a.Areaid == "-1")) throw new InvalidDataException();
            this.areaCombo.Items = SdoAreas.Select(area => area.AreaName).ToArray();
            var index = Program.Config.SelectedServer ?? 0;
            var valid = index >= 0 && index < SdoAreas.Length;
            this.areaCombo.Value = this.areaCombo.Items[valid ? index : 0];
            this.areaCombo.IsEnabled = true;
            if (!valid || Area?.AreaName != startupArea || !IsAutoLogin)
                CancelStartup();
            else if (StartupPending)
                startupDue = now + 3000;
        }
        catch (Exception ex)
        {
            Log.Warning("Area list unavailable ({Type})", ex.GetType().Name);
            SdoAreas = [];
            this.areaCombo.Items = ["大区加载失败"];
            CancelStartup();
        }
        finally { areaRequest = null; }
    }

    internal bool TakeStartup(long now)
    {
        if (startupDue == null || now < startupDue.Value) return false;
        var start = IsAutoLogin && Area?.AreaName == startupArea;
        CancelStartup();
        return start;
    }

    private Vector2 GetSize()
    {
        var vp = ImGuiHelpers.ViewportSize;
        return new Vector2(-1, vp.Y - 128f);
    }

    public override void Draw()
    {
        if (ImGui.BeginChild("###loginFrame", this.GetSize()))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(32f, 32f));
            PollAreas(Environment.TickCount64);
            this.areaCombo.Draw();
            if (areaRequest == null && SdoAreas.Length == 0 && ImGui.Button("重新获取大区"))
                areaRequest = SdoArea.Get();

            var previous = Username;
            this.loginInput.Draw();
            if (Username != previous)
            {
                CancelStartup();
                Password = string.Empty;
            }
            this.loginTypeCombo.Draw();
            if (LoginType is LoginType.SdoStatic or LoginType.WeGameToken)
            {
                this.passwordInput.Draw();
                if (!string.IsNullOrEmpty(Password)) CancelStartup();
            }
            this.fastLoginCheckbox.Draw();

            ImGui.Dummy(new Vector2(10));

            if (startupDue is long due)
            {
                Program.Invalidate(2);
                var seconds = Math.Max(0, (due - Environment.TickCount64 + 999) / 1000);
                if (ImGui.Button($"取消本次自动登录（{seconds} 秒）###skipAuto")) CancelStartup();
            }
            this.loginButton.Draw();

            ImGui.PopStyleVar();

            ImGui.NewLine();

            ImGui.OpenPopupOnItemClick(POPUP_ID_LOGINACTION, ImGuiPopupFlags.MouseButtonRight);

            ImGui.PushStyleColor(ImGuiCol.PopupBg, ImGuiColors.BlueShade1);

            if (ImGui.BeginPopupContextItem(POPUP_ID_LOGINACTION))
            {
                CancelStartup();
                if (ImGui.MenuItem("启动但不加载 Dalamud"))
                {
                    this.OnLogin?.Invoke(LoginAction.GameNoDalamud);
                }

                ImGui.Separator();

                if (ImGui.MenuItem("启动但不加载任何插件"))
                {
                    this.OnLogin?.Invoke(LoginAction.GameNoPlugins);
                }

                ImGui.Separator();

                if (ImGui.MenuItem("启动但不加载自定义插件"))
                {
                    this.OnLogin?.Invoke(LoginAction.GameNoThirdparty);
                }

                ImGui.Separator();

                if (ImGui.MenuItem("更新游戏不启动"))
                {
                    this.OnLogin?.Invoke(LoginAction.GameNoLaunch);
                }
                ImGui.Separator();

                if (ImGui.MenuItem("修复游戏"))
                {
                    this.OnLogin?.Invoke(LoginAction.Repair);
                }

                ImGui.Separator();

                if (ImGui.MenuItem("重新扫码登录"))
                {
                    this.OnLogin?.Invoke(LoginAction.ForceQR);
                }

                if (LauncherApp.IsDebug)
                {
                    ImGui.Separator();

                    if (ImGui.MenuItem("Fake Login"))
                    {
                        this.OnLogin?.Invoke(LoginAction.Fake);
                    }
                }

                ImGui.EndPopup();
            }

            ImGui.PopStyleColor();

            if (Program.AccountManager.CredProvider is NoCred)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.DalamudRed);
                ImGui.TextWrapped("密钥环不可用，无法保存密码和自动登录凭据。");
                ImGui.PopStyleColor();

                ImGui.Dummy(new Vector2(15));
            }

            ImGui.PushFont(FontManager.IconFont);

            var extraButtonSize = new Vector2(45) * ImGuiHelpers.GlobalScale;

            if (ImGui.Button(FontAwesomeIcon.CaretDown.ToIconString(), extraButtonSize))
            {
                ImGui.OpenPopup(POPUP_ID_LOGINACTION);
            }

            ImGui.SameLine();

            if (ImGui.Button(FontAwesomeIcon.UserFriends.ToIconString(), extraButtonSize))
            {
                CancelStartup();
                this.mainPage.AccountSwitcher.Open();
            }

            ImGui.PopFont();
        }

        ImGui.EndChild();

        base.Draw();
    }
}
