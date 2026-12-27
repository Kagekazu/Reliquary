using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Genesis;
using RelicTracker.Resources.Shared;

namespace RelicTracker;

public sealed class RunnerWindow : ThemedWindow
{
    private readonly PluginUI ui;
    private readonly TitleBarButton size;

    public RunnerWindow(PluginUI ui)
        : base("Reliquary###ReliquaryRunner", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
    {
        this.ui = ui;
        size = new()
        {
            ShowTooltip = () => ImGui.SetTooltip(ui.SmallRunner ? SharedStrings.ShowFullWindow : SharedStrings.ShowSmallWindow),
            Click = _ => ui.SmallRunner = !ui.SmallRunner,
        };
        TitleBarButtons.Add(size);
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Home,
            ShowTooltip = () => ImGui.SetTooltip(SharedStrings.OpenMainWindow),
            Click = _ =>
            {
                ui.IsOpen = true;
                ui.BringToFront();
            }
        });
    }

    protected override void DrawContent() => ui.DrawRunnerWindow();

    public override void PreDraw()
    {
        base.PreDraw();
        size.Icon = ui.SmallRunner ? FontAwesomeIcon.ExpandAlt : FontAwesomeIcon.CompressAlt;
        // Dalamud leaves the frame padding out when it puts its menu button next to the X, so the two overlap.
        var style = ImGui.GetStyle();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing with { X = style.ItemInnerSpacing.X + style.FramePadding.X });
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        base.PostDraw();
    }

    public override void OnClose() => ui.OnRunnerWindowClosed();
}
