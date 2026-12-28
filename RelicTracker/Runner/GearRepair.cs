namespace RelicTracker.Runner;

public interface IGearWorld
{
    float LowestCondition { get; }
    bool InCombat { get; }
    bool Busy { get; }
    bool InConversation { get; }
    bool CanSelfRepair { get; }
    void RepairStep(bool atNpc);
    bool WindowOpen { get; }
    void CloseWindow();
    bool StartTrip(out string? error);
    bool Travelling { get; }
    string? TripError { get; }
    void StopTrip();
}

public sealed class GearRepair(IGearWorld world, Func<long> clockMs, Func<int> percent, Action<string?> gaveUp)
{
    public const int AgainMinutes = 30;
    private const float Repaired = 99f;
    private const long StepMs = 500;
    private const long SelfMs = 20_000;
    private const long NpcMs = 3 * 60_000;

    private long? started;
    private long lastStep;
    private long againAt = long.MinValue;
    private bool atNpc;

    public bool Needed => started is not null
                          || (percent() > 0 && clockMs() >= againAt && !world.InCombat && world.LowestCondition is < Repaired and var lowest && lowest <= percent());

    // Repair All does nothing at all when the dark matter doesn't cover every worn item.
    public static bool HasDarkMatterFor(IReadOnlyCollection<uint> grades, Func<uint, int> heldFrom) =>
        grades.All(grade => heldFrom(grade) >= grades.Count(other => other >= grade));

    public bool Update()
    {
        if (!Needed)
        {
            return false;
        }

        var now = clockMs();
        if (started is null)
        {
            atNpc = !world.CanSelfRepair;
            if (atNpc)
            {
                world.CloseWindow();
                if (!world.StartTrip(out var error))
                {
                    GiveUp(now, error);
                    return false;
                }
            }

            (started, lastStep) = (now, now - StepMs);
        }

        var elapsed = now - started.Value;
        var repaired = world.LowestCondition >= Repaired;
        if (repaired && !world.Busy && !world.InConversation && !world.WindowOpen)
        {
            started = null;
            return false;
        }

        if (elapsed <= (atNpc ? NpcMs : SelfMs) && !(atNpc && world.TripError is not null))
        {
            if (!world.Busy && !(atNpc && world.Travelling) && now - lastStep >= StepMs)
            {
                lastStep = now;
                if (repaired)
                {
                    world.CloseWindow();
                }
                else
                {
                    world.RepairStep(atNpc);
                }
            }

            return true;
        }

        var why = atNpc ? world.TripError : null;
        world.CloseWindow();
        Leave();
        if (!repaired)
        {
            GiveUp(now, why);
        }

        return false;
    }

    private void GiveUp(long now, string? why)
    {
        againAt = now + (AgainMinutes * 60_000);
        gaveUp(why);
    }

    public void TryAgain() => againAt = long.MinValue;

    public void Cancel()
    {
        if (started is not null)
        {
            world.CloseWindow();
            Leave();
        }
    }

    private void Leave()
    {
        if (atNpc)
        {
            world.StopTrip();
        }

        started = null;
    }
}
