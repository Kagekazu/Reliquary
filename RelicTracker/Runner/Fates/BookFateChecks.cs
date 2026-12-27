namespace RelicTracker.Runner.Fates;

public sealed class BookFateChecks
{
    public const long EveryMs = 10 * 60_000;
    public const long LookMs = 60_000;

    private long last = long.MinValue;
    private uint book;

    public StepAction CheckAction(string label, Func<long> clockMs, bool always, Func<bool> done, Func<FateFarm> create, Func<FateFarm, string?> why, Func<FateFarm, string?> status)
    {
        FateFarm? farm = null;
        return new(
            label,
            () =>
            {
                farm = create();
                farm.Start();
                return null;
            },
            () =>
            {
                farm?.Update();
                return farm is { Finished: false };
            },
            // Once it ran, success is the farm's; the clock would fail a check that took longer than the interval.
            () => done() || (farm is null ? !always && !Due(clockMs()) : farm is { Finished: true, Failure: FarmFailure.None }),
            () => farm?.Abort(),
            // The runner calls this for a check it skipped too; that one must not restart the clock.
            () =>
            {
                if (farm is not null)
                {
                    Checked(clockMs());
                }
            },
            () => farm is null ? null : why(farm),
            () => farm is null ? null : status(farm),
            DrivesItself: true);
    }

    public bool Due(long now) => last == long.MinValue || now - last >= EveryMs;

    public void Checked(long now) => last = now;

    public void OnBook(uint note)
    {
        if (note != book)
        {
            (book, last) = (note, long.MinValue);
        }
    }
}
