using XIVLauncher.Common.Dalamud;

namespace XIVLauncher.Core.Components.SettingsPage.Tabs;

public class SettingsTabDalamud : SettingsTab
{
    public override string Title => "Dalamud";
    public override SettingsEntry[] Entries { get; }
    private SettingsEntry<bool> enableManualInjection;

    public SettingsTabDalamud()
    {
        bool unreadable = false;
        string ReadToken()
        {
            try { unreadable = false; return SoilGitHubApi.LoadToken(Program.storage.Root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                unreadable = true;
                return string.Empty;
            }
        }

        this.Entries = new SettingsEntry[]
        {

            new SettingsEntry<bool>("Enable Dalamud", "默认向 Universalis 上传市场数据。在 Dalamud 设置 → 常规中关闭“匿名上传市场数据”。", () => Program.Config.DalamudEnabled ?? true, b => Program.Config.DalamudEnabled = b),

            new SettingsEntry<string>("GitHub Token", "用于框架更新检查，缓解 GitHub 匿名请求限流。以明文保存在本机，仅发送给 api.github.com。留空并保存可清除已读取的令牌。",
                ReadToken,
                token =>
                {
                    if (unreadable && string.IsNullOrWhiteSpace(token)) return;
                    SoilGitHubApi.SaveToken(Program.storage.Root, token ?? string.Empty);
                    unreadable = false;
                })
            {
                IsPassword = true,
                CheckWarning = _ => unreadable ? "无法读取 github-token，请检查文件权限（0600）和格式。留空将保留原文件。" : null,
                CheckValidity = token =>
                {
                    try { SoilGitHubApi.NormalizeToken(token ?? string.Empty); return null; }
                    catch (ArgumentException) { return "格式无效，请仅粘贴 GitHub token，不要包含其他文字。"; }
                },
            },

            new SettingsEntry<DalamudLoadMethod>("Load Method", "Choose how Dalamud is loaded.", () => Program.Config.DalamudLoadMethod ?? DalamudLoadMethod.DllInject, method => Program.Config.DalamudLoadMethod = method),

            new NumericSettingsEntry("Injection Delay (ms)", "Choose how long to wait after the game has loaded before injecting.", () => Program.Config.DalamudLoadDelay, delay => Program.Config.DalamudLoadDelay = delay, 0, int.MaxValue, 1000),

            enableManualInjection = new SettingsEntry<bool>("Enable Manual Injection", "Use a local build of Dalamud instead of the automatically provided one (For developers only!)", () => Program.Config.DalamudManualInjectionEnabled ?? false, (enabled) =>
            {
                Program.Config.DalamudManualInjectionEnabled = enabled;

                if (!enabled)
                {
                    Program.DalamudUpdater.RunnerOverride = null;
                    return;
                }

                if (Program.Config.DalamudManualInjectPath is not null &&
                    Program.Config.DalamudManualInjectPath.Exists &&
                    Program.Config.DalamudManualInjectPath.GetFiles().FirstOrDefault(x => x.Name == Program.DALAMUD_INJECTOR_NAME) is not null)
                {
                    Program.DalamudUpdater.RunnerOverride = new FileInfo(Path.Combine(Program.Config.DalamudManualInjectPath.FullName, Program.DALAMUD_INJECTOR_NAME));
                }
            }),

            new SettingsEntry<DirectoryInfo>("Manual Injection Path", "The path to the local version of Dalamud where Dalamud.Injector.exe is located", () => Program.Config.DalamudManualInjectPath, (input) =>
            {
                if (enableManualInjection.Value == false) return;
                if (input is null) return;
                Program.Config.DalamudManualInjectPath = input;
                Program.DalamudUpdater.RunnerOverride = new FileInfo(Path.Combine(input.FullName, Program.DALAMUD_INJECTOR_NAME));
            })
            {
                CheckVisibility = () => enableManualInjection.Value,
                CheckValidity = input =>
                {
                    if (input is null || !input.Exists)
                    {
                        return "There is no directory at that path.";
                    }
                    else if (input.GetFiles().FirstOrDefault(x => x.Name == Program.DALAMUD_INJECTOR_NAME) is null)
                    {
                        return "Dalamud.Injector.exe was not found inside of the provided directory.";
                    }
                    return null;
                },
            },
        };
    }
}
