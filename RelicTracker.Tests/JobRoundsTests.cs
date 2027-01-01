using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class JobRoundsTests
{
    [Fact]
    public void RunsTheJobsInOrderAndSkipsOnesThatLeftTheStage()
    {
        var rounds = new JobRounds("Hyperconductive", [1, 2, 5], null);
        Assert.Equal((1, 1), (rounds.Next(_ => true), rounds.Number));
        Assert.Equal((5, 3), (rounds.Next(slot => slot != 2), rounds.Number));
        Assert.Null(rounds.Next(_ => true));
        Assert.Empty(rounds.Left);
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
