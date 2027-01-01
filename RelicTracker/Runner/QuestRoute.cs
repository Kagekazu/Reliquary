namespace RelicTracker.Runner;

public static class QuestRoute
{
    public static bool WaitsForMaterials(uint quest, IEnumerable<uint> open, IReadOnlySet<uint> materialQuests) =>
        open.TakeWhile(id => id != quest).Any(materialQuests.Contains);

    public static bool FinishesFirst(uint quest, IEnumerable<uint> open, Func<uint, bool> runs) => open.TakeWhile(runs).Contains(quest);

    public static List<uint> StillNeeded(
        IReadOnlyList<uint> prerequisites, IEnumerable<uint> targets, Func<uint, (IReadOnlyList<uint> Before, bool AnyOne)> links, Func<uint, bool> done, Func<uint, bool> canStart)
    {
        var listed = prerequisites.ToHashSet();
        uint[] goals = [.. targets];
        var earlier = prerequisites.Concat(goals).SelectMany(quest => links(quest).Before).ToHashSet();
        HashSet<uint> needed = [];
        HashSet<uint> visited = [];

        void Visit(uint quest)
        {
            if (done(quest) || !visited.Add(quest))
            {
                return;
            }

            if (listed.Contains(quest))
            {
                needed.Add(quest);
            }

            var (before, anyOne) = links(quest);
            if (!anyOne)
            {
                foreach (var step in before)
                {
                    Visit(step);
                }
            }
            else if (before.Count > 0 && !before.Any(done))
            {
                Visit(before.Cast<uint?>().FirstOrDefault(step => canStart(step!.Value)) ?? before.Cast<uint?>().FirstOrDefault(step => Open(step!.Value, [])) ?? before[^1]);
            }
        }

        bool Open(uint quest, HashSet<uint> path)
        {
            var (before, anyOne) = links(quest);
            return canStart(quest) || (path.Add(quest) && before.Count > 0
                && (anyOne ? before.Any(step => done(step) || Open(step, path)) : before.All(step => done(step) || Open(step, path))));
        }

        // Some prerequisites aren't linked in the game's data, so every loose end counts too.
        foreach (var quest in goals.Concat(prerequisites.Where(quest => !earlier.Contains(quest))))
        {
            Visit(quest);
        }

        return [.. prerequisites.Where(needed.Contains)];
    }
}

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
