using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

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
