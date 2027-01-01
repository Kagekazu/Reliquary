using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Resources.Shared;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long LeftToGetMs = 1_000;

    private readonly Dictionary<ManualStep, uint> leftToGet = [];
    private long leftToGetTick;

    public bool SmallRunner
    {
        get => config.SmallRunner;
        set
        {
            config.SmallRunner = value;
            config.OnSettingChanged();
        }
    }

    public void DrawRunnerWindow()
    {
        FlushInventoryCountInvalidation();
        if (stepRunner.Key is null)
        {
            ImGui.TextColored(MutedColor, RelicsStrings.RunnerIdle);
            return;
        }

        if (config.SmallRunner)
        {
            DrawSmallRunner();
            return;
        }

        ImGui.TextColored(HeaderColor, stepRunnerTitle);
        DrawRunnerActions();
        if (stepRunner.IsRunning)
        {
            DrawStepRunnerManual();
            DrawRunnerStop();
            ImGui.SameLine();
            DrawRunnerOpenRelic();
            return;
        }

        DrawStepRunnerResult();
        ImGui.Spacing();
        DrawRunnerRestart();
        if (ImGui.Button(RelicsStrings.RunnerDismiss + "##runner_dismiss"))
        {
            StopStepRunner();
            RunnerWindow.IsOpen = false;
        }
    }

    private void DrawRunnerStop()
    {
        if (Widgets.DangerButton(RelicsStrings.RunnerStop + "##runner_stop"))
        {
            chainLine = null;
            stepRunner.Stop();
        }

        Widgets.Tooltip(RelicsStrings.RunnerStopTooltip);
    }

    private void DrawSmallRunner()
    {
        // Any narrower and the title runs into the title bar buttons.
        ImGui.Dummy(new System.Numerics.Vector2(ImGui.GetFontSize() * 12, 1f));
        if (stepRunner.IsRunning)
        {
            DrawSmallStep(Started, AccentColor, stepRunner.CurrentLabel ?? string.Empty, Theme.Colors.Text, TimeSpan.FromMilliseconds(stepRunner.CurrentElapsedMs).ToString(@"m\:ss"));
            if (ImGui.IsItemHovered())
            {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextColored(HeaderColor, stepRunnerTitle);
                DrawRunnerActions();
            }

            ImGui.SameLine();
            DrawRunnerStop();
        }
        else if (stepRunner.FailedAction is { } failed)
        {
            var stopped = Loc.Format(RelicsStrings.RunnerStoppedAt, failed);
            DrawSmallStep('×', BadColor, stopped, BadColor);
            Widgets.Tooltip(stepRunner.Error is { } error ? Loc.Format(RelicsStrings.RunnerStoppedAtBecause, failed, error) : stopped);
        }
        else if (stepRunner.Finished && stepRunner.Manual.Count == 0)
        {
            DrawSmallStep(Done, AccentColor, RelicsStrings.RunnerDone, Theme.Colors.Text);
        }

        DrawSmallTasks();
        if (!stepRunner.IsRunning && (stepRunner.FailedAction is not null || stepRunner.Manual.All(entry => entry.Item is null || LeftToGet(entry) == 0)))
        {
            DrawRunnerRestart(stepOnly: true);
        }
    }

    private static void DrawSmallStep(char mark, System.Numerics.Vector4 markColor, string text, System.Numerics.Vector4 color, string? time = null)
    {
        var shown = text;
        for (var length = text.Length; length > 0 && ImGui.CalcTextSize(shown).X > RunnerWidth * 0.75f; length--)
        {
            shown = text[..length].TrimEnd() + "...";
        }

        using var group = ImRaii.Group();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(markColor, mark.ToString());
        ImGui.SameLine();
        ImGui.TextColored(color, shown);
        if (time is not null)
        {
            ImGui.SameLine();
            ImGui.TextColored(MutedColor, time);
        }
    }

    private void DrawSmallTasks()
    {
        var right = ImGui.GetCursorPosX() + RunnerWidth;
        var icon = ImGui.GetFrameHeight();
        var first = true;
        foreach (var entry in stepRunner.Manual)
        {
            if (entry.Item is not { } item)
            {
                continue;
            }

            var left = LeftToGet(entry);
            var count = left == 0 ? Done.ToString() : left.ToString("N0");
            StartSmallTask(icon + ImGui.CalcTextSize(count).X);
            using (ImRaii.Group())
            {
                DrawSeriesIcon(item.Id, icon);
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(left == 0 ? AccentColor : Theme.Colors.Text, count);
            }

            Widgets.Tooltip(left == 0 ? ItemDisplayNames.Resolve(item.Id) : item.Text(left));
        }

        string[] tasks = [.. stepRunner.Manual.Where(entry => entry.Item is null && entry.Kind != ManualKind.TurnInAfterMaterials).Select(entry => $"{NotStarted} {entry.Text}")];
        if (tasks.Length == 0)
        {
            return;
        }

        StartSmallTask(icon * 2);
        using (ImRaii.Group())
        {
            ImGui.AlignTextToFramePadding();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(WarningColor, FontAwesomeIcon.ExclamationTriangle.ToIconString());
            }

            ImGui.SameLine();
            ImGui.TextColored(WarningColor, tasks.Length.ToString());
        }

        Widgets.Tooltip(string.Join("\n", tasks.Prepend(RelicsStrings.RunnerStillYours)));

        void StartSmallTask(float width)
        {
            if (!first)
            {
                ImGui.SameLine(0f, ImGui.GetFontSize());
                if (ImGui.GetCursorPosX() + ImGui.GetStyle().ItemSpacing.X + width > right)
                {
                    ImGui.NewLine();
                }
            }

            first = false;
        }
    }

    private uint LeftToGet(ManualStep entry)
    {
        var now = Environment.TickCount64;
        if (now - leftToGetTick >= LeftToGetMs)
        {
            leftToGetTick = now;
            leftToGet.Clear();
        }

        return leftToGet.TryGetValue(entry, out var left) ? left : leftToGet[entry] = entry.Item?.Left() ?? 0;
    }

    public void OnRunnerWindowClosed()
    {
        if (!stepRunner.IsRunning && chainLine is null)
        {
            StopStepRunner();
        }
    }

    private void DrawStepRunnerResult()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + RunnerWidth);
        if (stepRunner.FailedAction is { } failed)
        {
            ImGui.TextColored(BadColor, stepRunner.Error is { } error
                ? Loc.Format(RelicsStrings.RunnerStoppedAtBecause, failed, error)
                : Loc.Format(RelicsStrings.RunnerStoppedAt, failed));
            if (stepRunner.Key?.StartsWith("materials|", StringComparison.Ordinal) != true)
            {
                ImGui.TextColored(MutedColor, RelicsStrings.RunnerFixThenRetry);
            }
        }
        else if (stepRunner.Finished)
        {
            ImGui.TextColored(HeaderColor, RelicsStrings.RunnerDone);
        }

        ImGui.PopTextWrapPos();
        DrawStepRunnerManual();
    }

    private void DrawStepRunnerManual()
    {
        if (stepRunner.Manual.Count == 0)
        {
            return;
        }

        ImGui.TextColored(WarningColor, RelicsStrings.RunnerStillYours);
        foreach (var line in stepRunner.Manual)
        {
            var got = line.Item is not null && LeftToGet(line) == 0;
            DrawRunnerRow(got ? Done : NotStarted, got ? AccentColor : WarningColor,
                line.Item is not { } item ? line.Text : got ? ItemDisplayNames.Resolve(item.Id) : item.Text(LeftToGet(line)),
                got ? AccentColor : Theme.Colors.Text, ImGui.GetCursorPosX() + RunnerWidth);
        }

        ImGui.Spacing();
    }

    // A fixed width: the window sizes itself to its content, so content sized to the window would never settle.
    private static float RunnerWidth => ImGui.GetFontSize() * 25;

    private static float RunnerMarkWidth => MathF.Round(ImGui.GetFontSize() * 1.5f);

    private static void DrawRunnerRow(char mark, System.Numerics.Vector4 markColor, string text, System.Numerics.Vector4 textColor, float right)
    {
        var left = ImGui.GetCursorPosX();
        var glyph = mark.ToString();
        ImGui.SetCursorPosX(left + MathF.Round((RunnerMarkWidth - ImGui.CalcTextSize(glyph).X) / 2f));
        ImGui.TextColored(markColor, glyph);
        ImGui.SameLine(left + RunnerMarkWidth);
        ImGui.PushTextWrapPos(right);
        Widgets.TextWrapped(text, textColor);
        ImGui.PopTextWrapPos();
    }

    private void DrawRunnerActions()
    {
        var labels = stepRunner.Labels;
        var total = stepRunner.Quiet.Count(quiet => !quiet);
        if (total > 1)
        {
            var finished = stepRunner.Quiet.Take(stepRunner.Done).Count(quiet => !quiet);
            ImGui.TextColored(MutedColor, Loc.Format(RelicsStrings.RunnerStepOf, Math.Min(finished + 1, total), total));
            Widgets.Bar((float)finished / total, RunnerWidth, AccentColor);
            ImGui.Spacing();
        }

        for (var index = 0; index < labels.Count; index++)
        {
            var running = index == stepRunner.Done && stepRunner.IsRunning;
            var failed = index == stepRunner.Done && stepRunner.FailedAction is not null;
            if (stepRunner.Quiet[index] && !running && !failed)
            {
                continue;
            }

            if (running)
            {
                DrawRunningAction(labels[index]);
                continue;
            }

            var (mark, color, text) = index < stepRunner.Done ? (Done, AccentColor, AccentColor)
                : failed ? ('×', BadColor, Theme.Colors.Text)
                : (NotStarted, MutedColor, MutedColor);
            DrawRunnerRow(mark, color, labels[index], text, ImGui.GetCursorPosX() + RunnerWidth);
        }

        ImGui.Spacing();
    }

    private void DrawRunningAction(string label)
    {
        var pause = MappingTheRealmIpc.MapProgress is { } mapped ? Loc.Format(RelicsStrings.RunnerMapBuilding, mapped)
            : !MappingTheRealmIpc.Pausing ? null
            : MappingTheRealmIpc.InCombat() ? RelicsStrings.RunnerTeleportAfterCombat
            : Loc.Format(RelicsStrings.RunnerTeleportIn, (MappingTheRealmIpc.PauseLeftMs + 999) / 1_000);
        var status = stepRunner.CurrentStatus ?? (pause is null ? null : string.Empty);
        var drawList = ImGui.GetWindowDrawList();
        var padding = ImGui.GetStyle().ItemSpacing.Y;
        var top = ImGui.GetCursorScreenPos();
        // The panel's height is known only after its text, but it has to be drawn behind it.
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.Dummy(new System.Numerics.Vector2(RunnerWidth, 1f));

        var left = ImGui.GetCursorPosX();
        var elapsed = TimeSpan.FromMilliseconds(stepRunner.CurrentElapsedMs).ToString(@"m\:ss");
        var elapsedLeft = left + RunnerWidth - padding - ImGui.CalcTextSize(elapsed).X;
        ImGui.SetCursorPosX(elapsedLeft);
        ImGui.TextColored(MutedColor, elapsed);
        ImGui.SameLine(left);
        DrawRunnerRow(Started, AccentColor, label, Theme.Colors.Text, elapsedLeft - ImGui.GetStyle().ItemSpacing.X);

        if (status is not null)
        {
            ImGui.Indent(RunnerMarkWidth);
            ImGui.PushTextWrapPos(left + RunnerWidth - padding);
            var split = StatusSplit.Of(status);
            DrawRunnerStatus(pause is null ? split : split with { Now = pause }, RunnerWidth - RunnerMarkWidth - padding);
            ImGui.PopTextWrapPos();
            ImGui.Unindent(RunnerMarkWidth);
        }

        ImGui.Dummy(new System.Numerics.Vector2(RunnerWidth, 1f));
        var bottom = ImGui.GetItemRectMax();
        drawList.ChannelsSetCurrent(0);
        drawList.AddRectFilled(top, bottom, ImGui.GetColorU32(Theme.Colors.Text with { W = 0.06f }), ImGui.GetStyle().FrameRounding);
        drawList.ChannelsMerge();
    }

    private void DrawRunnerStatus(StatusSplit status, float width)
    {
        if (status.Now is { } now)
        {
            Widgets.Highlight($"{StatusSplit.Arrow} {now}", width);
        }

        foreach (var line in status.Detail.Concat(status.Intro))
        {
            Widgets.TextWrapped(line, line.TrimStart().FirstOrDefault() == Started ? Theme.Colors.Text : MutedColor);
        }

        foreach (var group in status.Groups)
        {
            ImGui.TextUnformatted(group.Title);
            Widgets.Bar(group.Fraction, width, group.Fraction >= 1f ? MutedColor : AccentColor);
            if (config.ShowRunnerTargets)
            {
                using var indent = ImRaii.PushIndent();
                foreach (var target in group.Targets.Where(target => target.Length > 1))
                {
                    DrawMarked(target[0], target[1..].TrimStart());
                }
            }
        }

        if (status.Groups.Count == 0 || config.SmallRunner)
        {
            return;
        }

        ImGui.SetNextItemOpen(config.ShowRunnerTargets);
        var label = config.ShowRunnerTargets ? RelicsStrings.RunnerHideTargets : RelicsStrings.RunnerShowTargets;
        if (ImGui.TreeNodeEx(label + "###runner_targets", ImGuiTreeNodeFlags.NoTreePushOnOpen) != config.ShowRunnerTargets)
        {
            config.ShowRunnerTargets = !config.ShowRunnerTargets;
            config.OnSettingChanged();
        }
    }

    private (RelicLine Line, int Slot)? RunnerRelic()
    {
        var parts = stepRunner.Key?.Split('|');
        return parts is { Length: >= 2 } && int.TryParse(parts[^1], out var slot)
            && catalog.Lines.FirstOrDefault(candidate => candidate.CollectType == parts[0]) is { } line
                ? (line, slot)
                : null;
    }

    private void DrawRunnerRestart(bool stepOnly = false)
    {
        if (RunnerRelic() is not var (line, slot) || slot >= line.JobList.Count)
        {
            return;
        }

        var job = line.JobList[slot];
        var ownership = GetOwnership();
        var tier = CurrentStepTier(line, slot, ownership);
        if (tier < VisibleTierCount(line) && line.StepName(tier) is var stepName && StageRunnable(line, stepName, slot))
        {
            var (wrongJob, gearset) = JobFor(line, stepName, job);
            using (ImRaii.Disabled(wrongJob && gearset < 0))
            {
                if (Widgets.PrimaryButton(RelicsStrings.DoThisStep + "##runner_again"))
                {
                    chainLine = null;
                    StartStage(line, stepName, slot, withTurnIn: true, $"{GameText.Name(stepName)} ({GameText.Job(job)})");
                }
            }

            if (!stepOnly)
            {
                ImGui.SameLine();
            }
        }

        if (stepOnly)
        {
            return;
        }

        DrawFinishRelicButton(line, job, slot, ownership, rightAligned: false);
        ImGui.SameLine();
    }

    private void DrawRunnerOpenRelic()
    {
        if (RunnerRelic() is not var (line, slot))
        {
            return;
        }

        if (ImGui.Button(RelicsStrings.RunnerOpenRelic + "##runner_open"))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType, slot < line.JobList.Count ? line.JobList[slot] : null));
        }

        ImGui.SameLine();
    }
}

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
