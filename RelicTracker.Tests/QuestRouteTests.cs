using RelicTracker.Framework;
using RelicTracker.Runner;
using System.Text.Json;
using Xunit;

namespace RelicTracker.Tests;

public class QuestRouteTests
{
    // Pugilist's quests: 178 > 532 > 553 for characters who started as one, 533 for the others; 555 and 698 split the same way.
    private static readonly Dictionary<uint, (uint[] Before, bool AnyOne)> Pugilist = new()
    {
        [178] = ([], false),
        [532] = ([178], false),
        [553] = ([532], false),
        [533] = ([], false),
        [554] = ([553, 533], true),
        [555] = ([554, 533], false),
        [698] = ([554, 553], false),
        [558] = ([555, 698], true),
        [705] = ([], false),
        [1121] = ([558, 705], false),
    };

    private static readonly uint[] Prerequisites = [178, 532, 553, 533, 554, 555, 698, 558, 705];

    private static List<uint> Needed(uint[] done, params uint[] canStart) =>
        QuestRoute.StillNeeded(Prerequisites, [1121], quest => Pugilist[quest], done.Contains, canStart.Contains);

    [Fact]
    public void TheOtherRouteIsNeverAskedFor()
    {
        Assert.Empty(Needed([533, 554, 555, 558, 705]));
        Assert.Empty(Needed([178, 532, 553, 554, 698, 558, 705]));
        Assert.Equal([705u], Needed([533, 554, 555, 558]));
    }

    [Fact]
    public void AHalfDoneChainStaysOnItsOwnRoute()
    {
        Assert.Equal([555u, 558u], Needed([533, 554, 705], 555));
        Assert.Equal([698u, 558u], Needed([178, 532, 553, 554, 705], 698));
    }

    [Fact]
    public void ANewCharacterGetsTheRouteThatCanBeStarted()
    {
        Assert.Equal([533u, 554u, 555u, 558u], Needed([705], 533));
        Assert.Equal([178u, 532u, 553u, 554u, 698u, 558u], Needed([705], 178));
    }

    [Fact]
    public void QuestsWithoutALinkStillCount() =>
        Assert.Equal([9u], QuestRoute.StillNeeded([9], [], _ => ([], false), _ => false, _ => false));
}

public class QuestMatchTests
{
    private static readonly Dictionary<string, Dictionary<string, StepQuests>> Stages = Load();

    private static Dictionary<string, Dictionary<string, StepQuests>> Load([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, StepQuests>>>(
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "..", "data", "extracted", "relic_actions.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Theory]
    [InlineData("A Relic Reborn", 357)]
    [InlineData("A Relic Reborn", 361)]
    [InlineData("Anima Weapons", 2328)]
    [InlineData("Anima Weapons", 2396)]
    [InlineData("Resistance Weapons", 4039)]
    [InlineData("Phantom Weapons", 5455)]
    [InlineData("Phantom Weapons", 5503)]
    [InlineData("Skysteel Tools", 3849)]
    public void QuestionablesManualQuestsArePartOfTheirRelic(string relic, uint quest) =>
        Assert.True(QuestMatch.IsPartOf(Stages[relic].Values, 0, quest));

    [Fact]
    public void TheFirstRelicQuestBelongsToItsJobOnly()
    {
        Assert.True(QuestMatch.IsPartOf(Stages["A Relic Reborn"].Values, 2, 1119));
        Assert.False(QuestMatch.IsPartOf(Stages["A Relic Reborn"].Values, 0, 1119));
    }

    [Fact]
    public void AStageHelpsOnlyWithAnItemItGives()
    {
        Assert.True(QuestMatch.Helps(5455, [50059], null, [50059, 1]));
        Assert.False(QuestMatch.Helps(3944, [30886], null, [32957, 32958]));
    }

    [Fact]
    public void WithoutAnItemOnlyTheAnimaGrindsHelp()
    {
        Assert.True(QuestMatch.Helps(2396, [], Stages["Anima Weapons"]["Complete"], []));
        Assert.True(QuestMatch.Helps(2328, [], Stages["Anima Weapons"]["Reconditioned"], []));
        Assert.False(QuestMatch.Helps(2396, [], Stages["Anima Weapons"]["Reconditioned"], []));
        Assert.False(QuestMatch.Helps(5505, [], Stages["Phantom Weapons"]["Occultum"], [1]));
    }

    [Theory]
    [InlineData(3, new[] { 1, 3 }, 3)]
    [InlineData(-1, new[] { 1 }, 1)]
    [InlineData(0, new[] { 1, 3 }, null)]
    [InlineData(0, new int[0], null)]
    public void ThePlayersOwnJobDecidesBetweenRelics(int current, int[] slots, int? expected) =>
        Assert.Equal(expected, QuestMatch.PickSlot(current, slots));
}
