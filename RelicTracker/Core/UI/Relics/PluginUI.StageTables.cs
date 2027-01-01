using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private (string Series, Job Job) shownJob;
    private int askedStage;

    private int DrawJobStageTable(RelicLine line, IReadOnlyList<Job> jobs, int slot, int selected, RelicOwnership ownership)
    {
        var tiers = VisibleTierCount(line);
        var current = Enumerable.Range(0, jobs.Count).Select(row => CurrentStepTier(line, row, ownership)).ToArray();
        var progress = current.Select((tier, row) => tier > 0 && tier < tiers ? StageProgress(line, row, tier) : null).ToArray();
        var status = current.Select((tier, row) => tier >= tiers ? RelicsStrings.StageFinished
            : tier == 0 ? RelicsStrings.JobNotStarted
            : progress[row] is var (value, max) ? $"{GameText.Name(line.StepName(tier))} {value:N0}/{max:N0}"
            : GameText.Name(line.StepName(tier))).ToArray();
        var finished = current.Count(tier => tier >= tiers);
        var summary = Loc.Format(RelicsStrings.AllJobsSummary, finished, jobs.Count, current.Count(tier => tier > 0) - finished);
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Text, MutedColor))
        {
            ImGui.SetNextItemOpen(!config.HideOtherJobs);
            open = ImGui.TreeNodeEx(summary + "###all_jobs", ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth);
        }

        if (open == config.HideOtherJobs)
        {
            config.HideOtherJobs = !open;
            config.OnSettingChanged();
        }

        if (!open)
        {
            shownJob = default;
        }

        var names = jobs.Select(GameText.Job).ToArray();
        var clicked = -1;
        Widgets.BlockGrid("##JobStageTable", names.Max(name => ImGui.CalcTextSize(name).X), [.. Enumerable.Range(0, tiers).Select(tier => GameText.Name(line.StepName(tier)))], open ? jobs.Count : 1, (index, height) =>
        {
            var row = open ? index : slot;
            var next = current[row];
            using (ImRaii.PushColor(ImGuiCol.Text, row == slot ? AccentColor : MutedColor))
            using (ImRaii.PushStyle(ImGuiStyleVar.SelectableTextAlign, new Vector2(0f, 0.5f)))
            {
                if (ImGui.Selectable(names[row], false, ImGuiSelectableFlags.None, new(0, height)))
                {
                    SelectJob(line, jobs[row]);
                    selected = Math.Min(next, tiers - 1);
                }
            }

            if (open && row == slot && shownJob != (line.CollectType, jobs[row]))
            {
                shownJob = (line.CollectType, jobs[row]);
                if (!ImGui.IsItemVisible())
                {
                    ImGui.SetScrollHereY();
                }
            }

            Widgets.Tooltip($"{names[row]}: {status[row]}\n{Loc.Format(RelicsStrings.JobOpensCurrentStage, names[row])}");
            for (var tier = 0; tier < tiers; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(tier);
                var done = ownership.IsStepDoneOrManual(line, row, tier);
                var now = !done && tier == next && next > 0;
                var fraction = now && progress[row] is var (value, max) ? (float)value / Math.Max(1, max) : 0f;
                var text = !now ? string.Empty : progress[row] is null ? "●" : $"{(int)(fraction * 100)}%";
                if (Widgets.Block("##block", text, height, now ? AccentColor : null, fraction, row == slot && tier == selected, done))
                {
                    SelectJob(line, jobs[row]);
                    inspectedTier = tier == next ? null : tier;
                    selected = tier;
                }

                Widgets.Tooltip($"{names[row]} - {(now ? status[row] : GameText.Name(line.StepName(tier)))}\n{ItemDisplayNames.Resolve(line.RelicId(row, tier))}");
            }
        }, selectedColumn: selected,
            columnHelp: tier => Enumerable.Range(0, jobs.Count).Any(row => current[row] == tier && StageRunnable(line, line.StepName(tier), row)) ? RelicsStrings.StageForJobsTooltip : null,
            columnClicked: tier => clicked = tier);
        DrawStageForJobs(line, clicked);
        ImGui.Spacing();
        return selected;
    }

    private void DrawStageForJobs(RelicLine line, int clicked)
    {
        if (clicked >= 0)
        {
            askedStage = clicked;
            ImGui.OpenPopup("##stage_for_jobs");
        }

        using var popup = ImRaii.Popup("##stage_for_jobs");
        if (!popup)
        {
            return;
        }

        var stepName = line.StepName(askedStage);
        int[] slots = [.. Enumerable.Range(0, line.JobList.Count).Where(slot => IsOnStage(line, slot, askedStage))];
        int[] noGearset = [.. slots.Where(slot => IsJobBound(line, stepName, slot) && GearsetFor(line.JobList[slot]) < 0)];
        int[] ready = [.. slots.Except(noGearset)];
        string Jobs(int[] of) => string.Join(", ", of.Select(slot => GameText.Job(line.JobList[slot])));
        var skipped = noGearset.Length == 0 ? null : Loc.Format(RelicsStrings.RunnerNoGearsetFor, Jobs(noGearset));

        ImGui.TextColored(HeaderColor, GameText.Name(stepName));
        ImGui.PushTextWrapPos(RunnerWidth);
        if (ready.Length > 0)
        {
            ImGui.TextUnformatted(Loc.Format(RelicsStrings.StageForJobsList, Jobs(ready)));
        }

        if (skipped is not null)
        {
            ImGui.TextColored(WarningColor, skipped);
        }

        ImGui.PopTextWrapPos();
        using (ImRaii.Disabled(stepRunner.IsRunning || ready.Length == 0))
        {
            if (Widgets.PrimaryButton(RelicsStrings.DoThisStep + "##stage_for_jobs_start"))
            {
                chainLine = line;
                chainLastTier = null;
                chainJobs = new(stepName, ready, skipped);
                chainManual.Clear();
                ChainTick();
                ImGui.CloseCurrentPopup();
            }
        }

        if (stepRunner.IsRunning)
        {
            Widgets.Tooltip(RelicsStrings.RunnerAnotherStepIsRunning, ImGuiHoveredFlags.AllowWhenDisabled);
        }
    }

    private (int Value, int Max)? StageProgress(RelicLine line, int slot, int tier)
    {
        if (line.CollectType != ZodiacLine)
        {
            return null;
        }

        var from = line.RelicId(slot, tier - 1);
        return line.StepName(tier) switch
        {
            "Animus" when ZodiacProgress.Groups(from) is not null => BookCount(from),
            "Novus" when ZodiacProgress.Scroll(NovusOf(line, slot)) is { Held: true } scroll => (scroll.Infused, scroll.Limit),
            "Nexus" when ZodiacProgress.Light(from) is { } light => (light, ZodiacProgress.FullLight),
            "Zeta" when ZodiacProgress.Mahatma(from) is { } mahatma => (mahatma.Complete ? ZodiacProgress.MahatmaCount : mahatma.Mahatma - 1, ZodiacProgress.MahatmaCount),
            _ => null,
        };
    }

    private int DrawArmorGroupTierTable(ArmorSet set, string[] groups, int selected, RelicOwnership ownership)
    {
        var firstGroup = IsJobArmorSet(set) ? RelicsStrings.AllJobs : RelicsStrings.AllRoles;
        string[] labels = [firstGroup, .. groups];
        Widgets.BlockGrid("##ArmorGroupTierTable", labels.Max(label => ImGui.CalcTextSize(label).X), [.. set.Tiers.Select(tier => GameText.Name(tier.Label))], labels.Length, (row, height) =>
        {
            int? group = row == 0 ? null : row - 1;
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((height - ImGui.GetTextLineHeight()) / 2f));
            var next = FirstIncompleteArmorTier(set, ownership, group);
            ImGui.TextColored(group == armorGroup ? AccentColor : MutedColor, labels[row]);
            for (var tier = 0; tier < set.Tiers.Count; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(tier);
                var (owned, total) = ArmorGroupProgress(set.Tiers[tier], ownership, group);
                if (Widgets.Block("##block", $"{owned}/{total}", height, owned > 0 && tier == next ? AccentColor : null, (float)owned / Math.Max(1, total),
                        group == armorGroup && tier == selected, total > 0 && owned >= total))
                {
                    armorGroup = group;
                    selected = tier;
                }

                Widgets.Tooltip($"{labels[row]} - {GameText.Name(set.Tiers[tier].Label)}");
            }
        }, selectedColumn: selected);
        ImGui.Spacing();
        return selected;
    }

    private Job followedJob;

    private void FollowPlayerJob()
    {
        var current = PlayerJob.Current;
        if (current == Job.ADV || current == followedJob || stepRunner.IsRunning || chainLine is not null)
        {
            return;
        }

        followedJob = current;
        if (catalog.LinesFor(config.DetailExpansionId).FirstOrDefault(line => line.CollectType == config.DetailCollectType) is { } line
            && line.JobList.IndexOf(current) is >= 0 and var slot
            && current != JobOf(config.DetailJob)
            && CurrentStepTier(line, slot, GetOwnership()) < VisibleTierCount(line))
        {
            SelectJob(line, current);
        }
    }

    private int DefaultJobSlot(RelicLine line, RelicOwnership ownership) =>
        RelicStatusService.DefaultJobSlot(
            line.JobList.IndexOf(PlayerJob.Current),
            [.. line.JobList.Select((_, slot) => CurrentStepTier(line, slot, ownership))],
            VisibleTierCount(line));

    private void SelectJob(RelicLine line, Job job)
    {
        config.DetailJob = job.ToString();
        config.OnSettingChanged();
        inspectedRelic = (line.CollectType, job, CharacterScope.CurrentContentId);
        inspectedTier = null;
    }

    private static bool WrapSameLine(bool sameLine, float width, float right)
    {
        var fits = sameLine && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right;
        if (fits)
        {
            ImGui.SameLine();
        }

        return fits;
    }
}
