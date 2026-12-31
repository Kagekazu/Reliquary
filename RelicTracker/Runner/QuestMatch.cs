using RelicTracker.Framework;

namespace RelicTracker.Runner;

public static class QuestMatch
{
    // Growing the anima and filling its density: Questionable has no item to name there.
    private static readonly uint[] Grinds = [2328, 2396];

    public static bool IsPartOf(IEnumerable<StepQuests?> stages, int slot, uint quest) =>
        stages.Select(stage => stage?.ForSlot(slot)).Any(stage => stage is not null
            && (stage.OneTime.Contains(quest) || stage.Repeatable.Contains(quest) || stage.Prerequisites.Contains(quest) || stage.ItemQuests.Any(entry => entry.Quest == quest)));

    public static bool Helps(uint quest, IReadOnlyCollection<uint> missing, StepQuests? stage, IEnumerable<uint> gives) =>
        missing.Count == 0 ? Grinds.Contains(quest) && stage?.Repeatable.Contains(quest) == true : gives.Any(missing.Contains);

    // With several jobs at that stage, only the player's own job tells which relic is meant.
    public static int? PickSlot(int current, IReadOnlyList<int> slots) => slots.Contains(current) ? current : slots is [var only] ? only : null;
}
