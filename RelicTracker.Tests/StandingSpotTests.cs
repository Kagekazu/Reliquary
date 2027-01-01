using System.Numerics;
using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class StandingSpotTests
{
    private static readonly Vector3 Npc = new(100, 10, 100);
    private static readonly Vector3 Player = new(110, 10, 100);

    private static Vector3? Flat(Vector3 point) => point with { Y = 10 };

    private static Vector3[] Around(int seed, Vector3[]? others = null, Func<Vector3, Vector3?>? floor = null, Func<Vector3, bool>? sees = null, Func<Vector3, bool>? canLand = null) =>
        StandingSpot.Around(Npc, Player, others ?? [], floor ?? Flat, sees ?? (_ => true), canLand ?? (_ => true), random: new Random(seed));

    [Fact]
    public void SpotsDifferAndAreInTalkingRangeOnTheSideYouComeFrom()
    {
        var first = Enumerable.Range(0, 200).Select(seed => Around(seed)[0]).ToList();
        Assert.All(first, spot => Assert.InRange(Vector3.Distance(spot, Npc), StandingSpot.Nearest, StandingSpot.Farthest));
        Assert.All(first, spot => Assert.True(MathF.Abs(MathF.Atan2(spot.Z - Npc.Z, spot.X - Npc.X)) <= MathF.PI * 0.41f));
        Assert.Equal(200, first.Distinct().Count());
    }

    [Fact]
    public void AWallOnYourSideStillLeavesTheOtherSide()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            Assert.NotEmpty(Around(seed, sees: spot => spot.X < Npc.X));
        }
    }

    [Fact]
    public void ACrowdIsAvoidedButNeverStopsTheTrip()
    {
        Vector3[] left = [.. Enumerable.Range(0, 11).Select(step => Npc + new Vector3(step / 2f, 0, -2.5f))];
        Assert.All(Enumerable.Range(0, 200).Select(seed => Around(seed, left)[0]), spot => Assert.True(left.Min(other => Vector3.Distance(other, spot)) >= 1.5f));

        Vector3[] everywhere = [.. from x in Enumerable.Range(-6, 13) from z in Enumerable.Range(-6, 13) select Npc + new Vector3(x, 0, z)];
        Assert.NotEmpty(Around(1, everywhere));
    }

    [Fact]
    public void LandableGroundComesBeforeRoom()
    {
        var spots = Around(1, [Npc + new Vector3(2, 0, 0)], canLand: spot => spot.X > Npc.X);
        var landable = spots.Count(spot => spot.X > Npc.X);
        Assert.InRange(landable, 1, spots.Length - 1);
        Assert.All(spots.Take(landable), spot => Assert.True(spot.X > Npc.X));
    }

    [Theory]
    [InlineData(20f, 0.45f)]
    [InlineData(0.2f, 0.2f)]
    [InlineData(0f, 0f)]
    public void TheLandingIsShortOfTheSpotButNotPastThePlayer(float away, float expected)
    {
        var at = StandingSpot.LandsAt(Npc, Npc + new Vector3(0, 7, away));
        Assert.Equal(Npc.Z + expected, at.Z, 0.001f);
        Assert.Equal(Npc.Y, at.Y);
    }

    [Fact]
    public void AnotherFloorOrNoFloorIsNoSpot()
    {
        Assert.Empty(Around(1, floor: point => point with { Y = 14 }));
        Assert.Empty(Around(1, floor: _ => null));
    }

    [Fact]
    public void AFateSpotLiesWithinItsCircle()
    {
        var random = new Random(1);
        var spots = Enumerable.Range(0, 500).Select(_ => StandingSpot.Within(Npc, 10, random)).ToList();
        Assert.All(spots, spot => Assert.InRange(Vector3.Distance(spot, Npc), 0, 10));
        Assert.Contains(spots, spot => Vector3.Distance(spot, Npc) > 8);
        Assert.Equal(500, spots.Distinct().Count());
    }

    [Fact]
    public async Task AWalkWithoutAReachableSpotFailsInsteadOfStandingOnTheNpc()
    {
        List<Vector3> stood = [];
        Task Walk(IEnumerable<Vector3> spots) => StandingSpot.Walk(() => Task.CompletedTask, () => false, () => spots, _ => Task.FromResult<float?>(null), spot =>
        {
            stood.Add(spot);
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None, lookMs: 0);

        Assert.Equal("no spot", (await Assert.ThrowsAsync<InvalidOperationException>(() => Walk([]))).Message);
        Assert.Equal("no spot", (await Assert.ThrowsAsync<InvalidOperationException>(() => Walk([Npc]))).Message);
        Assert.Empty(stood);
    }

    [Fact]
    public async Task AWalkLooksAgainUntilTheFloorIsKnown()
    {
        var looks = 0;
        List<Vector3> stood = [];
        await StandingSpot.Walk(() => Task.CompletedTask, () => looks < 4, () => ++looks < 5 ? [] : [Npc], _ => Task.FromResult<float?>(1), spot =>
        {
            stood.Add(spot);
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None, lookMs: 150);

        Assert.Equal((5, 1), (looks, stood.Count));
    }

    [Fact]
    public async Task AWalkSkipsTheSpotsBesideOneThatIsCutOff()
    {
        List<Vector3> asked = [];
        await StandingSpot.Walk(() => Task.CompletedTask, () => false, () => [Npc, Npc + new Vector3(0.5f, 0, 0), Player], spot =>
        {
            asked.Add(spot);
            return Task.FromResult<float?>(spot == Player ? 1 : null);
        }, _ => Task.CompletedTask, "no spot", CancellationToken.None);

        Assert.Equal([Npc, Npc, Player], asked);
    }

    [Theory]
    [InlineData(0f, 99f, false, true)]
    [InlineData(0.9f, 99f, false, true)]
    [InlineData(4f, 99f, false, false)]
    [InlineData(4f, 0f, false, false)]
    [InlineData(4f, 0f, true, true)]
    public async Task ASpotOnlyCountsWhenAPathGoesAllTheWay(float walkEndsShort, float flightEndsShort, bool canFly, bool reachable)
    {
        Task<Vector3[]> Path(bool fly) => Task.FromResult<Vector3[]>([Player, Npc + new Vector3(fly ? flightEndsShort : walkEndsShort, 0, 0)]);

        Assert.Equal(reachable, await StandingSpot.LengthTo(Path, Player, Npc, canFly) != null);
        Assert.Null(await StandingSpot.LengthTo(_ => Task.FromResult<Vector3[]>([]), Player, Npc, canFly));
    }

    [Fact]
    public async Task ASpotNearbyIsOneTrip()
    {
        List<Vector3> stood = [];
        await StandingSpot.Walk(() => throw new InvalidOperationException("first trip"), () => false, () => [Npc], _ => Task.FromResult<float?>(20), spot =>
        {
            stood.Add(spot);
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None);
        Assert.Equal([Npc], stood);
    }

    [Fact]
    public async Task ASpotSeenOnTheWayReplacesTheFirstTrip()
    {
        TaskCompletionSource first = new();
        var looks = 0;
        List<Vector3> stood = [];
        await StandingSpot.Walk(() => first.Task, () => false, () => ++looks < 3 ? [] : [Npc], _ => Task.FromResult<float?>(20), spot =>
        {
            stood.Add(spot);
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None);
        Assert.Equal([Npc], stood);
        Assert.False(first.Task.IsCompleted);
    }

    [Fact]
    public async Task ALongWayRoundOnlyCountsAfterTheFirstTrip()
    {
        TaskCompletionSource first = new();
        var checks = 0;
        var checksAtTheSpot = 0;
        await StandingSpot.Walk(() => first.Task, () => false, () => [Npc], _ =>
        {
            if (++checks == 3)
            {
                first.SetResult();
            }

            return Task.FromResult<float?>(61);
        }, _ =>
        {
            checksAtTheSpot = checks;
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None);
        Assert.Equal(4, checksAtTheSpot);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATripThatIsStoppedOrFailsDuringACheckIsNotReplaced(bool stopped)
    {
        TaskCompletionSource first = new();
        var checks = 0;
        var stood = false;
        var walk = StandingSpot.Walk(() => first.Task, () => false, () => [Npc], _ =>
        {
            if (++checks == 1)
            {
                return Task.FromResult<float?>(61);
            }

            if (stopped)
            {
                first.SetCanceled();
            }
            else
            {
                first.SetException(new InvalidOperationException("no way there"));
            }

            return Task.FromResult<float?>(20);
        }, _ =>
        {
            stood = true;
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None);
        var end = await Assert.ThrowsAnyAsync<Exception>(() => walk);
        Assert.Equal((stopped, false), (end is OperationCanceledException, stood));
        Assert.Equal(!stopped, end.Message == "no way there");
    }

    [Theory]
    [InlineData(50f, 10f, true, 50f)]
    [InlineData(100f, 30f, true, 30f)]
    [InlineData(100f, 30f, false, 100f)]
    public async Task AFlightOnlyCountsWhenTheWalkIsLong(float walk, float flight, bool canFly, float expected)
    {
        Task<Vector3[]> Path(bool fly) => Task.FromResult<Vector3[]>([Npc + new Vector3(0, fly ? flight / 2 : walk / 2, 0), Npc]);

        Assert.Equal(expected, (await StandingSpot.LengthTo(Path, Npc, Npc, canFly))!.Value, 0.01f);
    }
}
