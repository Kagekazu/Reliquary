namespace RelicTracker.Runner.Shopping;

public interface IShopWorld
{
    bool FindsVendors { get; }
    Task<uint?> NearestVendor(uint item);
    bool Busy { get; }
    string? Buy(IReadOnlyList<(uint ItemId, uint Quantity)> items, uint vendor);
    bool Buying { get; }
    bool Bought { get; }
    string? Outcome { get; }
    void Cancel();
}

public sealed class ShoppingTrip(IShopWorld world, Func<long> clockMs, IReadOnlyList<(uint ItemId, uint Quantity)> items) : IRun
{
    public const long LookupMs = 10_000;
    private const long BusyMs = 10_000;

    private readonly List<(uint ItemId, uint Quantity)> left = [.. items];
    private readonly Dictionary<uint, uint> nearest = [];
    private readonly Queue<uint> unknown = new();
    private Task<uint?>? lookup;
    private uint asked;
    private uint here;
    private bool buying;
    private long askedAt;
    private long boughtAt;

    public bool Finished { get; private set; }

    public string? Error { get; private set; }

    public bool Succeeded { get; private set; }

    public void Start() => LookAround();

    public void Update()
    {
        if (Finished || (buying && world.Buying))
        {
            return;
        }

        if (buying)
        {
            buying = false;
            boughtAt = clockMs();
            if (left.Count == 0 || !world.Bought)
            {
                Succeeded = world.Bought;
                Error = world.Outcome;
                Finished = true;
                return;
            }
        }

        if (!Looking() && !(here != 0 && world.Busy && clockMs() - boughtAt < BusyMs))
        {
            BuyNext();
        }
    }

    public void Abort()
    {
        if (buying)
        {
            world.Cancel();
        }

        Finished = true;
    }

    private void LookAround()
    {
        nearest.Clear();
        if (world.FindsVendors)
        {
            left.ForEach(item => unknown.Enqueue(item.ItemId));
        }
    }

    private bool Looking()
    {
        if (lookup is not null)
        {
            if (!lookup.IsCompleted && clockMs() - askedAt < LookupMs)
            {
                return true;
            }

            if (lookup is { IsCompletedSuccessfully: true, Result: { } vendor })
            {
                nearest[asked] = vendor;
            }
            else if (!lookup.IsCompleted)
            {
                unknown.Clear();
            }

            lookup = null;
        }

        if (!unknown.TryDequeue(out asked))
        {
            return false;
        }

        askedAt = clockMs();
        lookup = world.NearestVendor(asked);
        return true;
    }

    private void BuyNext()
    {
        (uint ItemId, uint Quantity)[] next = [.. left.Where(item => nearest.ContainsKey(item.ItemId)).OrderByDescending(item => nearest[item.ItemId] == here).Take(1)];
        var vendor = next.Length > 0 ? nearest[next[0].ItemId] : 0;
        if (vendor == 0)
        {
            next = [.. left];
        }

        Error = world.Buy(next, vendor);
        Finished = Error is not null;
        buying = !Finished;
        left.RemoveAll(next.Contains);
        if (vendor != here)
        {
            here = vendor;
            LookAround();
        }
    }
}
