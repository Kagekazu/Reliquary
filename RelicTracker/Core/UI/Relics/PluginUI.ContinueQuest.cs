using RelicTracker.Framework;
using RelicTracker.Resources;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    public bool CanContinueQuest(uint quest, uint[] missing) => StageFor(quest, missing) is not null;

    public bool ContinueQuest(uint quest, uint[] missing)
    {
        if (StageFor(quest, missing) is not var (line, stepName, slot))
        {
            return false;
        }

        StartStage(line, stepName, slot, withTurnIn: true, $"{GameText.Name(stepName)} ({GameText.Job(line.JobList[slot])})");
        return true;
    }

    private (RelicLine Line, string StepName, int Slot)? StageFor(uint quest, uint[] missing)
    {
        if (stepRunner.IsRunning || chainLine is not null)
        {
            return null;
        }

        foreach (var line in catalog.Lines)
        {
            StepQuests?[] stages = [.. line.Steps.Select(step => catalog.QuestsFor(line.CollectType, step))];
            int[] slots = [.. Enumerable.Range(0, line.JobList.Count)
                .Where(slot => QuestMatch.IsPartOf(stages, slot, quest) && CurrentStageHelps(line, slot, quest, missing))];
            if (QuestMatch.PickSlot(line.JobList.IndexOf(PlayerJob.Current), slots) is not { } slot)
            {
                continue;
            }

            var stepName = line.StepName(CurrentStepTier(line, slot, GetOwnership()));
            var (wrongJob, gearset) = JobFor(line, stepName, line.JobList[slot]);
            if (!wrongJob || gearset >= 0)
            {
                return (line, stepName, slot);
            }
        }

        return null;
    }

    private bool CurrentStageHelps(RelicLine line, int slot, uint quest, uint[] missing)
    {
        var tier = CurrentStepTier(line, slot, GetOwnership());
        if (tier >= VisibleTierCount(line) || !StageRunnable(line, line.StepName(tier), slot))
        {
            return false;
        }

        var stepName = line.StepName(tier);
        var stage = catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot);
        return QuestMatch.Helps(quest, missing, stage,
        [
            line.RelicId(slot, tier),
            .. stage?.ItemQuests.Select(entry => entry.Item) ?? [],
            .. GetStepItems(line, stepName, slot).SelectMany(item => item.ItemIds ?? []),
        ]);
    }
}
