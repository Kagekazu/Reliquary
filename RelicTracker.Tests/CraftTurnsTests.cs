using RelicTracker.Runner.Crafting;
using Xunit;

namespace RelicTracker.Tests;

public sealed class CraftTurnsTests
{
    private readonly CraftTurns turns = new();
    private readonly HashSet<uint> ready = [];
    private readonly Dictionary<uint, CraftWant> wants = [];

    private void Want(uint item, int missing = 1, bool hq = false) => wants[item] = new(item, hq, missing);

    private List<string> Run(Func<CraftTurn, bool>? succeeds = null)
    {
        List<string> log = [];
        while (turns.Next([.. wants.Values.Where(want => want.Missing > 0)], (item, _) => ready.Contains(item)) is { } turn)
        {
            log.Add($"{(turn.Fetch ? "fetch" : "craft")} {turn.Amount}x{turn.Item}");
            Assert.True(log.Count < 50);
            if (succeeds?.Invoke(turn) == false)
            {
                continue;
            }

            if (turn.Fetch)
            {
                ready.Add(turn.Item);
            }
            else
            {
                wants[turn.Item] = wants[turn.Item] with { Missing = wants[turn.Item].Missing - turn.Amount };
            }
        }

        return log;
    }

    [Fact]
    public void FinishesEachItemBeforeFetchingForTheNext()
    {
        Want(1);
        Want(2, 3);
        Want(3);
        Assert.Equal(["fetch 1x1", "craft 1x1", "fetch 3x2", "craft 3x2", "fetch 1x3", "craft 1x3"], Run());
    }

    [Fact]
    public void CraftsWhatTheBagsAllowBeforeFetching()
    {
        Want(1);
        Want(2);
        ready.Add(2);
        Assert.Equal(["craft 1x2", "fetch 1x1", "craft 1x1"], Run());
    }

    [Fact]
    public void AnItemWhoseMaterialsCantBeHadDoesNotHoldUpTheRest()
    {
        Want(1);
        Want(2);
        Assert.Equal(["fetch 1x1", "fetch 1x2", "craft 1x2"], Run(turn => turn != new CraftTurn(1, 1, true)));
    }

    [Fact]
    public void FetchedMaterialsGoToTheItemTheyWereFetchedFor()
    {
        Want(1);
        Want(2);
        Assert.Equal(new CraftTurn(1, 1, true), turns.Next([.. wants.Values], (_, _) => false));
        Assert.Equal(new CraftTurn(2, 1, true), turns.Next([.. wants.Values], (_, _) => false));
        Assert.Equal(new CraftTurn(2, 1, false), turns.Next([.. wants.Values], (_, _) => true));
    }

    [Fact]
    public void HighQuality_MakesOneFirstAndTheRestOnlyIfItCameOutRight()
    {
        Want(1, 3, true);
        Assert.Equal(["fetch 3x1", "craft 1x1", "craft 2x1"], Run());

        Want(2, 3, true);
        Assert.Equal(["fetch 3x2", "craft 1x2"], Run(turn => turn.Fetch));
    }
}
