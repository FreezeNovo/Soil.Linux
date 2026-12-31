using System.Numerics;
using ImGuiNET;

namespace XIVLauncher.Core.Components;

public class QrEntryPage : Page
{
    private TextureWrap? qrImage;
    private byte[]? lastQr;

    public QrEntryPage(LauncherApp app)
        : base(app)
    {
    }

    public override void Draw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 7f);

        var childSize = new Vector2(300, 250);
        var vpSize = ImGuiHelpers.ViewportSize;

        ImGui.SetNextWindowPos(new Vector2(vpSize.X / 2 - childSize.X / 2, vpSize.Y / 2 - childSize.Y / 2), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.4f);

        if (ImGui.BeginChild("###qr", childSize, true, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar))
        {
            // center text in window
            ImGuiHelpers.CenteredText("请扫描二维码");

            if (this.App.qrBytes != null)
            {
                ImGui.Dummy(new Vector2(10, 10));
                if (qrImage == null || !ReferenceEquals(lastQr, this.App.qrBytes))
                {
                    var replacement = TextureWrap.Load(this.App.qrBytes);
                    qrImage?.Dispose();
                    qrImage = replacement;
                    lastQr = this.App.qrBytes;
                }
                var displaySize = qrImage.Size * 1.5f;
                var bPos = ImGui.GetWindowPos();
                var posX = (ImGui.GetWindowSize().X - displaySize.X) * 0.5f;
                var posY = ImGui.GetCursorPosY();
                var drawList = ImGui.GetWindowDrawList();
                drawList.AddRectFilled(new Vector2(bPos.X + posX, bPos.Y + posY ),
                    new Vector2(bPos.X + posX + displaySize.X , bPos.Y + posY + displaySize.Y ), 0xffffffff);
                ImGui.SetCursorPosX(posX);
                ImGui.Image(qrImage.ImGuiHandle, displaySize);
                ImGui.Dummy(new Vector2(10, 10));
            }

            if (ImGui.Button("取消###qrCancel"))
            {
                App.CancelQr();
            }
        }

        ImGui.EndChild();

        ImGui.PopStyleVar();

        base.Draw();
    }
}
