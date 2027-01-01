using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class RelicChainTests
{
    [Fact]
    public void FirstRunStartsTheNextStage() =>
        Assert.Equal(ChainMove.Stage, RelicChain.Next(2, 8, null, false, false));

    [Fact]
    public void AStageThatAdvancedMovesOn() =>
        Assert.Equal(ChainMove.Stage, RelicChain.Next(3, 8, 2, false, false));

    [Fact]
    public void AStageThatDidNotAdvancePreparesTheRestOnce()
    {
        Assert.Equal(ChainMove.Prepare, RelicChain.Next(2, 8, 2, false, false));
        Assert.Equal(ChainMove.Blocked, RelicChain.Next(2, 8, 2, false, true));
    }

    [Fact]
    public void AFailureEndsTheRunEvenMidChain() =>
        Assert.Equal(ChainMove.Failed, RelicChain.Next(3, 8, 2, true, false));

    [Fact]
    public void TheLastStageFinishes() =>
        Assert.Equal(ChainMove.Finished, RelicChain.Next(8, 8, 7, false, false));
}

public class JobRoundsTests
{
    [Fact]
    public void RunsTheJobsInOrderAndSkipsOnesThatLeftTheStage()
    {
        var rounds = new JobRounds("Hyperconductive", [1, 2, 5], null);
        Assert.Equal((1, 1), (rounds.Next(false, _ => true), rounds.Number));
        Assert.Equal((5, 3), (rounds.Next(false, slot => slot != 2), rounds.Number));
        Assert.Null(rounds.Next(false, _ => true));
        Assert.Empty(rounds.Left);
    }

    [Fact]
    public void AFailedStepStopsTheRunBeforeTheNextJob()
    {
        var rounds = new JobRounds("Hyperconductive", [1, 2], null);
        Assert.Equal(1, rounds.Next(false, _ => true));
        Assert.Null(rounds.Next(true, _ => true));
    }

    [Fact]
    public void JobsWithTheSameTaskLeftShareALine()
    {
        var rounds = new JobRounds("Hyperconductive", [1, 2, 3], "No gearset for SCH");
        rounds.AddLeft("MNK", ["Get 5 x Oil", "Hand in"]);
        rounds.AddLeft("WAR", ["Get 5 x Oil"]);
        rounds.AddLeft("DRG", []);
        Assert.Equal(["No gearset for SCH", "MNK, WAR: Get 5 x Oil", "MNK: Hand in"], rounds.Left);
    }
}
