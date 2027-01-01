using RelicTracker.Runner.Shopping;
using Xunit;

namespace RelicTracker.Tests;

public class ShoppingTripTests
{
    private long now;

    private sealed class FakeShop : IShopWorld
    {
        public readonly List<(string Items, uint Vendor)> Purchases = [];
        public readonly List<uint> Asked = [];
        public Func<uint, uint, Task<uint?>> Nearest = (_, _) => Task.FromResult<uint?>(null);
        public string? Refusal;
        public bool Fails;
        public int Cancels;

        public bool FindsVendors { get; set; } = true;
        public bool Busy { get; set; }
        public bool Buying { get; set; }
        public bool Bought => !Fails;
        public string? Outcome => Fails ? "bags full" : null;

        public Task<uint?> NearestVendor(uint item)
        {
            Asked.Add(item);
            return Nearest(item, Purchases.Count == 0 ? 0 : Purchases[^1].Vendor);
        }

        public string? Buy(IReadOnlyList<(uint ItemId, uint Quantity)> items, uint vendor)
        {
            if (Refusal is null)
            {
                Purchases.Add((string.Join(",", items.Select(item => $"{item.ItemId}x{item.Quantity}")), vendor));
            }

            return Refusal;
        }

        public void Cancel() => Cancels++;
    }

    private ShoppingTrip Trip(FakeShop shop, params (uint, uint)[] items)
    {
        var trip = new ShoppingTrip(shop, () => now, items);
        trip.Start();
        return trip;
    }

    private void Run(ShoppingTrip trip, long ms)
    {
        for (var end = now + ms; now < end && !trip.Finished; now += 100)
        {
            trip.Update();
        }
    }

    [Fact]
    public void BuysAtTheNearestVendor()
    {
        var shop = new FakeShop { Nearest = (_, _) => Task.FromResult<uint?>(50) };
        var trip = Trip(shop, (1, 10));
        Run(trip, 2_000);
        Assert.Equal([("1x10", 50u)], shop.Purchases);
        Assert.Equal((true, true, null), (trip.Finished, trip.Succeeded, trip.Error));
    }

    [Fact]
    public void BuysTheRestFromTheVendorItIsAtBeforeGoingOn()
    {
        // From the start item 3 looks nearest elsewhere, but the first vendor sells it too.
        var shop = new FakeShop { Nearest = (item, at) => Task.FromResult<uint?>(item == 2 ? 60u : item == 3 && at != 50 ? 70u : 50u) };
        var trip = Trip(shop, (1, 10), (2, 20), (3, 30));
        Run(trip, 5_000);
        Assert.Equal([("1x10", 50u), ("3x30", 50u), ("2x20", 60u)], shop.Purchases);
        Assert.Equal([1u, 2, 3, 2, 3], shop.Asked);
        Assert.True(trip.Finished);
    }

    [Fact]
    public void ItemsWithoutANearestVendorAreBoughtTogetherAtTheEnd()
    {
        var shop = new FakeShop { Nearest = (item, _) => item == 1 ? Task.FromException<uint?>(new InvalidOperationException()) : Task.FromResult<uint?>(item == 2 ? 60u : null) };
        Run(Trip(shop, (1, 10), (2, 20), (3, 30)), 5_000);
        Assert.Equal([("2x20", 60u), ("1x10,3x30", 0u)], shop.Purchases);
    }

    [Fact]
    public void AnOlderKnightshopperGetsTheWholeListAtOnce()
    {
        var shop = new FakeShop { FindsVendors = false };
        Run(Trip(shop, (1, 10), (2, 20)), 2_000);
        Assert.Empty(shop.Asked);
        Assert.Equal([("1x10,2x20", 0u)], shop.Purchases);
    }

    [Fact]
    public void ALookupThatNeverAnswersStopsHoldingUpThePurchase()
    {
        var shop = new FakeShop { Nearest = (_, _) => new TaskCompletionSource<uint?>().Task };
        var trip = Trip(shop, (1, 10), (2, 20));
        Run(trip, ShoppingTrip.LookupMs - 500);
        Assert.Empty(shop.Purchases);
        Run(trip, 2_000);
        Assert.Equal([("1x10,2x20", 0u)], shop.Purchases);
    }

    [Fact]
    public void AFailedPurchaseEndsTheTripWithItsReason()
    {
        var shop = new FakeShop { Nearest = (_, _) => Task.FromResult<uint?>(50), Fails = true };
        var trip = Trip(shop, (1, 10), (2, 20));
        Run(trip, 2_000);
        Assert.Single(shop.Purchases);
        Assert.Equal((true, false, "bags full"), (trip.Finished, trip.Succeeded, trip.Error));

        var refused = Trip(new FakeShop { Refusal = "busy" }, (1, 10));
        Run(refused, 2_000);
        Assert.Equal((true, "busy"), (refused.Finished, refused.Error));
    }

    [Fact]
    public void WaitsForKnightshopperBetweenPurchasesAndCancelsOnlyARunningOne()
    {
        var shop = new FakeShop { Nearest = (_, _) => Task.FromResult<uint?>(50), Buying = true };
        var trip = Trip(shop, (1, 10), (2, 20));
        Run(trip, 2_000);
        Assert.Single(shop.Purchases);

        (shop.Buying, shop.Busy) = (false, true);
        Run(trip, 2_000);
        Assert.Single(shop.Purchases);

        shop.Busy = false;
        shop.Buying = false;
        trip.Update();
        Assert.Equal(2, shop.Purchases.Count);

        shop.Buying = true;
        trip.Abort();
        Assert.Equal((true, 1), (trip.Finished, shop.Cancels));

        var looking = Trip(new FakeShop { Nearest = (_, _) => new TaskCompletionSource<uint?>().Task }, (1, 10));
        looking.Update();
        looking.Abort();
        Assert.True(looking.Finished);
    }
}
