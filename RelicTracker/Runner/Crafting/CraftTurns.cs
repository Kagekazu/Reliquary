namespace RelicTracker.Runner.Crafting;

public readonly record struct CraftWant(uint Item, bool Hq, int Missing);

public readonly record struct CraftTurn(uint Item, int Amount, bool Fetch);

public sealed class CraftTurns
{
    private readonly HashSet<uint> fetched = [];
    private readonly HashSet<uint> givenUp = [];
    private readonly HashSet<uint> provenHq = [];
    private CraftWant? last;
    private uint current;

    public CraftTurn? Next(IReadOnlyList<CraftWant> open, Func<uint, int, bool> craftable)
    {
        if (last is { } tried)
        {
            (open.FirstOrDefault(want => want.Item == tried.Item).Missing < tried.Missing ? provenHq : givenUp).Add(tried.Item);
        }

        last = null;
        var left = open.Where(want => !givenUp.Contains(want.Item)).ToList();

        // Another item must not use up the materials that were just fetched for this one.
        foreach (var want in left.OrderByDescending(want => want.Item == current))
        {
            // A normal-quality result wastes rare materials, so the first one shows whether the rest can go.
            for (var amount = want.Hq && !provenHq.Contains(want.Item) ? 1 : want.Missing; amount > 0; amount--)
            {
                if (craftable(want.Item, amount))
                {
                    last = want;
                    return new(want.Item, amount, false);
                }
            }
        }

        foreach (var want in left.Where(want => fetched.Add(want.Item)))
        {
            current = want.Item;
            return new(want.Item, want.Missing, true);
        }

        return null;
    }
}
