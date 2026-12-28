namespace RelicTracker.Runner.Retainers;

public interface ISaddlebagWorld
{
    bool IsOpen { get; }
    void Open();
    void Close();
    uint InBags(uint item, bool hq);
    bool OpenStack(uint item, bool hq);
    bool ItemMenuOpen { get; }
    void ChooseTakeAll();
}

public sealed class SaddlebagRestock(ISaddlebagWorld world, Func<long> clockMs, IReadOnlyList<RetainerRequest> requests)
    : PhasedRun<SaddlebagRestock.Phase, RestockFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long StepTimeoutMs = 15_000;
    private const long RetryMs = 500;
    private const long ArrivalMs = 3_000;

    public enum Phase { Open, Take, Done }

    private bool opened;
    private long held;
    private long? takenAt;

    public override void Update()
    {
        var late = Now - PhaseStarted > StepTimeoutMs;
        switch (CurrentPhase)
        {
            case Phase.Open:
                if (world.IsOpen)
                {
                    held = Held();
                    Next(Phase.Take);
                }
                else if (late)
                {
                    Finish(RestockFailure.Window);
                }
                else if (Due())
                {
                    opened = true;
                    world.Open();
                }

                break;
            case Phase.Take:
                Take(late);
                break;
        }
    }

    public override void Abort()
    {
        if (!Finished)
        {
            Finish(RestockFailure.None);
        }
    }

    private long Held() => requests.Sum(request => world.InBags(request.Item, request.Hq));

    private void Take(bool late)
    {
        if (Held() is var now && now > held)
        {
            held = now;
            takenAt = null;
            PhaseStarted = Now;
            late = false;
        }

        if (requests.All(request => world.InBags(request.Item, request.Hq) >= request.Target))
        {
            Finish(RestockFailure.None);
        }
        else if (late)
        {
            Finish(RestockFailure.NotReceived);
        }
        else if ((takenAt is null || Now - takenAt >= ArrivalMs) && Due())
        {
            if (world.ItemMenuOpen)
            {
                world.ChooseTakeAll();
                takenAt = Now;
                return;
            }

            var next = requests.First(request => world.InBags(request.Item, request.Hq) < request.Target);
            if (!world.OpenStack(next.Item, next.Hq))
            {
                Finish(RestockFailure.NotEnough);
            }
        }
    }

    private void Finish(RestockFailure failure)
    {
        Failure = failure;
        CurrentPhase = Phase.Done;
        if (opened)
        {
            world.Close();
        }
    }
}
