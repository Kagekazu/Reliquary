namespace RelicTracker.Runner.Fates;

public sealed class FateBreakHunt(Func<long> clockMs, Func<string?> startHunt, Func<bool> hunting, Action stopHunt, Func<bool> killed, Func<ushort> fateUp, Func<ushort, FateFarm> fateFarm) : IRun
{
    // WahTools can take a while (travel) to report busy after accepting a hunt.
    private const long StartGraceMs = 30_000;
    private const long FateCheckMs = 1_000;

    private long huntStarted;
    private bool sawHunting;
    private long lastFateCheck = long.MinValue;
    private readonly HashSet<ushort> tried = [];

    public bool Finished { get; private set; }

    public string? Error { get; private set; }

    public FateFarm? Farm { get; private set; }

    public FateFarm? FailedFarm { get; private set; }

    public bool Succeeded => Finished && Error is null && FailedFarm is null;

    public void Start() => StartHunt();

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        if (Farm is not null)
        {
            Farm.Update();
            if (!Farm.Finished)
            {
                return;
            }

            var farm = Farm;
            Farm = null;
            if (farm.Failure != FarmFailure.None)
            {
                FailedFarm = farm;
                Finished = true;
                return;
            }

            if (killed())
            {
                Finished = true;
                return;
            }

            StartHunt();
            return;
        }

        var now = clockMs();
        if (lastFateCheck == long.MinValue || now - lastFateCheck >= FateCheckMs)
        {
            lastFateCheck = now;
            if (fateUp() is var fate and not 0 && tried.Add(fate))
            {
                stopHunt();
                Farm = fateFarm(fate);
                Farm.Start();
                return;
            }
        }

        if (hunting())
        {
            sawHunting = true;
            return;
        }

        Finished = sawHunting || now - huntStarted > StartGraceMs;
    }

    public void Abort()
    {
        Farm?.Abort();
        Farm = null;
        stopHunt();
        Finished = true;
    }

    private void StartHunt()
    {
        huntStarted = clockMs();
        sawHunting = false;
        Error = startHunt();
        Finished = Error is not null;
    }
}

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
