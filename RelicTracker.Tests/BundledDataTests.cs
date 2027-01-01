using System.Text.Json;
using System.Text.Json.Serialization;
using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class BundledDataTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    private static T Load<T>(string file, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(source)!, "..", "data", "extracted", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)!;
    }

    [Theory]
    [InlineData("bossmod_fate_preset.json")]
    [InlineData("bossmod_leve_preset.json")]
    public void PresetHasOneRotationForEveryJob(string preset)
    {
        var modules = Load<JsonElement>(Path.Combine("..", preset)).GetProperty("Modules").EnumerateObject().Select(module => module.Name).ToArray();
        var jobs = Load<List<RelicLine>>("relic_lines.json").Single(line => line.CollectType == "Phantom Weapons").JobList;
        Assert.All(jobs, job => Assert.Single(modules, module => module.EndsWith(job.ToString(), StringComparison.Ordinal)));
    }

    [Fact]
    public void ChecklistMarkersBecomeKindsInEveryLanguage()
    {
        foreach (var culture in new[] { "", ".de", ".fr", ".ja", ".ko", ".zh-Hans", ".zh-Hant" })
        {
            var lines = Load<Dictionary<string, Dictionary<string, string>>>(Path.Combine("..", $"relic_checklists{culture}.json"))
                .Values.SelectMany(steps => steps.Values).SelectMany(ChecklistLine.Parse).ToArray();
            Assert.Equal(6, lines.Count(line => line.Kind == ChecklistKind.Once));
            Assert.Contains(lines, line => line.Kind == ChecklistKind.TurnIn);
            Assert.DoesNotContain(lines, line => line.Text.Contains('{'));
        }
    }

    [Fact]
    public void TradesLoadIntoTheirRecords()
    {
        var trades = Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json");
        Assert.Equal(1006972u, trades["Lucis Tools"]["Supra"].Npc);
        Assert.NotEmpty(trades["A Relic Reborn"]["Atma"].Talks!);
        Assert.NotNull(trades["Eureka Weapons"]["Base"].Menu);
    }

    [Fact]
    public void OnlyPhantomShopTradesWorkOnAnyJobOnceTheirQuestIsDone()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        string[] ShopOnly(bool done) =>
        [
            .. Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json")
                .SelectMany(line => line.Value.Select(step => (Line: line.Key, Step: step.Key, Trade: step.Value)))
                .Where(entry => quests.GetValueOrDefault(entry.Line)?.GetValueOrDefault(entry.Step) is { } needed && entry.Trade.IsShopOnly(needed, _ => done))
                .Select(entry => $"{entry.Line} {entry.Step}"),
        ];

        Assert.Equal(["Phantom Weapons Penumbrae", "Phantom Weapons Umbrae", "Phantom Weapons Obscurum", "Phantom Weapons Eclipticum", "Phantom Weapons Occultum"], ShopOnly(true));
        Assert.Empty(ShopOnly(false));
    }

    [Fact]
    public void QuestStepsLoadIntoTheirRecords()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        Assert.Contains(361u, quests["A Relic Reborn"]["Zodiac"].OneTime);
        Assert.Equal(10, quests["A Relic Reborn"]["Relic"].Slots.Count);
        Assert.Equal([539u], quests["Lucis Tools"]["Mastercraft"].ForSlot(0).OneTime);
        Assert.Equal([1423u], quests["Lucis Tools"]["Supra"].Prerequisites);
    }

    [Fact]
    public void FarmingLoadsIntoItsRecord()
    {
        var farming = Load<FateFarming>("fate_farming.json");
        Assert.True(farming.Steps["A Relic Reborn"]["Atma"].EquipPrevious);
        Assert.Equal([180u], farming.Items[7858].Zones);
        Assert.All(farming.Items.Values, item => Assert.NotEmpty(item.Zones));
        Assert.Equal([401u, 397u], farming.Items[31573].Zones);
        Assert.True(farming.Steps["Resistance Weapons"]["Augmented"].AcceptFirst);
        Assert.Equal((1111u, "Support"), (farming.Duties[31576][0].Territory, farming.Duties[31576][0].Mode));
    }

    [Fact]
    public void BooksLoadIntoTheirRecords()
    {
        var books = Load<Dictionary<uint, ZodiacBook>>("zodiac_books.json");
        Assert.Equal(9, books.Count);
        Assert.All(books.Values, book => Assert.Equal((10, 3, 3, 3), (book.Kills.Count, book.Dungeons.Count, book.Fates.Count, book.Leves.Count)));
        Assert.Equal(2001298u, books[1].EventItem);
    }

    [Fact]
    public void TomestoneFarmingLoadsIntoItsRecord()
    {
        var farming = Load<TomestoneFarming>("tomestone_farming.json");
        Assert.Equal(28u, farming.Items[1]);
        Assert.Equal(new TomestonePrice(1, 500), farming.Prices[38420]);
        Assert.Equal(2u, farming.Prices[46850].Tomestone);
        Assert.Equal((1110u, 150u), (farming.Duties[1][0].Territory, farming.Duties[1][0].Reward));
    }

    [Theory]
    [InlineData(9540u, 65892u)] // Sacred Spring Water: Wherefore Art Thou, Zodiac
    [InlineData(7885u, 0u)] // Superior Enchanted Ink
    [InlineData(5436u, 66857u)] // Aldgoat Horn: How Low Can You Go, a lock on the whole shop
    [InlineData(29661u, 69384u)] // Oddly Specific Petrified Log: Mislaid Plans, a lock on the whole shop
    public void ShopMaterialsNameTheQuestThatUnlocksThem(uint item, uint quest)
    {
        var rows = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json").Values.SelectMany(list => list);
        Assert.Equal(quest, rows.First(row => row.ItemId == item && row.Obtain == "buy").BuyAlternativeQuest);
    }

    [Theory]
    [InlineData("Animated", new uint[] { 13575, 13576 })] // Astral and Umbral Nodule
    [InlineData("Anima", new uint[] { 13577, 13578, 13579, 13580 })] // Enchanted Rubber, Carboncoat, Divine Water, Catalyst
    public void HoldingTheTradedAnimaItemsCoversEveryMaterial(string step, uint[] traded)
    {
        var sheet = new ExpansionSheet { Materials = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json")["HW"] };
        var index = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
        var rows = sheet.Materials.Where(row => row.Step == step && string.IsNullOrEmpty(row.Role)).ToArray();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(row.PerUnit, ShoppingListBuilder.QuestCreditFor(step, row.ItemId, 1, index, id => traded.Contains(id) ? 1u : 0u)));
    }

    [Fact]
    public void ResplendentChainLoadsIntoItsRecord()
    {
        var chain = Load<ResplendentChain>("resplendent_chain.json");
        Assert.Equal((1027566u, 820u), (chain.Npc, chain.Territory));
        Assert.Equal([33186u, 33194u, 33202u], chain.Slots[0].Tiers.Select(tier => tier.Material));
        Assert.Equal((33210u, 60u, 2u), (chain.Slots[0].Final, chain.Slots[0].Need, chain.Slots[0].BestReward));
    }

    [Fact]
    public void EveryLabelStillFindsItsProperty()
    {
        Assert.NotEqual(string.Empty, Load<RelicManifest>("manifest.json").SheetVersion);
        var ultimate = Load<List<RelicLine>>("ultimate_weapons.json")[0];
        Assert.True(ultimate.Jobs > 0 && ultimate.RelicIds.Count > 0);
        Assert.All(Load<List<RelicLine>>("relic_lines.json"), line => Assert.True(line.Steps.Count > 0 && line.JobList.Count == line.Jobs && line.RelicIds.Count > 0));
        Assert.Contains(Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json")["DoHDoL"], row => row is { Hq: true, PerUnit: > 0, Role: "craft" });
        Assert.Contains(Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json").Values.SelectMany(steps => steps.Values), trade => trade.Menu is { NotOptions.Count: > 0 });
        Assert.NotEmpty(Load<Dictionary<string, CollectableExchange>>("collectable_exchanges.json").Values.SelectMany(line => line.Steps.Values).SelectMany(step => step.Slots).SelectMany(slot => slot.Components).SelectMany(part => part.Sources));
    }

    [Fact]
    public void GrindLoadsIntoItsRecord()
    {
        var grind = Load<ZodiacGrind>("zodiac_grind.json");
        Assert.Equal(5u, grind.Duties[0].Content);
        Assert.Equal(1011791u, grind.Mahatma.Npc);
    }

    [Fact]
    public void EveryTradeInBelongsToOneStepAndJob()
    {
        var traded = Load<Dictionary<string, CollectableExchange>>("collectable_exchanges.json").Values.SelectMany(exchange => exchange.Steps)
            .SelectMany(step => step.Value.Slots.SelectMany((entry, slot) => entry.Components.SelectMany(component => component.Sources.Select(source => source.Collectable))
                .Concat(entry.ItemExchanges.Select(trade => trade.CostItem)).Distinct().Select(item => (Item: item, Step: step.Key, Slot: slot))))
            .ToLookup(entry => entry.Item);
        var rows = Load<JsonElement>("tool_extra_materials.json").EnumerateObject().Where(sheet => sheet.Value.ValueKind == JsonValueKind.Array)
            .SelectMany(sheet => sheet.Value.EnumerateArray())
            .Where(row => row.TryGetProperty("obtain", out var obtain) && obtain.GetString() is "fish" or "gather" or "craft")
            .Select(row => (Item: row.GetProperty("materialIds")[0].GetUInt32(), Step: row.GetProperty("step").GetString()!,
                Slot: row.TryGetProperty("jobs", out var jobs) ? jobs.EnumerateArray().Select(job => job.GetBoolean()).ToList() : []))
            .Where(row => traded.Contains(row.Item)).ToList();
        Assert.Equal(106, rows.Count);
        Assert.Equal(rows.Count, rows.DistinctBy(row => row.Item).Count());
        Assert.All(rows, row =>
        {
            var stage = Assert.Single(traded[row.Item]);
            Assert.Equal(stage.Step, row.Step);
            Assert.Equal([stage.Slot], Enumerable.Range(0, row.Slot.Count).Where(slot => row.Slot[slot]));
        });
    }

    [Fact]
    public void ExchangesLoadIntoTheirRecords()
    {
        var exchanges = Load<Dictionary<string, CollectableExchange>>("collectable_exchanges.json");
        var exchange = exchanges["Splendorous Tools"].Steps["Augmented"];
        Assert.Equal(1045069u, exchange.Npc);
        var carpenter = exchange.Slots[0].Components.Single();
        Assert.Equal((38772u, 60, 38756u, 900, 3), (carpenter.Item, carpenter.Need, carpenter.Sources[0].Collectable, carpenter.Sources[0].MinCollectability, carpenter.Sources[0].PerCollectable));
        Assert.Equal((39809u, 193, 70303u), exchanges["Splendorous Tools"].Steps["Chora-Zoi's"].Slots[10].Components[0].Sources.Select(source => (source.Collectable, source.MinCollectability, source.RequiredQuest)).Single());
        var miner = exchanges["Skysteel Tools"].Steps["Augmented Dragonsung"].Slots[8].ItemExchanges.Single();
        Assert.Equal((30335u, 50, 1770303u, 31127u, 10), (miner.Item, miner.Need, miner.Shop, miner.CostItem, miner.CostCount));
    }

    [Fact]
    public void EveryMaterialFarmAllCollectsHasAFarmStage()
    {
        var farming = Load<FateFarming>("fate_farming.json");
        var lines = Load<List<RelicLine>>("relic_lines.json");
        var rows = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json")
            .SelectMany(pair => pair.Value.Where(row => row.Obtain == "content" && !row.OneTime && (farming.Items.ContainsKey(row.ItemId) || farming.Duties.ContainsKey(row.ItemId)))
                .Select(row => (Expansion: pair.Key, Step: row.Step!.Trim())))
            .ToArray();
        Assert.Equal(12, rows.Count(row => row.Step == "Atma"));
        Assert.All(rows, row => Assert.Contains(lines, line => line.Expansion == row.Expansion
            && farming.Steps.TryGetValue(line.CollectType, out var steps) && steps.ContainsKey(row.Step)));
    }

    [Fact]
    public void EveryCountedMaterialBelongsToARelicStage()
    {
        var lines = Load<List<RelicLine>>("relic_lines.json");
        var materials = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json");
        var orphans = materials
            .SelectMany(pair => pair.Value.Where(row => row.MaterialIds.Count > 0)
                .Where(row => !lines.Any(line => line.Expansion == pair.Key && line.Steps.Contains(row.Step?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)))
                .Select(row => $"{pair.Key}: {row.Step} / {row.Material}"))
            .ToArray();
        Assert.Empty(orphans);
    }
}
