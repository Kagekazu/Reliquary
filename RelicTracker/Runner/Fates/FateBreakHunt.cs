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
    public const long LookMs = 60_000;

    private readonly HashSet<uint> looked = [];
    private uint book;

    public static List<uint> ZoneOrder(uint here, IEnumerable<uint> work, IReadOnlyCollection<uint> fates) =>
        [.. work.Concat(fates).Distinct().OrderByDescending(zone => zone == here).ThenByDescending(fates.Contains)];

    public StepAction CheckAction(string label, uint zone, Func<bool> done, Func<FateFarm> create, Func<FateFarm, string?> why, Func<FateFarm, string?> status)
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
            () => done() || looked.Contains(zone) || farm is { Finished: true, Failure: FarmFailure.None },
            () => farm?.Abort(),
            () => looked.Add(zone),
            () => farm is null ? null : why(farm),
            () => farm is null ? null : status(farm),
            DrivesItself: true);
    }

    public void OnBook(uint note)
    {
        if (note != book)
        {
            book = note;
            looked.Clear();
        }
    }
}
