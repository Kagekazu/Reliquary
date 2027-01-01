namespace RelicTracker.Runner;

public sealed class JobRounds(string stage, IReadOnlyList<int> slots, string? skipped)
{
    private readonly List<(string Job, string Task)> left = [];

    public string Stage => stage;

    public int Total => slots.Count;

    public int Number { get; private set; }

    public IEnumerable<string> Left =>
    [
        .. skipped is null ? [] : new[] { skipped },
        .. left.GroupBy(entry => entry.Task, entry => entry.Job).Select(jobs => $"{string.Join(", ", jobs.Distinct())}: {jobs.Key}"),
    ];

    public int? Next(bool lastFailed, Func<int, bool> onStage)
    {
        while (!lastFailed && Number < slots.Count)
        {
            var slot = slots[Number++];
            if (onStage(slot))
            {
                return slot;
            }
        }

        return null;
    }

    public void AddLeft(string job, IEnumerable<string> tasks) => left.AddRange(tasks.Select(task => (job, task)));
}
