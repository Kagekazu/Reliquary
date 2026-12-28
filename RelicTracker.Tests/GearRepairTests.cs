using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class GearRepairTests
{
    private sealed class FakeGear : IGearWorld
    {
        public float LowestCondition { get; set; } = 45;
        public bool InCombat { get; set; }
        public bool Busy => false;
        public bool InConversation => false;
        public bool WindowOpen { get; set; }
        public bool CanSelfRepair { get; init; } = true;
        public bool SelfWorks = true, CanTravel = true, NpcWorks = true;
        public int Steps, StepsOnTheWay, Trips, TripStops;
        private int travelTicks;

        public void RepairStep(bool atNpc)
        {
            Steps++;
            StepsOnTheWay += travelTicks > 0 ? 1 : 0;
            if (!WindowOpen)
            {
                WindowOpen = true;
            }
            else if (atNpc ? NpcWorks : SelfWorks)
            {
                LowestCondition = 100;
            }
        }

        public void CloseWindow() => WindowOpen = false;

        public bool StartTrip(out string? error)
        {
            Trips++;
            travelTicks = 50;
            error = CanTravel ? null : "not loaded";
            return CanTravel;
        }

        public bool Travelling => travelTicks > 0 && travelTicks-- > 0;

        public string? TripError { get; init; }

        public void StopTrip() => TripStops++;
    }

    private readonly List<string?> gaveUp = [];
    private long now;

    private GearRepair Repair(FakeGear gear, int percent = 50) => new(gear, () => now, () => percent, gaveUp.Add);

    private void Finish(GearRepair repair)
    {
        for (var tick = 0; tick < 10_000 && repair.Update(); tick++)
        {
            now += 100;
        }

        Assert.False(repair.Update());
    }

    [Theory]
    [InlineData(51, 50, false)]
    [InlineData(50, 50, true)]
    [InlineData(10, 0, false)]
    [InlineData(99, 99, false)]
    public void StartsAtTheChosenPercentAndNeverAtZero(float condition, int percent, bool needed) =>
        Assert.Equal(needed, Repair(new() { LowestCondition = condition }, percent).Needed);

    [Fact]
    public void RepairsByHandAndClosesTheWindow()
    {
        var gear = new FakeGear();
        Finish(Repair(gear));
        Assert.Equal((100f, false, 0), (gear.LowestCondition, gear.WindowOpen, gear.Trips));
        Assert.Empty(gaveUp);
    }

    [Fact]
    public void GoesStraightToAnNpcWhenThePlayerCantRepair()
    {
        var gear = new FakeGear { CanSelfRepair = false, SelfWorks = false };
        Finish(Repair(gear));
        Assert.Equal((100f, false, 1, 0), (gear.LowestCondition, gear.WindowOpen, gear.Trips, gear.StepsOnTheWay));
        Assert.InRange(now, 0, 10_000);
        Assert.Empty(gaveUp);
    }

    [Theory]
    [InlineData(true, 1, null)]
    [InlineData(false, 0, "not loaded")]
    public void ARepairThatCantBeDoneIsLeftForHalfAnHour(bool canTravel, int tripStops, string? why)
    {
        var gear = new FakeGear { CanSelfRepair = false, CanTravel = canTravel, NpcWorks = false };
        var repair = Repair(gear);
        Finish(repair);
        Assert.Equal((tripStops, false), (gear.TripStops, gear.WindowOpen));
        Assert.False(repair.Needed);
        Assert.Equal([why], gaveUp);
        now += 30 * 60_000;
        Assert.True(repair.Needed);
    }

    [Fact]
    public void StartingAgainSkipsTheHalfHour()
    {
        var gear = new FakeGear { CanSelfRepair = false, CanTravel = false };
        var repair = Repair(gear);
        Finish(repair);
        Assert.False(repair.Needed);
        repair.TryAgain();
        Assert.True(repair.Needed);
        Finish(repair);
        Assert.Equal((2, false), (gear.Trips, repair.Needed));
    }

    [Fact]
    public void ASelfRepairThatDoesNothingEnds()
    {
        var gear = new FakeGear { SelfWorks = false };
        var repair = Repair(gear);
        Finish(repair);
        Assert.Equal((0, false, false), (gear.Trips, gear.WindowOpen, repair.Needed));
        Assert.Equal([null], gaveUp);
        Assert.InRange(now, 20_000, 25_000);
    }

    [Theory]
    [InlineData(new uint[] { 5, 5, 5 }, new[] { 0, 0, 0, 0, 3, 0, 0, 0 }, true)]
    [InlineData(new uint[] { 5, 5, 5 }, new[] { 0, 0, 0, 0, 2, 0, 0, 0 }, false)]
    [InlineData(new uint[] { 5, 5, 5 }, new[] { 0, 0, 0, 0, 2, 0, 0, 1 }, true)]
    [InlineData(new uint[] { 5, 5, 8 }, new[] { 0, 0, 0, 0, 9, 0, 0, 0 }, false)]
    [InlineData(new uint[] { 5, 8 }, new[] { 0, 0, 0, 0, 0, 0, 0, 1 }, false)]
    [InlineData(new uint[] { 1 }, new[] { 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    public void DarkMatterHasToCoverEveryWornItem(uint[] worn, int[] held, bool enough) =>
        Assert.Equal(enough, GearRepair.HasDarkMatterFor(worn, from => held.Skip((int)from - 1).Sum()));

    [Fact]
    public void AFailedTripIsGivenUpAtOnce()
    {
        var gear = new FakeGear { CanSelfRepair = false, TripError = "no route" };
        var repair = Repair(gear);
        Finish(repair);
        Assert.Equal((1, 1, false), (gear.Trips, gear.TripStops, repair.Needed));
        Assert.Equal(["no route"], gaveUp);
        Assert.InRange(now, 0, 1_000);
    }

    [Fact]
    public void WaitsOutCombatAndCancelsCleanly()
    {
        var gear = new FakeGear { InCombat = true };
        var repair = Repair(gear);
        Assert.False(repair.Update());
        gear.InCombat = false;
        Assert.True(repair.Update());
        repair.Cancel();
        Assert.False(gear.WindowOpen);
        Assert.Equal(1, gear.Steps);
        Assert.Empty(gaveUp);
    }
}
