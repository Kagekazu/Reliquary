using System.Text.Json;
using RelicTracker.Framework;
using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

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
