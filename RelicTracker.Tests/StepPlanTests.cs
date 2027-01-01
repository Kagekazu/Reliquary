using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using RelicTracker.Framework;
using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class StepPlanTests
{
    private const int Alchemist = 6;

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    private static T Load<T>(string file, [CallerFilePath] string self = "") =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(self)!, "..", "data", "extracted", file)), Options)!;

    private static readonly Dictionary<string, List<ExpansionMaterialRow>> Rows = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json");
    private static readonly List<RelicLine> Lines = Load<List<RelicLine>>("relic_lines.json");

    private static List<StepMaterial> Build(string expansion, string step, int slot, Func<string, uint>? owned = null) =>
        StepMaterials.Build(new() { Materials = Rows[expansion] }, step, expansion == "DoHDoL", slot, _ => false,
            (row, need) => new(need, owned?.Invoke(row.Material!) ?? 0, 0));

    [Fact]
    public void AMaterialUsedByTwoCraftsIsOneRowWithBothAmounts()
    {
        var items = Build("DoHDoL", "Crystalline", Alchemist);
        Assert.Equal(80u, Assert.Single(items, item => item.Name == "Underground Spring Water").Count.Need);
        Assert.Equal(40u, Assert.Single(items, item => item.Name == "Lunatender Blossom").Count.Need);
    }

    [Fact]
    public void AHalfFinishedCraftOnlyNeedsIngredientsForTheRest()
    {
        var all = Build("DoHDoL", "Augmented", 0);
        var product = all.First(item => item.IsCraftProduct);
        Assert.True(product.Count.Need > 1);

        var rest = Build("DoHDoL", "Augmented", 0, name => name == product.Name ? product.Count.Need - 1 : 0);
        foreach (var part in all.Where(item => item.Row.CraftOfId == product.Row.ItemId))
        {
            var need = Assert.Single(rest, item => item.Name == part.Name).Count.Need;
            Assert.Equal((part.Count.Need + product.Count.Need - 1) / product.Count.Need, need);
        }

        Assert.DoesNotContain(Build("DoHDoL", "Augmented", 0, name => name == product.Name ? product.Count.Need : 0), item => item.Row.CraftOfId == product.Row.ItemId);
    }

    [Fact]
    public void EveryStageNeedsTheSumOfItsRows()
    {
        var stages = 0;
        foreach (var line in Lines.Where(line => Rows.ContainsKey(line.Expansion)))
        {
            var isTools = line.Expansion == "DoHDoL";
            var sheet = new ExpansionSheet { Materials = Rows[line.Expansion] };
            foreach (var step in line.Steps)
            {
                var fisher = isTools && ShoppingListBuilder.ToolStepHasFisherSection(sheet, step);
                for (var slot = 0; slot < line.Jobs; slot++)
                {
                    var expected = sheet.Materials
                        .Where(row => row.Step == step && row.PerUnit > 0 && !ShoppingListBuilder.IsQuestRewardRow(row)
                            && (isTools ? ShoppingListBuilder.ToolMaterialAppliesToSlot(row.Jobs, slot, fisher)
                                : !ShoppingListBuilder.IsJobSpecific(row.Jobs) || row.Jobs[slot] == true))
                        .DistinctBy(row => (row.ItemId, row.CraftOfId))
                        .GroupBy(row => row.Material!).ToDictionary(group => group.Key, group => (uint)group.Sum(row => row.PerUnit));
                    var actual = Build(line.Expansion, step, slot).ToDictionary(item => item.Name, item => item.Count.Need);
                    Assert.Equal(expected.OrderBy(entry => entry.Key, StringComparer.Ordinal), actual.OrderBy(entry => entry.Key, StringComparer.Ordinal));
                    stages += expected.Count > 0 ? 1 : 0;
                }
            }
        }

        Assert.True(stages > 300);
    }

    private static TurnInPlan Plan()
    {
        static StepAction Action(string label) => new(label, () => null, () => false, () => true, () => { });
        var plan = new TurnInPlan();
        plan.Unlock.Add(Action("earlier quest"));
        plan.HandIns.Add(Action("material quest"));
        plan.TurnIn.Add(Action("upgrade"));
        return plan;
    }

    [Fact]
    public void PreparingALaterStageRunsNoQuests()
    {
        var plan = Plan();
        Assert.False(plan.Hold(withTurnIn: false, materialsMissing: true));
        Assert.Equal(0, plan.Unlock.Count + plan.HandIns.Count + plan.TurnIn.Count);
    }

    [Fact]
    public void MissingMaterialsHoldEverythingThatTakesThem()
    {
        var plan = Plan();
        Assert.True(plan.Hold(withTurnIn: true, materialsMissing: true));
        Assert.Single(plan.Unlock);
        Assert.Equal(0, plan.HandIns.Count + plan.TurnIn.Count);

        plan = Plan();
        Assert.False(plan.Hold(withTurnIn: true, materialsMissing: false));
        Assert.Equal(["earlier quest", "material quest", "upgrade"], new[] { plan.Unlock, plan.HandIns, plan.TurnIn }.SelectMany(part => part).Select(action => action.Label));
    }

    [Fact]
    public void AShopOpenedByTheStagesOwnQuestComesAfterTheEarlierQuests()
    {
        static StepAction Action(string label) => new(label, () => null, () => false, () => true, () => { });
        var plan = Plan();
        plan.BuyDuringQuest(() => Action("accept upgrade"), [Action("buy")]);
        Assert.Equal(["material quest", "accept upgrade", "buy", "upgrade"], plan.HandIns.Concat(plan.TurnIn).Select(action => action.Label));

        plan = Plan();
        plan.TurnIn.Clear();
        plan.BuyDuringQuest(() => Action("accept upgrade"), [Action("buy")]);
        Assert.Single(plan.HandIns);
    }

    [Fact]
    public void StagesWhoseOwnQuestOpensTheShopAreKnown()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        (string Step, StepQuests Quests)[] stages =
        [
            .. Lines.Where(line => quests.ContainsKey(line.CollectType) && Rows.ContainsKey(line.Expansion))
                .SelectMany(line => quests[line.CollectType]
                    .Where(step => Rows[line.Expansion].Any(row => row.Step == step.Key && step.Value.OpensShop(row.BuyAlternativeQuest)))
                    .Select(step => (step.Key, step.Value))),
        ];
        Assert.Equal(["Amazing", "Eclipticum", "Majestic", "Mandervillous", "Obscurum", "Resistance", "Umbrae"], stages.Select(stage => stage.Step).Order());
        Assert.All(stages, stage => Assert.Single(stage.Quests.OneTime));
    }

    [Theory]
    [InlineData("Penumbrae", 5319u, false)]
    [InlineData("Obscurum", 5455u, true)]
    [InlineData("Eclipticum", 5503u, true)]
    public void AnOccultFarmWaitsForTheMaterialsOfTheQuestBeforeItsOwn(string step, uint farmQuest, bool waits)
    {
        var open = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json")["Phantom Weapons"][step].Prerequisites;
        HashSet<uint> missing = [.. Rows["DT"].Where(row => row.Step == step && row.UnlockQuest != 0).Select(row => row.UnlockQuest - 65536u)];
        Assert.Contains(farmQuest, missing);
        Assert.Equal(waits, QuestRoute.WaitsForMaterials(farmQuest, open, missing));
        Assert.False(QuestRoute.WaitsForMaterials(farmQuest, open, new HashSet<uint> { farmQuest }));
        Assert.False(QuestRoute.WaitsForMaterials(farmQuest, [farmQuest], missing));
    }

    [Fact]
    public void AnEarlierQuestOpensAShopOnlyWhenItFinishesBeforeTheBuying()
    {
        Assert.True(QuestRoute.FinishesFirst(2, [1, 2, 3], id => id != 3));
        Assert.False(QuestRoute.FinishesFirst(3, [1, 2, 3], id => id != 3));
        Assert.False(QuestRoute.FinishesFirst(3, [1, 2, 3], id => id != 2));
        Assert.False(QuestRoute.FinishesFirst(4, [1, 2, 3], _ => true));
    }

    [Fact]
    public void OnlyTheKoboldVendorStaysClosedToAStageThatBuysThere()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        List<string> closed = [];
        foreach (var line in Lines.Where(line => Rows.ContainsKey(line.Expansion)))
        {
            HashSet<uint> done = [];
            foreach (var step in line.Steps)
            {
                var stage = quests.GetValueOrDefault(line.CollectType)?.GetValueOrDefault(step);
                var rows = Rows[line.Expansion].Where(row => row.Step == step).ToArray();
                HashSet<uint> missing = [.. rows.Where(row => row.UnlockQuest != 0).Select(row => row.UnlockQuest - 65536u)];
                uint[] open = [.. (stage?.Prerequisites ?? []).Where(id => !done.Contains(id))];
                closed.AddRange(rows.Where(row => row is { Obtain: "buy", BuyAlternativeQuest: not 0 } && stage?.OpensShop(row.BuyAlternativeQuest) != true
                        && !done.Contains(row.BuyAlternativeQuest - 65536u) && !QuestRoute.FinishesFirst(row.BuyAlternativeQuest - 65536u, open, id => !missing.Contains(id)))
                    .Select(row => $"{step}: {row.Material}"));
                done.UnionWith([.. stage?.Prerequisites ?? [], .. stage?.OneTime ?? [], .. stage?.Repeatable ?? []]);
            }
        }

        Assert.Equal(["Lucis: Vitriol", "Supra: Aldgoat Horn", "Supra: Vitriol"], closed.Order());
    }

    [Fact]
    public void AScrollSlotCountsPastTenGradesWithTheNextMateria()
    {
        ushort[][] stats = [[1315, 1316, 1317, 1318, 1319], [1381, 1382, 1383, 1384, 1385]];
        Assert.Equal(0, ZodiacProgress.ScrollPoints(0, 0, stats));
        Assert.Equal(1, ZodiacProgress.ScrollPoints(1315, 0, stats));
        Assert.Equal(10, ZodiacProgress.ScrollPoints(1381, 9, stats));
        Assert.Equal(44, ZodiacProgress.ScrollPoints(1319, 3, stats));
        Assert.Equal(0, ZodiacProgress.ScrollPoints(9, 3, stats));
    }

    [Fact]
    public void QuestsThatTakeMaterialsAreKnown()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        Assert.All(quests.Values.SelectMany(steps => steps.Values).SelectMany(step => step.Slots.Prepend(step)), step => Assert.True(step.Repeatable.Count <= 1));
        var complete = quests["Anima Weapons"]["Complete"];
        Assert.Equal((2396u, new ItemQuest(2397, 16932, 4)), (Assert.Single(complete.Repeatable), Assert.Single(complete.ItemQuests)));
        Assert.Equal(66998u, Rows["ARR"].Single(row => row.Material == "Superior Enchanted Ink").UnlockQuest);

        var zenith = Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json")["A Relic Reborn"]["Zenith"].Slots;
        Assert.Equal(new ShopExchange(1769484, 6266, 2306), Assert.Single(zenith[0].Before));
        Assert.All(zenith.Skip(1), slot => Assert.Empty(slot.Before));
    }

    [Fact]
    public void AnArcanautsPieceCoversThePhantomVisionPieceItTradesFor()
    {
        var line = Load<List<ArmorLine>>("relic_armor.json").Single(armor => armor.LineName == "Phantom Armor");
        var (arcanauts, vision) = (line.Sets.Single(set => set.Name == ArmorCostCalculator.ArcanautsSet), line.Sets.Single(set => set.Name == ArmorCostCalculator.PhantomVisionSet));
        bool Covered(int arcanautsTier, int visionTier) =>
            ArmorCostCalculator.PieceSatisfied(line, vision, visionTier, 4, id => id == arcanauts.Tiers[arcanautsTier].PieceIds[4] ? 1u : 0u);

        Assert.Equal([false, false, false, false], Enumerable.Range(0, 4).Select(tier => Covered(0, tier)));
        Assert.Equal([true, true, false, false], Enumerable.Range(0, 4).Select(tier => Covered(1, tier)));
        Assert.Equal([true, true, true, false], Enumerable.Range(0, 4).Select(tier => Covered(2, tier)));
    }

    [Fact]
    public void TiersShareTheBagsInsteadOfEachCountingThemInFull()
    {
        Dictionary<uint, uint> bags = [];
        Assert.Equal((11_250u, 0u), ArmorCostCalculator.TakeFromBags(1, 3_750, bags, _ => 11_250));
        Assert.Equal((7_500u, 3_750u), ArmorCostCalculator.TakeFromBags(1, 11_250, bags, _ => 11_250));
        Assert.Equal((0u, 100u), ArmorCostCalculator.TakeFromBags(1, 100, bags, _ => 11_250));
    }

    [Fact]
    public void CosmicStagesSavedTooEarlyAreForgottenAndNothingElse()
    {
        var config = new Configuration();
        config.ProgressByCharacter[1] = new() { InventoryStepDone = ["Cosmic Tools|CRP|0", "Cosmic Tools|MIN|2", "Skysteel Tools|CRP|0"], RelicStepDone = ["Cosmic Tools|CRP|0"] };
        config.ForgetCosmicStages();
        Assert.Equal(["Skysteel Tools|CRP|0"], config.ProgressByCharacter[1].InventoryStepDone);
        Assert.Single(config.ProgressByCharacter[1].RelicStepDone);
    }
}
