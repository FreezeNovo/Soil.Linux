using System.Numerics;

using ImGuiNET;

using XIVLauncher.Common.Util;

namespace XIVLauncher.Core.Components.SettingsPage.Tabs;

public class SettingsTabAbout : SettingsTab
{
    private readonly TextureWrap logoTexture;

    public override SettingsEntry[] Entries => Array.Empty<SettingsEntry>();

    public override string Title => "About";

    public SettingsTabAbout()
    {
        this.logoTexture = TextureWrap.Load(AppUtil.GetEmbeddedResourceBytes("logo.png"));
    }

    public override void Draw()
    {
        ImGui.Image(this.logoTexture.ImGuiHandle, new Vector2(256) * ImGuiHelpers.GlobalScale);

        ImGui.Text($"XIVLauncher Core v{AppUtil.GetAssemblyVersion()}({AppUtil.GetGitHash()})");
        ImGui.Text("By goaaats & Bluefissure · Linux 维护 FreezeNovo");

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
            AppUtil.OpenBrowser("https://github.com/goaaats");

        ImGui.Dummy(new Vector2(20));

        ImGui.Text("Soil Linux · 非官方修改版 · GPLv3 · 不提供担保");
        ImGui.Text("Soil 默认上传市场数据，可在 Dalamud 设置的常规页关闭。");
        if (ImGui.Button("Open Upstream Repository"))
        {
            AppUtil.OpenBrowser("https://github.com/ottercorp/XIVLauncher.Core");
        }

        if (ImGui.Button("Upstream QQ Guild"))
        {
            AppUtil.OpenBrowser("https://pd.ottercorp.net");
        }

        if (ImGui.Button("See Software Licenses"))
        {
            PlatformHelpers.OpenBrowser(Path.Combine(AppContext.BaseDirectory, "licenses", "NOTICE.txt"));
        }

        base.Draw();
    }
}
